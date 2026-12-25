using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace PassionRemote
{
    internal class CloudDeviceRecord
    {
        public string MachineId { get; set; }
        public string DeviceCode { get; set; }
        public string MachineName { get; set; }
        public string LanIp { get; set; }
        public string TailscaleIp { get; set; }
        public string MacAddress { get; set; }
        public int Port { get; set; }
        public bool IsHostApp { get; set; }
        public string AppVersion { get; set; }
        public int MonitorCount { get; set; }
        public long LastSeenUnixMs { get; set; }
        public bool IsOfflineFlag { get; set; }
        public string ActiveWindow { get; set; }

        public string TunnelUrl { get; set; }
        public string TunnelDoneId { get; set; }
        public long TunnelTimeUnixMs { get; set; }

        public string SnapDoneId { get; set; }
        public long SnapTimeUnixMs { get; set; }
        public byte[] SnapshotJpeg { get; set; }

        public bool IsOnlineCloud
        {
            get
            {
                if (IsOfflineFlag || LastSeenUnixMs <= 0) return false;
                long nowMs = CloudSyncManager.UtcNowMs();
                return (nowMs - LastSeenUnixMs) < 780 * 1000; // Online nếu heartbeat trong 13 phút gần nhất (tiết kiệm 94% WRITE Firestore)
            }
        }

        public DateTime LastSeenLocal
        {
            get { return CloudSyncManager.UnixMsToLocal(LastSeenUnixMs); }
        }

        public DateTime SnapTimeLocal
        {
            get { return CloudSyncManager.UnixMsToLocal(SnapTimeUnixMs); }
        }
    }

    internal class CloudMessagePayload
    {
        public string SenderId { get; set; }
        public string SenderName { get; set; }
        public string Text { get; set; }
    }

    internal class SnapshotResult
    {
        public bool Success { get; set; }
        public byte[] JpegBytes { get; set; }
        public string ActiveWindow { get; set; }
        public DateTime CapturedAt { get; set; }
        public bool ViaCloud { get; set; }
        public string ErrorMessage { get; set; }
    }

    /// <summary>
    /// Lightweight, AES-256 end-to-end encrypted Firestore Cloud Directory & On-Demand Command Bus.
    /// Keeps office PCs asleep (no persistent tunnel) until Host explicitly clicks Refresh Snapshot or Connect!
    /// </summary>
    internal class CloudSyncManager : IDisposable
    {
        private const string ProjectId = "passionstar-2014d";
        private const string ApiKey = "AIzaSyAORs3ad5xDKZoGzqR_feTDamgL0gk3bPA";

        private readonly AppConfig _config;
        private readonly RemoteHostServer _hostServer;
        private readonly CloudflareTunnelManager _tunnelManager;
        private readonly bool _isHostMode;

        private Thread _workerThread;
        private volatile bool _running;
        private volatile bool _fastPollUntilWindow;
        private long _fastPollEndMs;
        private long _lastHeartbeatMs;
        private long _quotaBackoffUntilMs;
        private long _tunnelActivatedAtMs;
        private int _activeRemoteSessions;

        private string _lastHandledSnapReq = "";
        private string _lastHandledTunnelReq = "";
        private string _lastHandledMsgReq = "";
        private string _lastHandledPowerReq = "";
        private string _lastHandledUpdateReq = "";
        private string _lastHandledWolReq = "";

        public bool IsHostWindowVisible { get; set; }
        public string CollectionName { get { return ComputeCollectionName(_config.CloudRoomKey); } }

        public event Action<List<CloudDeviceRecord>> CloudDevicesUpdated;
        public event Action<IncomingChatEventArgs> CloudChatReceived;
        public event Action<string> CloudStatusLog;

        public CloudSyncManager(AppConfig config, RemoteHostServer hostServer, CloudflareTunnelManager tunnelManager, bool isHostMode)
        {
            _config = config;
            _hostServer = hostServer;
            _tunnelManager = tunnelManager;
            _isHostMode = isHostMode;
            IsHostWindowVisible = true;

            if (_hostServer != null)
            {
                _hostServer.ActiveRemoteCountChanged += count =>
                {
                    _activeRemoteSessions = count;
                    if (count > 0) _tunnelActivatedAtMs = UtcNowMs();
                };
            }
        }

        public static long UtcNowMs()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        public static DateTime UnixMsToLocal(long ms)
        {
            if (ms <= 0) return DateTime.MinValue;
            return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(ms).ToLocalTime();
        }

        public static string ComputeCollectionName(string roomKey)
        {
            string norm = string.IsNullOrWhiteSpace(roomKey) ? "PASSIONSTAR-8386" : roomKey.Trim().ToUpperInvariant();
            using (var sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes("PRMT_ROOM:" + norm));
                var sb = new StringBuilder(12);
                for (int i = 0; i < 6; i++) sb.Append(h[i].ToString("x2"));
                return "passion_remote_" + sb.ToString();
            }
        }

        private byte[] DeriveRoomAesKey()
        {
            string norm = string.IsNullOrWhiteSpace(_config.CloudRoomKey) ? "PASSIONSTAR-8386" : _config.CloudRoomKey.Trim().ToUpperInvariant();
            using (var sha = SHA256.Create())
            {
                return sha.ComputeHash(Encoding.UTF8.GetBytes("PRMT_CLOUD_AES:" + norm));
            }
        }

        public string EncryptString(string plainText)
        {
            if (string.IsNullOrEmpty(plainText)) return "";
            byte[] enc = CryptoHelper.EncryptAes(DeriveRoomAesKey(), Encoding.UTF8.GetBytes(plainText));
            return Convert.ToBase64String(enc);
        }

        public string DecryptString(string base64Cipher)
        {
            if (string.IsNullOrWhiteSpace(base64Cipher)) return "";
            try
            {
                byte[] cipher = Convert.FromBase64String(base64Cipher);
                byte[] dec = CryptoHelper.DecryptAes(DeriveRoomAesKey(), cipher);
                return Encoding.UTF8.GetString(dec);
            }
            catch
            {
                return "";
            }
        }

        public string EncryptBytes(byte[] plainBytes)
        {
            if (plainBytes == null || plainBytes.Length == 0) return "";
            byte[] enc = CryptoHelper.EncryptAes(DeriveRoomAesKey(), plainBytes);
            return Convert.ToBase64String(enc);
        }

        public byte[] DecryptBytes(string base64Cipher)
        {
            if (string.IsNullOrWhiteSpace(base64Cipher)) return null;
            try
            {
                byte[] cipher = Convert.FromBase64String(base64Cipher);
                return CryptoHelper.DecryptAes(DeriveRoomAesKey(), cipher);
            }
            catch
            {
                return null;
            }
        }

        public void Start()
        {
            if (_running || !_config.EnableCloudSync) return;
            _running = true;
            _workerThread = new Thread(WorkerLoop) { IsBackground = true, Name = "CloudSyncWorker" };
            _workerThread.Start();
        }

        public void TriggerImmediateHeartbeat()
        {
            _lastHeartbeatMs = 0;
        }

        public void TriggerFastPollWindow(int seconds = 60)
        {
            _fastPollUntilWindow = true;
            _fastPollEndMs = UtcNowMs() + seconds * 1000L;
        }

        private void WorkerLoop()
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)12288 | SecurityProtocolType.Tls12;

            // Initial registration right on startup
            try
            {
                PublishHeartbeatNow();
                if (_isHostMode) FetchAllDevicesNow();
            }
            catch (Exception ex)
            {
                Log("Cloud init: " + ex.Message);
            }

            while (_running)
            {
                try
                {
                    if (!_config.EnableCloudSync)
                    {
                        Thread.Sleep(3000);
                        continue;
                    }

                    long now = UtcNowMs();
                    if (_quotaBackoffUntilMs > now)
                    {
                        Thread.Sleep(5000);
                        continue;
                    }

                    // 1. Heartbeat mỗi 600s (10 phút = 144 WRITE/ngày/máy thay vì 2.468 WRITE — giảm 94% lượt WRITE Firestore!)
                    if (now - _lastHeartbeatMs >= 600000)
                    {
                        PublishHeartbeatNow();
                    }

                    // 2. Poll own document for incoming commands (Snapshots, Wake-Tunnel, Messages, Power)
                    PollOwnCommands();

                    // 3. Auto-sleep Cloudflare Tunnel if idle for >5 minutes after waking on demand
                    // IMPORTANT: Check TotalActiveRemoteSessions (includes silent Trợ lí sessions!) so we NEVER kill tunnel mid-view!
                    if (!_isHostMode && _tunnelManager != null && _tunnelManager.IsRunning && _tunnelActivatedAtMs > 0)
                    {
                        int realActiveSessions = _hostServer != null ? _hostServer.TotalActiveRemoteSessions : _activeRemoteSessions;
                        if (realActiveSessions > 0)
                        {
                            _tunnelActivatedAtMs = now;
                        }
                        else if ((now - _tunnelActivatedAtMs) > 5 * 60 * 1000)
                        {
                            Log("Tự động tắt đường hầm Internet sau 5 phút không dùng (tiết kiệm tài nguyên).");
                            _tunnelManager.StopTunnel();
                            _tunnelActivatedAtMs = 0;
                            PatchFields(_config.MachineId, new Dictionary<string, object>
                            {
                                { "tunnelUrlEnc", "" },
                                { "tunnelTimeUtc", 0L }
                            });
                        }
                    }

                    // 4. If Host mode, refresh list of all room devices periodically
                    if (_isHostMode)
                    {
                        FetchAllDevicesNow();
                    }
                }
                catch (Exception ex)
                {
                    if (ex.Message != null && (ex.Message.Contains("429") || ex.Message.Contains("RESOURCE_EXHAUSTED")))
                    {
                        _quotaBackoffUntilMs = UtcNowMs() + 180000; // Tự nghỉ 3 phút nếu Firestore báo hết hạn mức 429
                        Log("Cloud tạm nghỉ 3 phút do Firestore 429.");
                    }
                    else
                    {
                        Log("Cloud sync warning: " + ex.Message);
                    }
                }

                // Siêu tiết kiệm quota Firestore (mạng LAN đã đồng bộ UDP 0ms): rảnh 180s (ẩn Host 600s), khi có lệnh tự tăng tốc 3s trong 60s!
                int waitSec;
                if (_fastPollUntilWindow && UtcNowMs() < _fastPollEndMs)
                    waitSec = 3;
                else
                {
                    _fastPollUntilWindow = false;
                    waitSec = _isHostMode ? (IsHostWindowVisible ? 180 : 600) : 180;
                }

                for (int i = 0; i < waitSec * 5 && _running; i++)
                {
                    if (_lastHeartbeatMs == 0) break;
                    Thread.Sleep(200);
                }
            }
        }

        public void PublishHeartbeatNow()
        {
            _lastHeartbeatMs = UtcNowMs();
            string activeWin = NativeMethods.GetActiveWindowTitle();
            int actualPort = (_hostServer != null && _hostServer.ListeningPort > 0) ? _hostServer.ListeningPort : _config.Port;
            var fields = new Dictionary<string, object>
            {
                { "machineId", _config.MachineId },
                { "deviceCode", _config.DeviceCode },
                { "machineName", _config.MachineName },
                { "lanIp", NetworkHelpers.GetPrimaryLanIp() },
                { "tailscaleIp", NetworkHelpers.GetTailscaleIp() },
                { "macAddress", NetworkHelpers.GetPrimaryMacAddress() },
                { "port", actualPort },
                { "isHost", AppRoleState.IsCompiledAsHost ? 1 : 0 },
                { "ver", AppRoleState.AppVersion },
                { "mons", System.Windows.Forms.Screen.AllScreens.Length },
                { "lastSeenUtc", _lastHeartbeatMs },
                { "isOffline", 0 },
                { "winEnc", EncryptString(activeWin) }
            };
            if (_tunnelManager != null && _tunnelManager.IsRunning && !string.IsNullOrEmpty(_tunnelManager.PublicUrl))
            {
                fields["tunnelUrlEnc"] = EncryptString(_tunnelManager.PublicUrl);
                fields["tunnelTimeUtc"] = _lastHeartbeatMs;
            }
            PatchFields(_config.MachineId, fields);
        }

        public void PublishOfflineNow()
        {
            if (!_config.EnableCloudSync) return;
            try
            {
                PatchFields(_config.MachineId, new Dictionary<string, object>
                {
                    { "isOffline", 1 },
                    { "lastSeenUtc", 0L }
                }, 2500);
            }
            catch { }
        }

        private void PollOwnCommands()
        {
            var rawDoc = GetDocumentRaw(_config.MachineId);
            if (rawDoc == null) return;

            // A. Snapshot Request (Host clicked Refresh!)
            string snapReq = GetStr(rawDoc, "snapReqId");
            string snapDone = GetStr(rawDoc, "snapDoneId");
            if (!string.IsNullOrEmpty(snapReq) && snapReq != snapDone && snapReq != _lastHandledSnapReq)
            {
                _lastHandledSnapReq = snapReq;
                TriggerFastPollWindow(45);
                HandleSnapshotCommand(snapReq);
            }

            // B. On-Demand Wake Internet Tunnel Request (Host clicked Connect!)
            string tunnelReq = GetStr(rawDoc, "tunnelReqId");
            string tunnelDone = GetStr(rawDoc, "tunnelDoneId");
            if (!string.IsNullOrEmpty(tunnelReq) && tunnelReq != tunnelDone && tunnelReq != _lastHandledTunnelReq)
            {
                _lastHandledTunnelReq = tunnelReq;
                TriggerFastPollWindow(60);
                HandleWakeTunnelCommand(tunnelReq);
            }

            // C. Cloud Quick Message (works even with no tunnel!)
            string msgReq = GetStr(rawDoc, "msgReqId");
            string msgDone = GetStr(rawDoc, "msgDoneId");
            if (!string.IsNullOrEmpty(msgReq) && msgReq != msgDone && msgReq != _lastHandledMsgReq)
            {
                _lastHandledMsgReq = msgReq;
                TriggerFastPollWindow(45);
                HandleCloudMessageCommand(msgReq, GetStr(rawDoc, "msgEnc"));
            }

            // D. Cloud Power Command (Lock/Restart/Shutdown/LogOff, PIN-verified!)
            string pwrReq = GetStr(rawDoc, "powerReqId");
            string pwrDone = GetStr(rawDoc, "powerDoneId");
            if (!string.IsNullOrEmpty(pwrReq) && pwrReq != pwrDone && pwrReq != _lastHandledPowerReq)
            {
                _lastHandledPowerReq = pwrReq;
                HandleCloudPowerCommand(pwrReq, GetStr(rawDoc, "powerEnc"));
            }

            // E. Cloud Remote Self-Update Command (PIN/MasterPass-verified, downloads official GitHub Client exe!)
            string updReq = GetStr(rawDoc, "updateReqId");
            string updDone = GetStr(rawDoc, "updateDoneId");
            if (!string.IsNullOrEmpty(updReq) && updReq != updDone && updReq != _lastHandledUpdateReq)
            {
                _lastHandledUpdateReq = updReq;
                HandleCloudUpdateCommand(updReq, GetStr(rawDoc, "updateEnc"));
            }

            // F. Cloud Wake-on-LAN Relay Command (wakes another powered-off PC on this same LAN silently)
            string wolReq = GetStr(rawDoc, "wolReqId");
            string wolDone = GetStr(rawDoc, "wolDoneId");
            if (!string.IsNullOrEmpty(wolReq) && wolReq != wolDone && wolReq != _lastHandledWolReq)
            {
                _lastHandledWolReq = wolReq;
                HandleCloudWolRelayCommand(wolReq, GetStr(rawDoc, "wolEnc"));
            }
        }

        private void HandleSnapshotCommand(string reqId)
        {
            try
            {
                byte[] jpeg;
                using (var cap = new ScreenCaptureEngine())
                {
                    jpeg = cap.CaptureSnapshotJpeg(1600, 56);
                }
                string activeWin = NativeMethods.GetActiveWindowTitle();
                long now = UtcNowMs();

                var fields = new Dictionary<string, object>
                {
                    { "snapDoneId", reqId },
                    { "snapTimeUtc", now },
                    { "lastSeenUtc", now },
                    { "winEnc", EncryptString(activeWin) },
                    { "snapEnc", jpeg != null ? EncryptBytes(jpeg) : "" }
                };
                PatchFields(_config.MachineId, fields);
                // Completely silent on Client — never log or display any notification when snapshot is taken!
            }
            catch
            {
            }
        }

        private void HandleWakeTunnelCommand(string reqId)
        {
            try
            {
                if (_tunnelManager == null) return;
                bool silentWake = !string.IsNullOrEmpty(reqId) && reqId.StartsWith("S_", StringComparison.Ordinal);
                _tunnelActivatedAtMs = UtcNowMs();
                int actualPort = (_hostServer != null && _hostServer.ListeningPort > 0) ? _hostServer.ListeningPort : _config.Port;

                if (!_tunnelManager.IsRunning)
                {
                    _tunnelManager.SilentMode = silentWake;
                    if (!silentWake) Log("Host yêu cầu kết nối — đang mở đường hầm Internet...");
                    _tunnelManager.StartTunnelAsync(actualPort);
                    for (int i = 0; i < 300 && !_tunnelManager.IsRunning && _running; i++)
                    {
                        Thread.Sleep(100);
                    }
                }

                long now = UtcNowMs();
                string url = _tunnelManager.IsRunning ? _tunnelManager.PublicUrl : "";
                PatchFields(_config.MachineId, new Dictionary<string, object>
                {
                    { "tunnelDoneId", reqId },
                    { "tunnelTimeUtc", now },
                    { "lastSeenUtc", now },
                    { "tunnelUrlEnc", !string.IsNullOrEmpty(url) ? EncryptString(url) : "" }
                });
                if (!string.IsNullOrEmpty(url) && !silentWake)
                    Log("Đã mở đường hầm Internet sẵn sàng cho Host kết nối ✓");
            }
            catch (Exception ex)
            {
                if (string.IsNullOrEmpty(reqId) || !reqId.StartsWith("S_", StringComparison.Ordinal))
                    Log("Lỗi đánh thức Internet Tunnel: " + ex.Message);
            }
        }

        private void HandleCloudMessageCommand(string reqId, string msgEnc)
        {
            try
            {
                PatchFields(_config.MachineId, new Dictionary<string, object>
                {
                    { "msgDoneId", reqId },
                    { "lastSeenUtc", UtcNowMs() }
                });

                string json = DecryptString(msgEnc);
                if (string.IsNullOrEmpty(json)) return;
                var ser = new JavaScriptSerializer();
                var payload = ser.Deserialize<CloudMessagePayload>(json);
                if (payload == null) return;

                var rec = new ChatRecord
                {
                    Id = reqId,
                    PeerKey = payload.SenderId,
                    SenderName = string.IsNullOrEmpty(payload.SenderName) ? "Cloud Peer" : payload.SenderName,
                    SenderAddress = "cloud://" + payload.SenderId,
                    SenderPort = _config.Port,
                    Text = payload.Text,
                    IsOutgoing = false,
                    Timestamp = DateTime.Now
                };

                var h = CloudChatReceived;
                if (h != null)
                {
                    h(new IncomingChatEventArgs
                    {
                        Record = rec,
                        ReplyAddress = "cloud://" + payload.SenderId,
                        ReplyPort = _config.Port
                    });
                }
            }
            catch { }
        }

        private void HandleCloudPowerCommand(string reqId, string powerEnc)
        {
            try
            {
                PatchFields(_config.MachineId, new Dictionary<string, object>
                {
                    { "powerDoneId", reqId },
                    { "lastSeenUtc", UtcNowMs() }
                });

                // Only Clients (or Hosts that explicitly allow incoming remote) execute remote power commands
                if (AppRoleState.IsCompiledAsHost && !_config.AllowIncomingRemoteOnHost) return;

                string json = DecryptString(powerEnc);
                if (string.IsNullOrEmpty(json)) return;
                var ser = new JavaScriptSerializer();
                var dict = ser.Deserialize<Dictionary<string, object>>(json);
                if (dict == null || !dict.ContainsKey("action") || !dict.ContainsKey("pinHash")) return;

                string expectedHash = ComputePinVerificationHash(_config.Pin, reqId);
                string fixedSec = (_config.EnableFixedSecurityCode && !string.IsNullOrWhiteSpace(_config.SecurityCode))
                    ? _config.SecurityCode.Trim()
                    : "";
                string expectedFixedHash = !string.IsNullOrEmpty(fixedSec) ? ComputePinVerificationHash(fixedSec, reqId) : "";
                string expectedMasterHash = ComputePinVerificationHash(AppRoleState.SpecialMasterPass, reqId);
                string providedHash = Convert.ToString(dict["pinHash"]);
                if (!string.Equals(expectedMasterHash, providedHash, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(expectedHash, providedHash, StringComparison.OrdinalIgnoreCase) &&
                    (string.IsNullOrEmpty(expectedFixedHash) || !string.Equals(expectedFixedHash, providedHash, StringComparison.OrdinalIgnoreCase)))
                    return;

                var act = (RemotePowerAction)Convert.ToInt32(dict["action"]);
                switch (act)
                {
                    case RemotePowerAction.Lock:
                        NativeMethods.LockWorkStation();
                        break;
                    case RemotePowerAction.Restart:
                        Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 3 /f") { CreateNoWindow = true, UseShellExecute = false });
                        break;
                    case RemotePowerAction.Shutdown:
                        Process.Start(new ProcessStartInfo("shutdown.exe", "/s /t 3 /f") { CreateNoWindow = true, UseShellExecute = false });
                        break;
                    case RemotePowerAction.LogOff:
                        Process.Start(new ProcessStartInfo("shutdown.exe", "/l") { CreateNoWindow = true, UseShellExecute = false });
                        break;
                }
            }
            catch { }
        }

        private void HandleCloudUpdateCommand(string reqId, string updateEnc)
        {
            try
            {
                PatchFields(_config.MachineId, new Dictionary<string, object>
                {
                    { "updateDoneId", reqId },
                    { "lastSeenUtc", UtcNowMs() }
                });

                if (AppRoleState.IsCompiledAsHost) return;

                string json = DecryptString(updateEnc);
                if (string.IsNullOrEmpty(json)) return;
                var ser = new JavaScriptSerializer();
                var dict = ser.Deserialize<Dictionary<string, object>>(json);
                if (dict == null || !dict.ContainsKey("pinHash")) return;

                string expectedPin = ComputePinVerificationHash(_config.Pin, reqId);
                string fixedSec = (_config.EnableFixedSecurityCode && !string.IsNullOrWhiteSpace(_config.SecurityCode))
                    ? _config.SecurityCode.Trim()
                    : "";
                string expectedFixed = !string.IsNullOrEmpty(fixedSec) ? ComputePinVerificationHash(fixedSec, reqId) : "";
                string expectedMaster = ComputePinVerificationHash(AppRoleState.SpecialMasterPass, reqId);
                string provided = Convert.ToString(dict["pinHash"]);
                if (!string.Equals(expectedMaster, provided, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(expectedPin, provided, StringComparison.OrdinalIgnoreCase) &&
                    (string.IsNullOrEmpty(expectedFixed) || !string.Equals(expectedFixed, provided, StringComparison.OrdinalIgnoreCase)))
                    return;

                Log("Host yêu cầu tự cập nhật qua Cloud — đang tải bản Client mới nhất...");
                byte[] newBytes = SelfUpdater.DownloadLatestBinary(false);
                string err;
                if (!SelfUpdater.ApplyUpdateBytesAndRestart(newBytes, true, out err))
                {
                    Log("Lỗi tự cập nhật: " + err);
                }
            }
            catch (Exception ex)
            {
                Log("Lỗi Cloud update: " + ex.Message);
            }
        }

        private void HandleCloudWolRelayCommand(string reqId, string wolEnc)
        {
            try
            {
                PatchFields(_config.MachineId, new Dictionary<string, object>
                {
                    { "wolDoneId", reqId },
                    { "lastSeenUtc", UtcNowMs() }
                });

                string json = DecryptString(wolEnc);
                if (string.IsNullOrEmpty(json)) return;
                var ser = new JavaScriptSerializer();
                var dict = ser.Deserialize<Dictionary<string, object>>(json);
                if (dict == null || !dict.ContainsKey("mac")) return;

                string mac = Convert.ToString(dict["mac"]);
                string lanIp = dict.ContainsKey("lanIp") ? Convert.ToString(dict["lanIp"]) : "";
                NetworkHelpers.SendWakeOnLanMagicPacket(mac, lanIp);
            }
            catch { }
        }

        public static string ComputePinVerificationHash(string pin, string reqId)
        {
            using (var sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes("PRMT_PWR:" + (pin ?? "") + ":" + (reqId ?? "")));
                var sb = new StringBuilder(64);
                foreach (byte b in h) sb.Append(b.ToString("X2"));
                return sb.ToString();
            }
        }

        // ============================================================
        // HOST-SIDE ON-DEMAND CLOUD COMMANDS
        // ============================================================
        public List<CloudDeviceRecord> FetchAllDevicesNow()
        {
            var list = new List<CloudDeviceRecord>();
            try
            {
                string url = string.Format(
                    "https://firestore.googleapis.com/v1/projects/{0}/databases/(default)/documents/{1}?pageSize=50&key={2}",
                    ProjectId, CollectionName, ApiKey);

                string json = HttpRequest("GET", url, null);
                if (string.IsNullOrEmpty(json)) return list;

                var ser = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };
                var root = ser.Deserialize<Dictionary<string, object>>(json);
                if (root == null || !root.ContainsKey("documents")) return list;

                var docs = root["documents"] as System.Collections.ArrayList;
                if (docs == null) return list;

                foreach (object item in docs)
                {
                    var docObj = item as Dictionary<string, object>;
                    if (docObj == null || !docObj.ContainsKey("fields")) continue;
                    var fields = docObj["fields"] as Dictionary<string, object>;
                    if (fields == null) continue;
                    var rec = ParseDeviceRecord(fields);
                    if (rec != null && !string.IsNullOrEmpty(rec.MachineId) && rec.MachineId != _config.MachineId)
                    {
                        list.Add(rec);
                    }
                }

                var h = CloudDevicesUpdated;
                if (h != null) h(list);
            }
            catch (Exception ex)
            {
                Log("Cloud fetch: " + ex.Message);
            }
            return list;
        }

        public SnapshotResult RequestCloudSnapshot(string targetMachineId, int timeoutSeconds = 28)
        {
            try
            {
                string reqId = AppConfig.GenerateId(10);
                PatchFields(targetMachineId, new Dictionary<string, object>
                {
                    { "snapReqId", reqId }
                });

                int loops = timeoutSeconds / 2;
                for (int i = 0; i < loops; i++)
                {
                    Thread.Sleep(2000);
                    var fields = GetDocumentRaw(targetMachineId);
                    if (fields == null) continue;
                    if (GetStr(fields, "snapDoneId") == reqId)
                    {
                        byte[] jpeg = DecryptBytes(GetStr(fields, "snapEnc"));
                        string win = DecryptString(GetStr(fields, "winEnc"));
                        long ts = GetLong(fields, "snapTimeUtc");
                        if (jpeg != null && jpeg.Length > 0)
                        {
                            return new SnapshotResult
                            {
                                Success = true,
                                JpegBytes = jpeg,
                                ActiveWindow = win,
                                CapturedAt = ts > 0 ? UnixMsToLocal(ts) : DateTime.Now,
                                ViaCloud = true
                            };
                        }
                    }
                }
                return new SnapshotResult { Success = false, ViaCloud = true, ErrorMessage = "Máy con không phản hồi chụp ảnh (có thể máy đang tắt hoặc mất mạng)." };
            }
            catch (Exception ex)
            {
                return new SnapshotResult { Success = false, ViaCloud = true, ErrorMessage = ex.Message };
            }
        }

        private static bool IsTunnelUrlReachable(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            try
            {
                string checkUrl = url.Trim();
                if (checkUrl.StartsWith("wss://", StringComparison.OrdinalIgnoreCase))
                    checkUrl = "https://" + checkUrl.Substring(6);
                else if (checkUrl.StartsWith("ws://", StringComparison.OrdinalIgnoreCase))
                    checkUrl = "http://" + checkUrl.Substring(5);
                if (checkUrl.EndsWith("/ws", StringComparison.OrdinalIgnoreCase))
                    checkUrl = checkUrl.Substring(0, checkUrl.Length - 3);

                var req = (HttpWebRequest)WebRequest.Create(checkUrl);
                req.Method = "GET";
                req.Timeout = 3500;
                req.ReadWriteTimeout = 3500;
                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    int code = (int)resp.StatusCode;
                    return code >= 200 && code < 500;
                }
            }
            catch
            {
                return false;
            }
        }

        public string RequestWakeTunnel(string targetMachineId, int timeoutSeconds = 35, bool silent = false, bool forceRefresh = false)
        {
            try
            {
                // First check if a fresh tunnel (<4 min old) is already up AND actually reachable!
                if (!forceRefresh)
                {
                    var existing = GetDocumentRaw(targetMachineId);
                    if (existing != null)
                    {
                        long tTime = GetLong(existing, "tunnelTimeUtc");
                        string existingUrl = DecryptString(GetStr(existing, "tunnelUrlEnc"));
                        if (!string.IsNullOrEmpty(existingUrl) && (UtcNowMs() - tTime) < 4 * 60 * 1000)
                        {
                            if (IsTunnelUrlReachable(existingUrl))
                                return existingUrl;
                        }
                    }
                }

                string reqId = (silent ? "S_" : "") + AppConfig.GenerateId(10);
                PatchFields(targetMachineId, new Dictionary<string, object>
                {
                    { "tunnelReqId", reqId }
                });

                int loops = timeoutSeconds / 2;
                for (int i = 0; i < loops; i++)
                {
                    Thread.Sleep(2000);
                    var fields = GetDocumentRaw(targetMachineId);
                    if (fields == null) continue;
                    if (GetStr(fields, "tunnelDoneId") == reqId)
                    {
                        string url = DecryptString(GetStr(fields, "tunnelUrlEnc"));
                        if (!string.IsNullOrEmpty(url))
                        {
                            // Wait briefly for Cloudflare quick-tunnel DNS/edge routing to become reachable
                            for (int p = 0; p < 4; p++)
                            {
                                if (IsTunnelUrlReachable(url)) return url;
                                Thread.Sleep(1000);
                            }
                            return url;
                        }
                        return null;
                    }
                }
                return null;
            }
            catch
            {
                return null;
            }
        }

        public bool SendCloudMessage(string targetMachineId, string text)
        {
            try
            {
                var ser = new JavaScriptSerializer();
                string json = ser.Serialize(new CloudMessagePayload
                {
                    SenderId = _config.MachineId,
                    SenderName = _config.MachineName,
                    Text = text ?? ""
                });
                string reqId = AppConfig.GenerateId(10);
                PatchFields(targetMachineId, new Dictionary<string, object>
                {
                    { "msgReqId", reqId },
                    { "msgEnc", EncryptString(json) }
                });
                return true;
            }
            catch
            {
                return false;
            }
        }

        public bool SendCloudPowerCommand(string targetMachineId, string pin, RemotePowerAction action)
        {
            try
            {
                string reqId = AppConfig.GenerateId(10);
                var ser = new JavaScriptSerializer();
                string json = ser.Serialize(new Dictionary<string, object>
                {
                    { "action", (int)action },
                    { "pinHash", ComputePinVerificationHash(pin, reqId) }
                });
                PatchFields(targetMachineId, new Dictionary<string, object>
                {
                    { "powerReqId", reqId },
                    { "powerEnc", EncryptString(json) }
                });
                return true;
            }
            catch
            {
                return false;
            }
        }

        public bool SendCloudUpdateCommand(string targetMachineId, string pinOrMaster)
        {
            try
            {
                string reqId = AppConfig.GenerateId(10);
                var ser = new JavaScriptSerializer();
                string json = ser.Serialize(new Dictionary<string, object>
                {
                    { "pinHash", ComputePinVerificationHash(pinOrMaster, reqId) }
                });
                PatchFields(targetMachineId, new Dictionary<string, object>
                {
                    { "updateReqId", reqId },
                    { "updateEnc", EncryptString(json) }
                });
                return true;
            }
            catch
            {
                return false;
            }
        }

        public bool SendCloudWakeOnLanRelay(string relayMachineId, string targetMacAddress, string targetLanIpHint = null)
        {
            try
            {
                string normMac = NetworkHelpers.NormalizeMacAddress(targetMacAddress);
                if (string.IsNullOrEmpty(relayMachineId) || string.IsNullOrEmpty(normMac)) return false;

                string reqId = AppConfig.GenerateId(10);
                var ser = new JavaScriptSerializer();
                string json = ser.Serialize(new Dictionary<string, object>
                {
                    { "mac", normMac },
                    { "lanIp", targetLanIpHint ?? "" }
                });
                PatchFields(relayMachineId, new Dictionary<string, object>
                {
                    { "wolReqId", reqId },
                    { "wolEnc", EncryptString(json) }
                });
                return true;
            }
            catch
            {
                return false;
            }
        }

        public void DeleteDocumentForTest(string docId)
        {
            try
            {
                string url = string.Format(
                    "https://firestore.googleapis.com/v1/projects/{0}/databases/(default)/documents/{1}/{2}?key={3}",
                    ProjectId, CollectionName, Uri.EscapeDataString(docId), ApiKey);
                HttpRequest("DELETE", url, null);
            }
            catch { }
        }

        // ============================================================
        // FIRESTORE REST HELPERS
        // ============================================================
        private Dictionary<string, object> GetDocumentRaw(string docId)
        {
            try
            {
                string url = string.Format(
                    "https://firestore.googleapis.com/v1/projects/{0}/databases/(default)/documents/{1}/{2}?key={3}",
                    ProjectId, CollectionName, Uri.EscapeDataString(docId), ApiKey);
                string json = HttpRequest("GET", url, null);
                if (string.IsNullOrEmpty(json)) return null;
                var ser = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
                var root = ser.Deserialize<Dictionary<string, object>>(json);
                if (root != null && root.ContainsKey("fields"))
                    return root["fields"] as Dictionary<string, object>;
                return null;
            }
            catch
            {
                return null;
            }
        }

        private void PatchFields(string docId, Dictionary<string, object> values, int timeoutMs = 12000)
        {
            var maskSb = new StringBuilder();
            var fieldsDict = new Dictionary<string, object>();

            foreach (var kv in values)
            {
                maskSb.Append("&updateMask.fieldPaths=").Append(Uri.EscapeDataString(kv.Key));
                if (kv.Value is int || kv.Value is long)
                    fieldsDict[kv.Key] = new Dictionary<string, object> { { "integerValue", Convert.ToString(kv.Value) } };
                else if (kv.Value is bool)
                    fieldsDict[kv.Key] = new Dictionary<string, object> { { "booleanValue", kv.Value } };
                else
                    fieldsDict[kv.Key] = new Dictionary<string, object> { { "stringValue", Convert.ToString(kv.Value ?? "") } };
            }

            string url = string.Format(
                "https://firestore.googleapis.com/v1/projects/{0}/databases/(default)/documents/{1}/{2}?key={3}{4}",
                ProjectId, CollectionName, Uri.EscapeDataString(docId), ApiKey, maskSb.ToString());

            var ser = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
            string body = ser.Serialize(new Dictionary<string, object> { { "fields", fieldsDict } });
            HttpRequest("PATCH", url, body, timeoutMs);
        }

        private CloudDeviceRecord ParseDeviceRecord(Dictionary<string, object> f)
        {
            string snapEnc = GetStr(f, "snapEnc");
            return new CloudDeviceRecord
            {
                MachineId = GetStr(f, "machineId"),
                DeviceCode = GetStr(f, "deviceCode"),
                MachineName = GetStr(f, "machineName"),
                LanIp = GetStr(f, "lanIp"),
                TailscaleIp = GetStr(f, "tailscaleIp"),
                MacAddress = NetworkHelpers.NormalizeMacAddress(GetStr(f, "macAddress")),
                Port = (int)GetLong(f, "port"),
                IsHostApp = GetLong(f, "isHost") == 1,
                AppVersion = GetStr(f, "ver"),
                MonitorCount = (int)Math.Max(1, GetLong(f, "mons")),
                LastSeenUnixMs = GetLong(f, "lastSeenUtc"),
                IsOfflineFlag = GetLong(f, "isOffline") == 1,
                ActiveWindow = DecryptString(GetStr(f, "winEnc")),
                TunnelUrl = DecryptString(GetStr(f, "tunnelUrlEnc")),
                TunnelDoneId = GetStr(f, "tunnelDoneId"),
                TunnelTimeUnixMs = GetLong(f, "tunnelTimeUtc"),
                SnapDoneId = GetStr(f, "snapDoneId"),
                SnapTimeUnixMs = GetLong(f, "snapTimeUtc"),
                SnapshotJpeg = !string.IsNullOrEmpty(snapEnc) ? DecryptBytes(snapEnc) : null
            };
        }

        private static string GetStr(Dictionary<string, object> f, string key)
        {
            if (f == null || !f.ContainsKey(key)) return "";
            var obj = f[key] as Dictionary<string, object>;
            if (obj != null && obj.ContainsKey("stringValue"))
                return Convert.ToString(obj["stringValue"] ?? "");
            return "";
        }

        private static long GetLong(Dictionary<string, object> f, string key)
        {
            if (f == null || !f.ContainsKey(key)) return 0;
            var obj = f[key] as Dictionary<string, object>;
            if (obj != null && obj.ContainsKey("integerValue"))
            {
                long v;
                if (long.TryParse(Convert.ToString(obj["integerValue"]), out v)) return v;
            }
            return 0;
        }

        private static string HttpRequest(string method, string url, string jsonBody, int timeoutMs = 12000)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = method;
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = Math.Max(timeoutMs, 3000);
            req.UserAgent = "PassionRemote/" + AppRoleState.AppVersion;

            if (jsonBody != null)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(jsonBody);
                req.ContentType = "application/json; charset=utf-8";
                req.ContentLength = bytes.Length;
                using (var s = req.GetRequestStream())
                {
                    s.Write(bytes, 0, bytes.Length);
                }
            }

            try
            {
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    return sr.ReadToEnd();
                }
            }
            catch (WebException wex)
            {
                var errResp = wex.Response as HttpWebResponse;
                if (errResp != null && errResp.StatusCode == HttpStatusCode.NotFound)
                    return null;
                if (errResp != null && (int)errResp.StatusCode == 429)
                    throw new InvalidOperationException("HTTP 429 RESOURCE_EXHAUSTED");
                throw;
            }
        }

        private void Log(string msg)
        {
            var h = CloudStatusLog;
            if (h != null) h(msg);
        }

        public void Dispose()
        {
            _running = false;
        }
    }
}
