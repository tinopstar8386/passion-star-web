using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using PassionStarMCA.Services;

namespace PassionStarMCA.Capture;

public sealed class BackstageTraceEntry
{
    public string Timestamp { get; init; } = "";
    public string Kind { get; init; } = ""; // http-json | ws-text | ws-binary-decoded
    public string Url { get; init; } = "";
    public string Sample { get; init; } = "";
}

/// <summary>
/// Captures TikTok Webcast Protobuf gifts directly from TikTok LIVE Backstage (live-backstage.tiktok.com)
/// AND provides an optional safe API/WebSocket sniffer (never logs cookies/auth headers) so agency-specific
/// Backstage JSON endpoints can be inspected and mapped cleanly.
/// </summary>
public sealed class BackstageCaptureBridge
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private readonly CoreWebView2 _webView;
    private readonly RoomManager _rooms;
    private readonly string _tracePath;
    private readonly ConcurrentDictionary<string, string> _wsUrls = new();
    private readonly ConcurrentDictionary<string, string> _trackedHttp = new();
    private readonly List<BackstageTraceEntry> _traces = [];
    private readonly object _traceLock = new();
    private bool _attached;

    public volatile bool SniffEnabled;
    public event Action<int>? TraceCountChanged;

    public string TraceFilePath => _tracePath;

    public BackstageCaptureBridge(CoreWebView2 webView, RoomManager rooms, string dataDir)
    {
        _webView = webView;
        _rooms = rooms;
        _tracePath = Path.Combine(dataDir, "backstage_trace.json");
    }

    public async Task AttachAsync()
    {
        if (_attached) return;
        _attached = true;

        await _webView.CallDevToolsProtocolMethodAsync("Network.enable", """{"maxTotalBufferSize":20000000,"maxResourceBufferSize":5000000}""");

        _webView.GetDevToolsProtocolEventReceiver("Network.webSocketCreated").DevToolsProtocolEventReceived += OnWsCreated;
        _webView.GetDevToolsProtocolEventReceiver("Network.webSocketFrameReceived").DevToolsProtocolEventReceived += OnWsFrame;
        _webView.GetDevToolsProtocolEventReceiver("Network.responseReceived").DevToolsProtocolEventReceived += OnRespReceived;
        _webView.GetDevToolsProtocolEventReceiver("Network.loadingFinished").DevToolsProtocolEventReceived += OnLoadingFinished;
    }

    public void ClearTraces()
    {
        lock (_traceLock) _traces.Clear();
        SaveTraces();
        TraceCountChanged?.Invoke(0);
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
                if (batch.HasLiveActivity)
                {
                    _rooms.GetEngine(_rooms.ActiveRoomId).IngestProtobufBatch(batch, "ws-protobuf");
                    if (SniffEnabled)
                    {
                        AddTrace("ws-binary-decoded", wsUrl,
                            $"gifts={batch.Gifts.Count}, chats={batch.Chats.Count}, viewers={batch.ViewerCount}, likes={batch.LikeDelta}");
                    }
                }
            }
            else if (opcode == 1 && SniffEnabled)
            {
                AddTrace("ws-text", wsUrl, payloadData.Length > 4000 ? payloadData[..4000] : payloadData);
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

            if (url.Contains("/webcast/gift/list", StringComparison.OrdinalIgnoreCase))
            {
                _trackedHttp[reqId] = "gift-list|" + url;
                return;
            }
            if (url.Contains("/webcast/im/fetch", StringComparison.OrdinalIgnoreCase))
            {
                _trackedHttp[reqId] = "im-fetch|" + url;
                return;
            }

            if (SniffEnabled && mime.Contains("json", StringComparison.OrdinalIgnoreCase) &&
                (url.Contains("backstage", StringComparison.OrdinalIgnoreCase) ||
                 url.Contains("webcast", StringComparison.OrdinalIgnoreCase) ||
                 url.Contains("tiktok", StringComparison.OrdinalIgnoreCase)) &&
                !url.Contains("log", StringComparison.OrdinalIgnoreCase) &&
                !url.Contains("monitor", StringComparison.OrdinalIgnoreCase) &&
                !url.Contains("slardar", StringComparison.OrdinalIgnoreCase))
            {
                _trackedHttp[reqId] = "sniff-json|" + url;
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

            if (kind == "gift-list")
            {
                string jsonText = isBase64 ? Encoding.UTF8.GetString(Convert.FromBase64String(body)) : body;
                var items = TikTokWebcastDecoder.ParseGiftCatalogJson(jsonText);
                if (items.Count > 0)
                    _rooms.GetEngine(_rooms.ActiveRoomId).IngestGiftCatalog(items);
            }
            else if (kind == "im-fetch")
            {
                byte[] rawBytes = isBase64 ? Convert.FromBase64String(body) : Encoding.Latin1.GetBytes(body);
                var batch = TikTokWebcastDecoder.DecodeWebcastResponse(rawBytes);
                if (batch.HasLiveActivity)
                    _rooms.GetEngine(_rooms.ActiveRoomId).IngestProtobufBatch(batch, "http-protobuf");
            }
            else if (kind == "sniff-json" && SniffEnabled)
            {
                string jsonText = isBase64 ? Encoding.UTF8.GetString(Convert.FromBase64String(body)) : body;
                // Only record interesting endpoints (rooms/gifts/diamonds/anchor/live)
                if (jsonText.Contains("diamond", StringComparison.OrdinalIgnoreCase) ||
                    jsonText.Contains("gift", StringComparison.OrdinalIgnoreCase) ||
                    jsonText.Contains("room", StringComparison.OrdinalIgnoreCase) ||
                    jsonText.Contains("anchor", StringComparison.OrdinalIgnoreCase) ||
                    jsonText.Contains("live", StringComparison.OrdinalIgnoreCase))
                {
                    AddTrace("http-json", StripQuerySecrets(url), jsonText.Length > 6000 ? jsonText[..6000] : jsonText);
                }
            }
        }
        catch { /* ignore */ }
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
            if (_traces.Count > 80) _traces.RemoveAt(0);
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

    private static string StripQuerySecrets(string url)
    {
        int q = url.IndexOf('?');
        return q > 0 ? url[..q] : url;
    }
}
