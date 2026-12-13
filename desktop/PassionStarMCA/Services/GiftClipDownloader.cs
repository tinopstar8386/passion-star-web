using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PassionStarMCA.Services;

public sealed class GiftClipManifestEntry
{
    public string FileName { get; set; } = "";
    public string GiftName { get; set; } = "";
    public long GiftId { get; set; }
    public long EffectId { get; set; }
    public int DiamondCount { get; set; }
    public string Extension { get; set; } = "";
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = "";
    public string Md5 { get; set; } = "";
    public string CanonicalPath { get; set; } = "";
    public string Source { get; set; } = "";
    public DateTimeOffset DownloadedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class GiftClipManifestFile
{
    public List<GiftClipManifestEntry> Clips { get; set; } = [];
    public Dictionary<string, string> PathAliases { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> AssetIdAliases { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed record GiftClipStatsDto(
    bool Enabled,
    int TotalFiles,
    int DownloadedThisSession,
    int SkippedDuplicates,
    string ClipsDir,
    string LastDownloadedFile,
    List<GiftClipManifestEntry> RecentClips);

/// <summary>
/// Automatically downloads raw TikTok LIVE gift effect clips (.webm, .mp4, .zip, .svga, .pag)
/// WITHOUT converting them, with 4-layer persistent deduplication so no clip is ever downloaded twice:
/// 1) Canonical URL path (ignores rotating CDN host &amp; expiring query tokens)
/// 2) Effect/Asset ID &amp; declared MD5
/// 3) Existing file scan on disk (including manually placed clips)
/// 4) Post-download SHA-256 &amp; MD5 verification on temp .part file before committing
/// </summary>
public sealed class GiftClipDownloader : IDisposable
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private static readonly Regex InvalidFileCharsRegex = new(@"[^a-zA-Z0-9_\-\.\u00C0-\u024F\u1E00-\u1EFF]+", RegexOptions.Compiled);
    private static readonly string[] AllowedExtensions = [".webm", ".mp4", ".zip", ".svga", ".pag", ".webp"];

    private readonly string _clipsDir;
    private readonly string _manifestPath;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _downloadGate = new(3, 3);
    private readonly object _manifestLock = new();

    private readonly ConcurrentDictionary<string, byte> _seenCanonicalPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _seenAssetIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _seenSha256 = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _seenMd5 = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _inFlight = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<long, (long GiftId, string Name, int Diamonds)> _effectMeta = new();

    private GiftClipManifestFile _manifest = new();
    private int _downloadedThisSession;
    private int _skippedDuplicates;
    private string _lastDownloadedFile = "";
    private readonly object _recentGiftLock = new();
    private (string Name, long GiftId, int Diamonds, DateTimeOffset At) _lastBigGift = ("", 0, 0, DateTimeOffset.MinValue);
    private readonly ConcurrentQueue<string> _debugLog = new();

    public volatile bool Enabled = true;
    public string ClipsDir => _clipsDir;
    public event Action<GiftClipStatsDto>? StatsChanged;

    private void LogDebug(string msg)
    {
        _debugLog.Enqueue($"[{DateTimeOffset.Now:HH:mm:ss}] {msg}");
        while (_debugLog.Count > 120) _debugLog.TryDequeue(out _);
    }

    public List<string> GetDebugLog() => [.. _debugLog];

    public void NotifyRecentGift(string giftName, long giftId, int diamondCount)
    {
        if (string.IsNullOrWhiteSpace(giftName)) return;
        if (diamondCount < 5 && giftId <= 0) return;
        lock (_recentGiftLock)
        {
            // Prefer larger gifts if multiple arrive within 4 seconds
            var now = DateTimeOffset.UtcNow;
            if ((now - _lastBigGift.At).TotalSeconds < 4 && _lastBigGift.Diamonds > diamondCount)
                return;
            _lastBigGift = (giftName.Trim(), giftId, diamondCount, now);
        }
    }

    public GiftClipDownloader(string dataDir)
    {
        _clipsDir = Path.Combine(dataDir, "gift-clips");
        _manifestPath = Path.Combine(_clipsDir, "manifest.json");
        Directory.CreateDirectory(_clipsDir);

        _http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(45)
        };
        _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
        _http.DefaultRequestHeaders.TryAddWithoutValidation("Referer", "https://www.tiktok.com/");

        LoadManifestAndIndexExistingFiles();
    }

    private void LoadManifestAndIndexExistingFiles()
    {
        lock (_manifestLock)
        {
            try
            {
                if (File.Exists(_manifestPath))
                {
                    var loaded = JsonSerializer.Deserialize<GiftClipManifestFile>(File.ReadAllText(_manifestPath, Encoding.UTF8), JsonOpts);
                    if (loaded is not null) _manifest = loaded;
                }
            }
            catch { _manifest = new GiftClipManifestFile(); }

            // Drop manifest rows whose physical file was manually deleted by user so deleted clips can be re-downloaded if needed
            _manifest.Clips = _manifest.Clips
                .Where(c => !string.IsNullOrWhiteSpace(c.FileName) && File.Exists(Path.Combine(_clipsDir, c.FileName)))
                .ToList();

            var indexedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in _manifest.Clips)
            {
                indexedFiles.Add(c.FileName);
                if (!string.IsNullOrWhiteSpace(c.CanonicalPath)) _seenCanonicalPaths[c.CanonicalPath] = 1;
                if (!string.IsNullOrWhiteSpace(c.Sha256)) _seenSha256[c.Sha256] = 1;
                if (!string.IsNullOrWhiteSpace(c.Md5)) _seenMd5[c.Md5] = 1;
                if (c.EffectId > 0) _seenAssetIds[$"eff:{c.EffectId}{c.Extension}"] = 1;
            }

            foreach (var kv in _manifest.PathAliases)
            {
                if (File.Exists(Path.Combine(_clipsDir, kv.Value)))
                    _seenCanonicalPaths[kv.Key] = 1;
            }
            foreach (var kv in _manifest.AssetIdAliases)
            {
                if (File.Exists(Path.Combine(_clipsDir, kv.Value)))
                    _seenAssetIds[kv.Key] = 1;
            }

            // Index any pre-existing clip files already in data\gift-clips\ (even if copied manually)
            bool changed = false;
            try
            {
                foreach (var filePath in Directory.EnumerateFiles(_clipsDir))
                {
                    string name = Path.GetFileName(filePath);
                    string ext = Path.GetExtension(filePath).ToLowerInvariant();
                    if (name.Equals("manifest.json", StringComparison.OrdinalIgnoreCase) || ext == ".part") continue;
                    if (!AllowedExtensions.Contains(ext)) continue;
                    if (indexedFiles.Contains(name)) continue;

                    var fi = new FileInfo(filePath);
                    if (fi.Length < 1024) continue;

                    var (sha256, md5) = ComputeHashes(filePath);
                    var entry = new GiftClipManifestEntry
                    {
                        FileName = name,
                        GiftName = Path.GetFileNameWithoutExtension(name),
                        Extension = ext,
                        SizeBytes = fi.Length,
                        Sha256 = sha256,
                        Md5 = md5,
                        Source = "existing-disk",
                        DownloadedAt = fi.LastWriteTimeUtc
                    };
                    _manifest.Clips.Add(entry);
                    _seenSha256[sha256] = 1;
                    _seenMd5[md5] = 1;
                    changed = true;
                }
            }
            catch { /* ignore scan errors */ }

            if (changed) SaveManifestLocked();
        }
    }

    private void SaveManifestLocked()
    {
        try
        {
            Directory.CreateDirectory(_clipsDir);
            File.WriteAllText(_manifestPath, JsonSerializer.Serialize(_manifest, JsonOpts), Encoding.UTF8);
        }
        catch { /* ignore */ }
    }

    public GiftClipStatsDto GetSummary()
    {
        lock (_manifestLock)
        {
            var recent = _manifest.Clips
                .OrderByDescending(c => c.DownloadedAt)
                .Take(30)
                .ToList();
            return new GiftClipStatsDto(
                Enabled: Enabled,
                TotalFiles: _manifest.Clips.Count,
                DownloadedThisSession: _downloadedThisSession,
                SkippedDuplicates: _skippedDuplicates,
                ClipsDir: _clipsDir,
                LastDownloadedFile: _lastDownloadedFile,
                RecentClips: recent);
        }
    }

    /// <summary>
    /// Parses /webcast/gift/list/ JSON to map primary_effect_id -> (giftId, name, diamonds)
    /// and enqueue any direct gift effect video/asset URLs.
    /// </summary>
    public void IngestGiftListJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("data", out var data)) return;

            if (data.TryGetProperty("gifts", out var giftsArr) && giftsArr.ValueKind == JsonValueKind.Array)
                ProcessGiftArray(giftsArr);

            if (data.TryGetProperty("pages", out var pagesArr) && pagesArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var page in pagesArr.EnumerateArray())
                {
                    if (page.TryGetProperty("gifts", out var pg) && pg.ValueKind == JsonValueKind.Array)
                        ProcessGiftArray(pg);
                }
            }
        }
        catch { /* ignore */ }
    }

    private void ProcessGiftArray(JsonElement arr)
    {
        foreach (var g in arr.EnumerateArray())
        {
            long giftId = ReadLong(g, "id");
            string name = ReadString(g, "name");
            int diamonds = (int)ReadLong(g, "diamond_count");
            long effId = ReadLong(g, "primary_effect_id");
            if (effId <= 0) effId = ReadLong(g, "effect_id");

            if (effId > 0 && !string.IsNullOrWhiteSpace(name))
            {
                _effectMeta[effId] = (giftId, name, diamonds);
            }

            if (!Enabled) continue;

            // Check if the gift object itself embeds an effect/video resource URL
            foreach (var propName in new[] { "video_resource", "effect_resource", "resource_url", "asset", "effect" })
            {
                if (g.TryGetProperty(propName, out var sub))
                {
                    string url = ExtractFirstMediaUrl(sub);
                    if (!string.IsNullOrEmpty(url))
                    {
                        EnqueueDownload(url, giftName: name, giftId: giftId, effectId: effId, diamondCount: diamonds, expectedMd5: ReadString(sub, "md5"), source: "gift-list");
                    }
                }
            }
        }
    }

    /// <summary>
    /// Parses /webcast/assets/effects/ (or similar effect manifest JSON) and queues every unique clip asset
    /// that does not exist yet on disk.
    /// </summary>
    public void IngestEffectsManifestJson(string json)
    {
        if (!Enabled || string.IsNullOrWhiteSpace(json)) return;
        try
        {
            using var doc = JsonDocument.Parse(json);
            WalkJsonForAssets(doc.RootElement, 0);
        }
        catch { /* ignore */ }
    }

    private void WalkJsonForAssets(JsonElement el, int depth)
    {
        if (depth > 6) return;

        if (el.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in el.EnumerateArray())
                WalkJsonForAssets(item, depth + 1);
            return;
        }

        if (el.ValueKind != JsonValueKind.Object) return;

        // Check for TikTok effect asset object: { id, name/describe, md5, resource_url: { url_list: [...] } }
        string url = "";
        if (el.TryGetProperty("resource_url", out var resUrl))
            url = ExtractFirstMediaUrl(resUrl);
        if (string.IsNullOrEmpty(url) && el.TryGetProperty("resource_h264_url", out var h264Url))
            url = ExtractFirstMediaUrl(h264Url);
        if (string.IsNullOrEmpty(url) && el.TryGetProperty("resource_bytevc1_url", out var vc1Url))
            url = ExtractFirstMediaUrl(vc1Url);

        if (!string.IsNullOrEmpty(url))
        {
            long effId = ReadLong(el, "id");
            if (effId <= 0) effId = ReadLong(el, "effect_id");
            string name = ReadString(el, "name");
            if (string.IsNullOrWhiteSpace(name)) name = ReadString(el, "describe");
            string md5 = ReadString(el, "md5");

            long giftId = 0;
            int diamonds = 0;
            if (effId > 0 && _effectMeta.TryGetValue(effId, out var meta))
            {
                giftId = meta.GiftId;
                if (!string.IsNullOrWhiteSpace(meta.Name)) name = meta.Name;
                diamonds = meta.Diamonds;
            }

            EnqueueDownload(url, giftName: name, giftId: giftId, effectId: effId, diamondCount: diamonds, expectedMd5: md5, source: "effects-manifest");
        }

        foreach (var prop in el.EnumerateObject())
        {
            if (prop.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                WalkJsonForAssets(prop.Value, depth + 1);
        }
    }

    /// <summary>
    /// Inspects a live CDP network response URL &amp; MIME type and queues genuine TikTok gift effect clips
    /// (.webm, .mp4, .zip, .svga, .pag) while strictly ignoring livestream video pulls and user avatars.
    /// </summary>
    public void TryEnqueueFromNetworkResponse(string url, string mimeType, string source = "cdn-network")
    {
        if (!Enabled || string.IsNullOrWhiteSpace(url)) return;

        // Log ALL non-JS/CSS/HTML/avatar/livestream CDN responses so we can see TikTok's exact gift clip URL & MIME format
        bool isStaticNoise =
            mimeType.Contains("javascript", StringComparison.OrdinalIgnoreCase) ||
            mimeType.Contains("css", StringComparison.OrdinalIgnoreCase) ||
            mimeType.Contains("html", StringComparison.OrdinalIgnoreCase) ||
            mimeType.Contains("font", StringComparison.OrdinalIgnoreCase) ||
            mimeType.Contains("json", StringComparison.OrdinalIgnoreCase) ||
            mimeType.Contains("protobuf", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("pull-", StringComparison.OrdinalIgnoreCase) ||
            url.Contains(".flv", StringComparison.OrdinalIgnoreCase) ||
            url.Contains(".m3u8", StringComparison.OrdinalIgnoreCase) ||
            url.Contains(".ts", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("avt-", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("avatar", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("slardar", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("grade_badge", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("/webcast/im/fetch", StringComparison.OrdinalIgnoreCase);

        bool interestingForLog = !isStaticNoise && (
            mimeType.Contains("video", StringComparison.OrdinalIgnoreCase) ||
            mimeType.Contains("audio", StringComparison.OrdinalIgnoreCase) ||
            mimeType.Contains("zip", StringComparison.OrdinalIgnoreCase) ||
            mimeType.Contains("octet-stream", StringComparison.OrdinalIgnoreCase) ||
            mimeType.Contains("binary", StringComparison.OrdinalIgnoreCase) ||
            mimeType.Contains("mp4", StringComparison.OrdinalIgnoreCase) ||
            mimeType.Contains("webm", StringComparison.OrdinalIgnoreCase) ||
            url.Contains(".mp4", StringComparison.OrdinalIgnoreCase) ||
            url.Contains(".webm", StringComparison.OrdinalIgnoreCase) ||
            url.Contains(".zip", StringComparison.OrdinalIgnoreCase) ||
            url.Contains(".svga", StringComparison.OrdinalIgnoreCase) ||
            url.Contains(".pag", StringComparison.OrdinalIgnoreCase) ||
            url.Contains(".vap", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("effect", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("alpha", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("animation", StringComparison.OrdinalIgnoreCase) ||
            (url.Contains("webcast", StringComparison.OrdinalIgnoreCase) && !mimeType.Contains("image/png", StringComparison.OrdinalIgnoreCase) && !mimeType.Contains("image/jpeg", StringComparison.OrdinalIgnoreCase)));

        if (!IsLikelyGiftEffectClipUrl(url, mimeType, out string ext))
        {
            if (interestingForLog)
            {
                string shortUrl = url.IndexOf('?') is int q and > 0 ? url[..q] : url;
                LogDebug($"SKIP [{source}] mime='{mimeType}' url={shortUrl}");
            }
            return;
        }

        string shortMatchUrl = url.IndexOf('?') is int qm and > 0 ? url[..qm] : url;
        LogDebug($"MATCH [{source}] ext={ext} mime='{mimeType}' url={shortMatchUrl}");

        string giftName = "";
        long giftId = 0;
        int diamonds = 0;
        lock (_recentGiftLock)
        {
            if ((DateTimeOffset.UtcNow - _lastBigGift.At).TotalSeconds <= 10)
            {
                giftName = _lastBigGift.Name;
                giftId = _lastBigGift.GiftId;
                diamonds = _lastBigGift.Diamonds;
            }
        }

        EnqueueDownload(url, giftName: giftName, giftId: giftId, effectId: 0, diamondCount: diamonds, expectedMd5: "", source: source, forcedExt: ext);
    }

    /// <summary>
    /// Saves raw gift clip bytes captured directly from a Blob / WebView2 stream (no conversion),
    /// using magic-byte format detection and exact SHA-256 / MD5 content deduplication so no clip is ever saved twice.
    /// </summary>
    public bool SaveClipBytes(byte[] bytes, string mimeType, string source, string? hintGiftName = null, long giftId = 0, int diamondCount = 0)
    {
        if (!Enabled || bytes is null || bytes.Length < 4096 || bytes.Length > 100 * 1024 * 1024)
            return false;

        string ext = DetectMagicExtensionFromSpan(bytes, out bool isAnimatedWebp);
        if (ext == "reject")
            return false;
        if (string.IsNullOrEmpty(ext))
        {
            if (mimeType.Contains("webm", StringComparison.OrdinalIgnoreCase)) ext = ".webm";
            else if (mimeType.Contains("mp4", StringComparison.OrdinalIgnoreCase)) ext = ".mp4";
            else if (mimeType.Contains("zip", StringComparison.OrdinalIgnoreCase)) ext = ".zip";
            else return false;
        }
        if (ext == ".webp" && !isAnimatedWebp)
            return false;

        string sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        string md5 = Convert.ToHexString(MD5.HashData(bytes)).ToLowerInvariant();

        if (_seenSha256.ContainsKey(sha256) || _seenMd5.ContainsKey(md5))
        {
            Interlocked.Increment(ref _skippedDuplicates);
            LogDebug($"DEDUP_BLOB [{source}] sha256={sha256[..10]} ({bytes.Length:N0} bytes)");
            return false;
        }

        string giftName = hintGiftName ?? "";
        if (string.IsNullOrWhiteSpace(giftName))
        {
            lock (_recentGiftLock)
            {
                if ((DateTimeOffset.UtcNow - _lastBigGift.At).TotalSeconds <= 15)
                {
                    giftName = _lastBigGift.Name;
                    giftId = _lastBigGift.GiftId;
                    diamondCount = _lastBigGift.Diamonds;
                }
            }
        }

        string finalFileName;
        lock (_manifestLock)
        {
            var dup = _manifest.Clips.FirstOrDefault(c =>
                (string.Equals(c.Sha256, sha256, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(c.Md5, md5, StringComparison.OrdinalIgnoreCase)) &&
                File.Exists(Path.Combine(_clipsDir, c.FileName)));

            if (dup is not null)
            {
                _seenSha256[sha256] = 1;
                _seenMd5[md5] = 1;
                Interlocked.Increment(ref _skippedDuplicates);
                LogDebug($"DEDUP_BLOB [{source}] matched {dup.FileName}");
                return false;
            }

            finalFileName = BuildCleanFileName(giftName, giftId, 0, diamondCount, "", sha256, ext);
            string finalPath = Path.Combine(_clipsDir, finalFileName);
            if (File.Exists(finalPath))
            {
                string baseNoExt = Path.GetFileNameWithoutExtension(finalFileName);
                finalFileName = $"{baseNoExt}_{sha256[..6]}{ext}";
                finalPath = Path.Combine(_clipsDir, finalFileName);
            }

            string partFile = Path.Combine(_clipsDir, $".dl_{Guid.NewGuid():N}.part");
            try
            {
                File.WriteAllBytes(partFile, bytes);
                File.Move(partFile, finalPath);
            }
            catch
            {
                try { if (File.Exists(partFile)) File.Delete(partFile); } catch { }
                throw;
            }

            _manifest.Clips.Add(new GiftClipManifestEntry
            {
                FileName = finalFileName,
                GiftName = string.IsNullOrWhiteSpace(giftName) ? Path.GetFileNameWithoutExtension(finalFileName) : giftName.Trim(),
                GiftId = giftId,
                EffectId = 0,
                DiamondCount = diamondCount,
                Extension = ext,
                SizeBytes = bytes.Length,
                Sha256 = sha256,
                Md5 = md5,
                CanonicalPath = "",
                Source = source,
                DownloadedAt = DateTimeOffset.UtcNow
            });
            _seenSha256[sha256] = 1;
            _seenMd5[md5] = 1;
            _lastDownloadedFile = finalFileName;
            SaveManifestLocked();
        }

        Interlocked.Increment(ref _downloadedThisSession);
        LogDebug($"SAVED_BLOB [{source}] {finalFileName} ({bytes.Length:N0} bytes)");
        StatsChanged?.Invoke(GetSummary());
        return true;
    }

    private static string DetectMagicExtensionFromSpan(ReadOnlySpan<byte> head, out bool isAnimatedWebp)
    {
        isAnimatedWebp = false;
        if (head.Length < 12) return "reject";
        if (head[0] == (byte)'<' || head[0] == (byte)'{') return "reject";
        if (head[0] == 0x1A && head[1] == 0x45 && head[2] == 0xDF && head[3] == 0xA3) return ".webm";
        if (head[4] == (byte)'f' && head[5] == (byte)'t' && head[6] == (byte)'y' && head[7] == (byte)'p') return ".mp4";
        if (head[0] == 0x50 && head[1] == 0x4B && head[2] == 0x03 && head[3] == 0x04) return ".zip";
        if (head[0] == (byte)'R' && head[1] == (byte)'I' && head[2] == (byte)'F' && head[3] == (byte)'F' &&
            head[8] == (byte)'W' && head[9] == (byte)'E' && head[10] == (byte)'B' && head[11] == (byte)'P')
        {
            int len = Math.Min(64, head.Length);
            string ascii = Encoding.ASCII.GetString(head[..len]);
            if (ascii.Contains("ANIM", StringComparison.Ordinal) || (len > 20 && head[12] == (byte)'V' && head[15] == (byte)'X' && (head[20] & 0x02) != 0))
            {
                isAnimatedWebp = true;
                return ".webp";
            }
            return "reject";
        }
        if ((head[0] == 0x89 && head[1] == 0x50 && head[2] == 0x4E && head[3] == 0x47) ||
            (head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF))
            return "reject";
        return "";
    }

    /// <summary>
    /// Captures a gift clip directly from a WebView2 WebResourceResponseReceived event stream
    /// (catches blob: video/mp4 gift clips, iframes/workers &amp; signed CDN media with zero HTTP 403s),
    /// with fallback to HttpClient for http(s) URLs.
    /// </summary>
    public async Task TryCaptureFromWebViewStreamAsync(string url, string mimeType, Func<Task<Stream>> getContentStreamAsync, string source)
    {
        if (!Enabled || string.IsNullOrWhiteSpace(url)) return;

        // Special fast path: TikTok Backstage & TikTok Web play gift animations as blob:https://... (video/mp4 or video/webm)!
        if (url.StartsWith("blob:", StringComparison.OrdinalIgnoreCase) &&
            (mimeType.Contains("video/mp4", StringComparison.OrdinalIgnoreCase) ||
             mimeType.Contains("video/webm", StringComparison.OrdinalIgnoreCase)))
        {
            if (!_inFlight.TryAdd(url, 1)) return;
            try
            {
                LogDebug($"MATCH_BLOB_WV2 [{source}] mime='{mimeType}' url={url}");
                await using var stream = await getContentStreamAsync();
                if (stream is not null)
                {
                    using var ms = new MemoryStream();
                    await stream.CopyToAsync(ms);
                    byte[] data = ms.ToArray();
                    if (data.Length >= 4096)
                    {
                        await Task.Run(() => SaveClipBytes(data, mimeType, source));
                    }
                }
            }
            catch (Exception ex)
            {
                LogDebug($"BLOB_WV2_ERR {ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                _inFlight.TryRemove(url, out _);
            }
            return;
        }

        bool isStaticNoise =
            mimeType.Contains("javascript", StringComparison.OrdinalIgnoreCase) ||
            mimeType.Contains("css", StringComparison.OrdinalIgnoreCase) ||
            mimeType.Contains("html", StringComparison.OrdinalIgnoreCase) ||
            mimeType.Contains("font", StringComparison.OrdinalIgnoreCase) ||
            mimeType.Contains("json", StringComparison.OrdinalIgnoreCase) ||
            mimeType.Contains("protobuf", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("pull-", StringComparison.OrdinalIgnoreCase) ||
            url.Contains(".flv", StringComparison.OrdinalIgnoreCase) ||
            url.Contains(".m3u8", StringComparison.OrdinalIgnoreCase) ||
            url.Contains(".ts", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("avt-", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("avatar", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("slardar", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("grade_badge", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("/webcast/im/fetch", StringComparison.OrdinalIgnoreCase);

        if (!IsLikelyGiftEffectClipUrl(url, mimeType, out string ext))
        {
            if (!isStaticNoise && (
                mimeType.Contains("video", StringComparison.OrdinalIgnoreCase) ||
                mimeType.Contains("zip", StringComparison.OrdinalIgnoreCase) ||
                mimeType.Contains("octet-stream", StringComparison.OrdinalIgnoreCase) ||
                url.Contains(".mp4", StringComparison.OrdinalIgnoreCase) ||
                url.Contains(".webm", StringComparison.OrdinalIgnoreCase) ||
                url.Contains(".zip", StringComparison.OrdinalIgnoreCase) ||
                url.Contains(".svga", StringComparison.OrdinalIgnoreCase)))
            {
                string su = url.IndexOf('?') is int q and > 0 ? url[..q] : url;
                LogDebug($"SKIP [{source}] mime='{mimeType}' url={su}");
            }
            return;
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return;
        string canonicalPath = uri.AbsolutePath.Trim('/').ToLowerInvariant();
        if (_seenCanonicalPaths.ContainsKey(canonicalPath))
        {
            Interlocked.Increment(ref _skippedDuplicates);
            return;
        }
        if (!_inFlight.TryAdd(canonicalPath, 1)) return;

        string giftName = "";
        long giftId = 0;
        int diamonds = 0;
        lock (_recentGiftLock)
        {
            if ((DateTimeOffset.UtcNow - _lastBigGift.At).TotalSeconds <= 12)
            {
                giftName = _lastBigGift.Name;
                giftId = _lastBigGift.GiftId;
                diamonds = _lastBigGift.Diamonds;
            }
        }

        string shortUrl = url.IndexOf('?') is int qm and > 0 ? url[..qm] : url;
        LogDebug($"MATCH_WV2 [{source}] ext={ext} mime='{mimeType}' url={shortUrl}");

        string partFile = Path.Combine(_clipsDir, $".dl_{Guid.NewGuid():N}.part");
        bool gotStream = false;
        long bytesWritten = 0;
        try
        {
            try
            {
                await using var stream = await getContentStreamAsync();
                if (stream is not null)
                {
                    await using var dst = File.Create(partFile);
                    var buf = new byte[81920];
                    int read;
                    while ((read = await stream.ReadAsync(buf)) > 0)
                    {
                        await dst.WriteAsync(buf.AsMemory(0, read));
                        bytesWritten += read;
                        if (bytesWritten > 150L * 1024 * 1024) break;
                    }
                    gotStream = bytesWritten >= 4096;
                }
            }
            catch (Exception ex)
            {
                LogDebug($"WV2_STREAM_FALLBACK {ex.GetType().Name}: {ex.Message}");
            }

            if (gotStream)
            {
                string pCopy = partFile;
                partFile = "";
                await Task.Run(() => CommitPartFile(pCopy, bytesWritten, canonicalPath, "", ext, giftName, giftId, 0, diamonds, source, shortUrl));
            }
            else
            {
                // Fallback to direct HttpClient download
                if (File.Exists(partFile)) { try { File.Delete(partFile); } catch { } }
                partFile = "";
                await DownloadOnceAsync(url, canonicalPath, "", "", ext, giftName, giftId, 0, diamonds, source);
            }
        }
        catch (Exception ex)
        {
            LogDebug($"WV2_ERR {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            if (!string.IsNullOrEmpty(partFile) && File.Exists(partFile))
            {
                try { File.Delete(partFile); } catch { }
            }
            _inFlight.TryRemove(canonicalPath, out _);
        }
    }

    private void CommitPartFile(
        string partFile,
        long bytesWritten,
        string canonicalPath,
        string assetKey,
        string ext,
        string giftName,
        long giftId,
        long effectId,
        int diamondCount,
        string source,
        string shortUrl)
    {
        if (bytesWritten < 4096)
        {
            LogDebug($"TOO_SMALL bytes={bytesWritten} url={shortUrl}");
            try { File.Delete(partFile); } catch { }
            return;
        }

        // Magic-bytes verification: detect real clip format (.webm / .mp4 / .zip / animated .webp) and reject static images/HTML
        string detectedExt = DetectMagicExtension(partFile, out bool isAnimatedWebp);
        if (detectedExt == "reject")
        {
            LogDebug($"MAGIC_REJECT ext={ext} bytes={bytesWritten} url={shortUrl}");
            try { File.Delete(partFile); } catch { }
            return;
        }
        if (ext == ".webp" && !isAnimatedWebp)
        {
            // Skip static non-animated WebP thumbnails/icons!
            try { File.Delete(partFile); } catch { }
            return;
        }
        if (!string.IsNullOrEmpty(detectedExt))
            ext = detectedExt;

        // Layer 4 content-hash dedupe: verify SHA-256 & MD5 before committing file!
        var (sha256, md5) = ComputeHashes(partFile);
        string? existingMatchName = null;

        lock (_manifestLock)
        {
            var dup = _manifest.Clips.FirstOrDefault(c =>
                string.Equals(c.Sha256, sha256, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(c.Md5, md5, StringComparison.OrdinalIgnoreCase));

            if (dup is not null && File.Exists(Path.Combine(_clipsDir, dup.FileName)))
            {
                existingMatchName = dup.FileName;
                _manifest.PathAliases[canonicalPath] = dup.FileName;
                if (!string.IsNullOrEmpty(assetKey)) _manifest.AssetIdAliases[assetKey] = dup.FileName;
                _seenCanonicalPaths[canonicalPath] = 1;
                if (!string.IsNullOrEmpty(assetKey)) _seenAssetIds[assetKey] = 1;
                _seenSha256[sha256] = 1;
                _seenMd5[md5] = 1;
                SaveManifestLocked();
            }
        }

        if (existingMatchName is not null)
        {
            Interlocked.Increment(ref _skippedDuplicates);
            LogDebug($"DEDUP_HASH matched {existingMatchName}");
            try { File.Delete(partFile); } catch { }
            return;
        }

        string finalFileName = BuildCleanFileName(giftName, giftId, effectId, diamondCount, canonicalPath, sha256, ext);
        string finalPath = Path.Combine(_clipsDir, finalFileName);
        if (File.Exists(finalPath))
        {
            string baseNoExt = Path.GetFileNameWithoutExtension(finalFileName);
            finalFileName = $"{baseNoExt}_{sha256[..6]}{ext}";
            finalPath = Path.Combine(_clipsDir, finalFileName);
        }

        File.Move(partFile, finalPath);

        var entry = new GiftClipManifestEntry
        {
            FileName = finalFileName,
            GiftName = string.IsNullOrWhiteSpace(giftName) ? Path.GetFileNameWithoutExtension(finalFileName) : giftName.Trim(),
            GiftId = giftId,
            EffectId = effectId,
            DiamondCount = diamondCount,
            Extension = ext,
            SizeBytes = bytesWritten,
            Sha256 = sha256,
            Md5 = md5,
            CanonicalPath = canonicalPath,
            Source = source,
            DownloadedAt = DateTimeOffset.UtcNow
        };

        lock (_manifestLock)
        {
            _manifest.Clips.Add(entry);
            _seenCanonicalPaths[canonicalPath] = 1;
            if (!string.IsNullOrEmpty(assetKey)) _seenAssetIds[assetKey] = 1;
            _seenSha256[sha256] = 1;
            _seenMd5[md5] = 1;
            _lastDownloadedFile = finalFileName;
            SaveManifestLocked();
        }

        Interlocked.Increment(ref _downloadedThisSession);
        LogDebug($"SAVED {finalFileName} ({bytesWritten:N0} bytes)");
        StatsChanged?.Invoke(GetSummary());
    }

    private static string DetectMagicExtension(string filePath, out bool isAnimatedWebp)
    {
        isAnimatedWebp = false;
        try
        {
            var head = new byte[64];
            int read;
            using (var fs = File.OpenRead(filePath))
                read = fs.Read(head, 0, head.Length);
            if (read < 12) return "reject";

            // Reject HTML / JSON / XML text responses
            if (head[0] == (byte)'<' || head[0] == (byte)'{') return "reject";

            // WebM / Matroska EBML header: 1A 45 DF A3
            if (head[0] == 0x1A && head[1] == 0x45 && head[2] == 0xDF && head[3] == 0xA3)
                return ".webm";

            // MP4 / MOV ISO BMFF: ....ftyp
            if (head[4] == (byte)'f' && head[5] == (byte)'t' && head[6] == (byte)'y' && head[7] == (byte)'p')
                return ".mp4";

            // ZIP (TikTok AlphaPlayer / gift bundle): PK\x03\x04
            if (head[0] == 0x50 && head[1] == 0x4B && head[2] == 0x03 && head[3] == 0x04)
                return ".zip";

            // RIFF....WEBP (check VP8X animation flag or ANIM chunk in first 64 bytes)
            if (head[0] == (byte)'R' && head[1] == (byte)'I' && head[2] == (byte)'F' && head[3] == (byte)'F' &&
                head[8] == (byte)'W' && head[9] == (byte)'E' && head[10] == (byte)'B' && head[11] == (byte)'P')
            {
                string ascii = Encoding.ASCII.GetString(head, 0, read);
                if (ascii.Contains("ANIM", StringComparison.Ordinal) || (read > 20 && head[12] == (byte)'V' && head[15] == (byte)'X' && (head[20] & 0x02) != 0))
                {
                    isAnimatedWebp = true;
                    return ".webp";
                }
                return "reject";
            }

            // Static PNG / JPEG -> reject (not a clip!)
            if ((head[0] == 0x89 && head[1] == 0x50 && head[2] == 0x4E && head[3] == 0x47) ||
                (head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF))
                return "reject";

            return "";
        }
        catch { return ""; }
    }

    public static bool IsLikelyGiftEffectClipUrl(string url, string mimeType, out string ext)
    {
        ext = "";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme is not ("http" or "https")) return false;

        string host = uri.Host.ToLowerInvariant();
        string path = uri.AbsolutePath.ToLowerInvariant();

        // Must come from TikTok / ByteDance CDN or webcast host
        bool isTikTokCdn =
            host.Contains("tiktokcdn") ||
            host.Contains("tiktokv") ||
            host.Contains("ttwstatic") ||
            host.Contains("byteoversea") ||
            host.Contains("ibyteimg") ||
            host.Contains("ibytedtos") ||
            host.Contains("muscdn") ||
            host.Contains("tiktok.com");
        if (!isTikTokCdn) return false;

        // Strictly reject live video stream pulls, HLS/FLV segments, avatars, covers, icons, and analytics
        if (host.Contains("pull-") || host.Contains("flv") || host.Contains("hls") ||
            path.Contains("/live/") || path.Contains(".m3u8") || path.Contains(".ts") || path.Contains(".flv") ||
            path.Contains("avt-") || path.Contains("avatar") || path.Contains("watermark") ||
            path.Contains("cover") || path.Contains("emoji") || path.Contains("badge") ||
            path.Contains("grade") || path.Contains("level_icon") || path.Contains("slardar") ||
            path.Contains("resize:") || path.Contains("cropcenter:"))
        {
            return false;
        }

        // Strip TikTok image/object transform suffixes (~tplv-...) before checking extension
        int tplvIdx = path.IndexOf("~tplv-", StringComparison.Ordinal);
        string cleanPath = tplvIdx > 0 ? path[..tplvIdx] : path;

        // Determine file extension from path or MIME
        string pathExt = Path.GetExtension(cleanPath);
        if (pathExt is ".webm" or ".mp4" or ".zip" or ".svga" or ".pag")
        {
            ext = pathExt;
        }
        else if (mimeType.Contains("video/webm", StringComparison.OrdinalIgnoreCase))
        {
            ext = ".webm";
        }
        else if (mimeType.Contains("video/mp4", StringComparison.OrdinalIgnoreCase))
        {
            ext = ".mp4";
        }
        else if (mimeType.Contains("application/zip", StringComparison.OrdinalIgnoreCase) ||
                 mimeType.Contains("application/x-zip", StringComparison.OrdinalIgnoreCase))
        {
            ext = ".zip";
        }
        else if (mimeType.Contains("octet-stream", StringComparison.OrdinalIgnoreCase) &&
                 (host.Contains("webcast") || path.Contains("gift") || path.Contains("effect") || path.Contains("alpha") || path.Contains("webcast") || path.Contains("resource")))
        {
            ext = ".mp4";
        }
        else if (mimeType.Contains("image/webp", StringComparison.OrdinalIgnoreCase) &&
                 (host.Contains("webcast") || path.Contains("webcast")) &&
                 !path.Contains("tplv-resize") && !path.Contains("tplv-obj.webp"))
        {
            ext = ".webp"; // verified as animated WebP via magic bytes before saving
        }
        else
        {
            return false;
        }

        // For .webm, .svga, .pag on TikTok/webcast CDN -> always genuine effect/animation assets
        if (ext is ".webm" or ".svga" or ".pag")
            return true;

        // For .mp4 / .zip / animated .webp on LIVE room / Backstage CDN (livestream pulls, avatars & icons were already rejected above)
        bool isCdnAssetPath =
            host.Contains("webcast") ||
            host.Contains("tiktokcdn") ||
            host.Contains("ttwstatic") ||
            host.Contains("byteoversea") ||
            host.Contains("ibytedtos") ||
            path.Contains("webcast") ||
            path.Contains("gift") ||
            path.Contains("effect") ||
            path.Contains("alpha") ||
            path.Contains("magic") ||
            path.Contains("resource");

        return isCdnAssetPath;
    }

    public void EnqueueDownload(
        string url,
        string giftName,
        long giftId,
        long effectId,
        int diamondCount,
        string expectedMd5,
        string source,
        string forcedExt = "")
    {
        if (!Enabled || string.IsNullOrWhiteSpace(url)) return;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return;

        string ext = !string.IsNullOrWhiteSpace(forcedExt) ? forcedExt.ToLowerInvariant() : Path.GetExtension(uri.AbsolutePath).ToLowerInvariant();
        if (!AllowedExtensions.Contains(ext))
        {
            // Fallback for signature-less CDN paths without extension
            if (url.Contains("webm", StringComparison.OrdinalIgnoreCase)) ext = ".webm";
            else if (url.Contains("svga", StringComparison.OrdinalIgnoreCase)) ext = ".svga";
            else if (url.Contains("zip", StringComparison.OrdinalIgnoreCase)) ext = ".zip";
            else ext = ".mp4";
        }

        string canonicalPath = uri.AbsolutePath.Trim('/').ToLowerInvariant();
        string assetKey = effectId > 0 ? $"eff:{effectId}{ext}" : "";
        string cleanMd5 = (expectedMd5 ?? "").Trim().ToLowerInvariant();

        // Layer 1 & 2 pre-download dedupe: canonical path, asset ID, or known MD5 -> skip without touching network!
        if (_seenCanonicalPaths.ContainsKey(canonicalPath) ||
            (!string.IsNullOrEmpty(assetKey) && _seenAssetIds.ContainsKey(assetKey)) ||
            (!string.IsNullOrEmpty(cleanMd5) && _seenMd5.ContainsKey(cleanMd5)))
        {
            Interlocked.Increment(ref _skippedDuplicates);
            return;
        }

        string flightKey = !string.IsNullOrEmpty(assetKey) ? assetKey : canonicalPath;
        if (!_inFlight.TryAdd(flightKey, 1))
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                await DownloadOnceAsync(url, canonicalPath, assetKey, cleanMd5, ext, giftName, giftId, effectId, diamondCount, source);
            }
            catch (Exception ex) { LogDebug($"DL_ERR {ex.GetType().Name}: {ex.Message}"); }
            finally
            {
                _inFlight.TryRemove(flightKey, out _);
            }
        });
    }

    private async Task DownloadOnceAsync(
        string url,
        string canonicalPath,
        string assetKey,
        string expectedMd5,
        string ext,
        string giftName,
        long giftId,
        long effectId,
        int diamondCount,
        string source)
    {
        await _downloadGate.WaitAsync();
        string partFile = Path.Combine(_clipsDir, $".dl_{Guid.NewGuid():N}.part");
        try
        {
            // Re-check inside gate in case another task just finished it
            if (_seenCanonicalPaths.ContainsKey(canonicalPath) ||
                (!string.IsNullOrEmpty(assetKey) && _seenAssetIds.ContainsKey(assetKey)) ||
                (!string.IsNullOrEmpty(expectedMd5) && _seenMd5.ContainsKey(expectedMd5)))
            {
                Interlocked.Increment(ref _skippedDuplicates);
                return;
            }

            using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            if (!resp.IsSuccessStatusCode)
            {
                LogDebug($"HTTP_FAIL status={(int)resp.StatusCode} url={(url.IndexOf('?') is int q1 and > 0 ? url[..q1] : url)}");
                return;
            }

            string ct = resp.Content.Headers.ContentType?.MediaType ?? "";
            if (ct.Contains("text/html", StringComparison.OrdinalIgnoreCase) ||
                ct.Contains("application/json", StringComparison.OrdinalIgnoreCase))
            {
                LogDebug($"CT_REJECT ct='{ct}' url={(url.IndexOf('?') is int q2 and > 0 ? url[..q2] : url)}");
                return;
            }

            // Refine extension from Content-Type if needed
            if (ct.Contains("video/webm", StringComparison.OrdinalIgnoreCase)) ext = ".webm";
            else if (ct.Contains("video/mp4", StringComparison.OrdinalIgnoreCase)) ext = ".mp4";
            else if (ct.Contains("application/zip", StringComparison.OrdinalIgnoreCase)) ext = ".zip";

            long bytesWritten = 0;
            await using (var src = await resp.Content.ReadAsStreamAsync())
            await using (var dst = File.Create(partFile))
            {
                var buf = new byte[81920];
                int read;
                while ((read = await src.ReadAsync(buf)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, read));
                    bytesWritten += read;
                    if (bytesWritten > 150L * 1024 * 1024) return; // safety cap 150 MB
                }
            }

            // Reject tiny/corrupt error payloads (< 4 KB)
            if (bytesWritten < 4096)
            {
                LogDebug($"TOO_SMALL bytes={bytesWritten} url={(url.IndexOf('?') is int q3 and > 0 ? url[..q3] : url)}");
                return;
            }

            // Layer 4 content-hash dedupe: verify SHA-256 & MD5 before committing file!
            var (sha256, md5) = ComputeHashes(partFile);
            string? existingMatchName = null;

            lock (_manifestLock)
            {
                var dup = _manifest.Clips.FirstOrDefault(c =>
                    string.Equals(c.Sha256, sha256, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(c.Md5, md5, StringComparison.OrdinalIgnoreCase));

                if (dup is not null && File.Exists(Path.Combine(_clipsDir, dup.FileName)))
                {
                    existingMatchName = dup.FileName;
                    _manifest.PathAliases[canonicalPath] = dup.FileName;
                    if (!string.IsNullOrEmpty(assetKey)) _manifest.AssetIdAliases[assetKey] = dup.FileName;
                    _seenCanonicalPaths[canonicalPath] = 1;
                    if (!string.IsNullOrEmpty(assetKey)) _seenAssetIds[assetKey] = 1;
                    _seenSha256[sha256] = 1;
                    _seenMd5[md5] = 1;
                    SaveManifestLocked();
                }
            }

            if (existingMatchName is not null)
            {
                Interlocked.Increment(ref _skippedDuplicates);
                return; // .part file is deleted in finally -> ZERO duplicate file!
            }

            string finalFileName = BuildCleanFileName(giftName, giftId, effectId, diamondCount, canonicalPath, sha256, ext);
            string finalPath = Path.Combine(_clipsDir, finalFileName);

            // Layer 3 filename collision guard
            if (File.Exists(finalPath))
            {
                // Different content but same base name -> append short hash suffix
                string baseNoExt = Path.GetFileNameWithoutExtension(finalFileName);
                finalFileName = $"{baseNoExt}_{sha256[..6]}{ext}";
                finalPath = Path.Combine(_clipsDir, finalFileName);
            }

            File.Move(partFile, finalPath);
            partFile = ""; // moved successfully

            var entry = new GiftClipManifestEntry
            {
                FileName = finalFileName,
                GiftName = string.IsNullOrWhiteSpace(giftName) ? Path.GetFileNameWithoutExtension(finalFileName) : giftName.Trim(),
                GiftId = giftId,
                EffectId = effectId,
                DiamondCount = diamondCount,
                Extension = ext,
                SizeBytes = bytesWritten,
                Sha256 = sha256,
                Md5 = md5,
                CanonicalPath = canonicalPath,
                Source = source,
                DownloadedAt = DateTimeOffset.UtcNow
            };

            lock (_manifestLock)
            {
                _manifest.Clips.Add(entry);
                _seenCanonicalPaths[canonicalPath] = 1;
                if (!string.IsNullOrEmpty(assetKey)) _seenAssetIds[assetKey] = 1;
                _seenSha256[sha256] = 1;
                _seenMd5[md5] = 1;
                _lastDownloadedFile = finalFileName;
                SaveManifestLocked();
            }

            Interlocked.Increment(ref _downloadedThisSession);
            LogDebug($"SAVED {finalFileName} ({bytesWritten:N0} bytes)");
            StatsChanged?.Invoke(GetSummary());
        }
        finally
        {
            if (!string.IsNullOrEmpty(partFile) && File.Exists(partFile))
            {
                try { File.Delete(partFile); } catch { /* ignore */ }
            }
            _downloadGate.Release();
        }
    }

    private static string BuildCleanFileName(
        string giftName,
        long giftId,
        long effectId,
        int diamondCount,
        string canonicalPath,
        string sha256,
        string ext)
    {
        var parts = new List<string>();
        string cleanName = SanitizeSlug(giftName);
        if (!string.IsNullOrEmpty(cleanName)) parts.Add(cleanName);
        if (diamondCount > 0) parts.Add($"{diamondCount}xu");
        if (giftId > 0) parts.Add($"g{giftId}");
        if (effectId > 0) parts.Add($"eff{effectId}");

        if (parts.Count == 0)
        {
            string urlStem = SanitizeSlug(Path.GetFileNameWithoutExtension(canonicalPath));
            if (urlStem.Length > 36) urlStem = urlStem[..36];
            parts.Add(string.IsNullOrEmpty(urlStem) ? $"clip_{sha256[..10]}" : $"{urlStem}_{sha256[..6]}");
        }

        return string.Join("_", parts) + ext;
    }

    private static string SanitizeSlug(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return "";
        string s = InvalidFileCharsRegex.Replace(input.Trim(), "_").Trim('_');
        return s.Length > 48 ? s[..48].Trim('_') : s;
    }

    private static (string Sha256, string Md5) ComputeHashes(string filePath)
    {
        using var sha = SHA256.Create();
        using var md5 = MD5.Create();
        using var fs = File.OpenRead(filePath);
        var buf = new byte[65536];
        int read;
        while ((read = fs.Read(buf, 0, buf.Length)) > 0)
        {
            sha.TransformBlock(buf, 0, read, null, 0);
            md5.TransformBlock(buf, 0, read, null, 0);
        }
        sha.TransformFinalBlock([], 0, 0);
        md5.TransformFinalBlock([], 0, 0);
        return (Convert.ToHexString(sha.Hash!).ToLowerInvariant(), Convert.ToHexString(md5.Hash!).ToLowerInvariant());
    }

    private static string ExtractFirstMediaUrl(JsonElement el)
    {
        if (el.ValueKind == JsonValueKind.String)
        {
            var s = el.GetString() ?? "";
            return s.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? s : "";
        }
        if (el.ValueKind != JsonValueKind.Object) return "";

        if (el.TryGetProperty("url_list", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in list.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    var u = item.GetString() ?? "";
                    if (u.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return u;
                }
            }
        }
        if (el.TryGetProperty("url", out var single) && single.ValueKind == JsonValueKind.String)
        {
            var u = single.GetString() ?? "";
            if (u.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return u;
        }
        return "";
    }

    private static string ReadString(JsonElement el, string prop) =>
        el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? ""
            : "";

    private static long ReadLong(JsonElement el, string prop)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(prop, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long n)) return n;
        if (v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), out long s)) return s;
        return 0;
    }

    public void Dispose()
    {
        _http.Dispose();
        _downloadGate.Dispose();
    }
}
