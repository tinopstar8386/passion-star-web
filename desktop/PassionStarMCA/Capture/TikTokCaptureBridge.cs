using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using PassionStarMCA.Services;

namespace PassionStarMCA.Capture;

/// <summary>
/// Attaches 3-layer real-time TikTok LIVE gift capture directly to an embedded WebView2:
/// Layer 1: CDP Network.webSocketFrameReceived -> binary PushFrame protobuf decode (exact giftId, diamonds, groupId, user)
/// Layer 2: CDP Network.responseReceived -> /webcast/gift/list/ catalog + /webcast/im/fetch/ protobuf poll
/// Layer 3: Injected DOM MutationObserver fallback via WebMessageReceived
/// </summary>
public sealed class TikTokCaptureBridge
{
    private readonly CoreWebView2 _webView;
    private readonly McaEngine _engine;
    private readonly GiftClipDownloader? _clipDownloader;
    private readonly ConcurrentDictionary<string, string> _wsUrls = new();
    private readonly ConcurrentDictionary<string, string> _trackedHttpRequests = new();
    private bool _attached;
    public volatile bool UltraLightMode = false;

    private const string DomFallbackScript = """
        (() => {
          if (window.__MCA_DOM_WATCHER__) return;
          window.__MCA_DOM_WATCHER__ = true;

          const dedupe = new Map();
          function reportGift(nickname, giftName, repeatCount, avatarUrl) {
            nickname = String(nickname || '').replace(/\s+/g, ' ').trim();
            giftName = String(giftName || '').replace(/\s+/g, ' ').trim();
            repeatCount = Math.max(1, parseInt(repeatCount, 10) || 1);
            if (!nickname || !giftName || nickname.length > 64 || giftName.length > 64) return;

            const bucket = Math.floor(Date.now() / 1200);
            const key = nickname.toLowerCase() + '|' + giftName.toLowerCase() + '|' + repeatCount + '|' + bucket;
            if (dedupe.has(key)) return;
            dedupe.set(key, Date.now());
            if (dedupe.size > 300) {
              const cutoff = Date.now() - 10000;
              for (const [k, t] of dedupe.entries()) if (t < cutoff) dedupe.delete(k);
            }

            if (window.chrome && window.chrome.webview) {
              window.chrome.webview.postMessage({
                type: 'dom-gift',
                nickname,
                giftName,
                repeatCount,
                avatarUrl: avatarUrl || ''
              });
            }
          }

          function tryParseEl(el) {
            if (!el || !el.innerText) return false;
            const clean = el.innerText.replace(/\r/g, '').trim();
            if (!clean || clean.length > 240) return false;
            const img = el.querySelector && el.querySelector('img');
            const avatar = img && img.src ? img.src : '';

            const flat = clean.replace(/\n+/g, ' ');
            let m = flat.match(/^(.+?)\s+(?:đã gửi|đã tặng|gửi tặng|sent|送出|送了)\s+(.+?)(?:\s*[x×]\s*(\d+))?$/i);
            if (m) {
              reportGift(m[1], m[2], m[3] || 1, avatar);
              return true;
            }

            const lines = clean.split('\n').map(s => s.trim()).filter(Boolean);
            if (lines.length >= 2 && lines.length <= 4) {
              const gm = lines[1].match(/^(?:đã gửi|đã tặng|gửi tặng|sent|送出|送了)\s+(.+?)(?:\s*[x×]\s*(\d+))?$/i);
              if (gm) {
                const cm = (lines[2] || '').match(/^[x×]?\s*(\d+)$/i);
                reportGift(lines[0], gm[1], gm[2] || (cm ? cm[1] : 1), avatar);
                return true;
              }
            }
            return false;
          }

          function scanNode(node) {
            if (!node || node.nodeType !== 1) return;
            const e2e = (node.getAttribute && node.getAttribute('data-e2e')) || '';
            const cls = typeof node.className === 'string' ? node.className : '';
            if (/gift|combo|tray/i.test(e2e) || /gift|combo|tray/i.test(cls)) {
              if (tryParseEl(node)) return;
            }
            if (node.querySelectorAll) {
              const els = node.querySelectorAll('[data-e2e*="gift"], [class*="GiftMessage"], [class*="GiftTray"], [class*="gift-message"], [class*="gift-tray"]');
              for (const el of els) tryParseEl(el);
            }
          }

          const mo = new MutationObserver((mutations) => {
            for (const mut of mutations) {
              if (mut.type === 'characterData' && mut.target && mut.target.parentElement) {
                const host = mut.target.parentElement.closest('[data-e2e*="gift"], [class*="Gift"], [class*="gift"]');
                if (host) tryParseEl(host);
              }
              for (const n of mut.addedNodes) {
                if (n.nodeType === 1) scanNode(n);
              }
            }
          });

          function boot() {
            if (!document.body) { setTimeout(boot, 500); return; }
            mo.observe(document.body, { childList: true, subtree: true, characterData: true });
          }
          boot();

          // Safe Ultra-Light Mode: gently pauses & hides <video> in DOM without blocking network requests
          // (avoids XGPlayer 204 retry storms that trigger TikTok IP/CDN throttling!)
          window.__MCA_SET_ULTRALIGHT__ = (enabled) => {
            window.__MCA_ULTRALIGHT_ON__ = !!enabled;
            applyUltraLight();
          };
          function applyUltraLight() {
            const on = !!window.__MCA_ULTRALIGHT_ON__;
            document.querySelectorAll('video').forEach(v => {
              const src = String(v.currentSrc || v.src || '').toLowerCase();
              // Never interrupt gift effect animation videos (let them finish loading so GiftClipDownloader catches them!)
              const isGiftEffectVideo = (src.includes('webcast') || src.includes('gift') || src.includes('effect')) &&
                                        (src.includes('.mp4') || src.includes('.webm')) &&
                                        !src.startsWith('blob:');
              if (isGiftEffectVideo) {
                v.muted = true;
                return;
              }
              if (on) {
                v.muted = true;
                if (!v.paused) { try { v.pause(); } catch {} }
                v.style.visibility = 'hidden';
              } else {
                v.style.visibility = '';
                if (v.paused) { try { v.play().catch(() => {}); } catch {} }
              }
            });
          }
          setInterval(() => {
            if (window.__MCA_ULTRALIGHT_ON__) applyUltraLight();
          }, 3000);

          // Offline / Ended / 18+ Login-Required LIVE room detector (prevents false "lost signal" alarms!)
          let lastReportedState = '';
          function checkRoomLiveStatus() {
            try {
              const bodyText = (document.body && document.body.innerText) ? document.body.innerText.slice(0, 2500) : '';
              const ageGatePatterns = [
                /Log in to confirm your age/i,
                /may not be comfortable for some audiences/i,
                /Đăng nhập để xác nhận tuổi/i,
                /xác nhận độ tuổi/i,
                /không phù hợp với một số khán giả/i,
                /登录以确认您的年龄/
              ];
              if (ageGatePatterns.some(rx => rx.test(bodyText))) {
                if (lastReportedState !== 'login-required' && window.chrome && window.chrome.webview) {
                  lastReportedState = 'login-required';
                  window.chrome.webview.postMessage({ type: 'room-login-required' });
                }
                return;
              }

              const offlinePatterns = [
                /LIVE has ended/i,
                /LIVE ended/i,
                /is not hosting a LIVE/i,
                /isn't hosting a LIVE/i,
                /currently not live/i,
                /no LIVE right now/i,
                /Phiên LIVE đã kết thúc/i,
                /LIVE đã kết thúc/i,
                /hiện không phát LIVE/i,
                /không phát trực tiếp/i,
                /chưa phát LIVE/i,
                /Tài khoản này hiện không phát LIVE/i,
                /直播已结束/
              ];
              const matchedOffline = offlinePatterns.some(rx => rx.test(bodyText));
              const hasEndedBanner = !!document.querySelector('[data-e2e*="live-end"], [class*="LiveEnd"], [class*="EndScreen"]');

              if (matchedOffline || hasEndedBanner) {
                if (lastReportedState !== 'offline' && window.chrome && window.chrome.webview) {
                  lastReportedState = 'offline';
                  window.chrome.webview.postMessage({
                    type: 'room-offline',
                    reason: /kết thúc|ended|结束/i.test(bodyText) ? 'Phiên LIVE đã kết thúc' : 'Phòng chưa phát LIVE'
                  });
                }
              }
            } catch {}
          }
          setTimeout(checkRoomLiveStatus, 2500);
          setInterval(checkRoomLiveStatus, 4500);
        })();
        """;

    public TikTokCaptureBridge(CoreWebView2 webView, McaEngine engine, GiftClipDownloader? clipDownloader = null)
    {
        _webView = webView;
        _engine = engine;
        _clipDownloader = clipDownloader;
    }

    public async Task AttachAsync()
    {
        if (_attached) return;
        _attached = true;

        // Enable Chrome DevTools Protocol Network domain inside WebView2
        await _webView.CallDevToolsProtocolMethodAsync("Network.enable", """{"maxTotalBufferSize":20000000,"maxResourceBufferSize":5000000}""");

        // Layer 1: WebSocket tracking & binary frame capture
        var wsCreated = _webView.GetDevToolsProtocolEventReceiver("Network.webSocketCreated");
        wsCreated.DevToolsProtocolEventReceived += OnWebSocketCreated;

        var wsFrameReceived = _webView.GetDevToolsProtocolEventReceiver("Network.webSocketFrameReceived");
        wsFrameReceived.DevToolsProtocolEventReceived += OnWebSocketFrameReceived;

        // Layer 2: HTTP /webcast/gift/list/ & /webcast/im/fetch/ capture
        var respReceived = _webView.GetDevToolsProtocolEventReceiver("Network.responseReceived");
        respReceived.DevToolsProtocolEventReceived += OnResponseReceived;

        var loadFinished = _webView.GetDevToolsProtocolEventReceiver("Network.loadingFinished");
        loadFinished.DevToolsProtocolEventReceived += OnLoadingFinished;

        // Layer 3: DOM fallback & Safe Ultra-Light helper via AddScriptToExecuteOnDocumentCreatedAsync
        await _webView.AddScriptToExecuteOnDocumentCreatedAsync(DomFallbackScript);
        _webView.WebMessageReceived += OnWebMessageReceived;
    }

    public async Task ApplySafeUltraLightAsync(bool enabled)
    {
        UltraLightMode = enabled;
        try
        {
            await _webView.ExecuteScriptAsync($"window.__MCA_SET_ULTRALIGHT__ && window.__MCA_SET_ULTRALIGHT__({(enabled ? "true" : "false")});");
        }
        catch { /* ignore if page not loaded yet */ }
    }

    private void OnWebSocketCreated(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.ParameterObjectAsJson);
            var root = doc.RootElement;
            string reqId = root.TryGetProperty("requestId", out var r) ? r.GetString() ?? "" : "";
            string url = root.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";
            if (!string.IsNullOrEmpty(reqId))
                _wsUrls[reqId] = url;
        }
        catch { /* ignore */ }
    }

    private void OnWebSocketFrameReceived(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.ParameterObjectAsJson);
            var root = doc.RootElement;

            string reqId = root.TryGetProperty("requestId", out var r) ? r.GetString() ?? "" : "";
            if (_wsUrls.TryGetValue(reqId, out var wsUrl) &&
                !wsUrl.Contains("webcast", StringComparison.OrdinalIgnoreCase) &&
                !wsUrl.Contains("tiktok", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (!root.TryGetProperty("response", out var resp)) return;
            int opcode = resp.TryGetProperty("opcode", out var op) && op.TryGetInt32(out int o) ? o : 0;
            if (opcode != 2) return; // Only binary WebSocket frames carry TikTok Protobuf

            string? b64 = resp.TryGetProperty("payloadData", out var pd) ? pd.GetString() : null;
            if (string.IsNullOrEmpty(b64)) return;

            byte[] frameBytes = Convert.FromBase64String(b64);
            var batch = TikTokWebcastDecoder.DecodePushFrame(frameBytes);
            if (batch.StreamEnded)
            {
                _engine.MarkRoomOffline("Phiên LIVE đã kết thúc");
                return;
            }
            if (batch.HasLiveActivity)
            {
                foreach (var g in batch.Gifts)
                    if (g.GiftType == 2 || g.DiamondCount >= 5)
                        _clipDownloader?.NotifyRecentGift(g.GiftName, g.GiftId, g.DiamondCount);
                _engine.IngestProtobufBatch(batch, "ws-protobuf");
            }
            else if (batch.MessagesDecoded > 0)
            {
                // Keep-alive / heartbeat only refreshes an already-live room (never marks an offline room as live)
                _engine.RecordHeartbeat("ws-protobuf");
            }
        }
        catch
        {
            // Ignore non-protobuf binary frames
        }
    }

    private void OnResponseReceived(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs e)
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
            _clipDownloader?.TryEnqueueFromNetworkResponse(url, mime, "live-cdn");

            if (url.Contains("/webcast/gift/list", StringComparison.OrdinalIgnoreCase))
            {
                _trackedHttpRequests[reqId] = "gift-list";
            }
            else if (url.Contains("/webcast/assets/effects", StringComparison.OrdinalIgnoreCase) ||
                     url.Contains("/assets/effects", StringComparison.OrdinalIgnoreCase) ||
                     url.Contains("/gift/effect", StringComparison.OrdinalIgnoreCase))
            {
                _trackedHttpRequests[reqId] = "effects-manifest";
            }
            else if (url.Contains("/webcast/im/fetch", StringComparison.OrdinalIgnoreCase))
            {
                _trackedHttpRequests[reqId] = "im-fetch";
            }
            else if (url.Contains("/api-live/user/room", StringComparison.OrdinalIgnoreCase) ||
                     url.Contains("/webcast/room/enter", StringComparison.OrdinalIgnoreCase))
            {
                _trackedHttpRequests[reqId] = "room-info";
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
            if (string.IsNullOrEmpty(reqId) || !_trackedHttpRequests.TryRemove(reqId, out var kind))
                return;

            string paramJson = JsonSerializer.Serialize(new { requestId = reqId });
            string bodyJson = await _webView.CallDevToolsProtocolMethodAsync("Network.getResponseBody", paramJson);
            using var bodyDoc = JsonDocument.Parse(bodyJson);
            var root = bodyDoc.RootElement;

            string body = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
            bool isBase64 = root.TryGetProperty("base64Encoded", out var b64) && b64.GetBoolean();
            if (string.IsNullOrEmpty(body)) return;

            if (kind == "gift-list")
            {
                string jsonText = isBase64
                    ? System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(body))
                    : body;
                _clipDownloader?.IngestGiftListJson(jsonText);
                var items = TikTokWebcastDecoder.ParseGiftCatalogJson(jsonText);
                if (items.Count > 0)
                    _engine.IngestGiftCatalog(items);
            }
            else if (kind == "effects-manifest")
            {
                string jsonText = isBase64
                    ? System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(body))
                    : body;
                _clipDownloader?.IngestEffectsManifestJson(jsonText);
            }
            else if (kind == "im-fetch")
            {
                byte[] rawBytes = isBase64
                    ? Convert.FromBase64String(body)
                    : System.Text.Encoding.Latin1.GetBytes(body);
                var batch = TikTokWebcastDecoder.DecodeWebcastResponse(rawBytes);
                if (batch.StreamEnded)
                    _engine.MarkRoomOffline("Phiên LIVE đã kết thúc");
                else if (batch.HasLiveActivity)
                {
                    foreach (var g in batch.Gifts)
                        if (g.GiftType == 2 || g.DiamondCount >= 5)
                            _clipDownloader?.NotifyRecentGift(g.GiftName, g.GiftId, g.DiamondCount);
                    _engine.IngestProtobufBatch(batch, "http-protobuf");
                }
            }
            else if (kind == "room-info")
            {
                string jsonText = isBase64
                    ? System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(body))
                    : body;
                CheckRoomInfoJson(jsonText);
            }
        }
        catch
        {
            // Ignore transient response body retrieval errors
        }
    }

    private void CheckRoomInfoJson(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
                return;

            // TikTok /api-live/user/room: data.liveRoom.status (2 = live, 4 = offline) or data.status
            if (data.TryGetProperty("liveRoom", out var lr) && lr.ValueKind == JsonValueKind.Object)
            {
                if (lr.TryGetProperty("status", out var st) && st.TryGetInt32(out int statusVal) && statusVal != 2)
                {
                    _engine.MarkRoomOffline("Phòng chưa phát LIVE");
                    return;
                }
            }
            if (data.TryGetProperty("user", out var u) && u.ValueKind == JsonValueKind.Object &&
                u.TryGetProperty("roomId", out var rid))
            {
                string ridStr = rid.ValueKind == JsonValueKind.String ? (rid.GetString() ?? "") : rid.GetRawText();
                if (string.IsNullOrWhiteSpace(ridStr) || ridStr == "0")
                {
                    _engine.MarkRoomOffline("Phòng chưa phát LIVE");
                    return;
                }
            }
            if (data.TryGetProperty("status", out var dst) && dst.TryGetInt32(out int dStatus) && dStatus == 4)
            {
                _engine.MarkRoomOffline("Phiên LIVE đã kết thúc");
            }
        }
        catch { /* ignore */ }
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            string type = root.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";

            if (type == "room-login-required")
            {
                _engine.MarkRoomLoginRequired();
                return;
            }

            if (type == "room-offline")
            {
                string reason = root.TryGetProperty("reason", out var rs) ? rs.GetString() ?? "Phòng chưa phát LIVE" : "Phòng chưa phát LIVE";
                _engine.MarkRoomOffline(reason);
                return;
            }

            if (type != "dom-gift") return;

            string nickname = root.TryGetProperty("nickname", out var n) ? n.GetString() ?? "" : "";
            string giftName = root.TryGetProperty("giftName", out var g) ? g.GetString() ?? "" : "";
            int repeatCount = root.TryGetProperty("repeatCount", out var rc) && rc.TryGetInt32(out int c) ? c : 1;
            string avatar = root.TryGetProperty("avatarUrl", out var a) ? a.GetString() ?? "" : "";

            if (!string.IsNullOrWhiteSpace(nickname) && !string.IsNullOrWhiteSpace(giftName))
            {
                _engine.IngestDomGift(nickname, giftName, repeatCount, avatar);
            }
        }
        catch { /* ignore */ }
    }
}
