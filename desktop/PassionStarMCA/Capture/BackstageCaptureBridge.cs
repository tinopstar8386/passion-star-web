using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;
using PassionStarMCA.Services;

namespace PassionStarMCA.Capture;

public sealed class BackstageTraceEntry
{
    public string Timestamp { get; init; } = "";
    public string Kind { get; init; } = ""; // http-json | ws-text | ws-binary-decoded | im-fetch-decoded
    public string Url { get; init; } = "";
    public string Sample { get; init; } = "";
}

public sealed class BackstageLiveRoomInfo
{
    public string TiktokRoomId { get; set; } = "";
    public string UniqueId { get; set; } = "";
    public string Nickname { get; set; } = "";
    public int ViewerCount { get; set; }
    public long Diamonds { get; set; }
    public DateTimeOffset LastSeen { get; set; } = DateTimeOffset.UtcNow;

    public string CleanHandle => UniqueId.Trim().TrimStart('@');
    public string LiveUrl => !string.IsNullOrWhiteSpace(CleanHandle)
        ? $"https://www.tiktok.com/@{CleanHandle}/live"
        : "";
    public string Key => !string.IsNullOrWhiteSpace(TiktokRoomId)
        ? $"rid:{TiktokRoomId}"
        : $"uid:{CleanHandle.ToLowerInvariant()}";
}

/// <summary>
/// Captures TikTok Webcast Protobuf gifts directly from TikTok LIVE Backstage (live-backstage.tiktok.com),
/// automatically routes each TikTok room_id to its own isolated room slot (no manual room switching!),
/// auto-discovers all currently LIVE agency rooms from Backstage API JSON &amp; DOM for 1-click / automatic
/// multi-room capture, and provides a safe API/WebSocket sniffer.
/// </summary>
public sealed class BackstageCaptureBridge
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private static readonly Regex RoomIdParamRegex = new(@"(?:^|[?&])(?:room_id|roomId|live_room_id)=(\d{10,22})(?:&|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex SensitiveQueryRegex = new(@"([?&])(msToken|X-Bogus|X-Gnarly|_signature|signature|verifyFp|s_v_web_id|cookie|token|session|csrf|sec_uid)=[^&]*", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly CoreWebView2 _webView;
    private readonly RoomManager _rooms;
    private readonly GiftClipDownloader? _clipDownloader;
    private readonly string _tracePath;
    private readonly ConcurrentDictionary<string, string> _wsUrls = new();
    private readonly ConcurrentDictionary<string, string> _trackedHttp = new();
    private readonly ConcurrentDictionary<string, BackstageLiveRoomInfo> _discovered = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _tiktokRoomToSlot = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _handleToSlot = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<BackstageTraceEntry> _traces = [];
    private readonly object _traceLock = new();
    private readonly object _bindLock = new();
    private bool _attached;

    private volatile bool _sniffEnabled;
    public bool SniffEnabled
    {
        get => _sniffEnabled;
        set
        {
            _sniffEnabled = value;
            if (value) SaveTraces();
        }
    }

    public event Action<int>? TraceCountChanged;
    public event Action<IReadOnlyList<BackstageLiveRoomInfo>>? DiscoveredRoomsChanged;

    public string TraceFilePath => _tracePath;

    public BackstageCaptureBridge(CoreWebView2 webView, RoomManager rooms, string dataDir, GiftClipDownloader? clipDownloader = null)
    {
        _webView = webView;
        _rooms = rooms;
        _clipDownloader = clipDownloader;
        _tracePath = Path.Combine(dataDir, "backstage_trace.json");
    }

    public async Task AttachAsync()
    {
        if (_attached) return;
        _attached = true;

        await _webView.CallDevToolsProtocolMethodAsync("Network.enable", """{"maxTotalBufferSize":25000000,"maxResourceBufferSize":6000000}""");

        _webView.GetDevToolsProtocolEventReceiver("Network.webSocketCreated").DevToolsProtocolEventReceived += OnWsCreated;
        _webView.GetDevToolsProtocolEventReceiver("Network.webSocketFrameReceived").DevToolsProtocolEventReceived += OnWsFrame;
        _webView.GetDevToolsProtocolEventReceiver("Network.responseReceived").DevToolsProtocolEventReceived += OnRespReceived;
        _webView.GetDevToolsProtocolEventReceiver("Network.loadingFinished").DevToolsProtocolEventReceived += OnLoadingFinished;
    }

    public IReadOnlyList<BackstageLiveRoomInfo> GetDiscoveredRooms()
    {
        var cutoff = DateTimeOffset.UtcNow.AddMinutes(-20);
        return _discovered.Values
            .Where(r => r.LastSeen >= cutoff && (!string.IsNullOrWhiteSpace(r.CleanHandle) || !string.IsNullOrWhiteSpace(r.TiktokRoomId)))
            .OrderByDescending(r => r.ViewerCount)
            .ThenByDescending(r => r.LastSeen)
            .ToList();
    }

    public void ClearTraces()
    {
        lock (_traceLock) _traces.Clear();
        SaveTraces();
        TraceCountChanged?.Invoke(0);
    }

    /// <summary>
    /// Resolves (or automatically allocates) a dedicated RoomManager slot for a TikTok room_id and/or @handle
    /// so multiple LIVE rooms from Backstage never collide into one slot.
    /// </summary>
    public string ResolveOrBindSlot(string? tiktokRoomId, string? uniqueId = null, string? nickname = null)
    {
        string rid = (tiktokRoomId ?? "").Trim();
        string handle = (uniqueId ?? "").Trim().TrimStart('@');

        if (!string.IsNullOrEmpty(rid) && _tiktokRoomToSlot.TryGetValue(rid, out var mappedByRid))
        {
            if (!string.IsNullOrEmpty(handle))
            {
                _handleToSlot[handle] = mappedByRid;
                SyncSlotMetadata(mappedByRid, handle, nickname);
            }
            return mappedByRid;
        }

        if (!string.IsNullOrEmpty(handle) && _handleToSlot.TryGetValue(handle, out var mappedByHandle))
        {
            if (!string.IsNullOrEmpty(rid))
                _tiktokRoomToSlot[rid] = mappedByHandle;
            SyncSlotMetadata(mappedByHandle, handle, nickname);
            return mappedByHandle;
        }

        // Look up discovered metadata if only room_id was provided
        if (!string.IsNullOrEmpty(rid) && string.IsNullOrEmpty(handle) &&
            _discovered.TryGetValue($"rid:{rid}", out var known))
        {
            handle = known.CleanHandle;
            if (string.IsNullOrWhiteSpace(nickname)) nickname = known.Nickname;
        }

        if (string.IsNullOrEmpty(rid) && string.IsNullOrEmpty(handle))
            return _rooms.ActiveRoomId;

        lock (_bindLock)
        {
            if (!string.IsNullOrEmpty(rid) && _tiktokRoomToSlot.TryGetValue(rid, out var againRid))
                return againRid;
            if (!string.IsNullOrEmpty(handle) && _handleToSlot.TryGetValue(handle, out var againHandle))
            {
                if (!string.IsNullOrEmpty(rid)) _tiktokRoomToSlot[rid] = againHandle;
                return againHandle;
            }

            var allRooms = _rooms.GetRoomList();
            var usedSlots = new HashSet<string>(_tiktokRoomToSlot.Values.Concat(_handleToSlot.Values), StringComparer.OrdinalIgnoreCase);

            // 1. Match an existing slot whose configured channel already matches @handle
            if (!string.IsNullOrEmpty(handle))
            {
                foreach (var item in allRooms)
                {
                    var snap = _rooms.GetEngine(item.RoomId).GetSnapshot();
                    string ch = (snap.Room.Channel ?? "").Trim().TrimStart('@');
                    if (string.Equals(ch, handle, StringComparison.OrdinalIgnoreCase))
                    {
                        BindSlotInternal(item.RoomId, rid, handle, nickname);
                        return item.RoomId;
                    }
                }
            }

            // 2. Pick first free slot with no channel and not bound to another Backstage room
            foreach (var item in allRooms)
            {
                if (usedSlots.Contains(item.RoomId)) continue;
                var snap = _rooms.GetEngine(item.RoomId).GetSnapshot();
                if (string.IsNullOrWhiteSpace(snap.Room.Channel) && !snap.Room.IsConnected)
                {
                    BindSlotInternal(item.RoomId, rid, handle, nickname);
                    return item.RoomId;
                }
            }

            // 3. Pick first slot not bound to another Backstage room (even if idle/offline)
            foreach (var item in allRooms)
            {
                if (usedSlots.Contains(item.RoomId)) continue;
                BindSlotInternal(item.RoomId, rid, handle, nickname);
                return item.RoomId;
            }

            // 4. All existing slots are busy with other LIVE rooms -> automatically add a new room slot!
            string newLabel = BuildSlotLabel(allRooms.Count + 1, handle, nickname, rid);
            var created = _rooms.AddRoom(newLabel);
            BindSlotInternal(created.RoomId, rid, handle, nickname);
            return created.RoomId;
        }
    }

    private void BindSlotInternal(string slotId, string rid, string handle, string? nickname)
    {
        if (!string.IsNullOrEmpty(rid)) _tiktokRoomToSlot[rid] = slotId;
        if (!string.IsNullOrEmpty(handle)) _handleToSlot[handle] = slotId;
        SyncSlotMetadata(slotId, handle, nickname, rid);
    }

    private void SyncSlotMetadata(string slotId, string handle, string? nickname, string? rid = null)
    {
        try
        {
            var eng = _rooms.GetEngine(slotId);
            var snap = eng.GetSnapshot();
            string cleanHandle = handle.Trim().TrimStart('@');
            if (!string.IsNullOrEmpty(cleanHandle))
            {
                string desiredChannel = "@" + cleanHandle;
                string desiredUrl = $"https://www.tiktok.com/@{cleanHandle}/live";
                if (!string.Equals(snap.Room.Channel, desiredChannel, StringComparison.OrdinalIgnoreCase))
                {
                    eng.UpdateRoomConnection(desiredChannel, desiredUrl, snap.Room.IsConnected);
                }
            }
            else if (!string.IsNullOrEmpty(rid) && string.IsNullOrWhiteSpace(snap.Room.Channel))
            {
                eng.UpdateRoomConnection($"room:{rid}", "", snap.Room.IsConnected);
            }

            // Update generic "Phòng N" label to include the anchor handle/nickname for clarity
            var item = _rooms.GetRoomList().FirstOrDefault(r => r.RoomId == slotId);
            if (item is not null && Regex.IsMatch(item.Label.Trim(), @"^Phòng\s+\d+$", RegexOptions.IgnoreCase))
            {
                string suffix = !string.IsNullOrEmpty(cleanHandle)
                    ? $"@{cleanHandle}"
                    : (!string.IsNullOrWhiteSpace(nickname) ? nickname.Trim() : "");
                if (!string.IsNullOrEmpty(suffix))
                {
                    _rooms.RenameRoom(slotId, $"{item.Label.Trim()} · {suffix}");
                }
            }
        }
        catch { /* ignore */ }
    }

    private static string BuildSlotLabel(int index, string handle, string? nickname, string rid)
    {
        if (!string.IsNullOrEmpty(handle)) return $"Phòng {index} · @{handle}";
        if (!string.IsNullOrWhiteSpace(nickname)) return $"Phòng {index} · {nickname.Trim()}";
        if (!string.IsNullOrEmpty(rid)) return $"Phòng {index} · {rid[^Math.Min(6, rid.Length)..]}";
        return $"Phòng {index}";
    }

    /// <summary>
    /// Scans the currently loaded TikTok LIVE Backstage DOM for explicit tiktok.com/@handle/live links
    /// paired with room IDs (never scrapes raw @mentions from live chat boxes).
    /// </summary>
    public async Task<IReadOnlyList<BackstageLiveRoomInfo>> ScanDomLiveRoomsAsync()
    {
        try
        {
            const string script = """
                (() => {
                  const found = new Map();
                  const add = (handle, roomId, nick) => {
                    handle = String(handle || '').trim().replace(/^@+/, '');
                    roomId = String(roomId || '').trim();
                    nick = String(nick || '').trim();
                    if (handle && !/^[a-zA-Z0-9._]{2,32}$/.test(handle)) handle = '';
                    if (!roomId && !handle) return;
                    const key = roomId ? ('rid:' + roomId) : ('uid:' + handle.toLowerCase());
                    const prev = found.get(key) || { tiktokRoomId: '', uniqueId: '', nickname: '' };
                    if (roomId && !prev.tiktokRoomId) prev.tiktokRoomId = roomId;
                    if (handle && !prev.uniqueId) prev.uniqueId = handle;
                    if (nick && !prev.nickname) prev.nickname = nick;
                    found.set(key, prev);
                  };

                  // Only trust explicit links containing tiktok.com/@handle/live or room_id=<digits>
                  document.querySelectorAll('a[href], [data-href], [data-url]').forEach(el => {
                    const href = el.getAttribute('href') || el.getAttribute('data-href') || el.getAttribute('data-url') || '';
                    const hm = href.match(/tiktok\.com\/@([a-zA-Z0-9._]{2,32})\/live/i);
                    const rm = href.match(/(?:room_id|roomId)=(\d{10,22})/i);
                    if (hm || rm) add(hm ? hm[1] : '', rm ? rm[1] : '', (el.innerText || '').trim().slice(0, 40));
                  });

                  return Array.from(found.values());
                })();
                """;

            string raw = await _webView.ExecuteScriptAsync(script);
            if (!string.IsNullOrWhiteSpace(raw) && raw != "null")
            {
                using var doc = JsonDocument.Parse(raw);
                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    bool changed = false;
                    foreach (var el in doc.RootElement.EnumerateArray())
                    {
                        string rid = el.TryGetProperty("tiktokRoomId", out var r) ? r.GetString() ?? "" : "";
                        string uid = el.TryGetProperty("uniqueId", out var u) ? u.GetString() ?? "" : "";
                        string nick = el.TryGetProperty("nickname", out var n) ? n.GetString() ?? "" : "";
                        if (!string.IsNullOrEmpty(rid) && UpsertDiscoveredRoom(rid, uid, nick, 0, 0))
                            changed = true;
                    }
                    if (changed)
                        DiscoveredRoomsChanged?.Invoke(GetDiscoveredRooms());
                }
            }
        }
        catch { /* ignore DOM script failures */ }

        return GetDiscoveredRooms();
    }

    public bool IsRoomStreamingInBackstage(string? tiktokRoomId, string? uniqueId = null)
    {
        string rid = (tiktokRoomId ?? "").Trim();
        string handle = (uniqueId ?? "").Trim().TrimStart('@');
        if (!string.IsNullOrEmpty(rid) && _tiktokRoomToSlot.TryGetValue(rid, out var s1))
            return _rooms.GetEngine(s1).GetSnapshot().Room.IsConnected;
        if (!string.IsNullOrEmpty(handle) && _handleToSlot.TryGetValue(handle, out var s2))
            return _rooms.GetEngine(s2).GetSnapshot().Room.IsConnected;
        return false;
    }

    private void OnWsCreated(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.ParameterObjectAsJson);
            string reqId = doc.RootElement.TryGetProperty("requestId", out var r) ? r.GetString() ?? "" : "";
            string url = doc.RootElement.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";
            if (!string.IsNullOrEmpty(reqId)) _wsUrls[reqId] = url;
        }
        catch { /* ignore */ }
    }

    private void OnWsFrame(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.ParameterObjectAsJson);
            var root = doc.RootElement;
            string reqId = root.TryGetProperty("requestId", out var r) ? r.GetString() ?? "" : "";
            _wsUrls.TryGetValue(reqId, out var wsUrl);
            wsUrl ??= "";

            if (!root.TryGetProperty("response", out var resp)) return;
            int opcode = resp.TryGetProperty("opcode", out var op) && op.TryGetInt32(out int o) ? o : 0;
            string payloadData = resp.TryGetProperty("payloadData", out var pd) ? pd.GetString() ?? "" : "";
            if (string.IsNullOrEmpty(payloadData)) return;

            if (opcode == 2)
            {
                byte[] bytes = Convert.FromBase64String(payloadData);
                var batch = TikTokWebcastDecoder.DecodePushFrame(bytes);
                string tiktokRoomId = ExtractRoomId(wsUrl);
                string targetSlot = ResolveOrBindSlot(tiktokRoomId);

                if (batch.StreamEnded)
                {
                    _rooms.GetEngine(targetSlot).MarkRoomOffline("Phiên LIVE đã kết thúc");
                }
                else if (batch.HasLiveActivity)
                {
                    _rooms.GetEngine(targetSlot).IngestProtobufBatch(batch, "ws-protobuf");
                    if (SniffEnabled)
                    {
                        AddTrace("ws-binary-decoded", SanitizeUrl(wsUrl),
                            $"slot={targetSlot}, room_id={tiktokRoomId}, gifts={batch.Gifts.Count}, chats={batch.Chats.Count}, viewers={batch.ViewerCount}, likes={batch.LikeDelta}");
                    }
                }
                else if (batch.MessagesDecoded > 0)
                {
                    _rooms.GetEngine(targetSlot).RecordHeartbeat("ws-protobuf");
                }
            }
            else if (opcode == 1 && SniffEnabled)
            {
                AddTrace("ws-text", SanitizeUrl(wsUrl), payloadData.Length > 4000 ? payloadData[..4000] : payloadData);
            }
        }
        catch { /* ignore */ }
    }

    private void OnRespReceived(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.ParameterObjectAsJson);
            var root = doc.RootElement;
            string reqId = root.TryGetProperty("requestId", out var r) ? r.GetString() ?? "" : "";
            if (string.IsNullOrEmpty(reqId) || !root.TryGetProperty("response", out var resp)) return;

            string url = resp.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";
            string mime = resp.TryGetProperty("mimeType", out var m) ? m.GetString() ?? "" : "";

            // Auto-catch raw gift effect clips (.webm, .mp4, .zip, .svga, .pag) without duplicates
            _clipDownloader?.TryEnqueueFromNetworkResponse(url, mime, "backstage-cdn");

            if (url.Contains("/webcast/gift/list", StringComparison.OrdinalIgnoreCase))
            {
                _trackedHttp[reqId] = "gift-list|" + url;
                return;
            }
            if (url.Contains("/webcast/assets/effects", StringComparison.OrdinalIgnoreCase) ||
                url.Contains("/assets/effects", StringComparison.OrdinalIgnoreCase) ||
                url.Contains("/gift/effect", StringComparison.OrdinalIgnoreCase))
            {
                _trackedHttp[reqId] = "effects-manifest|" + url;
                return;
            }
            if (url.Contains("/webcast/im/fetch", StringComparison.OrdinalIgnoreCase))
            {
                _trackedHttp[reqId] = "im-fetch|" + url;
                return;
            }

            // Always track Backstage / Webcast JSON endpoints for automatic live-room discovery & optional API tracing
            bool isTikTokHost =
                url.Contains("backstage", StringComparison.OrdinalIgnoreCase) ||
                url.Contains("webcast", StringComparison.OrdinalIgnoreCase) ||
                url.Contains("tiktok.com", StringComparison.OrdinalIgnoreCase);

            bool isNoise =
                url.Contains("slardar", StringComparison.OrdinalIgnoreCase) ||
                url.Contains("monitor_web", StringComparison.OrdinalIgnoreCase) ||
                url.Contains("/monitor/", StringComparison.OrdinalIgnoreCase) ||
                url.Contains("mcs.", StringComparison.OrdinalIgnoreCase) ||
                url.Contains("collector", StringComparison.OrdinalIgnoreCase) ||
                url.Contains("perf", StringComparison.OrdinalIgnoreCase) ||
                url.Contains("batch_event", StringComparison.OrdinalIgnoreCase);

            if (isTikTokHost && !isNoise &&
                (mime.Contains("json", StringComparison.OrdinalIgnoreCase) ||
                 url.Contains("/portal/", StringComparison.OrdinalIgnoreCase) ||
                 url.Contains("/anchor/", StringComparison.OrdinalIgnoreCase) ||
                 url.Contains("/live/", StringComparison.OrdinalIgnoreCase)))
            {
                _trackedHttp[reqId] = "json-api|" + url;
            }
        }
        catch { /* ignore */ }
    }

    private async void OnLoadingFinished(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.ParameterObjectAsJson);
            string reqId = doc.RootElement.TryGetProperty("requestId", out var r) ? r.GetString() ?? "" : "";
            if (string.IsNullOrEmpty(reqId) || !_trackedHttp.TryRemove(reqId, out var tagged)) return;

            int sep = tagged.IndexOf('|');
            string kind = tagged[..sep];
            string url = tagged[(sep + 1)..];

            string bodyJson = await _webView.CallDevToolsProtocolMethodAsync("Network.getResponseBody", JsonSerializer.Serialize(new { requestId = reqId }));
            using var bodyDoc = JsonDocument.Parse(bodyJson);
            var root = bodyDoc.RootElement;
            string body = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
            bool isBase64 = root.TryGetProperty("base64Encoded", out var b64) && b64.GetBoolean();
            if (string.IsNullOrEmpty(body)) return;

            string tiktokRoomId = ExtractRoomId(url);

            if (kind == "gift-list")
            {
                string jsonText = isBase64 ? Encoding.UTF8.GetString(Convert.FromBase64String(body)) : body;
                _clipDownloader?.IngestGiftListJson(jsonText);
                var items = TikTokWebcastDecoder.ParseGiftCatalogJson(jsonText);
                if (items.Count > 0)
                {
                    if (!string.IsNullOrEmpty(tiktokRoomId))
                    {
                        string slot = ResolveOrBindSlot(tiktokRoomId);
                        _rooms.GetEngine(slot).IngestGiftCatalog(items);
                    }
                    else
                    {
                        // Share catalog across all rooms when room_id is absent
                        foreach (var rItem in _rooms.GetRoomList())
                            _rooms.GetEngine(rItem.RoomId).IngestGiftCatalog(items);
                    }
                }
            }
            else if (kind == "effects-manifest")
            {
                string jsonText = isBase64 ? Encoding.UTF8.GetString(Convert.FromBase64String(body)) : body;
                _clipDownloader?.IngestEffectsManifestJson(jsonText);
            }
            else if (kind == "im-fetch")
            {
                byte[] rawBytes = isBase64 ? Convert.FromBase64String(body) : Encoding.Latin1.GetBytes(body);
                var batch = TikTokWebcastDecoder.DecodeWebcastResponse(rawBytes);
                string slot = ResolveOrBindSlot(tiktokRoomId);

                if (batch.StreamEnded)
                {
                    _rooms.GetEngine(slot).MarkRoomOffline("Phiên LIVE đã kết thúc");
                }
                else if (batch.HasLiveActivity)
                {
                    _rooms.GetEngine(slot).IngestProtobufBatch(batch, "http-protobuf");
                }
                else if (batch.MessagesDecoded > 0)
                {
                    _rooms.GetEngine(slot).RecordHeartbeat("http-protobuf");
                }

                if (SniffEnabled && (batch.HasLiveActivity || batch.MessagesDecoded > 0))
                {
                    AddTrace("im-fetch-decoded", SanitizeUrl(url),
                        $"slot={slot}, room_id={tiktokRoomId}, gifts={batch.Gifts.Count}, chats={batch.Chats.Count}, viewers={batch.ViewerCount}, likes={batch.LikeDelta}");
                }
            }
            else if (kind == "json-api")
            {
                string jsonText = isBase64 ? Encoding.UTF8.GetString(Convert.FromBase64String(body)) : body;
                if (string.IsNullOrWhiteSpace(jsonText)) return;
                char first = jsonText.TrimStart()[0];
                if (first != '{' && first != '[') return;

                // 1. Always run live-room auto-discovery & effect manifest discovery from Backstage JSON responses
                int added = TryDiscoverRoomsFromJson(jsonText);
                if (added > 0)
                {
                    DiscoveredRoomsChanged?.Invoke(GetDiscoveredRooms());
                }
                if (jsonText.Contains("resource_url", StringComparison.OrdinalIgnoreCase) ||
                    jsonText.Contains("resource_bytevc1_url", StringComparison.OrdinalIgnoreCase))
                {
                    _clipDownloader?.IngestEffectsManifestJson(jsonText);
                }

                // 2. If API sniffer is enabled, record interesting Backstage endpoints safely
                if (SniffEnabled &&
                    (added > 0 ||
                     jsonText.Contains("room_id", StringComparison.OrdinalIgnoreCase) ||
                     jsonText.Contains("roomId", StringComparison.OrdinalIgnoreCase) ||
                     jsonText.Contains("diamond", StringComparison.OrdinalIgnoreCase) ||
                     jsonText.Contains("gift", StringComparison.OrdinalIgnoreCase) ||
                     jsonText.Contains("anchor", StringComparison.OrdinalIgnoreCase) ||
                     jsonText.Contains("live", StringComparison.OrdinalIgnoreCase)))
                {
                    AddTrace("http-json", SanitizeUrl(url), jsonText.Length > 6000 ? jsonText[..6000] : jsonText);
                }
            }
        }
        catch { /* ignore */ }
    }

    private int TryDiscoverRoomsFromJson(string jsonText)
    {
        int discoveredCount = 0;
        try
        {
            using var doc = JsonDocument.Parse(jsonText);
            WalkJsonForRooms(doc.RootElement, 0, ref discoveredCount);
        }
        catch { /* ignore invalid JSON */ }
        return discoveredCount;
    }

    private void WalkJsonForRooms(JsonElement el, int depth, ref int discoveredCount)
    {
        if (depth > 8) return;

        if (el.ValueKind == JsonValueKind.Array)
        {
            int idx = 0;
            foreach (var item in el.EnumerateArray())
            {
                if (++idx > 120) break;
                WalkJsonForRooms(item, depth + 1, ref discoveredCount);
            }
            return;
        }

        if (el.ValueKind != JsonValueKind.Object) return;

        // Check if this object represents a LIVE room / anchor row (handles both flat AND sibling-nested schemas)
        string rid = ReadIdString(el, "room_id", "roomId", "room_id_str", "roomIdStr", "live_room_id", "liveRoomId");
        string[] nestedRoomContainers = ["live_info", "liveInfo", "room_info", "roomInfo", "live_room_info", "liveRoomInfo", "room", "live", "base_info", "baseInfo"];
        string[] nestedAnchorContainers = ["anchor", "anchor_info", "anchorInfo", "anchor_base_info", "anchorBaseInfo", "creator", "creator_info", "creatorInfo", "host", "host_info", "hostInfo", "owner", "user", "user_info", "userInfo", "base_info", "baseInfo", "room", "room_info", "roomInfo", "live_info", "liveInfo"];

        if (!IsValidTiktokRoomId(rid))
        {
            foreach (var rc in nestedRoomContainers)
            {
                if (el.TryGetProperty(rc, out var sub) && sub.ValueKind == JsonValueKind.Object)
                {
                    rid = ReadIdString(sub, "room_id", "roomId", "room_id_str", "roomIdStr", "live_room_id", "liveRoomId", "id", "id_str");
                    if (IsValidTiktokRoomId(rid)) break;
                }
            }
        }

        if (IsValidTiktokRoomId(rid))
        {
            // Skip explicitly offline rows if a clear offline flag is present
            bool explicitlyOffline =
                (TryReadBool(el, "is_live", out bool isLive1) && !isLive1) ||
                (TryReadBool(el, "isLive", out bool isLive2) && !isLive2) ||
                (TryReadInt(el, "live_status", out int ls) && ls == 0) ||
                (TryReadInt(el, "room_status", out int rs) && rs == 4);

            if (!explicitlyOffline)
            {
                string uid = ReadHandle(el);
                string nick = ReadNickname(el);
                int viewers = ReadIntAny(el, "user_count", "viewer_count", "audience_count", "watching_count", "live_viewer_count", "current_viewer_count", "online_audience_count");
                long diamonds = ReadLongAny(el, "diamond_count", "diamonds", "fan_ticket", "total_diamonds", "live_diamonds");

                foreach (var subName in nestedAnchorContainers)
                {
                    if (el.TryGetProperty(subName, out var sub) && sub.ValueKind == JsonValueKind.Object)
                    {
                        if (string.IsNullOrEmpty(uid)) uid = ReadHandle(sub);
                        if (string.IsNullOrEmpty(nick)) nick = ReadNickname(sub);
                        if (viewers == 0) viewers = ReadIntAny(sub, "user_count", "viewer_count", "audience_count", "watching_count", "online_audience_count");
                        if (diamonds == 0) diamonds = ReadLongAny(sub, "diamond_count", "diamonds", "fan_ticket", "total_diamonds");
                    }
                }

                if (!string.IsNullOrEmpty(uid) || !string.IsNullOrEmpty(nick))
                {
                    if (UpsertDiscoveredRoom(rid, uid, nick, viewers, diamonds))
                        discoveredCount++;
                }
            }
        }

        foreach (var prop in el.EnumerateObject())
        {
            if (prop.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
            {
                WalkJsonForRooms(prop.Value, depth + 1, ref discoveredCount);
            }
        }
    }

    private bool UpsertDiscoveredRoom(string rid, string uid, string nick, int viewers, long diamonds)
    {
        rid = (rid ?? "").Trim();
        uid = (uid ?? "").Trim().TrimStart('@');
        nick = (nick ?? "").Trim();

        if (!IsValidTiktokRoomId(rid)) rid = "";
        if (string.IsNullOrEmpty(rid) && string.IsNullOrEmpty(uid)) return false;

        string key = !string.IsNullOrEmpty(rid) ? $"rid:{rid}" : $"uid:{uid.ToLowerInvariant()}";

        // If we previously stored by uid only and now have rid, merge them
        if (!string.IsNullOrEmpty(rid) && !string.IsNullOrEmpty(uid))
        {
            _discovered.TryRemove($"uid:{uid.ToLowerInvariant()}", out _);
        }

        bool isNewOrUpdated = false;
        _discovered.AddOrUpdate(
            key,
            _ =>
            {
                isNewOrUpdated = true;
                return new BackstageLiveRoomInfo
                {
                    TiktokRoomId = rid,
                    UniqueId = uid,
                    Nickname = nick,
                    ViewerCount = viewers,
                    Diamonds = diamonds,
                    LastSeen = DateTimeOffset.UtcNow
                };
            },
            (_, existing) =>
            {
                if (!string.IsNullOrEmpty(rid) && string.IsNullOrEmpty(existing.TiktokRoomId)) { existing.TiktokRoomId = rid; isNewOrUpdated = true; }
                if (!string.IsNullOrEmpty(uid) && string.IsNullOrEmpty(existing.UniqueId)) { existing.UniqueId = uid; isNewOrUpdated = true; }
                if (!string.IsNullOrEmpty(nick) && string.IsNullOrEmpty(existing.Nickname)) { existing.Nickname = nick; isNewOrUpdated = true; }
                if (viewers > 0) existing.ViewerCount = viewers;
                if (diamonds > 0) existing.Diamonds = diamonds;
                existing.LastSeen = DateTimeOffset.UtcNow;
                return existing;
            });

        // If already bound to a slot, enrich its metadata immediately
        if (!string.IsNullOrEmpty(rid) && _tiktokRoomToSlot.TryGetValue(rid, out var slotId) && !string.IsNullOrEmpty(uid))
        {
            _handleToSlot[uid] = slotId;
            SyncSlotMetadata(slotId, uid, nick, rid);
        }

        return isNewOrUpdated;
    }

    private static bool IsValidTiktokRoomId(string s) =>
        s.Length is >= 10 and <= 22 && long.TryParse(s, out long v) && v > 1_000_000_000L;

    private static string ExtractRoomId(string url)
    {
        if (string.IsNullOrEmpty(url)) return "";
        var m = RoomIdParamRegex.Match(url);
        return m.Success ? m.Groups[1].Value : "";
    }

    private static string ReadIdString(JsonElement el, params string[] names)
    {
        foreach (var n in names)
        {
            if (!el.TryGetProperty(n, out var v)) continue;
            if (v.ValueKind == JsonValueKind.String)
            {
                var s = (v.GetString() ?? "").Trim();
                if (!string.IsNullOrEmpty(s)) return s;
            }
            else if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long num) && num > 0)
            {
                return num.ToString();
            }
        }
        return "";
    }

    private static string ReadHandle(JsonElement el)
    {
        foreach (var n in new[] { "unique_id", "uniqueId", "display_id", "displayId", "anchor_display_id", "anchorDisplayId", "anchor_unique_id", "anchorUniqueId", "host_display_id", "hostDisplayId", "creator_display_id", "creatorDisplayId", "tiktok_id", "tiktokId", "user_name", "userName", "username", "handle" })
        {
            if (el.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String)
            {
                var s = (v.GetString() ?? "").Trim().TrimStart('@');
                if (s.Length is >= 2 and <= 40 && !s.Contains(' ')) return s;
            }
        }
        return "";
    }

    private static string ReadNickname(JsonElement el)
    {
        foreach (var n in new[] { "nickname", "nick_name", "nickName", "anchor_name", "anchorName", "display_name", "displayName" })
        {
            if (el.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String)
            {
                var s = (v.GetString() ?? "").Trim();
                if (!string.IsNullOrEmpty(s)) return s;
            }
        }
        return "";
    }

    private static bool TryReadBool(JsonElement el, string name, out bool val)
    {
        val = false;
        if (!el.TryGetProperty(name, out var v)) return false;
        if (v.ValueKind == JsonValueKind.True) { val = true; return true; }
        if (v.ValueKind == JsonValueKind.False) { val = false; return true; }
        return false;
    }

    private static bool TryReadInt(JsonElement el, string name, out int val)
    {
        val = 0;
        if (!el.TryGetProperty(name, out var v)) return false;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out val)) return true;
        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out val)) return true;
        return false;
    }

    private static int ReadIntAny(JsonElement el, params string[] names)
    {
        foreach (var n in names)
            if (TryReadInt(el, n, out int v) && v > 0) return v;
        return 0;
    }

    private static long ReadLongAny(JsonElement el, params string[] names)
    {
        foreach (var n in names)
        {
            if (!el.TryGetProperty(n, out var v)) continue;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long lv) && lv > 0) return lv;
            if (v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), out long sv) && sv > 0) return sv;
        }
        return 0;
    }

    private void AddTrace(string kind, string url, string sample)
    {
        int count;
        lock (_traceLock)
        {
            _traces.Add(new BackstageTraceEntry
            {
                Timestamp = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                Kind = kind,
                Url = url,
                Sample = sample
            });
            if (_traces.Count > 100) _traces.RemoveAt(0);
            count = _traces.Count;
        }
        SaveTraces();
        TraceCountChanged?.Invoke(count);
    }

    private void SaveTraces()
    {
        try
        {
            List<BackstageTraceEntry> copy;
            lock (_traceLock) copy = [.. _traces];
            Directory.CreateDirectory(Path.GetDirectoryName(_tracePath)!);
            File.WriteAllText(_tracePath, JsonSerializer.Serialize(copy, JsonOpts), Encoding.UTF8);
        }
        catch { /* ignore */ }
    }

    private static string SanitizeUrl(string url)
    {
        if (string.IsNullOrEmpty(url)) return "";
        return SensitiveQueryRegex.Replace(url, "$1$2=***");
    }
}
