using System.Collections.Concurrent;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using PassionStarMCA.Models;

namespace PassionStarMCA.Services;

/// <summary>
/// Embedded ASP.NET Core Kestrel server supporting multi-room (6+ simultaneous TikTok LIVE rooms):
/// - Serves Dashboard UI + 4 transparent OBS Overlays (per room via ?room=room-1..room-6)
/// - WebSocket /ws?room=all (dashboard) or /ws?room=room-1 (specific room overlay)
/// - Multi-room REST API + combined all-rooms CSV export
/// </summary>
public sealed class LocalOverlayServer : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private sealed record WsClient(WebSocket Socket, string SubscribedRoom);

    private readonly RoomManager _rooms;
    private readonly GiftClipDownloader? _clipDownloader;
    private readonly Func<Task<object>>? _backstageDebugProvider;
    private readonly string _wwwrootPath;
    private readonly int _port;
    private readonly ConcurrentDictionary<string, WsClient> _wsClients = new();
    private WebApplication? _app;

    public string BaseUrl => $"http://127.0.0.1:{_port}";

    public LocalOverlayServer(RoomManager rooms, string wwwrootPath, int port = 5888, GiftClipDownloader? clipDownloader = null, Func<Task<object>>? backstageDebugProvider = null)
    {
        _rooms = rooms;
        _clipDownloader = clipDownloader;
        _backstageDebugProvider = backstageDebugProvider;
        _wwwrootPath = wwwrootPath;
        _port = port;

        _rooms.RoomStateChanged += (roomId, snapshot) =>
            _ = BroadcastToRoomAsync(roomId, new { type = "state", roomId, data = snapshot });

        _rooms.RoomGiftCaptured += (roomId, gift) =>
            _ = BroadcastToRoomAsync(roomId, new { type = "gift", roomId, data = gift });

        _rooms.OverviewChanged += overview =>
            _ = BroadcastToDashboardAsync(new { type = "overview", data = overview });
    }

    public async Task StartAsync(CancellationToken ct = default)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls($"http://127.0.0.1:{_port}");

        var app = builder.Build();
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });

        if (Directory.Exists(_wwwrootPath))
        {
            var provider = new PhysicalFileProvider(_wwwrootPath);
            app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = provider });
            app.UseStaticFiles(new StaticFileOptions { FileProvider = provider });
        }

        // Clean overlay routes for OBS / TikTok LIVE Studio (?room=room-1 .. room-6)
        app.MapGet("/overlay/pk-multi", () => ServeHtml("overlays/pk-multi.html"));
        app.MapGet("/overlay/pk-battle", () => ServeHtml("overlays/pk-battle.html"));
        app.MapGet("/overlay/sticker-dance", () => ServeHtml("overlays/sticker-dance.html"));
        app.MapGet("/overlay/arena", () => ServeHtml("overlays/arena.html"));

        // WebSocket hub
        app.Map("/ws", HandleWebSocketAsync);

        var api = app.MapGroup("/api");

        // Multi-room management APIs
        api.MapGet("/rooms", () => Results.Json(_rooms.GetOverview(), JsonOpts));

        api.MapPost("/rooms", async (HttpContext ctx) =>
        {
            var body = await ReadJsonAsync(ctx);
            string? label = body.TryGetProperty("label", out var l) ? l.GetString() : null;
            var created = _rooms.AddRoom(label);
            return Results.Json(created, JsonOpts);
        });

        api.MapPost("/rooms/{roomId}/rename", async (string roomId, HttpContext ctx) =>
        {
            var body = await ReadJsonAsync(ctx);
            string label = body.TryGetProperty("label", out var l) ? l.GetString() ?? "" : "";
            _rooms.RenameRoom(roomId, label);
            return Results.Ok(new { ok = true });
        });

        api.MapDelete("/rooms/{roomId}", (string roomId) =>
        {
            var eng = _rooms.GetEngine(roomId);
            eng.RequestRoomCommand("""{"action":"close-room"}""");
            bool removed = _rooms.RemoveRoom(roomId);
            return Results.Ok(new { ok = removed });
        });

        api.MapPost("/rooms/{roomId}/activate", (string roomId) =>
        {
            _rooms.SetActiveRoom(roomId);
            _rooms.GetEngine(roomId).RequestRoomCommand("""{"action":"activate-room"}""");
            return Results.Ok(new { ok = true });
        });

        // Per-room APIs (accept ?room=<roomId>, default active room)
        McaEngine EngineOf(HttpContext ctx)
        {
            string? roomId = ctx.Request.Query["room"].FirstOrDefault();
            return _rooms.GetEngine(roomId);
        }

        api.MapGet("/state", (HttpContext ctx) => Results.Json(EngineOf(ctx).GetSnapshot(), JsonOpts));
        api.MapGet("/catalog", (HttpContext ctx) => Results.Json(EngineOf(ctx).GetCatalog(), JsonOpts));
        api.MapGet("/clips", () => _clipDownloader is not null
            ? Results.Json(_clipDownloader.GetSummary(), JsonOpts)
            : Results.Json(new { enabled = false, totalFiles = 0 }, JsonOpts));
        api.MapGet("/clips/debug", () => _clipDownloader is not null
            ? Results.Json(new { stats = _clipDownloader.GetSummary(), log = _clipDownloader.GetDebugLog() }, JsonOpts)
            : Results.Json(new { log = Array.Empty<string>() }, JsonOpts));
        api.MapPost("/clips/toggle", () =>
        {
            if (_clipDownloader is null) return Results.Ok(new { enabled = false });
            _clipDownloader.Enabled = !_clipDownloader.Enabled;
            return Results.Json(_clipDownloader.GetSummary(), JsonOpts);
        });
        api.MapGet("/backstage/debug", async () =>
        {
            if (_backstageDebugProvider is null) return Results.Json(new { ready = false }, JsonOpts);
            var info = await _backstageDebugProvider();
            return Results.Json(info, JsonOpts);
        });

        api.MapPost("/room/connect", async (HttpContext ctx) =>
        {
            var body = await ReadJsonAsync(ctx);
            string channel = body.TryGetProperty("channel", out var c) ? c.GetString() ?? "" : "";
            EngineOf(ctx).RequestRoomCommand(JsonSerializer.Serialize(new { action = "connect", channel }));
            return Results.Ok(new { ok = true });
        });

        api.MapPost("/room/command", async (HttpContext ctx) =>
        {
            var raw = await new StreamReader(ctx.Request.Body).ReadToEndAsync();
            EngineOf(ctx).RequestRoomCommand(raw);
            return Results.Ok(new { ok = true });
        });

        api.MapPost("/mode", async (HttpContext ctx) =>
        {
            var body = await ReadJsonAsync(ctx);
            if (body.TryGetProperty("mode", out var m) && m.GetString() is { } mode)
                EngineOf(ctx).SetActiveMode(mode);
            return Results.Ok(new { ok = true });
        });

        api.MapPost("/settings", async (HttpContext ctx) =>
        {
            var s = await ctx.Request.ReadFromJsonAsync<ScoringSettings>(JsonOpts);
            if (s is not null) EngineOf(ctx).UpdateSettings(s);
            return Results.Ok(new { ok = true });
        });

        api.MapPost("/idols", async (HttpContext ctx) =>
        {
            var idol = await ctx.Request.ReadFromJsonAsync<IdolProfile>(JsonOpts);
            if (idol is null) return Results.BadRequest();
            var saved = EngineOf(ctx).UpsertIdol(idol);
            return Results.Json(saved, JsonOpts);
        });

        api.MapDelete("/idols/{id}", (string id, HttpContext ctx) =>
        {
            EngineOf(ctx).DeleteIdol(id);
            return Results.Ok(new { ok = true });
        });

        api.MapPost("/idols/{id}/center", (string id, HttpContext ctx) =>
        {
            EngineOf(ctx).SetActiveCenterIdol(id);
            return Results.Ok(new { ok = true });
        });

        api.MapPost("/idols/{id}/adjust", async (string id, HttpContext ctx) =>
        {
            var body = await ReadJsonAsync(ctx);
            double delta = body.TryGetProperty("delta", out var d) ? d.GetDouble() : 0;
            EngineOf(ctx).AdjustIdolScore(id, delta);
            return Results.Ok(new { ok = true });
        });

        api.MapPost("/gifts/simulate", async (HttpContext ctx) =>
        {
            var body = await ReadJsonAsync(ctx);
            string nickname = body.TryGetProperty("nickname", out var n) ? n.GetString() ?? "Fan Test" : "Fan Test";
            string giftName = body.TryGetProperty("giftName", out var g) ? g.GetString() ?? "Rose" : "Rose";
            int count = body.TryGetProperty("count", out var c) && c.TryGetInt32(out int ci) ? ci : 1;
            int? diamonds = body.TryGetProperty("diamonds", out var dm) && dm.ValueKind == JsonValueKind.Number ? dm.GetInt32() : null;
            string? idolId = body.TryGetProperty("idolId", out var ii) ? ii.GetString() : null;
            var ev = EngineOf(ctx).SimulateGift(nickname, giftName, count, diamonds, idolId);
            return Results.Json(ev, JsonOpts);
        });

        api.MapPost("/gifts/ingest", async (HttpContext ctx) =>
        {
            var body = await ReadJsonAsync(ctx);
            string nickname = body.TryGetProperty("nickname", out var n) ? n.GetString() ?? "Viewer" : "Viewer";
            string giftName = body.TryGetProperty("giftName", out var g) ? g.GetString() ?? "Gift" : "Gift";
            int count = body.TryGetProperty("count", out var c) && c.TryGetInt32(out int ci) ? ci : 1;
            int? diamonds = body.TryGetProperty("diamonds", out var dm) && dm.ValueKind == JsonValueKind.Number ? dm.GetInt32() : null;
            var ev = EngineOf(ctx).SimulateGift(nickname, giftName, count, diamonds, null);
            return Results.Json(ev, JsonOpts);
        });

        api.MapPost("/gifts/{id}/reassign", async (string id, HttpContext ctx) =>
        {
            var body = await ReadJsonAsync(ctx);
            string idolId = body.TryGetProperty("idolId", out var i) ? i.GetString() ?? "" : "";
            EngineOf(ctx).ReassignGift(id, idolId);
            return Results.Ok(new { ok = true });
        });

        api.MapPost("/gifts/{id}/undo", (string id, HttpContext ctx) =>
        {
            EngineOf(ctx).UndoGift(id);
            return Results.Ok(new { ok = true });
        });

        api.MapPost("/reset", async (HttpContext ctx) =>
        {
            var body = await ReadJsonAsync(ctx);
            string scope = body.TryGetProperty("scope", out var s) ? s.GetString() ?? "all" : "all";
            EngineOf(ctx).ResetScores(scope);
            return Results.Ok(new { ok = true });
        });

        api.MapPost("/pk-battle", async (HttpContext ctx) =>
        {
            var body = await ReadJsonAsync(ctx);
            EngineOf(ctx).UpdatePkBattle(pk =>
            {
                if (body.TryGetProperty("roundTitle", out var rt)) pk.RoundTitle = rt.GetString() ?? pk.RoundTitle;
                if (body.TryGetProperty("redName", out var rn)) pk.RedName = rn.GetString() ?? pk.RedName;
                if (body.TryGetProperty("blueName", out var bn)) pk.BlueName = bn.GetString() ?? pk.BlueName;
                if (body.TryGetProperty("redColor", out var rc)) pk.RedColor = rc.GetString() ?? pk.RedColor;
                if (body.TryGetProperty("blueColor", out var bc)) pk.BlueColor = bc.GetString() ?? pk.BlueColor;
                if (body.TryGetProperty("multiplier", out var m) && m.TryGetDouble(out double mv)) pk.Multiplier = Math.Max(0.1, mv);
                if (body.TryGetProperty("redDelta", out var rd) && rd.TryGetDouble(out double rdv)) pk.RedScore = Math.Max(0, pk.RedScore + rdv);
                if (body.TryGetProperty("blueDelta", out var bd) && bd.TryGetDouble(out double bdv)) pk.BlueScore = Math.Max(0, pk.BlueScore + bdv);
                if (body.TryGetProperty("timerSeconds", out var ts) && ts.TryGetInt32(out int tsv)) pk.TimerSeconds = Math.Max(0, tsv);
                if (body.TryGetProperty("timerRunning", out var tr)) pk.TimerRunning = tr.GetBoolean();
            });
            return Results.Ok(new { ok = true });
        });

        api.MapPost("/arena", async (HttpContext ctx) =>
        {
            var body = await ReadJsonAsync(ctx);
            bool takeover = body.TryGetProperty("triggerTakeover", out var tk) && tk.GetBoolean();
            bool defendWin = body.TryGetProperty("defendWin", out var dw) && dw.GetBoolean();
            EngineOf(ctx).UpdateArena(ar =>
            {
                if (body.TryGetProperty("roundTitle", out var rt)) ar.RoundTitle = rt.GetString() ?? ar.RoundTitle;
                if (body.TryGetProperty("defenderIdolId", out var di)) ar.DefenderIdolId = di.GetString();
                if (body.TryGetProperty("challengerIdolId", out var ci)) ar.ChallengerIdolId = ci.GetString();
                if (body.TryGetProperty("defenderDelta", out var dd) && dd.TryGetDouble(out double ddv)) ar.DefenderScore = Math.Max(0, ar.DefenderScore + ddv);
                if (body.TryGetProperty("challengerDelta", out var cd) && cd.TryGetDouble(out double cdv)) ar.ChallengerScore = Math.Max(0, ar.ChallengerScore + cdv);
                if (body.TryGetProperty("defenderStreak", out var ds) && ds.TryGetInt32(out int dsv)) ar.DefenderStreak = Math.Max(0, dsv);
                if (body.TryGetProperty("autoTakeover", out var at)) ar.AutoTakeover = at.GetBoolean();
                if (body.TryGetProperty("timerSeconds", out var ts) && ts.TryGetInt32(out int tsv)) ar.TimerSeconds = Math.Max(0, tsv);
                if (body.TryGetProperty("timerRunning", out var tr)) ar.TimerRunning = tr.GetBoolean();
            }, triggerTakeover: takeover, defendWin: defendWin);
            return Results.Ok(new { ok = true });
        });

        api.MapPost("/stickers/rules", async (HttpContext ctx) =>
        {
            var rule = await ctx.Request.ReadFromJsonAsync<StickerRule>(JsonOpts);
            if (rule is not null) EngineOf(ctx).UpsertStickerRule(rule);
            return Results.Ok(new { ok = true });
        });

        api.MapDelete("/stickers/rules/{id}", (string id, HttpContext ctx) =>
        {
            EngineOf(ctx).DeleteStickerRule(id);
            return Results.Ok(new { ok = true });
        });

        api.MapPost("/stickers/queue/{id}/{action}", (string id, string action, HttpContext ctx) =>
        {
            EngineOf(ctx).UpdateStickerQueueItem(id, action);
            return Results.Ok(new { ok = true });
        });

        api.MapPost("/stickers/queue/manual", async (HttpContext ctx) =>
        {
            var body = await ReadJsonAsync(ctx);
            string label = body.TryGetProperty("label", out var l) ? l.GetString() ?? "Nhảy Sticker" : "Nhảy Sticker";
            string icon = body.TryGetProperty("icon", out var ic) ? ic.GetString() ?? "💃" : "💃";
            string fanName = body.TryGetProperty("fanName", out var fn) ? fn.GetString() ?? "Operator" : "Operator";
            string idolName = body.TryGetProperty("idolName", out var idn) ? idn.GetString() ?? "Team" : "Team";
            int count = body.TryGetProperty("count", out var c) && c.TryGetInt32(out int ci) ? ci : 1;
            EngineOf(ctx).AddManualStickerQueue(label, icon, fanName, idolName, count);
            return Results.Ok(new { ok = true });
        });

        api.MapGet("/export/csv", (HttpContext ctx) =>
        {
            string roomId = ctx.Request.Query["room"].FirstOrDefault() ?? _rooms.ActiveRoomId;
            var csv = _rooms.GetEngine(roomId).ExportCsv();
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray();
            var filename = $"PassionStarMCA_{roomId}_{DateTime.Now:yyyyMMdd_HHmm}.csv";
            return Results.File(bytes, "text/csv; charset=utf-8", filename);
        });

        api.MapGet("/export/csv-all", () =>
        {
            var csv = _rooms.ExportAllRoomsCsv();
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray();
            var filename = $"PassionStarMCA_ALL_ROOMS_{DateTime.Now:yyyyMMdd_HHmm}.csv";
            return Results.File(bytes, "text/csv; charset=utf-8", filename);
        });

        _app = app;
        await app.StartAsync(ct);
    }

    private IResult ServeHtml(string relativePath)
    {
        var full = Path.Combine(_wwwrootPath, relativePath);
        if (!File.Exists(full)) return Results.NotFound("Overlay not found");
        return Results.File(full, "text/html; charset=utf-8");
    }

    private async Task HandleWebSocketAsync(HttpContext ctx)
    {
        if (!ctx.WebSockets.IsWebSocketRequest)
        {
            ctx.Response.StatusCode = 400;
            return;
        }

        string subRoom = ctx.Request.Query["room"].FirstOrDefault() ?? _rooms.ActiveRoomId;
        using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
        string clientId = Guid.NewGuid().ToString("N");
        _wsClients[clientId] = new WsClient(ws, subRoom);

        try
        {
            if (subRoom == "all")
            {
                await SendToSocketAsync(ws, new { type = "overview", data = _rooms.GetOverview() });
                string activeId = _rooms.ActiveRoomId;
                await SendToSocketAsync(ws, new { type = "state", roomId = activeId, data = _rooms.GetEngine(activeId).GetSnapshot() });
            }
            else
            {
                await SendToSocketAsync(ws, new { type = "state", roomId = subRoom, data = _rooms.GetEngine(subRoom).GetSnapshot() });
            }

            var buffer = new byte[2048];
            while (ws.State == WebSocketState.Open)
            {
                var result = await ws.ReceiveAsync(buffer, ctx.RequestAborted);
                if (result.MessageType == WebSocketMessageType.Close)
                    break;
            }
        }
        catch
        {
            // Disconnected
        }
        finally
        {
            _wsClients.TryRemove(clientId, out _);
        }
    }

    private async Task BroadcastToRoomAsync(string roomId, object payload)
    {
        if (_wsClients.IsEmpty) return;
        byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, JsonOpts));
        var segment = new ArraySegment<byte>(bytes);

        foreach (var kv in _wsClients)
        {
            var client = kv.Value;
            if (client.SubscribedRoom != "all" && client.SubscribedRoom != roomId)
                continue;

            if (client.Socket.State != WebSocketState.Open)
            {
                _wsClients.TryRemove(kv.Key, out _);
                continue;
            }
            try
            {
                await client.Socket.SendAsync(segment, WebSocketMessageType.Text, true, CancellationToken.None);
            }
            catch
            {
                _wsClients.TryRemove(kv.Key, out _);
            }
        }
    }

    private async Task BroadcastToDashboardAsync(object payload)
    {
        if (_wsClients.IsEmpty) return;
        byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, JsonOpts));
        var segment = new ArraySegment<byte>(bytes);

        foreach (var kv in _wsClients)
        {
            var client = kv.Value;
            if (client.SubscribedRoom != "all") continue;

            if (client.Socket.State != WebSocketState.Open)
            {
                _wsClients.TryRemove(kv.Key, out _);
                continue;
            }
            try
            {
                await client.Socket.SendAsync(segment, WebSocketMessageType.Text, true, CancellationToken.None);
            }
            catch
            {
                _wsClients.TryRemove(kv.Key, out _);
            }
        }
    }

    private static async Task SendToSocketAsync(WebSocket ws, object payload)
    {
        if (ws.State != WebSocketState.Open) return;
        byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, JsonOpts));
        await ws.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpContext ctx)
    {
        using var doc = await JsonDocument.ParseAsync(ctx.Request.Body);
        return doc.RootElement.Clone();
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}
