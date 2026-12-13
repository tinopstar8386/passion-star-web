using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using PassionStarMCA.Capture;
using PassionStarMCA.Models;

namespace PassionStarMCA.Services;

public sealed class McaEngine : IDisposable
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private readonly object _sync = new();
    private readonly GiftDeduplicator _deduplicator = new();
    private readonly string _dataDir;
    private readonly string _configPath;
    private readonly string _catalogPath;
    private readonly string _sessionsDir;

    private readonly Dictionary<long, GiftCatalogItem> _catalogById = new();
    private readonly Dictionary<string, GiftCatalogItem> _catalogByName = new(StringComparer.OrdinalIgnoreCase);

    private readonly RoomStatus _room = new();
    private ScoringSettings _settings = new();
    private List<IdolProfile> _idols = [];
    private List<StickerRule> _stickerRules = [];
    private readonly List<StickerQueueItem> _stickerQueue = [];
    private PkBattleState _pkBattle = new();
    private ArenaState _arena = new();
    private readonly List<CapturedGiftEvent> _allGifts = [];
    private readonly List<ChatMessageEvent> _recentChats = [];
    private readonly Dictionary<string, TopFanSummary> _fans = new(StringComparer.OrdinalIgnoreCase);

    private readonly Timer _timer;
    private DateTimeOffset _lastAutoReloadAt = DateTimeOffset.MinValue;
    private DateTimeOffset _lastNavigationAt = DateTimeOffset.MinValue;
    private bool _confirmedLive;
    private int _heartbeatTickCounter;

    public event Action<McaStateSnapshot>? StateChanged;
    public event Action<CapturedGiftEvent>? GiftCaptured;
    public event Action<string>? RoomActionRequested; // e.g., navigate/reload/mute commands

    public McaEngine(string dataDir, int serverPort)
    {
        _dataDir = dataDir;
        _configPath = Path.Combine(_dataDir, "config.json");
        _catalogPath = Path.Combine(_dataDir, "catalog.json");
        _sessionsDir = Path.Combine(_dataDir, "sessions");

        Directory.CreateDirectory(_dataDir);
        Directory.CreateDirectory(_sessionsDir);

        _room.ServerBaseUrl = $"http://127.0.0.1:{serverPort}";

        SeedDefaultCatalog();
        LoadCatalog();
        LoadConfig();
        _room.UltraLightMode = _settings.UltraLightMode;

        _timer = new Timer(OnTimerTick, null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    private void SeedDefaultCatalog()
    {
        var defaults = new GiftCatalogItem[]
        {
            new() { GiftId = 5655, Name = "Rose", DiamondCount = 1, Describe = "Hoa hồng" },
            new() { GiftId = 5269, Name = "TikTok", DiamondCount = 1, Describe = "TikTok" },
            new() { GiftId = 7934, Name = "Heart Me", DiamondCount = 1, Describe = "Thả tim cho tôi" },
            new() { GiftId = 5487, Name = "Finger Heart", DiamondCount = 5, Describe = "Bắn tim" },
            new() { GiftId = 5879, Name = "Doughnut", DiamondCount = 30, Describe = "Bánh rán" },
            new() { GiftId = 5658, Name = "Perfume", DiamondCount = 20, Describe = "Nước hoa" },
            new() { GiftId = 5827, Name = "Ice Cream Cone", DiamondCount = 1, Describe = "Kem ốc quế" },
            new() { GiftId = 5659, Name = "Rosa", DiamondCount = 10, Describe = "Hoa hồng Rosa" },
            new() { GiftId = 6064, Name = "GG", DiamondCount = 1, Describe = "GG" },
            new() { GiftId = 5660, Name = "Hand Hearts", DiamondCount = 100, Describe = "Tim tay" },
            new() { GiftId = 6104, Name = "Corgi", DiamondCount = 299, Describe = "Cún Corgi" },
            new() { GiftId = 5760, Name = "Swan", DiamondCount = 699, Describe = "Thiên nga" },
            new() { GiftId = 6267, Name = "Galaxy", DiamondCount = 1000, Describe = "Dải ngân hà" },
            new() { GiftId = 6093, Name = "Whale Diving", DiamondCount = 2150, Describe = "Cá voi lặn" },
            new() { GiftId = 6369, Name = "Lion", DiamondCount = 29999, Describe = "Sư tử" },
            new() { GiftId = 6427, Name = "TikTok Universe", DiamondCount = 44999, Describe = "Vũ trụ TikTok" }
        };
        foreach (var item in defaults)
            UpsertCatalogItemInternal(item);
    }

    private void LoadCatalog()
    {
        try
        {
            if (!File.Exists(_catalogPath)) return;
            var items = JsonSerializer.Deserialize<List<GiftCatalogItem>>(File.ReadAllText(_catalogPath), JsonOpts);
            if (items is null) return;
            foreach (var item in items)
                UpsertCatalogItemInternal(item);
        }
        catch
        {
            // Ignore corrupted cache
        }
    }

    private void SaveCatalogInternal()
    {
        try
        {
            File.WriteAllText(_catalogPath, JsonSerializer.Serialize(_catalogById.Values.OrderBy(x => x.DiamondCount).ToList(), JsonOpts));
        }
        catch { /* ignore */ }
    }

    private void LoadConfig()
    {
        try
        {
            if (File.Exists(_configPath))
            {
                var cfg = JsonSerializer.Deserialize<PersistedConfig>(File.ReadAllText(_configPath), JsonOpts);
                if (cfg is not null)
                {
                    _room.Channel = cfg.LastChannel ?? "";
                    _settings = cfg.Settings ?? new ScoringSettings();
                    _idols = cfg.Idols ?? [];
                    _stickerRules = cfg.StickerRules ?? [];
                    _pkBattle = cfg.PkBattle ?? new PkBattleState();
                    _arena = cfg.Arena ?? new ArenaState();
                }
            }
        }
        catch { /* fallback to defaults */ }

        if (_idols.Count == 0)
        {
            _idols =
            [
                new IdolProfile { Id = "idol-1", Name = "Idol 1", Color = "#ff3b5c", TeamId = "red", IsActiveCenter = true, AssignedGiftNames = ["Rose"] },
                new IdolProfile { Id = "idol-2", Name = "Idol 2", Color = "#3b82f6", TeamId = "blue", AssignedGiftNames = ["TikTok"] },
                new IdolProfile { Id = "idol-3", Name = "Idol 3", Color = "#f59e0b", TeamId = "red", AssignedGiftNames = ["Finger Heart"] },
                new IdolProfile { Id = "idol-4", Name = "Idol 4", Color = "#10b981", TeamId = "blue", AssignedGiftNames = ["Doughnut"] }
            ];
        }

        if (_stickerRules.Count == 0)
        {
            _stickerRules =
            [
                new StickerRule { Id = "stk-1", Label = "Nhảy Rose", Icon = "🌹", GiftName = "Rose", MinDiamonds = 1 },
                new StickerRule { Id = "stk-2", Label = "Bắn Tim Dance", Icon = "🫶", GiftName = "Finger Heart", MinDiamonds = 5 },
                new StickerRule { Id = "stk-3", Label = "Nhảy Doughnut", Icon = "🍩", GiftName = "Doughnut", MinDiamonds = 30 },
                new StickerRule { Id = "stk-4", Label = "Solo VIP Galaxy", Icon = "🌌", GiftName = "Galaxy", MinDiamonds = 1000 }
            ];
        }

        if (string.IsNullOrEmpty(_arena.DefenderIdolId) && _idols.Count >= 1)
            _arena.DefenderIdolId = _idols[0].Id;
        if (string.IsNullOrEmpty(_arena.ChallengerIdolId) && _idols.Count >= 2)
            _arena.ChallengerIdolId = _idols[1].Id;
    }

    private void SaveConfigInternal()
    {
        try
        {
            var cfg = new PersistedConfig
            {
                LastChannel = _room.Channel,
                Settings = _settings,
                Idols = _idols,
                StickerRules = _stickerRules,
                PkBattle = _pkBattle,
                Arena = _arena
            };
            File.WriteAllText(_configPath, JsonSerializer.Serialize(cfg, JsonOpts));
        }
        catch { /* ignore */ }
    }

    private void AppendGiftToSessionLogInternal(CapturedGiftEvent ev)
    {
        try
        {
            var file = Path.Combine(_sessionsDir, $"{DateTime.Now:yyyy-MM-dd}.jsonl");
            var line = JsonSerializer.Serialize(ev, JsonOpts).Replace("\r", "").Replace("\n", " ");
            File.AppendAllText(file, line + Environment.NewLine, Encoding.UTF8);
        }
        catch { /* ignore */ }
    }

    private void UpsertCatalogItemInternal(GiftCatalogItem item)
    {
        if (item.GiftId > 0)
            _catalogById[item.GiftId] = item;
        if (!string.IsNullOrWhiteSpace(item.Name))
            _catalogByName[NormalizeText(item.Name)] = item;
        if (!string.IsNullOrWhiteSpace(item.Describe))
            _catalogByName[NormalizeText(item.Describe)] = item;
    }

    public int IngestGiftCatalog(IEnumerable<GiftCatalogItem> items)
    {
        int count = 0;
        lock (_sync)
        {
            foreach (var item in items)
            {
                UpsertCatalogItemInternal(item);
                count++;
            }
            if (count > 0) SaveCatalogInternal();
        }
        if (count > 0) BroadcastState();
        return count;
    }

    public List<GiftCatalogItem> GetCatalog()
    {
        lock (_sync)
        {
            return _catalogById.Values
                .OrderBy(x => x.DiamondCount)
                .ThenBy(x => x.Name)
                .ToList();
        }
    }

    public void UpdateRoomConnection(string channel, string url, bool isConnected, string? captureMode = null)
    {
        lock (_sync)
        {
            if (!string.IsNullOrWhiteSpace(channel)) _room.Channel = channel;
            if (!string.IsNullOrWhiteSpace(url))
            {
                bool urlChanged = !string.Equals(_room.Url, url, StringComparison.OrdinalIgnoreCase);
                _room.Url = url;
                _lastNavigationAt = DateTimeOffset.UtcNow;
                if (urlChanged)
                {
                    _confirmedLive = false;
                    _room.LastPacketAt = null;
                    _room.SecondsSinceLastPacket = 0;
                    _room.HealthStatus = "idle";
                }
            }
            // Do NOT mark IsConnected=true just from page HTTP 200; wait for real live stream activity or backup socket
            if (!isConnected)
                _room.IsConnected = false;
            if (!string.IsNullOrWhiteSpace(captureMode) && !_confirmedLive)
                _room.CaptureMode = captureMode;
            SaveConfigInternal();
        }
        BroadcastState();
    }

    public void MarkRoomOffline(string reason = "Phòng chưa phát LIVE")
    {
        lock (_sync)
        {
            _confirmedLive = false;
            _room.IsConnected = false;
            _room.HealthStatus = "offline";
            _room.CaptureMode = reason;
            _room.ViewerCount = 0;
            _room.LastPacketAt = null;
            _room.SecondsSinceLastPacket = 0;
        }
        BroadcastState();
    }

    public void MarkRoomLoginRequired()
    {
        lock (_sync)
        {
            _confirmedLive = false;
            _room.IsConnected = false;
            _room.HealthStatus = "login-required";
            _room.CaptureMode = "🔒 Phòng 18+ (Cần đăng nhập TikTok)";
            _room.ViewerCount = 0;
            _room.LastPacketAt = null;
            _room.SecondsSinceLastPacket = 0;
        }
        BroadcastState();
    }

    public void RecordHeartbeat(string source)
    {
        bool shouldBroadcast = false;
        lock (_sync)
        {
            // Never revive an offline room from generic WS heartbeats alone
            if (source == "ws-protobuf" && !_confirmedLive)
                return;

            var wasUnhealthy = _room.HealthStatus is "warning" or "reconnecting" or "idle";
            _room.LastPacketAt = DateTimeOffset.UtcNow;
            _room.SecondsSinceLastPacket = 0;
            _room.HealthStatus = "healthy";
            _room.IsConnected = true;

            if (source == "ws-protobuf")
            {
                _room.WsFramesDecoded++;
                if (!_room.CaptureMode.Contains("WebSocket"))
                    _room.CaptureMode = _room.BackupConnected
                        ? "Dual-Source (WebView WS + Backup)"
                        : "WebSocket Protobuf (Ổn định)";
            }
            else if (source == "backup-ws")
            {
                _confirmedLive = true;
                _room.BackupConnected = true;
                if (_room.WsFramesDecoded == 0)
                    _room.CaptureMode = "Direct Backup WebSocket (Không cần web)";
                else
                    _room.CaptureMode = "Dual-Source (WebView WS + Backup)";
            }

            if (wasUnhealthy || (++_heartbeatTickCounter % 8 == 0))
                shouldBroadcast = true;
        }
        if (shouldBroadcast) BroadcastState();
    }

    public void IncrementBlockedMedia()
    {
        bool shouldBroadcast = false;
        lock (_sync)
        {
            _room.BlockedMediaCount++;
            if (_room.BlockedMediaCount <= 5 || _room.BlockedMediaCount % 5 == 0)
                shouldBroadcast = true;
        }
        if (shouldBroadcast) BroadcastState();
    }

    public void SetUltraLightMode(bool enabled)
    {
        lock (_sync)
        {
            _settings.UltraLightMode = enabled;
            _room.UltraLightMode = enabled;
            SaveConfigInternal();
        }
        BroadcastState();
    }

    public void UpdateBackupStatus(bool connected, string status)
    {
        lock (_sync)
        {
            _room.BackupConnected = connected;
            _room.BackupStatus = status;
            if (connected)
            {
                _room.IsConnected = true;
                _room.LastPacketAt = DateTimeOffset.UtcNow;
                _room.SecondsSinceLastPacket = 0;
                _room.HealthStatus = "healthy";
                _room.CaptureMode = _room.WsFramesDecoded > 0
                    ? "Dual-Source (WebView WS + Backup)"
                    : "Direct Backup WebSocket (Không cần web)";
            }
            else if (_room.WsFramesDecoded == 0 && string.IsNullOrEmpty(_room.Url))
            {
                _room.IsConnected = false;
                _room.HealthStatus = "idle";
                _room.CaptureMode = "Chưa kết nối";
            }
        }
        BroadcastState();
    }

    public void IngestBackupGift(DecodedGiftPacket g)
    {
        CapturedGiftEvent? emitted = null;
        lock (_sync)
        {
            _room.BackupEventsCaptured++;
            _room.BackupConnected = true;
            _room.IsConnected = true;
            _room.LastPacketAt = DateTimeOffset.UtcNow;
            _room.SecondsSinceLastPacket = 0;
            _room.HealthStatus = "healthy";

            var cat = LookupCatalogInternal(g.GiftId, g.GiftName);
            string giftName = !string.IsNullOrWhiteSpace(g.GiftName) ? g.GiftName : (cat?.Name ?? $"Gift #{g.GiftId}");
            int diamondCount = g.DiamondCount > 0 ? g.DiamondCount : (cat?.DiamondCount ?? 0);
            string iconUrl = !string.IsNullOrWhiteSpace(g.GiftIconUrl) ? g.GiftIconUrl : (cat?.IconUrl ?? "");

            if (g.GiftId > 0 && !string.IsNullOrWhiteSpace(giftName))
            {
                UpsertCatalogItemInternal(new GiftCatalogItem
                {
                    GiftId = g.GiftId,
                    Name = giftName,
                    DiamondCount = diamondCount,
                    IconUrl = iconUrl,
                    GiftType = g.GiftType
                });
            }

            int delta = _deduplicator.ComputeProtobufDelta(
                g.UserId, g.UniqueId, g.Nickname,
                g.GiftId, giftName, g.GroupId,
                g.RepeatCount, g.RepeatEnd, "backup-ws");

            if (delta <= 0) return;

            emitted = RecordGiftInternal(
                source: "backup-ws",
                userId: g.UserId,
                uniqueId: g.UniqueId,
                nickname: string.IsNullOrWhiteSpace(g.Nickname) ? "Viewer" : g.Nickname,
                avatarUrl: g.AvatarUrl,
                giftId: g.GiftId,
                giftName: giftName,
                giftIconUrl: iconUrl,
                diamondCount: diamondCount,
                countDelta: delta,
                totalRepeatCount: g.RepeatCount,
                groupId: g.GroupId);
        }

        if (emitted is not null)
        {
            GiftCaptured?.Invoke(emitted);
            BroadcastState();
        }
    }

    public void IngestBackupRoomStats(int? viewerCount, long? totalLikes, DecodedChatPacket? chat)
    {
        bool changed = false;
        lock (_sync)
        {
            _room.LastPacketAt = DateTimeOffset.UtcNow;
            _room.SecondsSinceLastPacket = 0;
            _room.HealthStatus = "healthy";

            if (viewerCount.HasValue && viewerCount.Value != _room.ViewerCount)
            {
                _room.ViewerCount = viewerCount.Value;
                changed = true;
            }
            if (totalLikes.HasValue && totalLikes.Value > _room.TotalLikes)
            {
                _room.TotalLikes = totalLikes.Value;
                changed = true;
            }
            if (chat is not null)
            {
                _recentChats.Insert(0, new ChatMessageEvent
                {
                    Nickname = chat.Nickname,
                    UniqueId = chat.UniqueId,
                    Comment = chat.Comment
                });
                if (_recentChats.Count > 50) _recentChats.RemoveRange(50, _recentChats.Count - 50);
                changed = true;
            }
        }
        if (changed) BroadcastState();
    }

    public void UpdateAnchorIdentity(string? channel, string? nickname, string? url = null, long? actualRoomDiamonds = null, int? viewerCount = null)
    {
        bool changed = false;
        lock (_sync)
        {
            if (!string.IsNullOrWhiteSpace(channel) && !string.Equals(_room.Channel, channel, StringComparison.OrdinalIgnoreCase))
            {
                _room.Channel = channel.Trim();
                changed = true;
            }
            if (!string.IsNullOrWhiteSpace(nickname) && !string.Equals(_room.AnchorNickname, nickname, StringComparison.Ordinal))
            {
                _room.AnchorNickname = nickname.Trim();
                changed = true;
            }
            if (!string.IsNullOrWhiteSpace(url) && !string.Equals(_room.Url, url, StringComparison.OrdinalIgnoreCase))
            {
                _room.Url = url.Trim();
                changed = true;
            }
            if (actualRoomDiamonds.HasValue && actualRoomDiamonds.Value > _room.ActualRoomDiamonds)
            {
                _room.ActualRoomDiamonds = actualRoomDiamonds.Value;
                changed = true;
            }
            if (viewerCount.HasValue && viewerCount.Value > 0 && viewerCount.Value != _room.ViewerCount)
            {
                _room.ViewerCount = viewerCount.Value;
                changed = true;
            }
            if (changed) SaveConfigInternal();
        }
        if (changed) BroadcastState();
    }

    public void UpdateActualRoomDiamonds(long diamonds)
    {
        if (diamonds <= 0) return;
        bool changed = false;
        lock (_sync)
        {
            if (diamonds > _room.ActualRoomDiamonds)
            {
                _room.ActualRoomDiamonds = diamonds;
                changed = true;
            }
        }
        if (changed) BroadcastState();
    }

    public void SetRoomMuted(bool muted)
    {
        lock (_sync)
        {
            _room.IsMuted = muted;
        }
        BroadcastState();
    }

    public void RequestRoomCommand(string commandJson)
    {
        RoomActionRequested?.Invoke(commandJson);
    }

    public void IngestProtobufBatch(DecodedRoomBatch batch, string transportSource)
    {
        var emittedGifts = new List<CapturedGiftEvent>();
        bool changed = false;

        lock (_sync)
        {
            if (batch.StreamEnded)
            {
                _confirmedLive = false;
                _room.IsConnected = false;
                _room.HealthStatus = "offline";
                _room.CaptureMode = "Phiên LIVE đã kết thúc";
                _room.ViewerCount = 0;
                _room.LastPacketAt = null;
                _room.SecondsSinceLastPacket = 0;
                changed = true;
            }
            else if (batch.HasLiveActivity)
            {
                _confirmedLive = true;
                if (transportSource == "ws-protobuf")
                {
                    _room.WsFramesDecoded++;
                    _room.IsConnected = true;
                    _room.LastPacketAt = DateTimeOffset.UtcNow;
                    _room.SecondsSinceLastPacket = 0;
                    _room.HealthStatus = "healthy";
                    _room.CaptureMode = _room.BackupConnected
                        ? "Dual-Source (WebView WS + Backup)"
                        : "WebSocket Protobuf (Chính xác 100%)";
                }
                else if (transportSource == "http-protobuf")
                {
                    _room.HttpFramesDecoded++;
                    _room.IsConnected = true;
                    _room.LastPacketAt = DateTimeOffset.UtcNow;
                    _room.SecondsSinceLastPacket = 0;
                    _room.HealthStatus = "healthy";
                    if (_room.WsFramesDecoded == 0)
                        _room.CaptureMode = "HTTP Protobuf Poll";
                }
                else if (transportSource == "backup-ws")
                {
                    _room.BackupEventsCaptured++;
                    _room.BackupConnected = true;
                    _room.IsConnected = true;
                    _room.LastPacketAt = DateTimeOffset.UtcNow;
                    _room.SecondsSinceLastPacket = 0;
                    _room.HealthStatus = "healthy";
                    _room.CaptureMode = _room.WsFramesDecoded > 0
                        ? "Dual-Source (WebView WS + Backup)"
                        : "Direct Backup WebSocket (Không cần web)";
                }
            }

            if (batch.ViewerCount.HasValue && batch.ViewerCount.Value != _room.ViewerCount)
            {
                _room.ViewerCount = batch.ViewerCount.Value;
                changed = true;
            }

            if (batch.RoomFanTicketCount.HasValue && batch.RoomFanTicketCount.Value > _room.ActualRoomDiamonds)
            {
                _room.ActualRoomDiamonds = batch.RoomFanTicketCount.Value;
                changed = true;
            }

            if (batch.TotalLikes.HasValue && batch.TotalLikes.Value > _room.TotalLikes)
            {
                _room.TotalLikes = batch.TotalLikes.Value;
                changed = true;
            }
            else if (batch.LikeDelta > 0)
            {
                _room.TotalLikes += batch.LikeDelta;
                changed = true;
            }

            foreach (var chat in batch.Chats)
            {
                _recentChats.Insert(0, new ChatMessageEvent
                {
                    Nickname = chat.Nickname,
                    UniqueId = chat.UniqueId,
                    Comment = chat.Comment
                });
                if (_recentChats.Count > 50) _recentChats.RemoveRange(50, _recentChats.Count - 50);
                changed = true;
            }

            foreach (var g in batch.Gifts)
            {
                // Enrich from catalog if protobuf omitted name/diamonds/icon
                var cat = LookupCatalogInternal(g.GiftId, g.GiftName);
                string giftName = !string.IsNullOrWhiteSpace(g.GiftName) ? g.GiftName : (cat?.Name ?? $"Gift #{g.GiftId}");
                int diamondCount = g.DiamondCount > 0 ? g.DiamondCount : (cat?.DiamondCount ?? 0);
                string iconUrl = !string.IsNullOrWhiteSpace(g.GiftIconUrl) ? g.GiftIconUrl : (cat?.IconUrl ?? "");

                // Also learn newly seen gift into catalog
                if (g.GiftId > 0 && !string.IsNullOrWhiteSpace(giftName))
                {
                    UpsertCatalogItemInternal(new GiftCatalogItem
                    {
                        GiftId = g.GiftId,
                        Name = giftName,
                        DiamondCount = diamondCount,
                        IconUrl = iconUrl,
                        GiftType = g.GiftType
                    });
                }

                int delta = _deduplicator.ComputeProtobufDelta(
                    g.UserId, g.UniqueId, g.Nickname,
                    g.GiftId, giftName, g.GroupId,
                    g.RepeatCount, g.RepeatEnd, transportSource);

                if (delta <= 0) continue;

                var ev = RecordGiftInternal(
                    source: transportSource,
                    userId: g.UserId,
                    uniqueId: g.UniqueId,
                    nickname: string.IsNullOrWhiteSpace(g.Nickname) ? "Viewer" : g.Nickname,
                    avatarUrl: g.AvatarUrl,
                    giftId: g.GiftId,
                    giftName: giftName,
                    giftIconUrl: iconUrl,
                    diamondCount: diamondCount,
                    countDelta: delta,
                    totalRepeatCount: g.RepeatCount,
                    groupId: g.GroupId);

                emittedGifts.Add(ev);
                changed = true;
            }
        }

        foreach (var ev in emittedGifts)
            GiftCaptured?.Invoke(ev);

        if (changed)
            BroadcastState();
    }

    public void IngestDomGift(string nickname, string giftName, int repeatCount, string avatarUrl = "")
    {
        CapturedGiftEvent? emitted = null;
        lock (_sync)
        {
            _room.DomEventsCaptured++;
            _room.IsConnected = true;
            _room.LastPacketAt = DateTimeOffset.UtcNow;
            _room.SecondsSinceLastPacket = 0;
            _room.HealthStatus = "healthy";
            if (_room.WsFramesDecoded == 0 && _room.HttpFramesDecoded == 0 && !_room.BackupConnected)
                _room.CaptureMode = "DOM Watcher (Dự phòng)";

            int delta = _deduplicator.ComputeDomDelta(nickname, giftName, Math.Max(1, repeatCount));
            if (delta <= 0) return;

            var cat = LookupCatalogInternal(0, giftName);
            emitted = RecordGiftInternal(
                source: "dom",
                userId: "",
                uniqueId: nickname,
                nickname: nickname,
                avatarUrl: avatarUrl,
                giftId: cat?.GiftId ?? 0,
                giftName: cat?.Name ?? giftName,
                giftIconUrl: cat?.IconUrl ?? "",
                diamondCount: cat?.DiamondCount ?? 1,
                countDelta: delta,
                totalRepeatCount: repeatCount,
                groupId: 0);
        }

        if (emitted is not null)
        {
            GiftCaptured?.Invoke(emitted);
            BroadcastState();
        }
    }

    public CapturedGiftEvent SimulateGift(string nickname, string giftName, int count, int? customDiamonds, string? forceIdolId)
    {
        CapturedGiftEvent ev;
        lock (_sync)
        {
            var cat = LookupCatalogInternal(0, giftName);
            int diamonds = customDiamonds ?? cat?.DiamondCount ?? 1;
            ev = RecordGiftInternal(
                source: "sim",
                userId: $"sim-{NormalizeText(nickname)}",
                uniqueId: nickname,
                nickname: string.IsNullOrWhiteSpace(nickname) ? "Fan Test" : nickname,
                avatarUrl: "",
                giftId: cat?.GiftId ?? 0,
                giftName: cat?.Name ?? giftName,
                giftIconUrl: cat?.IconUrl ?? "",
                diamondCount: Math.Max(1, diamonds),
                countDelta: Math.Max(1, count),
                totalRepeatCount: Math.Max(1, count),
                groupId: 0,
                overrideIdolId: forceIdolId);
        }

        GiftCaptured?.Invoke(ev);
        BroadcastState();
        return ev;
    }

    private CapturedGiftEvent RecordGiftInternal(
        string source,
        string userId,
        string uniqueId,
        string nickname,
        string avatarUrl,
        long giftId,
        string giftName,
        string giftIconUrl,
        int diamondCount,
        int countDelta,
        int totalRepeatCount,
        long groupId,
        string? overrideIdolId = null)
    {
        // Resolve idol assignment
        IdolProfile? targetIdol = ResolveTargetIdolInternal(giftId, giftName, overrideIdolId);
        long totalDiamonds = (long)Math.Max(0, diamondCount) * countDelta;
        double basePoints = (totalDiamonds > 0 ? totalDiamonds : countDelta) * _settings.PointsPerDiamond;

        var ev = new CapturedGiftEvent
        {
            Timestamp = DateTimeOffset.UtcNow,
            Source = source,
            UserId = userId,
            UniqueId = uniqueId,
            Nickname = nickname,
            AvatarUrl = avatarUrl,
            GiftId = giftId,
            GiftName = giftName,
            GiftIconUrl = giftIconUrl,
            DiamondCount = diamondCount,
            CountDelta = countDelta,
            TotalRepeatCount = totalRepeatCount,
            GroupId = groupId,
            AssignedIdolId = targetIdol?.Id,
            AssignedIdolName = targetIdol?.Name,
            AssignedTeamId = targetIdol?.TeamId,
            PointsAwarded = basePoints
        };

        // Always record raw capture stats first (user's top priority: thu thập quà trước đã!)
        _allGifts.Insert(0, ev);
        if (_allGifts.Count > 5000) _allGifts.RemoveRange(5000, _allGifts.Count - 5000);

        _room.TotalGiftsCaptured += countDelta;
        _room.TotalDiamondsCaptured += totalDiamonds;
        if (_room.ActualRoomDiamonds > 0)
            _room.ActualRoomDiamonds += totalDiamonds;
        else
            _room.ActualRoomDiamonds = _room.TotalDiamondsCaptured;
        _room.LastGiftAt = ev.Timestamp;

        // Track Top Fans
        string fanKey = !string.IsNullOrWhiteSpace(userId) ? userId : NormalizeText(nickname);
        if (!_fans.TryGetValue(fanKey, out var fan))
        {
            fan = new TopFanSummary { UserKey = fanKey, Nickname = nickname, AvatarUrl = avatarUrl };
            _fans[fanKey] = fan;
        }
        fan.Nickname = nickname;
        if (!string.IsNullOrWhiteSpace(avatarUrl)) fan.AvatarUrl = avatarUrl;
        fan.TotalDiamonds += totalDiamonds;
        fan.GiftCount += countDelta;

        // Apply scoring to idol + PK 2-team + Arena
        if (targetIdol is not null)
        {
            ApplyScoreDeltaToIdolInternal(targetIdol, basePoints, totalDiamonds, countDelta);
        }

        // Check Sticker Dance rules
        var matchedRule = MatchStickerRuleInternal(giftId, giftName, diamondCount);
        if (matchedRule is not null)
        {
            _stickerQueue.Add(new StickerQueueItem
            {
                StickerLabel = matchedRule.Label,
                Icon = matchedRule.Icon,
                FanName = nickname,
                FanAvatar = avatarUrl,
                GiftName = giftName,
                GiftIconUrl = giftIconUrl,
                Count = countDelta,
                Diamonds = (int)Math.Min(int.MaxValue, totalDiamonds),
                IdolName = targetIdol?.Name ?? "Team",
                Status = "pending"
            });
            if (_stickerQueue.Count > 200) _stickerQueue.RemoveAt(0);
        }

        AppendGiftToSessionLogInternal(ev);
        return ev;
    }

    private void ApplyScoreDeltaToIdolInternal(IdolProfile idol, double pointsDelta, long diamondsDelta, long giftCountDelta)
    {
        idol.Score = Math.Max(0, idol.Score + pointsDelta);
        idol.TotalDiamonds = Math.Max(0, idol.TotalDiamonds + diamondsDelta);
        idol.GiftCount = Math.Max(0, idol.GiftCount + giftCountDelta);

        // Update PK 2-team bar
        double battlePoints = pointsDelta * _pkBattle.Multiplier;
        if (string.Equals(idol.TeamId, "blue", StringComparison.OrdinalIgnoreCase))
            _pkBattle.BlueScore = Math.Max(0, _pkBattle.BlueScore + battlePoints);
        else
            _pkBattle.RedScore = Math.Max(0, _pkBattle.RedScore + battlePoints);

        // Update Arena (Đấu Lôi Đài)
        if (idol.Id == _arena.DefenderIdolId)
        {
            _arena.DefenderScore = Math.Max(0, _arena.DefenderScore + pointsDelta);
        }
        else if (idol.Id == _arena.ChallengerIdolId)
        {
            _arena.ChallengerScore = Math.Max(0, _arena.ChallengerScore + pointsDelta);
            if (_arena.AutoTakeover && _arena.ChallengerScore > _arena.DefenderScore && _arena.DefenderScore >= 0)
            {
                PerformArenaTakeoverInternal();
            }
        }
    }

    private void PerformArenaTakeoverInternal()
    {
        var newDefender = _idols.FirstOrDefault(i => i.Id == _arena.ChallengerIdolId);
        var oldDefender = _idols.FirstOrDefault(i => i.Id == _arena.DefenderIdolId);
        if (newDefender is null) return;

        _arena.LastEventBanner = $"🔥 {newDefender.Name} ĐÃ LẬT ĐỔ {oldDefender?.Name ?? "CHỦ ĐÀI"} LÊN NGÔI CHỦ ĐÀI!";
        var oldDefId = _arena.DefenderIdolId;
        _arena.DefenderIdolId = newDefender.Id;
        _arena.DefenderScore = _arena.ChallengerScore;
        _arena.DefenderStreak = 1;
        _arena.ChallengerIdolId = oldDefId;
        _arena.ChallengerScore = 0;
    }

    private IdolProfile? ResolveTargetIdolInternal(long giftId, string giftName, string? overrideIdolId)
    {
        if (!string.IsNullOrWhiteSpace(overrideIdolId))
            return _idols.FirstOrDefault(i => i.Id == overrideIdolId);

        string normGift = NormalizeText(giftName);

        // 1. Exact giftId mapping
        if (giftId > 0)
        {
            var byId = _idols.FirstOrDefault(i => i.AssignedGiftIds.Contains(giftId));
            if (byId is not null) return byId;
        }

        // 2. Gift name mapping
        if (!string.IsNullOrEmpty(normGift))
        {
            var byName = _idols.FirstOrDefault(i =>
                i.AssignedGiftNames.Any(n => NormalizeText(n) == normGift));
            if (byName is not null) return byName;
        }

        // 3. Fallback to active center idol
        if (_settings.FallbackToActiveCenterIdol)
            return _idols.FirstOrDefault(i => i.IsActiveCenter) ?? _idols.FirstOrDefault();

        return null;
    }

    private StickerRule? MatchStickerRuleInternal(long giftId, string giftName, int diamondCount)
    {
        string norm = NormalizeText(giftName);
        var exact = _stickerRules.FirstOrDefault(r =>
            (giftId > 0 && r.GiftId == giftId) ||
            (!string.IsNullOrWhiteSpace(r.GiftName) && NormalizeText(r.GiftName) == norm));
        if (exact is not null) return exact;

        return _stickerRules
            .Where(r => string.IsNullOrWhiteSpace(r.GiftName) && !r.GiftId.HasValue && r.MinDiamonds > 0 && diamondCount >= r.MinDiamonds)
            .OrderByDescending(r => r.MinDiamonds)
            .FirstOrDefault();
    }

    private GiftCatalogItem? LookupCatalogInternal(long giftId, string giftName)
    {
        if (giftId > 0 && _catalogById.TryGetValue(giftId, out var byId))
            return byId;
        string norm = NormalizeText(giftName);
        if (!string.IsNullOrEmpty(norm) && _catalogByName.TryGetValue(norm, out var byName))
            return byName;
        return null;
    }

    // ===== Operator Control Methods =====

    public void SetActiveMode(string mode)
    {
        lock (_sync)
        {
            _settings.ActiveMode = mode;
            SaveConfigInternal();
        }
        BroadcastState();
    }

    public void UpdateSettings(ScoringSettings newSettings)
    {
        lock (_sync)
        {
            _settings = newSettings;
            SaveConfigInternal();
        }
        BroadcastState();
    }

    public IdolProfile UpsertIdol(IdolProfile idol)
    {
        lock (_sync)
        {
            var existing = _idols.FirstOrDefault(i => i.Id == idol.Id);
            if (existing is null)
            {
                if (string.IsNullOrWhiteSpace(idol.Id))
                    idol.Id = "idol-" + Guid.NewGuid().ToString("N")[..6];
                _idols.Add(idol);
                existing = idol;
            }
            else
            {
                existing.Name = idol.Name;
                existing.AvatarUrl = idol.AvatarUrl;
                existing.Color = idol.Color;
                existing.TeamId = idol.TeamId;
                existing.AssignedGiftIds = idol.AssignedGiftIds ?? [];
                existing.AssignedGiftNames = idol.AssignedGiftNames ?? [];
            }

            if (idol.IsActiveCenter)
            {
                foreach (var i in _idols) i.IsActiveCenter = i.Id == existing.Id;
            }

            SaveConfigInternal();
            BroadcastState();
            return existing;
        }
    }

    public void DeleteIdol(string idolId)
    {
        lock (_sync)
        {
            _idols.RemoveAll(i => i.Id == idolId);
            if (_arena.DefenderIdolId == idolId) _arena.DefenderIdolId = _idols.FirstOrDefault()?.Id;
            if (_arena.ChallengerIdolId == idolId) _arena.ChallengerIdolId = _idols.Skip(1).FirstOrDefault()?.Id;
            SaveConfigInternal();
        }
        BroadcastState();
    }

    public void SetActiveCenterIdol(string idolId)
    {
        lock (_sync)
        {
            foreach (var i in _idols) i.IsActiveCenter = i.Id == idolId;
            SaveConfigInternal();
        }
        BroadcastState();
    }

    public void AdjustIdolScore(string idolId, double delta)
    {
        lock (_sync)
        {
            var idol = _idols.FirstOrDefault(i => i.Id == idolId);
            if (idol is null) return;
            ApplyScoreDeltaToIdolInternal(idol, delta, 0, 0);
            SaveConfigInternal();
        }
        BroadcastState();
    }

    public void ReassignGift(string eventId, string newIdolId)
    {
        lock (_sync)
        {
            var ev = _allGifts.FirstOrDefault(g => g.Id == eventId);
            if (ev is null || ev.IsUndone) return;
            var newIdol = _idols.FirstOrDefault(i => i.Id == newIdolId);
            if (newIdol is null) return;

            if (!string.IsNullOrEmpty(ev.AssignedIdolId))
            {
                var oldIdol = _idols.FirstOrDefault(i => i.Id == ev.AssignedIdolId);
                if (oldIdol is not null)
                    ApplyScoreDeltaToIdolInternal(oldIdol, -ev.PointsAwarded, -ev.TotalDiamonds, -ev.CountDelta);
            }

            ev.AssignedIdolId = newIdol.Id;
            ev.AssignedIdolName = newIdol.Name;
            ev.AssignedTeamId = newIdol.TeamId;
            ApplyScoreDeltaToIdolInternal(newIdol, ev.PointsAwarded, ev.TotalDiamonds, ev.CountDelta);
            SaveConfigInternal();
        }
        BroadcastState();
    }

    public void UndoGift(string eventId)
    {
        lock (_sync)
        {
            var ev = _allGifts.FirstOrDefault(g => g.Id == eventId);
            if (ev is null || ev.IsUndone) return;
            ev.IsUndone = true;

            if (!string.IsNullOrEmpty(ev.AssignedIdolId))
            {
                var idol = _idols.FirstOrDefault(i => i.Id == ev.AssignedIdolId);
                if (idol is not null)
                    ApplyScoreDeltaToIdolInternal(idol, -ev.PointsAwarded, -ev.TotalDiamonds, -ev.CountDelta);
            }
            SaveConfigInternal();
        }
        BroadcastState();
    }

    public void ResetScores(string scope)
    {
        lock (_sync)
        {
            if (scope is "all" or "pk-multi")
            {
                foreach (var i in _idols)
                {
                    i.Score = 0;
                    i.TotalDiamonds = 0;
                    i.GiftCount = 0;
                }
            }
            if (scope is "all" or "pk-battle")
            {
                _pkBattle.RedScore = 0;
                _pkBattle.BlueScore = 0;
            }
            if (scope is "all" or "arena")
            {
                _arena.DefenderScore = 0;
                _arena.ChallengerScore = 0;
                _arena.LastEventBanner = "";
            }
            if (scope is "all" or "sticker-dance")
            {
                _stickerQueue.Clear();
            }
            SaveConfigInternal();
        }
        BroadcastState();
    }

    public void UpdatePkBattle(Action<PkBattleState> updater)
    {
        lock (_sync)
        {
            updater(_pkBattle);
            SaveConfigInternal();
        }
        BroadcastState();
    }

    public void UpdateArena(Action<ArenaState> updater, bool triggerTakeover = false, bool defendWin = false)
    {
        lock (_sync)
        {
            updater(_arena);
            if (triggerTakeover) PerformArenaTakeoverInternal();
            if (defendWin)
            {
                _arena.DefenderStreak++;
                var def = _idols.FirstOrDefault(i => i.Id == _arena.DefenderIdolId);
                _arena.LastEventBanner = $"🛡️ {def?.Name ?? "CHỦ ĐÀI"} THỦ ĐÀI THÀNH CÔNG (CHUỖI {_arena.DefenderStreak})!";
                _arena.ChallengerScore = 0;
            }
            SaveConfigInternal();
        }
        BroadcastState();
    }

    public void UpsertStickerRule(StickerRule rule)
    {
        lock (_sync)
        {
            var existing = _stickerRules.FirstOrDefault(r => r.Id == rule.Id);
            if (existing is null)
            {
                if (string.IsNullOrWhiteSpace(rule.Id))
                    rule.Id = "stk-" + Guid.NewGuid().ToString("N")[..6];
                _stickerRules.Add(rule);
            }
            else
            {
                existing.Label = rule.Label;
                existing.Icon = rule.Icon;
                existing.GiftId = rule.GiftId;
                existing.GiftName = rule.GiftName;
                existing.MinDiamonds = rule.MinDiamonds;
            }
            SaveConfigInternal();
        }
        BroadcastState();
    }

    public void DeleteStickerRule(string ruleId)
    {
        lock (_sync)
        {
            _stickerRules.RemoveAll(r => r.Id == ruleId);
            SaveConfigInternal();
        }
        BroadcastState();
    }

    public void UpdateStickerQueueItem(string itemId, string action)
    {
        lock (_sync)
        {
            var item = _stickerQueue.FirstOrDefault(q => q.Id == itemId);
            if (item is null) return;

            if (action == "delete")
            {
                _stickerQueue.Remove(item);
            }
            else if (action == "dancing")
            {
                foreach (var q in _stickerQueue.Where(x => x.Status == "dancing"))
                    q.Status = "done";
                item.Status = "dancing";
            }
            else if (action == "done")
            {
                item.Status = "done";
            }
            else if (action == "top")
            {
                _stickerQueue.Remove(item);
                _stickerQueue.Insert(0, item);
            }
        }
        BroadcastState();
    }

    public void AddManualStickerQueue(string label, string icon, string fanName, string idolName, int count)
    {
        lock (_sync)
        {
            _stickerQueue.Add(new StickerQueueItem
            {
                StickerLabel = label,
                Icon = string.IsNullOrWhiteSpace(icon) ? "💃" : icon,
                FanName = string.IsNullOrWhiteSpace(fanName) ? "Operator" : fanName,
                GiftName = "Thêm tay",
                Count = Math.Max(1, count),
                IdolName = idolName,
                Status = "pending"
            });
        }
        BroadcastState();
    }

    public string ExportCsv()
    {
        var sb = new StringBuilder();
        sb.AppendLine("ThoiGian,Nguon,UserId,TikTokID,TenFan,TenQua,GiftId,GiaTriXu,SoLuong,TongXu,IdolDuocTinh,Phe,DiemCong,DaHoanTac");
        lock (_sync)
        {
            foreach (var g in _allGifts.AsEnumerable().Reverse())
            {
                sb.AppendLine(string.Join(",",
                    CsvEsc(g.Timestamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")),
                    CsvEsc(g.Source),
                    CsvEsc(g.UserId),
                    CsvEsc(g.UniqueId),
                    CsvEsc(g.Nickname),
                    CsvEsc(g.GiftName),
                    g.GiftId,
                    g.DiamondCount,
                    g.CountDelta,
                    g.TotalDiamonds,
                    CsvEsc(g.AssignedIdolName ?? "Chưa gán"),
                    CsvEsc(g.AssignedTeamId ?? ""),
                    g.PointsAwarded.ToString(CultureInfo.InvariantCulture),
                    g.IsUndone ? "TRUE" : "FALSE"));
            }
        }
        return sb.ToString();
    }

    public McaStateSnapshot GetSnapshot()
    {
        lock (_sync)
        {
            return new McaStateSnapshot
            {
                Room = new RoomStatus
                {
                    Channel = _room.Channel,
                    AnchorNickname = _room.AnchorNickname,
                    Url = _room.Url,
                    IsConnected = _room.IsConnected,
                    CaptureMode = _room.CaptureMode,
                    ViewerCount = _room.ViewerCount,
                    TotalLikes = _room.TotalLikes,
                    ActualRoomDiamonds = _room.ActualRoomDiamonds,
                    TotalGiftsCaptured = _room.TotalGiftsCaptured,
                    TotalDiamondsCaptured = _room.TotalDiamondsCaptured,
                    WsFramesDecoded = _room.WsFramesDecoded,
                    HttpFramesDecoded = _room.HttpFramesDecoded,
                    DomEventsCaptured = _room.DomEventsCaptured,
                    BackupEventsCaptured = _room.BackupEventsCaptured,
                    BlockedMediaCount = _room.BlockedMediaCount,
                    UltraLightMode = _room.UltraLightMode,
                    IsMuted = _room.IsMuted,
                    LastGiftAt = _room.LastGiftAt,
                    LastPacketAt = _room.LastPacketAt,
                    SecondsSinceLastPacket = _room.SecondsSinceLastPacket,
                    HealthStatus = _room.HealthStatus,
                    AutoReconnectCount = _room.AutoReconnectCount,
                    BackupConnected = _room.BackupConnected,
                    BackupStatus = _room.BackupStatus,
                    ServerBaseUrl = _room.ServerBaseUrl
                },
                Settings = _settings,
                Idols = _idols.Select(i => new IdolProfile
                {
                    Id = i.Id,
                    Name = i.Name,
                    AvatarUrl = i.AvatarUrl,
                    Color = i.Color,
                    TeamId = i.TeamId,
                    Score = i.Score,
                    TotalDiamonds = i.TotalDiamonds,
                    GiftCount = i.GiftCount,
                    AssignedGiftIds = [.. i.AssignedGiftIds],
                    AssignedGiftNames = [.. i.AssignedGiftNames],
                    IsActiveCenter = i.IsActiveCenter
                }).ToList(),
                PkBattle = _pkBattle,
                Arena = _arena,
                StickerRules = [.. _stickerRules],
                StickerQueue = _stickerQueue.Where(q => q.Status != "done").Take(40).Concat(_stickerQueue.Where(q => q.Status == "done").TakeLast(10)).ToList(),
                RecentGifts = _allGifts.Take(120).ToList(),
                RecentChats = _recentChats.Take(30).ToList(),
                TopFans = _fans.Values.OrderByDescending(f => f.TotalDiamonds).ThenByDescending(f => f.GiftCount).Take(20).ToList(),
                CatalogCount = _catalogById.Count
            };
        }
    }

    private void OnTimerTick(object? state)
    {
        bool changed = false;
        bool shouldTriggerAutoReload = false;
        var now = DateTimeOffset.UtcNow;

        lock (_sync)
        {
            if (_pkBattle.TimerRunning && _pkBattle.TimerSeconds > 0)
            {
                _pkBattle.TimerSeconds--;
                if (_pkBattle.TimerSeconds == 0) _pkBattle.TimerRunning = false;
                changed = true;
            }
            if (_arena.TimerRunning && _arena.TimerSeconds > 0)
            {
                _arena.TimerSeconds--;
                if (_arena.TimerSeconds == 0) _arena.TimerRunning = false;
                changed = true;
            }
            if (_settings.MultiPkTimerRunning && _settings.MultiPkTimerSeconds > 0)
            {
                _settings.MultiPkTimerSeconds--;
                if (_settings.MultiPkTimerSeconds == 0) _settings.MultiPkTimerRunning = false;
                changed = true;
            }

            // Watchdog: ONLY monitor rooms confirmed genuinely LIVE (NEVER trigger on offline/ended/18+ login rooms!)
            bool hasLiveStream = _confirmedLive && _room.HealthStatus is not ("offline" or "login-required") && !string.IsNullOrWhiteSpace(_room.Url);
            if (hasLiveStream && _room.LastPacketAt.HasValue)
            {
                int silentSec = Math.Max(0, (int)(now - _room.LastPacketAt.Value).TotalSeconds);
                if (silentSec != _room.SecondsSinceLastPacket)
                {
                    _room.SecondsSinceLastPacket = silentSec;
                    if (silentSec >= 20 || silentSec % 10 == 0) changed = true;
                }

                int reconnectThreshold = Math.Max(45, _settings.WatchdogTimeoutSeconds);
                int warnThreshold = Math.Max(25, reconnectThreshold - 15);

                if (silentSec >= reconnectThreshold)
                {
                    bool cooldownPassed = (now - _lastAutoReloadAt).TotalSeconds >= 120 &&
                                          (now - _lastNavigationAt).TotalSeconds >= 60 &&
                                          _room.AutoReconnectCount < 3;
                    if (_settings.AutoReconnectEnabled && cooldownPassed)
                    {
                        _room.HealthStatus = "reconnecting";
                        _room.AutoReconnectCount++;
                        _lastAutoReloadAt = now;
                        shouldTriggerAutoReload = true;
                        changed = true;
                    }
                    else if (_room.HealthStatus != "warning" && _room.HealthStatus != "reconnecting")
                    {
                        _room.HealthStatus = "warning";
                        changed = true;
                    }
                }
                else if (silentSec >= warnThreshold)
                {
                    if (_room.HealthStatus != "warning")
                    {
                        _room.HealthStatus = "warning";
                        changed = true;
                    }
                }
                else if (_room.HealthStatus != "healthy")
                {
                    _room.HealthStatus = "healthy";
                    changed = true;
                }
            }
        }

        if (shouldTriggerAutoReload)
        {
            RequestRoomCommand("""{"action":"auto-reload"}""");
        }

        if (changed) BroadcastState();
    }

    private void BroadcastState()
    {
        StateChanged?.Invoke(GetSnapshot());
    }

    private static string NormalizeText(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return "";
        var normalized = input.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        foreach (char c in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(c);
        }
        return sb.ToString()
            .Replace('đ', 'd').Replace('Đ', 'D')
            .Trim().ToLowerInvariant();
    }

    private static string CsvEsc(string s)
    {
        if (s.Contains(',') || s.Contains('"') || s.Contains('\n'))
            return $"\"{s.Replace("\"", "\"\"")}\"";
        return s;
    }

    public void Dispose()
    {
        _timer.Dispose();
    }
}
