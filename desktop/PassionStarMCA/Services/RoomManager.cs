using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Text.Json;
using PassionStarMCA.Models;

namespace PassionStarMCA.Services;

public sealed class RoomSummaryDto
{
    public string RoomId { get; init; } = "";
    public string Label { get; init; } = "";
    public string Channel { get; init; } = "";
    public string AnchorNickname { get; init; } = "";
    public string Url { get; init; } = "";
    public bool IsConnected { get; init; }
    public string CaptureMode { get; init; } = "";
    public string HealthStatus { get; init; } = "idle";
    public string ProxyUrl { get; init; } = "";
    public int SecondsSinceLastPacket { get; init; }
    public int ViewerCount { get; init; }
    public long ActualRoomDiamonds { get; init; }
    public long TotalGiftsCaptured { get; init; }
    public long TotalDiamondsCaptured { get; init; }
    public long WsFramesDecoded { get; init; }
    public bool IsMuted { get; init; }
    public bool UltraLightMode { get; init; }
    public string LastGiftSummary { get; init; } = "";
}

public sealed class MultiRoomOverviewDto
{
    public string ActiveRoomId { get; init; } = "room-1";
    public int ConnectedCount { get; init; }
    public long GrandActualRoomDiamonds { get; init; }
    public long GrandTotalGifts { get; init; }
    public long GrandTotalDiamonds { get; init; }
    public List<RoomSummaryDto> Rooms { get; init; } = [];
}

public sealed class RoomRegistryItem
{
    public string RoomId { get; set; } = "";
    public string Label { get; set; } = "";
}

/// <summary>
/// Manages multiple independent TikTok LIVE rooms (default 6 rooms, expandable) inside one PassionStarMCA.exe.
/// Each room has its own McaEngine, persistent config/logs, and isolated OBS overlay stream (?room=roomId).
/// </summary>
public sealed class RoomManager : IDisposable
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private readonly object _sync = new();
    private readonly string _dataDir;
    private readonly string _registryPath;
    private readonly int _serverPort;
    private readonly List<RoomRegistryItem> _registry = [];
    private readonly ConcurrentDictionary<string, McaEngine> _engines = new();

    public string ActiveRoomId { get; private set; } = "room-1";

    public event Action<string, McaStateSnapshot>? RoomStateChanged;
    public event Action<string, CapturedGiftEvent>? RoomGiftCaptured;
    public event Action<string, string>? RoomCommandRequested; // (roomId, commandJson)
    public event Action<MultiRoomOverviewDto>? OverviewChanged;

    public RoomManager(string dataDir, int serverPort)
    {
        _dataDir = dataDir;
        _serverPort = serverPort;
        _registryPath = Path.Combine(_dataDir, "rooms_registry.json");
        Directory.CreateDirectory(_dataDir);

        LoadOrInitRegistry();
        foreach (var item in _registry)
        {
            CreateEngineInternal(item.RoomId);
        }

        if (_registry.Count > 0)
            ActiveRoomId = _registry[0].RoomId;
    }

    private void LoadOrInitRegistry()
    {
        try
        {
            if (File.Exists(_registryPath))
            {
                var loaded = JsonSerializer.Deserialize<List<RoomRegistryItem>>(File.ReadAllText(_registryPath), JsonOpts);
                if (loaded is { Count: > 0 })
                {
                    _registry.AddRange(loaded);
                    return;
                }
            }
        }
        catch { /* fallback */ }

        // Default 6 ready-to-use room slots
        for (int i = 1; i <= 6; i++)
        {
            _registry.Add(new RoomRegistryItem
            {
                RoomId = $"room-{i}",
                Label = $"Phòng {i}"
            });
        }
        SaveRegistryInternal();
    }

    private void SaveRegistryInternal()
    {
        try
        {
            File.WriteAllText(_registryPath, JsonSerializer.Serialize(_registry, JsonOpts));
        }
        catch { /* ignore */ }
    }

    private McaEngine CreateEngineInternal(string roomId)
    {
        // Keep room-1 backward compatible with existing data/config.json if rooms/room-1 doesn't exist yet
        string roomDir = Path.Combine(_dataDir, "rooms", roomId);
        Directory.CreateDirectory(roomDir);

        if (roomId == "room-1")
        {
            string legacyCfg = Path.Combine(_dataDir, "config.json");
            string newCfg = Path.Combine(roomDir, "config.json");
            if (File.Exists(legacyCfg) && !File.Exists(newCfg))
            {
                try { File.Copy(legacyCfg, newCfg); } catch { /* ignore */ }
            }
        }

        var engine = new McaEngine(roomDir, _serverPort);
        engine.StateChanged += snap =>
        {
            RoomStateChanged?.Invoke(roomId, snap);
            OverviewChanged?.Invoke(GetOverview());
        };
        engine.GiftCaptured += ev =>
        {
            RoomGiftCaptured?.Invoke(roomId, ev);
        };
        engine.RoomActionRequested += cmd =>
        {
            RoomCommandRequested?.Invoke(roomId, cmd);
        };

        _engines[roomId] = engine;
        return engine;
    }

    public McaEngine GetEngine(string? roomId)
    {
        string id = string.IsNullOrWhiteSpace(roomId) ? ActiveRoomId : roomId.Trim();
        if (_engines.TryGetValue(id, out var eng))
            return eng;

        // Fallback to first room
        return _engines.Values.First();
    }

    public IReadOnlyList<RoomRegistryItem> GetRoomList()
    {
        lock (_sync) return [.. _registry];
    }

    public void SetActiveRoom(string roomId)
    {
        if (!_engines.ContainsKey(roomId)) return;
        ActiveRoomId = roomId;
        OverviewChanged?.Invoke(GetOverview());
    }

    public RoomRegistryItem AddRoom(string? label)
    {
        RoomRegistryItem item;
        lock (_sync)
        {
            int nextNum = _registry.Count + 1;
            string id = $"room-{Guid.NewGuid().ToString("N")[..6]}";
            item = new RoomRegistryItem
            {
                RoomId = id,
                Label = string.IsNullOrWhiteSpace(label) ? $"Phòng {nextNum}" : label.Trim()
            };
            _registry.Add(item);
            SaveRegistryInternal();
            CreateEngineInternal(id);
        }
        OverviewChanged?.Invoke(GetOverview());
        return item;
    }

    public void RenameRoom(string roomId, string newLabel)
    {
        if (string.IsNullOrWhiteSpace(newLabel)) return;
        lock (_sync)
        {
            var item = _registry.FirstOrDefault(r => r.RoomId == roomId);
            if (item is null) return;
            item.Label = newLabel.Trim();
            SaveRegistryInternal();
        }
        OverviewChanged?.Invoke(GetOverview());
    }

    public bool RemoveRoom(string roomId)
    {
        McaEngine? removed = null;
        lock (_sync)
        {
            if (_registry.Count <= 1) return false;
            var item = _registry.FirstOrDefault(r => r.RoomId == roomId);
            if (item is null) return false;
            _registry.Remove(item);
            _engines.TryRemove(roomId, out removed);
            if (ActiveRoomId == roomId)
                ActiveRoomId = _registry[0].RoomId;
            SaveRegistryInternal();
        }
        removed?.Dispose();
        OverviewChanged?.Invoke(GetOverview());
        return true;
    }

    public MultiRoomOverviewDto GetOverview()
    {
        List<RoomRegistryItem> list;
        lock (_sync) list = [.. _registry];

        var rooms = new List<RoomSummaryDto>(list.Count);
        int connected = 0;
        long grandActualDiamonds = 0;
        long totalGifts = 0;
        long totalDiamonds = 0;

        foreach (var item in list)
        {
            if (!_engines.TryGetValue(item.RoomId, out var eng)) continue;
            var snap = eng.GetSnapshot();
            var r = snap.Room;
            if (r.IsConnected) connected++;
            long effectiveActual = Math.Max(r.ActualRoomDiamonds, r.TotalDiamondsCaptured);
            grandActualDiamonds += effectiveActual;
            totalGifts += r.TotalGiftsCaptured;
            totalDiamonds += r.TotalDiamondsCaptured;

            var lastGift = snap.RecentGifts.FirstOrDefault();
            string lastSummary = lastGift is not null
                ? $"{lastGift.Nickname} → {lastGift.GiftName} x{lastGift.CountDelta} ({lastGift.TotalDiamonds:N0} xu)"
                : "";

            rooms.Add(new RoomSummaryDto
            {
                RoomId = item.RoomId,
                Label = item.Label,
                Channel = r.Channel,
                AnchorNickname = r.AnchorNickname,
                Url = r.Url,
                IsConnected = r.IsConnected,
                CaptureMode = r.CaptureMode,
                HealthStatus = r.HealthStatus,
                ProxyUrl = snap.Settings.ProxyUrl,
                SecondsSinceLastPacket = r.SecondsSinceLastPacket,
                ViewerCount = r.ViewerCount,
                ActualRoomDiamonds = effectiveActual,
                TotalGiftsCaptured = r.TotalGiftsCaptured,
                TotalDiamondsCaptured = r.TotalDiamondsCaptured,
                WsFramesDecoded = r.WsFramesDecoded,
                IsMuted = r.IsMuted,
                UltraLightMode = r.UltraLightMode,
                LastGiftSummary = lastSummary
            });
        }

        return new MultiRoomOverviewDto
        {
            ActiveRoomId = ActiveRoomId,
            ConnectedCount = connected,
            GrandActualRoomDiamonds = grandActualDiamonds,
            GrandTotalGifts = totalGifts,
            GrandTotalDiamonds = totalDiamonds,
            Rooms = rooms
        };
    }

    public string ExportAllRoomsCsv()
    {
        var sb = new StringBuilder();
        sb.AppendLine("Phong,Kenh,ThoiGian,Nguon,UserId,TikTokID,TenFan,TenQua,GiftId,GiaTriXu,SoLuong,TongXu,IdolDuocTinh,Phe,DiemCong,DaHoanTac");
        foreach (var item in GetRoomList())
        {
            if (!_engines.TryGetValue(item.RoomId, out var eng)) continue;
            var snap = eng.GetSnapshot();
            var roomCsv = eng.ExportCsv();
            var lines = roomCsv.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 1; i < lines.Length; i++)
            {
                sb.AppendLine($"\"{item.Label.Replace("\"", "\"\"")}\",\"{snap.Room.Channel.Replace("\"", "\"\"")}\",{lines[i].TrimEnd('\r')}");
            }
        }
        return sb.ToString();
    }

    public void Dispose()
    {
        foreach (var eng in _engines.Values)
            eng.Dispose();
        _engines.Clear();
    }
}
