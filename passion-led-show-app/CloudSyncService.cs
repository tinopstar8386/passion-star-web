using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PassionLedShow;

/// <summary>
/// Cầu nối đồng bộ 2 chiều giữa App cục bộ (LAN 0ms) và Google Firestore (điều khiển từ xa qua 4G/Internet).
/// Miễn nhiễm hoàn toàn với lỗi lệch đồng hồ Windows nhờ so sánh updateTime chuẩn máy chủ Google + updateId.
/// </summary>
public sealed class CloudSyncService : IDisposable
{
    public const string FirestoreDocUrl =
        "https://firestore.googleapis.com/v1/projects/passionstar-2014d/databases/(default)/documents/system_config/led_show_live";

    private readonly ConfigStore _store;
    private readonly WebSocketHub _hub;
    private readonly AppSettings _settings;
    private readonly HttpClient _http;
    private readonly CancellationTokenSource _cts = new();

    private readonly object _pushLock = new();
    private JsonObject? _pendingPush;
    private CancellationTokenSource? _pushDebounceCts;
    private int _backoffMs = 0;
    private DateTime _lastLanActivityUtc = DateTime.MinValue;

    public event Action<bool, string>? StatusChanged;

    public CloudSyncService(ConfigStore store, WebSocketHub hub, AppSettings settings)
    {
        _store = store;
        _hub = hub;
        _settings = settings;
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
    }

    public void Start()
    {
        _ = Task.Run(PollLoopAsync);
    }

    public void QueuePushToCloud(JsonObject cfg)
    {
        _lastLanActivityUtc = DateTime.UtcNow;
        if (!_settings.AutoSyncCloud) return;

        CancellationTokenSource nextCts;
        lock (_pushLock)
        {
            _pendingPush = (cfg.DeepClone() as JsonObject) ?? new JsonObject();
            _pushDebounceCts?.Cancel();
            _pushDebounceCts?.Dispose();
            _pushDebounceCts = new CancellationTokenSource();
            nextCts = _pushDebounceCts;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(1500, nextCts.Token);
                await PushPendingWithRetryAsync(nextCts.Token);
            }
            catch (OperationCanceledException) { }
        });
    }

    public async Task<bool> PullNowAsync(CancellationToken ct = default)
    {
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _cts.Token);
            using var resp = await _http.GetAsync(FirestoreDocUrl, linked.Token);
            if (resp.StatusCode == HttpStatusCode.TooManyRequests)
            {
                _backoffMs = Math.Min(300000, Math.Max(120000, _backoffMs == 0 ? 120000 : (int)(_backoffMs * 1.5)));
                SetStatus(true, "LAN 0ms (Cloud tạm nghẽn 429)");
                return false;
            }

            if (!resp.IsSuccessStatusCode)
            {
                SetStatus(false, $"LAN 0ms (Cloud HTTP {(int)resp.StatusCode})");
                return false;
            }

            _backoffMs = 0;
            var raw = await resp.Content.ReadAsStringAsync(linked.Token);
            var doc = JsonNode.Parse(raw) as JsonObject;
            var serverTime = doc?["updateTime"]?.GetValue<string>() ?? "";
            var parsed = ParseFirestoreDoc(doc);

            if (parsed is not null)
            {
                var (saved, _, changed) = _store.UpdateConfig(parsed, "cloud", serverTime);
                if (changed)
                {
                    await _hub.BroadcastConfigAsync(saved);
                }
            }

            SetStatus(true, "LAN 0ms + Cloud OK", serverTime);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch
        {
            SetStatus(false, "LAN 0ms (Cloud Offline)");
            return false;
        }
    }

    private async Task PollLoopAsync()
    {
        // Kéo ngay cấu hình mới nhất từ Cloud lúc mở App
        if (_settings.AutoSyncCloud)
        {
            await PullNowAsync(_cts.Token);
        }

        while (!_cts.IsCancellationRequested)
        {
            try
            {
                // Tiết kiệm 87%-95% lượt READ Firestore: 60s mặc định, và giãn lên 180s khi đang điều khiển trực tiếp qua LAN!
                var lanRecentlyActive = _hub.ConnectedCount > 1 || (DateTime.UtcNow - _lastLanActivityUtc).TotalMinutes < 5;
                var baseDelayMs = lanRecentlyActive ? 180000 : 60000;
                var delayMs = _backoffMs > 0 ? _backoffMs : baseDelayMs;
                await Task.Delay(delayMs, _cts.Token);

                if (!_settings.AutoSyncCloud) continue;
                await PullNowAsync(_cts.Token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch { }
        }
    }

    private async Task PushPendingWithRetryAsync(CancellationToken ct)
    {
        JsonObject? payload;
        lock (_pushLock)
        {
            payload = _pendingPush?.DeepClone() as JsonObject;
        }
        if (payload is null) return;

        var bodyObj = new JsonObject
        {
            ["fields"] = BuildFirestoreFields(payload)
        };
        var jsonBody = bodyObj.ToJsonString();

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            if (ct.IsCancellationRequested || _cts.IsCancellationRequested) return;
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Patch, FirestoreDocUrl)
                {
                    Content = new StringContent(jsonBody, Encoding.UTF8, "application/json")
                };
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _cts.Token);
                using var resp = await _http.SendAsync(req, linked.Token);

                if (resp.IsSuccessStatusCode)
                {
                    _backoffMs = 0;
                    var raw = await resp.Content.ReadAsStringAsync(linked.Token);
                    var doc = JsonNode.Parse(raw) as JsonObject;
                    var serverTime = doc?["updateTime"]?.GetValue<string>();
                    SetStatus(true, "LAN 0ms + Cloud OK", serverTime);
                    return;
                }

                if (resp.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    _backoffMs = 30000;
                    SetStatus(true, "LAN 0ms (Đợi đẩy Cloud 429...)");
                    await Task.Delay(attempt * 4500, linked.Token);
                }
                else
                {
                    SetStatus(false, $"LAN 0ms (Lỗi đẩy Cloud {(int)resp.StatusCode})");
                    await Task.Delay(3000, linked.Token);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch
            {
                SetStatus(false, "LAN 0ms (Cloud Offline)");
                try { await Task.Delay(3500, ct); } catch { return; }
            }
        }
    }

    private void SetStatus(bool ok, string text, string? serverUpdateTime = null)
    {
        _store.SetCloudState(ok, text, serverUpdateTime);
        StatusChanged?.Invoke(ok, text);
    }

    private static JsonObject? ParseFirestoreDoc(JsonObject? doc)
    {
        if (doc?["fields"] is not JsonObject fields) return null;
        var result = new JsonObject();
        foreach (var kv in fields)
        {
            if (kv.Value is JsonObject valObj)
            {
                var converted = FromFsVal(valObj);
                if (converted is not null) result[kv.Key] = converted;
            }
        }
        return result;
    }

    private static JsonNode? FromFsVal(JsonObject v)
    {
        if (v.TryGetPropertyValue("stringValue", out var s) && s is not null)
            return JsonValue.Create(s.GetValue<string>());
        if (v.TryGetPropertyValue("booleanValue", out var b) && b is not null)
            return JsonValue.Create(b.GetValue<bool>());
        if (v.TryGetPropertyValue("integerValue", out var i) && i is not null)
        {
            if (long.TryParse(i.GetValue<string>(), out var iv)) return JsonValue.Create(iv);
        }
        if (v.TryGetPropertyValue("doubleValue", out var d) && d is not null)
            return JsonValue.Create(d.GetValue<double>());
        if (v.TryGetPropertyValue("arrayValue", out var arrNode) && arrNode is JsonObject arrObj)
        {
            var outArr = new JsonArray();
            if (arrObj["values"] is JsonArray vals)
            {
                foreach (var item in vals)
                {
                    if (item is JsonObject itemObj)
                    {
                        var cv = FromFsVal(itemObj);
                        if (cv is not null) outArr.Add(cv);
                    }
                }
            }
            return outArr;
        }
        return null;
    }

    private static JsonObject BuildFirestoreFields(JsonObject payload)
    {
        var fields = new JsonObject();
        foreach (var kv in payload)
        {
            if (kv.Key.StartsWith("_")) continue;
            fields[kv.Key] = ToFsVal(kv.Value);
        }
        return fields;
    }

    private static JsonObject ToFsVal(JsonNode? node)
    {
        if (node is null) return new JsonObject { ["stringValue"] = "" };

        if (node is JsonArray arr)
        {
            var vals = new JsonArray();
            foreach (var item in arr) vals.Add(ToFsVal(item));
            return new JsonObject { ["arrayValue"] = new JsonObject { ["values"] = vals } };
        }

        if (node is JsonValue val)
        {
            if (val.TryGetValue<bool>(out var b))
                return new JsonObject { ["booleanValue"] = b };
            if (val.TryGetValue<long>(out var l))
                return new JsonObject { ["integerValue"] = l.ToString() };
            if (val.TryGetValue<double>(out var d))
                return new JsonObject { ["integerValue"] = Math.Round(d).ToString("F0") };
            if (val.TryGetValue<string>(out var s))
                return new JsonObject { ["stringValue"] = s };
        }

        return new JsonObject { ["stringValue"] = node.ToJsonString() };
    }

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
        _pushDebounceCts?.Cancel();
        _pushDebounceCts?.Dispose();
        _http.Dispose();
    }
}
