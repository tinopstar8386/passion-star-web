using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;

namespace PassionLedShow;

public sealed class LanServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    public int Port { get; }
    public string LanIp { get; }
    public string LocalBaseUrl => $"http://127.0.0.1:{Port}";
    public string LanControlUrl => $"http://{LanIp}:{Port}";

    public LanServer(
        string wwwrootDir,
        int port,
        ConfigStore store,
        WebSocketHub hub,
        CloudSyncService cloudSync,
        ImageCacheService imageCache,
        AppSettings settings)
    {
        Port = port;
        LanIp = DetectPrimaryLanIp();

        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

        var app = builder.Build();
        app.UseWebSockets(new WebSocketOptions
        {
            KeepAliveInterval = TimeSpan.FromSeconds(25)
        });

        // Cho phép gọi từ điện thoại/trình duyệt khác trong LAN không bị lỗi CORS
        app.Use(async (ctx, next) =>
        {
            ctx.Response.Headers["Access-Control-Allow-Origin"] = "*";
            ctx.Response.Headers["Access-Control-Allow-Methods"] = "GET,POST,OPTIONS";
            ctx.Response.Headers["Access-Control-Allow-Headers"] = "Content-Type";
            if (HttpMethods.IsOptions(ctx.Request.Method))
            {
                ctx.Response.StatusCode = 204;
                return;
            }
            await next();
        });

        if (Directory.Exists(wwwrootDir))
        {
            var provider = new PhysicalFileProvider(wwwrootDir);
            app.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = provider,
                ServeUnknownFileTypes = true,
                OnPrepareResponse = ctx =>
                {
                    if (ctx.File.Name.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
                    {
                        ctx.Context.Response.Headers["Cache-Control"] = "no-cache, no-store, must-revalidate";
                    }
                    else
                    {
                        ctx.Context.Response.Headers["Cache-Control"] = "public, max-age=604800";
                    }
                }
            });
        }

        app.MapGet("/", () => Results.Redirect("/led-show.html"));
        app.MapGet("/player", () =>
        {
            var liteVal = settings.PerfMode == "ultra" ? "2" : (settings.PerfMode == "full" ? "0" : "1");
            return Results.Redirect($"/led-show.html?clean=1&lite={liteVal}&app=1");
        });

        app.MapGet("/api/health", () => Results.Json(new
        {
            app = "PassionLedShow",
            version = "1.0.0",
            lanUrl = LanControlUrl,
            perfMode = settings.PerfMode,
            clients = hub.ConnectedCount,
            cloudOk = store.CloudOk,
            cloudStatus = store.CloudStatusText,
            lastCloudSyncUtc = store.LastCloudSyncUtc
        }));

        app.MapGet("/api/config", () => Results.Json(new
        {
            ok = true,
            config = store.GetSnapshot(),
            cloudOk = store.CloudOk,
            cloudStatus = store.CloudStatusText
        }));

        app.MapPost("/api/config", async (HttpContext ctx) =>
        {
            try
            {
                using var reader = new StreamReader(ctx.Request.Body);
                var body = await reader.ReadToEndAsync(ctx.RequestAborted);
                var node = JsonNode.Parse(body) as JsonObject;
                if (node is null)
                {
                    return Results.BadRequest(new { ok = false, error = "JSON không hợp lệ" });
                }

                var sender = node["sender"]?.GetValue<string>();
                var (saved, rev, _) = store.UpdateConfig(node, "lan");

                // 1. Bắn ngay qua WebSocket 0ms tới màn hình chiếu và các thiết bị đang mở
                await hub.BroadcastConfigAsync(saved, excludeSender: sender);

                // 2. Âm thầm đẩy bản sao lên Cloud ở nền để bạn đi xa mở 4G vẫn đồng bộ
                cloudSync.QueuePushToCloud(saved);

                return Results.Json(new { ok = true, revision = rev });
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { ok = false, error = ex.Message });
            }
        });

        app.MapPost("/api/sync-now", async (CancellationToken ct) =>
        {
            var ok = await cloudSync.PullNowAsync(ct);
            return Results.Json(new { ok, status = store.CloudStatusText });
        });

        app.MapPost("/api/clear-cache", () =>
        {
            var removed = imageCache.ClearCache();
            return Results.Json(new { ok = true, removed });
        });

        app.MapGet("/api/img-cache", async (HttpContext ctx) =>
        {
            var rawUrl = ctx.Request.Query["url"].ToString();
            if (string.IsNullOrWhiteSpace(rawUrl))
            {
                ctx.Response.StatusCode = 400;
                return;
            }

            var cached = await imageCache.GetOrFetchAsync(rawUrl, ctx.RequestAborted);
            if (cached is null)
            {
                ctx.Response.StatusCode = 502;
                return;
            }

            ctx.Response.ContentType = cached.Value.ContentType;
            ctx.Response.Headers["Cache-Control"] = "public, max-age=604800";
            await ctx.Response.Body.WriteAsync(cached.Value.Bytes, ctx.RequestAborted);
        });

        app.Map("/ws/sync", async (HttpContext ctx) =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest)
            {
                ctx.Response.StatusCode = 400;
                return;
            }

            var clientId = ctx.Request.Query["client"].ToString();
            if (string.IsNullOrWhiteSpace(clientId)) clientId = "anon_" + Guid.NewGuid().ToString("N")[..6];
            var role = ctx.Request.Query["role"].ToString();
            if (string.IsNullOrWhiteSpace(role)) role = "player";

            var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            var snapshot = store.HasConfig() ? store.GetSnapshot() : null;
            await hub.HandleConnectionAsync(ws, clientId, role, snapshot, ctx.RequestAborted);
        });

        _app = app;
    }

    public Task StartAsync(CancellationToken ct = default) => _app.StartAsync(ct);

    public async ValueTask DisposeAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await _app.StopAsync(cts.Token);
        }
        catch { }
        await _app.DisposeAsync();
    }

    public static string DetectPrimaryLanIp()
    {
        try
        {
            var candidates = new List<(int Score, string Ip)>();
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;

                var desc = (ni.Name + " " + ni.Description).ToLowerInvariant();
                if (desc.Contains("virtual") || desc.Contains("vmware") || desc.Contains("vbox") ||
                    desc.Contains("hyper-v") || desc.Contains("vethernet") || desc.Contains("docker") ||
                    desc.Contains("tailscale") || desc.Contains("zerotier") || desc.Contains("wsl"))
                {
                    continue;
                }

                var props = ni.GetIPProperties();
                var hasGateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork);

                foreach (var ua in props.UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var ip = ua.Address.ToString();
                    if (ip.StartsWith("127.") || ip.StartsWith("169.254.")) continue;

                    var score = 0;
                    if (hasGateway) score += 50;
                    if (ip.StartsWith("192.168.")) score += 30;
                    else if (ip.StartsWith("10.")) score += 20;
                    else if (ip.StartsWith("172.")) score += 10;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) score += 10;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet) score += 12;

                    candidates.Add((score, ip));
                }
            }

            if (candidates.Count > 0)
            {
                return candidates.OrderByDescending(c => c.Score).First().Ip;
            }

            // Dự phòng dùng UDP socket probe để lấy IP định tuyến chính
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0);
            socket.Connect("8.8.8.8", 65530);
            if (socket.LocalEndPoint is IPEndPoint ep) return ep.Address.ToString();
        }
        catch { }

        return "127.0.0.1";
    }
}
