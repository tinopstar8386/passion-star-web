using System.Text.Json;
using System.Text.Json.Nodes;

namespace PassionLedShow;

public sealed class ConfigStore
{
    private readonly string _configPath;
    private readonly object _sync = new();
    private JsonObject _current = new();
    private long _revision = 0;

    public string LastUpdateId { get; private set; } = "";
    public string LastCloudServerTime { get; private set; } = "";
    public string CloudStatusText { get; private set; } = "Đang kết nối Cloud...";
    public bool CloudOk { get; private set; } = false;
    public DateTime? LastCloudSyncUtc { get; private set; }

    private static readonly JsonSerializerOptions WriteOpts = new()
    {
        WriteIndented = true
    };

    public ConfigStore(string dataDir)
    {
        Directory.CreateDirectory(dataDir);
        _configPath = Path.Combine(dataDir, "led_show_config.json");
        LoadFromDisk();
    }

    private void LoadFromDisk()
    {
        lock (_sync)
        {
            try
            {
                if (!File.Exists(_configPath)) return;
                var raw = File.ReadAllText(_configPath);
                var parsed = JsonNode.Parse(raw) as JsonObject;
                if (parsed is not null)
                {
                    _current = parsed;
                    LastUpdateId = parsed["updateId"]?.GetValue<string>() ?? "";
                    LastCloudServerTime = parsed["_serverUpdateTime"]?.GetValue<string>() ?? "";
                }
            }
            catch { }
        }
    }

    public JsonObject GetSnapshot()
    {
        lock (_sync)
        {
            return (_current.DeepClone() as JsonObject) ?? new JsonObject();
        }
    }

    public bool HasConfig()
    {
        lock (_sync)
        {
            return _current.Count > 0;
        }
    }

    public (JsonObject Saved, long Revision, bool Changed) UpdateConfig(
        JsonObject incoming,
        string source,
        string? serverUpdateTime = null)
    {
        lock (_sync)
        {
            var incomingId = incoming["updateId"]?.GetValue<string>() ?? "";

            if (source == "cloud")
            {
                var srvChanged = !string.IsNullOrEmpty(serverUpdateTime) && serverUpdateTime != LastCloudServerTime;
                var idChanged = !string.IsNullOrEmpty(incomingId) && incomingId != LastUpdateId;

                if (!string.IsNullOrEmpty(incomingId) && incomingId == LastUpdateId)
                {
                    if (!string.IsNullOrEmpty(serverUpdateTime)) LastCloudServerTime = serverUpdateTime;
                    return ((_current.DeepClone() as JsonObject) ?? new JsonObject(), _revision, false);
                }

                if (!srvChanged && !idChanged && _current.Count > 0)
                {
                    return ((_current.DeepClone() as JsonObject) ?? new JsonObject(), _revision, false);
                }
            }

            var clone = (incoming.DeepClone() as JsonObject) ?? new JsonObject();
            if (string.IsNullOrWhiteSpace(incomingId))
            {
                incomingId = $"lan_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}_{Interlocked.Increment(ref _revision)}";
                clone["updateId"] = incomingId;
            }
            else
            {
                _revision++;
            }

            if (clone["updatedAt"] is null)
            {
                clone["updatedAt"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            }

            if (!string.IsNullOrEmpty(serverUpdateTime))
            {
                clone["_serverUpdateTime"] = serverUpdateTime;
                LastCloudServerTime = serverUpdateTime;
            }

            LastUpdateId = incomingId;
            _current = clone;

            SaveToDiskLocked();
            return ((_current.DeepClone() as JsonObject) ?? new JsonObject(), _revision, true);
        }
    }

    public void SetCloudState(bool ok, string status, string? serverUpdateTime = null)
    {
        lock (_sync)
        {
            CloudOk = ok;
            CloudStatusText = status;
            if (ok) LastCloudSyncUtc = DateTime.UtcNow;
            if (!string.IsNullOrEmpty(serverUpdateTime))
            {
                LastCloudServerTime = serverUpdateTime;
                if (_current.Count > 0)
                {
                    _current["_serverUpdateTime"] = serverUpdateTime;
                    SaveToDiskLocked();
                }
            }
        }
    }

    private void SaveToDiskLocked()
    {
        try
        {
            var tmp = _configPath + ".tmp";
            File.WriteAllText(tmp, _current.ToJsonString(WriteOpts));
            File.Move(tmp, _configPath, overwrite: true);
        }
        catch { }
    }
}
