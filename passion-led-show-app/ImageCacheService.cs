using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace PassionLedShow;

public sealed class ImageCacheService : IDisposable
{
    private readonly string _cacheDir;
    private readonly HttpClient _http;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new();
    private const long MaxCacheBytes = 300L * 1024L * 1024L; // Giới hạn 300MB trên ổ cứng

    public ImageCacheService(string dataDir)
    {
        _cacheDir = Path.Combine(dataDir, "img-cache");
        Directory.CreateDirectory(_cacheDir);
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5
        };
        _http = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(18)
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) PassionLedShow/1.0");
    }

    public async Task<(byte[] Bytes, string ContentType)?> GetOrFetchAsync(string url, CancellationToken ct)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return null;
        }

        var hash = ComputeSha256(url);
        var binPath = Path.Combine(_cacheDir, hash + ".bin");
        var metaPath = Path.Combine(_cacheDir, hash + ".ct");

        if (File.Exists(binPath))
        {
            try
            {
                File.SetLastAccessTimeUtc(binPath, DateTime.UtcNow);
                var bytes = await File.ReadAllBytesAsync(binPath, ct);
                var ctype = File.Exists(metaPath) ? (await File.ReadAllTextAsync(metaPath, ct)).Trim() : "image/jpeg";
                if (bytes.Length > 0) return (bytes, string.IsNullOrEmpty(ctype) ? "image/jpeg" : ctype);
            }
            catch { }
        }

        var gate = _locks.GetOrAdd(hash, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            if (File.Exists(binPath))
            {
                var cached = await File.ReadAllBytesAsync(binPath, ct);
                var ctype = File.Exists(metaPath) ? (await File.ReadAllTextAsync(metaPath, ct)).Trim() : "image/jpeg";
                if (cached.Length > 0) return (cached, string.IsNullOrEmpty(ctype) ? "image/jpeg" : ctype);
            }

            using var req = new HttpRequestMessage(HttpMethod.Get, uri);
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode) return null;

            var ctHeader = resp.Content.Headers.ContentType?.MediaType ?? "image/jpeg";
            if (!ctHeader.StartsWith("image/", StringComparison.OrdinalIgnoreCase) &&
                !ctHeader.Equals("application/octet-stream", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var data = await resp.Content.ReadAsByteArrayAsync(ct);
            if (data.Length == 0 || data.Length > 25 * 1024 * 1024) return null;

            try
            {
                var tmp = binPath + ".tmp";
                await File.WriteAllBytesAsync(tmp, data, ct);
                File.Move(tmp, binPath, overwrite: true);
                await File.WriteAllTextAsync(metaPath, ctHeader, ct);
                _ = Task.Run(CleanupIfOversized);
            }
            catch { }

            return (data, ctHeader);
        }
        catch
        {
            return null;
        }
        finally
        {
            gate.Release();
        }
    }

    public int ClearCache()
    {
        var count = 0;
        try
        {
            foreach (var f in Directory.GetFiles(_cacheDir))
            {
                try { File.Delete(f); count++; } catch { }
            }
        }
        catch { }
        return count;
    }

    private void CleanupIfOversized()
    {
        try
        {
            var files = new DirectoryInfo(_cacheDir).GetFiles("*.bin")
                .OrderBy(f => f.LastAccessTimeUtc)
                .ToList();
            long total = files.Sum(f => f.Length);
            if (total <= MaxCacheBytes) return;

            foreach (var f in files)
            {
                if (total <= MaxCacheBytes * 0.75) break;
                try
                {
                    total -= f.Length;
                    var meta = Path.ChangeExtension(f.FullName, ".ct");
                    f.Delete();
                    if (File.Exists(meta)) File.Delete(meta);
                }
                catch { }
            }
        }
        catch { }
    }

    private static string ComputeSha256(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public void Dispose()
    {
        _http.Dispose();
    }
}
