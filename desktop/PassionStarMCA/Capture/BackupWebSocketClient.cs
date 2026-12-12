using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using PassionStarMCA.Services;

namespace PassionStarMCA.Capture;

/// <summary>
/// Pure C# Direct / Backup WebSocket client (zero browser dependency).
/// Connects to TikFinity Desktop (ws://localhost:21213/), EulerStream, or any custom TikTok LIVE WebSocket relay.
/// Supports both JSON events (TikFinity/custom) and binary TikTok PushFrame protobuf frames, with automatic reconnect.
/// </summary>
public sealed class BackupWebSocketClient : IAsyncDisposable
{
    private readonly McaEngine _engine;
    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private string _url = "";

    public bool IsRunning => _cts is not null && !_cts.IsCancellationRequested;
    public string CurrentUrl => _url;

    public BackupWebSocketClient(McaEngine engine)
    {
        _engine = engine;
    }

    public async Task StartAsync(string wsUrl)
    {
        await StopAsync();

        wsUrl = (wsUrl ?? "").Trim();
        if (string.IsNullOrEmpty(wsUrl))
        {
            _engine.UpdateBackupStatus(false, "Chưa nhập địa chỉ WebSocket");
            return;
        }

        _url = wsUrl;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _loopTask = Task.Run(() => RunReconnectLoopAsync(wsUrl, token), token);
    }

    public async Task StopAsync()
    {
        if (_cts is not null)
        {
            try { _cts.Cancel(); } catch { /* ignore */ }
            if (_loopTask is not null)
            {
                try { await _loopTask; } catch { /* ignore */ }
            }
            _cts.Dispose();
            _cts = null;
            _loopTask = null;
        }
        _engine.UpdateBackupStatus(false, "Đã tắt");
    }

    private async Task RunReconnectLoopAsync(string wsUrl, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            using var ws = new ClientWebSocket();
            ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);

            try
            {
                _engine.UpdateBackupStatus(false, $"Đang kết nối {wsUrl}...");
                using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                connectCts.CancelAfter(TimeSpan.FromSeconds(8));
                await ws.ConnectAsync(new Uri(wsUrl), connectCts.Token);

                _engine.UpdateBackupStatus(true, $"Đã kết nối ({wsUrl})");

                var buffer = new byte[16 * 1024];
                while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    using var ms = new MemoryStream();
                    WebSocketReceiveResult result;
                    do
                    {
                        result = await ws.ReceiveAsync(buffer, ct);
                        if (result.MessageType == WebSocketMessageType.Close)
                            break;
                        if (result.Count > 0)
                            ms.Write(buffer, 0, result.Count);
                    } while (!result.EndOfMessage);

                    if (result.MessageType == WebSocketMessageType.Close)
                        break;

                    byte[] payload = ms.ToArray();
                    if (payload.Length == 0) continue;

                    if (result.MessageType == WebSocketMessageType.Binary)
                    {
                        var batch = TikTokWebcastDecoder.DecodePushFrame(payload);
                        if (batch.MessagesDecoded > 0 || batch.Gifts.Count > 0)
                            _engine.IngestProtobufBatch(batch, "backup-ws");
                        else
                            _engine.RecordHeartbeat("backup-ws");
                    }
                    else if (result.MessageType == WebSocketMessageType.Text)
                    {
                        string text = Encoding.UTF8.GetString(payload);
                        ProcessTextMessage(text);
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _engine.UpdateBackupStatus(false, $"Mất kết nối ({ex.Message}) — tự thử lại sau 3s...");
            }

            if (ct.IsCancellationRequested) break;
            try { await Task.Delay(3000, ct); } catch { break; }
        }
    }

    private void ProcessTextMessage(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return;

            _engine.RecordHeartbeat("backup-ws");

            // Format 1: TikFinity Desktop WebSocket { "event": "gift" | "chat" | "like" | "roomUser", "data": { ... } }
            if (root.TryGetProperty("event", out var evEl) && root.TryGetProperty("data", out var dataEl) && dataEl.ValueKind == JsonValueKind.Object)
            {
                string evName = (evEl.GetString() ?? "").ToLowerInvariant();
                switch (evName)
                {
                    case "gift":
                        ParseAndIngestJsonGift(dataEl);
                        return;
                    case "chat":
                        string nick = ReadStr(dataEl, "nickname", "uniqueId", "user");
                        string uid = ReadStr(dataEl, "userId", "uniqueId");
                        string uniq = ReadStr(dataEl, "uniqueId", "nickname");
                        string comment = ReadStr(dataEl, "comment", "message", "text");
                        if (!string.IsNullOrWhiteSpace(comment))
                            _engine.IngestBackupRoomStats(null, null, new DecodedChatPacket(uid, uniq, nick, comment));
                        return;
                    case "roomuser":
                        int viewers = ReadInt(dataEl, "viewerCount", "total");
                        if (viewers > 0) _engine.IngestBackupRoomStats(viewers, null, null);
                        return;
                    case "like":
                        long totalLikes = ReadLong(dataEl, "totalLikeCount", "total");
                        if (totalLikes > 0) _engine.IngestBackupRoomStats(null, totalLikes, null);
                        return;
                }
            }

            // Format 2: Flat JSON gift payload { "giftName": "...", "nickname": "...", "diamondCount": 1, "repeatCount": 1 }
            if (root.TryGetProperty("giftName", out _) || root.TryGetProperty("giftId", out _))
            {
                ParseAndIngestJsonGift(root);
            }
        }
        catch
        {
            // Ignore non-JSON or unrecognized text frames
        }
    }

    private void ParseAndIngestJsonGift(JsonElement d)
    {
        long giftId = ReadLong(d, "giftId", "id");
        string giftName = ReadStr(d, "giftName", "name");
        int diamondCount = ReadInt(d, "diamondCount", "diamonds", "coinCount");
        int repeatCount = Math.Max(1, ReadInt(d, "repeatCount", "count", "comboCount"));
        bool repeatEnd = ReadBool(d, "repeatEnd");
        long groupId = ReadLong(d, "groupId");
        int giftType = ReadInt(d, "giftType");

        string userId = ReadStr(d, "userId");
        string uniqueId = ReadStr(d, "uniqueId", "username");
        string nickname = ReadStr(d, "nickname", "uniqueId", "username");
        string avatar = ReadStr(d, "profilePictureUrl", "avatarUrl");
        string giftIcon = ReadStr(d, "giftPictureUrl", "giftIconUrl", "iconUrl");

        if (giftId == 0 && string.IsNullOrWhiteSpace(giftName)) return;

        _engine.IngestBackupGift(new DecodedGiftPacket
        {
            GiftId = giftId,
            GiftName = giftName,
            GiftIconUrl = giftIcon,
            DiamondCount = diamondCount,
            GiftType = giftType,
            RepeatCount = repeatCount,
            RepeatEnd = repeatEnd,
            GroupId = groupId,
            UserId = userId,
            UniqueId = uniqueId,
            Nickname = string.IsNullOrWhiteSpace(nickname) ? "Viewer" : nickname,
            AvatarUrl = avatar
        });
    }

    private static string ReadStr(JsonElement el, params string[] keys)
    {
        foreach (var k in keys)
        {
            if (el.TryGetProperty(k, out var v))
            {
                if (v.ValueKind == JsonValueKind.String)
                {
                    var s = v.GetString();
                    if (!string.IsNullOrWhiteSpace(s)) return s;
                }
                else if (v.ValueKind == JsonValueKind.Number)
                {
                    return v.GetRawText();
                }
            }
        }
        return "";
    }

    private static int ReadInt(JsonElement el, params string[] keys)
    {
        foreach (var k in keys)
        {
            if (el.TryGetProperty(k, out var v))
            {
                if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i)) return i;
                if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out int si)) return si;
            }
        }
        return 0;
    }

    private static long ReadLong(JsonElement el, params string[] keys)
    {
        foreach (var k in keys)
        {
            if (el.TryGetProperty(k, out var v))
            {
                if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long l)) return l;
                if (v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), out long sl)) return sl;
            }
        }
        return 0;
    }

    private static bool ReadBool(JsonElement el, params string[] keys)
    {
        foreach (var k in keys)
        {
            if (el.TryGetProperty(k, out var v))
            {
                if (v.ValueKind == JsonValueKind.True) return true;
                if (v.ValueKind == JsonValueKind.False) return false;
                if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i)) return i != 0;
            }
        }
        return false;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
    }
}
