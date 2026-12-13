using System.Text.Json.Serialization;

namespace PassionStarMCA.Models;

public sealed record GiftCatalogItem
{
    public long GiftId { get; init; }
    public string Name { get; init; } = "";
    public int DiamondCount { get; init; }
    public string IconUrl { get; init; } = "";
    public string Describe { get; init; } = "";
    public int GiftType { get; init; }
}

public sealed class IdolProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "Idol";
    public string AvatarUrl { get; set; } = "";
    public string Color { get; set; } = "#ff4d6d";
    public string TeamId { get; set; } = "red"; // "red" or "blue"
    public double Score { get; set; }
    public long TotalDiamonds { get; set; }
    public long GiftCount { get; set; }
    public List<long> AssignedGiftIds { get; set; } = [];
    public List<string> AssignedGiftNames { get; set; } = [];
    public bool IsActiveCenter { get; set; }
}

public sealed class StickerRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Label { get; set; } = "Nhảy Sticker";
    public string Icon { get; set; } = "💃";
    public long? GiftId { get; set; }
    public string GiftName { get; set; } = "";
    public int MinDiamonds { get; set; }
}

public sealed class StickerQueueItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string StickerLabel { get; set; } = "";
    public string Icon { get; set; } = "💃";
    public string FanName { get; set; } = "";
    public string FanAvatar { get; set; } = "";
    public string GiftName { get; set; } = "";
    public string GiftIconUrl { get; set; } = "";
    public int Count { get; set; } = 1;
    public int Diamonds { get; set; }
    public string IdolName { get; set; } = "";
    public string Status { get; set; } = "pending"; // pending | dancing | done
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class CapturedGiftEvent
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;
    public string Source { get; set; } = "ws-protobuf"; // ws-protobuf | http-protobuf | dom | sim
    public string UserId { get; set; } = "";
    public string UniqueId { get; set; } = "";
    public string Nickname { get; set; } = "";
    public string AvatarUrl { get; set; } = "";
    public long GiftId { get; set; }
    public string GiftName { get; set; } = "";
    public string GiftIconUrl { get; set; } = "";
    public int DiamondCount { get; set; }
    public int CountDelta { get; set; } = 1;
    public int TotalRepeatCount { get; set; } = 1;
    public long GroupId { get; set; }
    public long TotalDiamonds => (long)DiamondCount * CountDelta;
    public string? AssignedIdolId { get; set; }
    public string? AssignedIdolName { get; set; }
    public string? AssignedTeamId { get; set; }
    public double PointsAwarded { get; set; }
    public bool IsUndone { get; set; }
}

public sealed class ChatMessageEvent
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;
    public string Nickname { get; set; } = "";
    public string UniqueId { get; set; } = "";
    public string Comment { get; set; } = "";
}

public sealed class PkBattleState
{
    public string RoundTitle { get; set; } = "PK 2 PHE — THANH MÁU";
    public string RedName { get; set; } = "PHE ĐỎ";
    public string BlueName { get; set; } = "PHE XANH";
    public string RedColor { get; set; } = "#ff3b5c";
    public string BlueColor { get; set; } = "#2563eb";
    public double RedScore { get; set; }
    public double BlueScore { get; set; }
    public double Multiplier { get; set; } = 1.0;
    public int TimerSeconds { get; set; } = 300;
    public bool TimerRunning { get; set; }
}

public sealed class ArenaState
{
    public string RoundTitle { get; set; } = "ĐẤU LÔI ĐÀI";
    public string? DefenderIdolId { get; set; }
    public string? ChallengerIdolId { get; set; }
    public double DefenderScore { get; set; }
    public double ChallengerScore { get; set; }
    public int DefenderStreak { get; set; } = 1;
    public bool AutoTakeover { get; set; } = true;
    public int TimerSeconds { get; set; } = 180;
    public bool TimerRunning { get; set; }
    public string LastEventBanner { get; set; } = "";
}

public sealed class ScoringSettings
{
    public double PointsPerDiamond { get; set; } = 1.0;
    public bool FallbackToActiveCenterIdol { get; set; } = true;
    public bool CaptureUnassignedGifts { get; set; } = true;
    public string ActiveMode { get; set; } = "pk-multi"; // pk-multi | pk-battle | sticker-dance | arena
    public string MultiPkTitle { get; set; } = "BXH IDOL LIVE";
    public int MultiPkTimerSeconds { get; set; } = 300;
    public bool MultiPkTimerRunning { get; set; }
    // v1.1.1 Safe reliability settings (no network retry storms)
    public bool UltraLightMode { get; set; } = false;
    public bool AutoReconnectEnabled { get; set; } = false;
    public int WatchdogTimeoutSeconds { get; set; } = 60;
    public bool AlarmSoundEnabled { get; set; } = true;
    public string BackupWsUrl { get; set; } = "ws://localhost:21213/";
    public bool BackupWsAutoConnect { get; set; }
    // v2.1 Per-room network isolation (each room has its own WebView2 profile + optional proxy)
    public string ProxyUrl { get; set; } = "";
}

public sealed class RoomStatus
{
    public string Channel { get; set; } = "";
    public string AnchorNickname { get; set; } = "";
    public string Url { get; set; } = "";
    public bool IsConnected { get; set; }
    public string CaptureMode { get; set; } = "Chưa kết nối";
    public int ViewerCount { get; set; }
    public long TotalLikes { get; set; }
    public long ActualRoomDiamonds { get; set; }
    public long TotalGiftsCaptured { get; set; }
    public long TotalDiamondsCaptured { get; set; }
    public long WsFramesDecoded { get; set; }
    public long HttpFramesDecoded { get; set; }
    public long DomEventsCaptured { get; set; }
    public long BackupEventsCaptured { get; set; }
    public long BlockedMediaCount { get; set; }
    public bool UltraLightMode { get; set; } = false;
    public bool IsMuted { get; set; } = true;
    public DateTimeOffset? LastGiftAt { get; set; }
    public DateTimeOffset? LastPacketAt { get; set; }
    public int SecondsSinceLastPacket { get; set; }
    public string HealthStatus { get; set; } = "idle"; // idle | healthy | warning | reconnecting
    public int AutoReconnectCount { get; set; }
    public bool BackupConnected { get; set; }
    public string BackupStatus { get; set; } = "Tắt";
    public string ServerBaseUrl { get; set; } = "http://127.0.0.1:5888";
}

public sealed class TopFanSummary
{
    public string UserKey { get; set; } = "";
    public string Nickname { get; set; } = "";
    public string AvatarUrl { get; set; } = "";
    public long TotalDiamonds { get; set; }
    public long GiftCount { get; set; }
}

public sealed class PersistedConfig
{
    public string LastChannel { get; set; } = "";
    public ScoringSettings Settings { get; set; } = new();
    public List<IdolProfile> Idols { get; set; } = [];
    public List<StickerRule> StickerRules { get; set; } = [];
    public PkBattleState PkBattle { get; set; } = new();
    public ArenaState Arena { get; set; } = new();
}

public sealed class McaStateSnapshot
{
    public RoomStatus Room { get; init; } = new();
    public ScoringSettings Settings { get; init; } = new();
    public List<IdolProfile> Idols { get; init; } = [];
    public PkBattleState PkBattle { get; init; } = new();
    public ArenaState Arena { get; init; } = new();
    public List<StickerRule> StickerRules { get; init; } = [];
    public List<StickerQueueItem> StickerQueue { get; init; } = [];
    public List<CapturedGiftEvent> RecentGifts { get; init; } = [];
    public List<ChatMessageEvent> RecentChats { get; init; } = [];
    public List<TopFanSummary> TopFans { get; init; } = [];
    public int CatalogCount { get; init; }
}
