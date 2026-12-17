using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;

namespace PassionRemote
{
    internal class CloudflareTunnelManager : IDisposable
    {
        private const string CloudflaredDownloadUrl =
            "https://github.com/cloudflare/cloudflared/releases/latest/download/cloudflared-windows-amd64.exe";

        private static readonly Regex TunnelUrlRegex =
            new Regex(@"https://[a-zA-Z0-9-]+\.trycloudflare\.com", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private Process _process;
        private readonly object _lock = new object();
        private volatile bool _isStarting;

        public string PublicUrl { get; private set; }
        public bool SilentMode { get; set; }
        public bool IsRunning
        {
            get
            {
                lock (_lock)
                {
                    return _process != null && !_process.HasExited && !string.IsNullOrEmpty(PublicUrl);
                }
            }
        }

        public event Action<string> StatusChanged;
        public event Action<string> TunnelReady;
        public event Action<string> TunnelStopped;

        private static string CloudflaredPath
        {
            get { return Path.Combine(AppConfig.AppDataDir, "cloudflared.exe"); }
        }

        public void StartTunnelAsync(int localPort)
        {
            if (_isStarting || IsRunning) return;
            _isStarting = true;
            PublicUrl = "";

            var t = new Thread(() =>
            {
                try
                {
                    if (!File.Exists(CloudflaredPath) || new FileInfo(CloudflaredPath).Length < 1000000)
                    {
                        RaiseStatus("Đang tải Cloudflare Tunnel (chỉ tải 1 lần đầu ~35MB)...");
                        DownloadCloudflared();
                    }

                    RaiseStatus("Đang mở đường hầm Internet (Cloudflare Edge VN)...");
                    LaunchProcess(localPort);
                }
                catch (Exception ex)
                {
                    _isStarting = false;
                    RaiseStatus("Lỗi bật Internet: " + ex.Message);
                    var h = TunnelStopped;
                    if (h != null) h("Không thể mở tunnel: " + ex.Message);
                }
            })
            {
                IsBackground = true,
                Name = "CloudflareTunnelStart"
            };
            t.Start();
        }

        private void DownloadCloudflared()
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)12288 | SecurityProtocolType.Tls12;
            string tmpPath = CloudflaredPath + ".downloading";
            if (File.Exists(tmpPath)) File.Delete(tmpPath);

            using (var wc = new WebClient())
            {
                wc.Headers.Add("User-Agent", "PassionRemote/1.0");
                int lastPct = -1;
                var done = new ManualResetEventSlim(false);
                Exception downloadErr = null;

                wc.DownloadProgressChanged += (s, e) =>
                {
                    if (e.ProgressPercentage != lastPct && (e.ProgressPercentage % 5 == 0 || e.ProgressPercentage == 100))
                    {
                        lastPct = e.ProgressPercentage;
                        RaiseStatus("Đang tải Cloudflare Tunnel... " + e.ProgressPercentage + "%");
                    }
                };
                wc.DownloadFileCompleted += (s, e) =>
                {
                    if (e.Error != null) downloadErr = e.Error;
                    done.Set();
                };

                wc.DownloadFileAsync(new Uri(CloudflaredDownloadUrl), tmpPath);
                if (!done.Wait(TimeSpan.FromMinutes(3)))
                {
                    wc.CancelAsync();
                    throw new TimeoutException("Tải cloudflared quá thời gian chờ.");
                }
                if (downloadErr != null) throw downloadErr;
            }

            if (File.Exists(CloudflaredPath)) File.Delete(CloudflaredPath);
            File.Move(tmpPath, CloudflaredPath);
        }

        private void LaunchProcess(int localPort)
        {
            var psi = new ProcessStartInfo
            {
                FileName = CloudflaredPath,
                Arguments = "tunnel --url http://127.0.0.1:" + localPort + " --no-autoupdate --protocol auto",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };

            var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            bool urlFound = false;
            bool edgeRegistered = false;

            Action<string> inspectLine = (line) =>
            {
                if (string.IsNullOrEmpty(line)) return;
                if (!urlFound)
                {
                    var m = TunnelUrlRegex.Match(line);
                    if (m.Success)
                    {
                        urlFound = true;
                        PublicUrl = m.Value;
                    }
                }
                if (line.IndexOf("Registered tunnel connection", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    edgeRegistered = true;
                }
            };

            proc.ErrorDataReceived += (s, e) => inspectLine(e.Data);
            proc.OutputDataReceived += (s, e) => inspectLine(e.Data);
            proc.Exited += (s, e) =>
            {
                _isStarting = false;
                PublicUrl = "";
                var st = TunnelStopped;
                if (st != null) st("Đường hầm Internet đã tắt.");
            };

            lock (_lock)
            {
                StopInternal();
                _process = proc;
                _process.Start();
                _process.BeginErrorReadLine();
                _process.BeginOutputReadLine();
            }

            // Wait up to 25 seconds for URL
            for (int i = 0; i < 250 && !urlFound && !proc.HasExited; i++)
            {
                Thread.Sleep(100);
            }

            if (urlFound && !proc.HasExited)
            {
                // Wait up to 4 seconds for Cloudflare edge connection registration so Host does not hit DNS/530 errors
                for (int i = 0; i < 40 && !edgeRegistered && !proc.HasExited; i++)
                    Thread.Sleep(100);
                _isStarting = false;
                RaiseStatus("Đã bật Internet: " + PublicUrl);
                var ready = TunnelReady;
                if (ready != null) ready(PublicUrl);
            }

            if (!urlFound)
            {
                _isStarting = false;
                StopTunnel();
                throw new TimeoutException("Cloudflare không cấp được đường dẫn (kiểm tra kết nối mạng).");
            }
        }

        public void StopTunnel()
        {
            lock (_lock)
            {
                StopInternal();
            }
            _isStarting = false;
            PublicUrl = "";
            RaiseStatus("Kết nối Internet đang tắt (chỉ dùng LAN/Wi-Fi)");
            var st = TunnelStopped;
            if (st != null) st("Đã tắt kết nối Internet.");
        }

        private void StopInternal()
        {
            if (_process != null)
            {
                try
                {
                    if (!_process.HasExited) _process.Kill();
                }
                catch { }
                try { _process.Dispose(); } catch { }
                _process = null;
            }
        }

        private void RaiseStatus(string msg)
        {
            if (SilentMode) return;
            var h = StatusChanged;
            if (h != null) h(msg);
        }

        public void Dispose()
        {
            lock (_lock)
            {
                StopInternal();
            }
        }
    }
}
