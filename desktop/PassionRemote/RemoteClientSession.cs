using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace PassionRemote
{
    internal class RemoteAuthFailedException : InvalidOperationException
    {
        public RemoteAuthFailedException(string message) : base(message) { }
    }

    internal class QuickSendResult
    {
        public bool Success { get; set; }
        public bool WrongPinOrAuthRequired { get; set; }
        public string ErrorMessage { get; set; }
        public string RemoteHostName { get; set; }
        public string RemoteHostId { get; set; }
        public string RemoteDeviceCode { get; set; }
        public RemoteDeviceDetails DeviceDetails { get; set; }
    }

    internal class ConnectionStats
    {
        public int Fps { get; set; }
        public int PingMs { get; set; }
        public int KbPerSec { get; set; }
        public int ScreenWidth { get; set; }
        public int ScreenHeight { get; set; }
        public bool IsInternetTunnel { get; set; }
    }

    internal class RemoteClientSession : IDisposable
    {
        private readonly AppConfig _config;
        private IRemoteTransport _transport;
        private Thread _recvThread;
        private Thread _pingThread;
        private volatile bool _running;

        private readonly object _frameLock = new object();
        private Bitmap _canvasBitmap;
        private int _framesInWindow;
        private long _lastStatsTicks;
        private long _lastBytesRead;
        private int _currentFps;
        private int _currentPingMs;
        private int _currentKbPerSec;

        public string RemoteHostName { get; private set; }
        public string RemoteHostId { get; private set; }
        public string RemoteDeviceCode { get; private set; }
        public List<string> RemoteMonitors { get; private set; }
        public bool IsConnected { get { return _running && _transport != null && _transport.IsConnected; } }
        public bool IsWebSocket { get { return _transport != null && _transport.IsWebSocket; } }

        public event Action FrameUpdated;
        public event Action<ConnectionStats> StatsUpdated;
        public event Action<byte[]> AudioChunkReceived;
        public event Action<string> ClipboardReceived;
        public event Action<ChatRecord> ChatReceived;
        public event Action<string> Disconnected;

        public RemoteClientSession(AppConfig config)
        {
            _config = config;
            RemoteMonitors = new List<string>();
        }

        private static IRemoteTransport OpenTransport(string address, int defaultPort, int timeoutMs)
        {
            if (string.IsNullOrWhiteSpace(address))
                throw new ArgumentException("Địa chỉ máy đích trống.");

            string trimmed = address.Trim();
            if (NetworkHelpers.IsWebSocketAddress(trimmed))
            {
                string wsUrl = NetworkHelpers.NormalizeWebSocketUrl(trimmed);
                return WebSocketClientTransport.Connect(wsUrl, Math.Max(timeoutMs, 12000));
            }

            if (trimmed.StartsWith("tcp://", StringComparison.OrdinalIgnoreCase))
                trimmed = trimmed.Substring(6);

            string host = trimmed;
            int port = defaultPort > 0 ? defaultPort : 45900;
            int colonIdx = trimmed.LastIndexOf(':');
            if (colonIdx > 0)
            {
                int parsedPort;
                if (int.TryParse(trimmed.Substring(colonIdx + 1), out parsedPort))
                {
                    host = trimmed.Substring(0, colonIdx);
                    port = parsedPort;
                }
            }

            var tcp = new TcpClient();
            IAsyncResult ar = tcp.BeginConnect(host, port, null, null);
            if (!ar.AsyncWaitHandle.WaitOne(timeoutMs, false))
            {
                try { tcp.Close(); } catch { }
                throw new TimeoutException("Không thể kết nối tới " + host + ":" + port + " (hết thời gian chờ).");
            }
            tcp.EndConnect(ar);
            return new TcpRawTransport(tcp, true);
        }

        public const string PartnerApprovalToken = "__ASK_PARTNER__";

        private static bool PerformHandshake(
            IRemoteTransport transport,
            AppConfig config,
            SessionMode mode,
            string pin,
            out string hostName,
            out string hostId,
            out string deviceCode,
            out List<string> monitors,
            out string errorReason,
            out bool authFailed,
            bool silentMode = false)
        {
            hostName = "";
            hostId = "";
            deviceCode = "";
            monitors = new List<string>();
            errorReason = "";
            authFailed = false;

            byte[] clientNonce = CryptoHelper.GenerateRandomBytes(16);

            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms))
            {
                bw.Write((byte)mode);
                BinaryPacketIO.WriteString(bw, config.MachineName);
                BinaryPacketIO.WriteString(bw, config.MachineId);
                bw.Write(clientNonce.Length);
                bw.Write(clientNonce);
                bw.Write((byte)(silentMode ? 1 : 0));
                transport.SendPacket(PacketType.Hello, ms.ToArray());
            }

            PacketFrame chal = transport.ReceivePacket();
            if (chal == null || chal.Type != PacketType.Challenge)
            {
                errorReason = "Máy đích không phản hồi đúng giao thức PassionRemote.";
                return false;
            }

            byte[] hostNonce;
            bool authRequired;
            using (var ms = new MemoryStream(chal.Payload))
            using (var br = new BinaryReader(ms))
            {
                hostName = BinaryPacketIO.ReadString(br);
                hostId = BinaryPacketIO.ReadString(br);
                int nLen = br.ReadInt32();
                hostNonce = br.ReadBytes(nLen);
                authRequired = br.ReadByte() != 0;
                if (ms.Position < ms.Length)
                    deviceCode = BinaryPacketIO.ReadString(br);
                else
                    deviceCode = AppConfig.GenerateDeviceCode(hostId);
            }

            byte[] sessionKey = null;
            if (authRequired)
            {
                if (string.IsNullOrEmpty(pin))
                {
                    authFailed = true;
                    errorReason = "Máy đích yêu cầu mã bảo mật hoặc sự chấp thuận.";
                    return false;
                }
                if (pin == PartnerApprovalToken)
                {
                    transport.SendPacket(PacketType.AuthResponse, new byte[] { 0xFF });
                    sessionKey = CryptoHelper.DeriveSessionKey("APPROVED:" + config.MachineId, hostNonce, clientNonce);
                }
                else
                {
                    byte[] hmac = CryptoHelper.ComputeAuthHmac(pin, hostNonce, clientNonce);
                    transport.SendPacket(PacketType.AuthResponse, hmac);
                    sessionKey = CryptoHelper.DeriveSessionKey(pin, hostNonce, clientNonce);
                }
            }

            PacketFrame res = transport.ReceivePacket();
            if (res == null || res.Type != PacketType.AuthResult)
            {
                errorReason = "Mất kết nối trong khi xác thực.";
                return false;
            }

            bool ok;
            using (var br = new BinaryReader(new MemoryStream(res.Payload)))
            {
                ok = br.ReadByte() != 0;
                errorReason = BinaryPacketIO.ReadString(br);
                int monCount = br.ReadByte();
                for (int i = 0; i < monCount; i++)
                {
                    monitors.Add(BinaryPacketIO.ReadString(br));
                }
            }

            if (!ok)
            {
                authFailed = authRequired;
                return false;
            }

            if (sessionKey != null)
            {
                transport.EnableEncryption(sessionKey);
            }

            return true;
        }

        public void ConnectRemote(string address, int port, string pin, QualityPreset initialPreset, bool silentMode = false)
        {
            _transport = OpenTransport(address, port, 6000);
            string hName, hId, devCode, err;
            List<string> mons;
            bool authFailed;

            if (!PerformHandshake(_transport, _config, SessionMode.RemoteDesktop, pin,
                out hName, out hId, out devCode, out mons, out err, out authFailed, silentMode))
            {
                _transport.Dispose();
                _transport = null;
                string msg = string.IsNullOrEmpty(err) ? "Xác thực thất bại." : err;
                if (authFailed) throw new RemoteAuthFailedException(msg);
                throw new InvalidOperationException(msg);
            }

            RemoteHostName = hName;
            RemoteHostId = hId;
            RemoteDeviceCode = devCode;
            RemoteMonitors = mons;
            _running = true;
            _lastStatsTicks = Stopwatch.GetTimestamp();

            ApplyQualityPreset(0, initialPreset, true);

            _recvThread = new Thread(ReceiveLoop) { IsBackground = true, Name = "ClientRecv" };
            _recvThread.Start();

            _pingThread = new Thread(PingLoop) { IsBackground = true, Name = "ClientPing" };
            _pingThread.Start();
        }

        public static QuickSendResult SendPowerCommand(
            AppConfig config,
            string targetAddress,
            int targetPort,
            string pin,
            RemotePowerAction action)
        {
            IRemoteTransport transport = null;
            try
            {
                transport = OpenTransport(targetAddress, targetPort, 5000);
                string hName, hId, devCode, err;
                List<string> mons;
                bool authFailed;

                if (!PerformHandshake(transport, config, SessionMode.QuickCommand, pin,
                    out hName, out hId, out devCode, out mons, out err, out authFailed, true))
                {
                    return new QuickSendResult
                    {
                        Success = false,
                        WrongPinOrAuthRequired = authFailed,
                        ErrorMessage = err,
                        RemoteHostName = hName,
                        RemoteHostId = hId,
                        RemoteDeviceCode = devCode
                    };
                }

                transport.SendPacket(PacketType.PowerCommand, new[] { (byte)action });
                PacketFrame ack = transport.ReceivePacket();
                bool ok = ack != null && ack.Type == PacketType.ChatAck;
                try { transport.SendPacket(PacketType.Disconnect, new byte[0]); } catch { }

                return new QuickSendResult
                {
                    Success = ok,
                    ErrorMessage = ok ? "" : "Không nhận được phản hồi lệnh nguồn.",
                    RemoteHostName = hName,
                    RemoteHostId = hId,
                    RemoteDeviceCode = devCode
                };
            }
            catch (Exception ex)
            {
                return new QuickSendResult { Success = false, ErrorMessage = ex.Message };
            }
            finally
            {
                if (transport != null) transport.Dispose();
            }
        }

        public static QuickSendResult QueryRemoteDeviceInfo(
            AppConfig config,
            string targetAddress,
            int targetPort,
            string pin)
        {
            IRemoteTransport transport = null;
            try
            {
                transport = OpenTransport(targetAddress, targetPort, 5000);
                string hName, hId, devCode, err;
                List<string> mons;
                bool authFailed;

                if (!PerformHandshake(transport, config, SessionMode.QuickCommand, pin,
                    out hName, out hId, out devCode, out mons, out err, out authFailed, true))
                {
                    return new QuickSendResult
                    {
                        Success = false,
                        WrongPinOrAuthRequired = authFailed,
                        ErrorMessage = err,
                        RemoteHostName = hName,
                        RemoteHostId = hId,
                        RemoteDeviceCode = devCode
                    };
                }

                transport.SendPacket(PacketType.DeviceInfoQuery, new byte[0]);
                PacketFrame rep = transport.ReceivePacket();
                if (rep == null || rep.Type != PacketType.DeviceInfoReply)
                {
                    return new QuickSendResult { Success = false, ErrorMessage = "Không đọc được thông tin thiết bị." };
                }

                RemoteDeviceDetails info;
                using (var ms = new MemoryStream(rep.Payload))
                using (var br = new BinaryReader(ms))
                {
                    info = new RemoteDeviceDetails
                    {
                        MachineName = BinaryPacketIO.ReadString(br),
                        DeviceCode = BinaryPacketIO.ReadString(br),
                        OsVersion = BinaryPacketIO.ReadString(br),
                        LanIp = BinaryPacketIO.ReadString(br),
                        MonitorCount = br.ReadInt32(),
                        PrimaryResolution = BinaryPacketIO.ReadString(br),
                        UptimeMinutes = br.ReadInt32(),
                        IsHostApp = br.ReadByte() != 0,
                        MacAddress = (ms.Position < ms.Length) ? NetworkHelpers.NormalizeMacAddress(BinaryPacketIO.ReadString(br)) : ""
                    };
                }
                try { transport.SendPacket(PacketType.Disconnect, new byte[0]); } catch { }

                return new QuickSendResult
                {
                    Success = true,
                    RemoteHostName = hName,
                    RemoteHostId = hId,
                    RemoteDeviceCode = devCode,
                    DeviceDetails = info
                };
            }
            catch (Exception ex)
            {
                return new QuickSendResult { Success = false, ErrorMessage = ex.Message };
            }
            finally
            {
                if (transport != null) transport.Dispose();
            }
        }

        public static SnapshotResult CaptureLanSnapshot(
            AppConfig config,
            string targetAddress,
            int targetPort,
            string pin)
        {
            IRemoteTransport transport = null;
            try
            {
                transport = OpenTransport(targetAddress, targetPort, 4000);
                string hName, hId, devCode, err;
                List<string> mons;
                bool authFailed;

                if (!PerformHandshake(transport, config, SessionMode.QuickCommand, pin,
                    out hName, out hId, out devCode, out mons, out err, out authFailed, true))
                {
                    return new SnapshotResult
                    {
                        Success = false,
                        ErrorMessage = authFailed ? "NEED_PIN:" + err : err
                    };
                }

                transport.SendPacket(PacketType.SnapshotQuery, new byte[0]);
                PacketFrame rep = transport.ReceivePacket();
                if (rep == null || rep.Type != PacketType.SnapshotReply)
                    return new SnapshotResult { Success = false, ErrorMessage = "Không nhận được ảnh chụp màn hình." };

                using (var br = new BinaryReader(new MemoryStream(rep.Payload)))
                {
                    string activeWin = BinaryPacketIO.ReadString(br);
                    int len = br.ReadInt32();
                    byte[] jpeg = len > 0 ? br.ReadBytes(len) : null;
                    try { transport.SendPacket(PacketType.Disconnect, new byte[0]); } catch { }
                    return new SnapshotResult
                    {
                        Success = jpeg != null && jpeg.Length > 0,
                        JpegBytes = jpeg,
                        ActiveWindow = activeWin,
                        CapturedAt = DateTime.Now,
                        ViaCloud = false
                    };
                }
            }
            catch (Exception ex)
            {
                return new SnapshotResult { Success = false, ErrorMessage = ex.Message };
            }
            finally
            {
                if (transport != null) transport.Dispose();
            }
        }

        public static QuickSendResult PushSelfUpdate(
            AppConfig config,
            string targetAddress,
            int targetPort,
            string pin,
            byte[] newClientExeBytes)
        {
            string valErr;
            if (!SelfUpdater.ValidatePeBinary(newClientExeBytes, out valErr))
                return new QuickSendResult { Success = false, ErrorMessage = valErr };

            IRemoteTransport transport = null;
            try
            {
                transport = OpenTransport(targetAddress, targetPort, 6000);
                string hName, hId, devCode, err;
                List<string> mons;
                bool authFailed;

                if (!PerformHandshake(transport, config, SessionMode.QuickCommand, pin,
                    out hName, out hId, out devCode, out mons, out err, out authFailed, true))
                {
                    return new QuickSendResult
                    {
                        Success = false,
                        WrongPinOrAuthRequired = authFailed,
                        ErrorMessage = err,
                        RemoteHostName = hName,
                        RemoteHostId = hId,
                        RemoteDeviceCode = devCode
                    };
                }

                transport.SendPacket(PacketType.SelfUpdatePush, newClientExeBytes);
                PacketFrame ack = transport.ReceivePacket();
                string ackText = "";
                if (ack != null && ack.Type == PacketType.ChatAck && ack.Payload.Length >= 4)
                {
                    using (var br = new BinaryReader(new MemoryStream(ack.Payload)))
                        ackText = BinaryPacketIO.ReadString(br);
                }
                bool ok = ackText == "UPDATE_OK";
                try { transport.SendPacket(PacketType.Disconnect, new byte[0]); } catch { }
                return new QuickSendResult
                {
                    Success = ok,
                    ErrorMessage = ok ? "" : (string.IsNullOrEmpty(ackText) ? "Máy con chưa hỗ trợ nhận cập nhật tự động (cần chép bản v2.3 lần cuối này)." : ackText),
                    RemoteHostName = hName,
                    RemoteHostId = hId,
                    RemoteDeviceCode = devCode
                };
            }
            catch (Exception ex)
            {
                return new QuickSendResult { Success = false, ErrorMessage = ex.Message };
            }
            finally
            {
                if (transport != null) transport.Dispose();
            }
        }

        public static QuickSendResult SendQuickClipboard(
            AppConfig config,
            string targetAddress,
            int targetPort,
            string pin,
            string clipboardText)
        {
            IRemoteTransport transport = null;
            try
            {
                transport = OpenTransport(targetAddress, targetPort, 5000);
                string hName, hId, devCode, err;
                List<string> mons;
                bool authFailed;

                if (!PerformHandshake(transport, config, SessionMode.QuickCommand, pin,
                    out hName, out hId, out devCode, out mons, out err, out authFailed, true))
                {
                    return new QuickSendResult
                    {
                        Success = false,
                        WrongPinOrAuthRequired = authFailed,
                        ErrorMessage = err,
                        RemoteHostName = hName,
                        RemoteHostId = hId,
                        RemoteDeviceCode = devCode
                    };
                }

                transport.SendPacket(PacketType.ClipboardSync, Encoding.UTF8.GetBytes(clipboardText ?? ""));
                PacketFrame ack = transport.ReceivePacket();
                bool ok = ack != null && ack.Type == PacketType.ChatAck;
                try { transport.SendPacket(PacketType.Disconnect, new byte[0]); } catch { }
                return new QuickSendResult { Success = ok, RemoteHostName = hName, RemoteHostId = hId, RemoteDeviceCode = devCode };
            }
            catch (Exception ex)
            {
                return new QuickSendResult { Success = false, ErrorMessage = ex.Message };
            }
            finally
            {
                if (transport != null) transport.Dispose();
            }
        }

        public static QuickSendResult SendQuickMessage(
            AppConfig config,
            string targetAddress,
            int targetPort,
            string pin,
            string messageText,
            string replyAddress)
        {
            IRemoteTransport transport = null;
            try
            {
                transport = OpenTransport(targetAddress, targetPort, 5000);
                string hName, hId, devCode, err;
                List<string> mons;
                bool authFailed;

                if (!PerformHandshake(transport, config, SessionMode.QuickMessage, pin,
                    out hName, out hId, out devCode, out mons, out err, out authFailed))
                {
                    return new QuickSendResult
                    {
                        Success = false,
                        WrongPinOrAuthRequired = authFailed,
                        ErrorMessage = err,
                        RemoteHostName = hName,
                        RemoteHostId = hId,
                        RemoteDeviceCode = devCode
                    };
                }

                string msgId = AppConfig.GenerateId(10);
                using (var ms = new MemoryStream())
                using (var bw = new BinaryWriter(ms))
                {
                    BinaryPacketIO.WriteString(bw, msgId);
                    BinaryPacketIO.WriteString(bw, config.MachineName);
                    BinaryPacketIO.WriteString(bw, config.MachineId);
                    BinaryPacketIO.WriteString(bw, replyAddress ?? NetworkHelpers.GetPrimaryLanIp());
                    bw.Write((ushort)config.Port);
                    bw.Write(DateTime.UtcNow.Ticks);
                    BinaryPacketIO.WriteString(bw, messageText ?? "");
                    transport.SendPacket(PacketType.ChatMessage, ms.ToArray());
                }

                PacketFrame ack = transport.ReceivePacket();
                bool ok = ack != null && ack.Type == PacketType.ChatAck;
                try { transport.SendPacket(PacketType.Disconnect, new byte[0]); } catch { }

                return new QuickSendResult
                {
                    Success = ok,
                    ErrorMessage = ok ? "" : "Không nhận được xác nhận từ máy đích.",
                    RemoteHostName = hName,
                    RemoteHostId = hId,
                    RemoteDeviceCode = devCode
                };
            }
            catch (Exception ex)
            {
                return new QuickSendResult
                {
                    Success = false,
                    ErrorMessage = ex.Message
                };
            }
            finally
            {
                if (transport != null) transport.Dispose();
            }
        }

        public static QuickSendResult SendQuickFile(
            AppConfig config,
            string targetAddress,
            int targetPort,
            string pin,
            string filePath,
            string replyAddress)
        {
            if (!File.Exists(filePath))
                return new QuickSendResult { Success = false, ErrorMessage = "Tệp không tồn tại." };

            var fi = new FileInfo(filePath);
            if (fi.Length > 25 * 1024 * 1024)
                return new QuickSendResult { Success = false, ErrorMessage = "Tệp vượt quá giới hạn 25 MB cho gửi nhanh." };

            IRemoteTransport transport = null;
            try
            {
                byte[] fileBytes = File.ReadAllBytes(filePath);
                transport = OpenTransport(targetAddress, targetPort, 6000);
                string hName, hId, devCode, err;
                List<string> mons;
                bool authFailed;

                if (!PerformHandshake(transport, config, SessionMode.QuickMessage, pin,
                    out hName, out hId, out devCode, out mons, out err, out authFailed))
                {
                    return new QuickSendResult
                    {
                        Success = false,
                        WrongPinOrAuthRequired = authFailed,
                        ErrorMessage = err,
                        RemoteHostName = hName,
                        RemoteHostId = hId,
                        RemoteDeviceCode = devCode
                    };
                }

                string fileId = AppConfig.GenerateId(10);
                using (var ms = new MemoryStream(fileBytes.Length + 256))
                using (var bw = new BinaryWriter(ms))
                {
                    BinaryPacketIO.WriteString(bw, fileId);
                    BinaryPacketIO.WriteString(bw, config.MachineName);
                    BinaryPacketIO.WriteString(bw, config.MachineId);
                    BinaryPacketIO.WriteString(bw, replyAddress ?? NetworkHelpers.GetPrimaryLanIp());
                    bw.Write((ushort)config.Port);
                    BinaryPacketIO.WriteString(bw, fi.Name);
                    bw.Write(fileBytes.Length);
                    bw.Write(fileBytes);
                    transport.SendPacket(PacketType.FileTransfer, ms.ToArray());
                }

                PacketFrame ack = transport.ReceivePacket();
                bool ok = ack != null && ack.Type == PacketType.ChatAck;
                try { transport.SendPacket(PacketType.Disconnect, new byte[0]); } catch { }

                return new QuickSendResult
                {
                    Success = ok,
                    ErrorMessage = ok ? "" : "Không nhận được xác nhận tệp.",
                    RemoteHostName = hName,
                    RemoteHostId = hId,
                    RemoteDeviceCode = devCode
                };
            }
            catch (Exception ex)
            {
                return new QuickSendResult { Success = false, ErrorMessage = ex.Message };
            }
            finally
            {
                if (transport != null) transport.Dispose();
            }
        }

        public void ApplyQualityPreset(int monitorIdx, QualityPreset preset, bool forceFull)
        {
            byte quality = 80;
            byte scale = 100;
            byte fps = 40;
            bool isInternet = IsWebSocket;

            switch (preset)
            {
                case QualityPreset.UltraLan:
                    quality = isInternet ? (byte)70 : (byte)82;
                    scale = isInternet ? (byte)88 : (byte)100;
                    fps = isInternet ? (byte)35 : (byte)45;
                    break;
                case QualityPreset.Balanced:
                    quality = isInternet ? (byte)54 : (byte)70;
                    scale = isInternet ? (byte)76 : (byte)88;
                    fps = isInternet ? (byte)30 : (byte)35;
                    break;
                case QualityPreset.LowBandwidth:
                    quality = isInternet ? (byte)42 : (byte)48;
                    scale = isInternet ? (byte)62 : (byte)65;
                    fps = (byte)24;
                    break;
            }

            SendStreamSettings((byte)monitorIdx, quality, scale, fps, forceFull);
        }

        public void SendStreamSettings(byte monitorIdx, byte quality, byte scalePct, byte maxFps, bool forceFull)
        {
            if (!IsConnected) return;
            try
            {
                byte[] payload = new byte[] { monitorIdx, quality, scalePct, maxFps, (byte)(forceFull ? 1 : 0) };
                _transport.SendPacket(PacketType.StreamSettings, payload);
            }
            catch { }
        }

        public void SetRemoteAudioEnabled(bool enabled)
        {
            if (!IsConnected) return;
            try
            {
                _transport.SendPacket(PacketType.AudioControl, new byte[] { (byte)(enabled ? 1 : 0) });
            }
            catch { }
        }

        public void SendMouse(RemoteMouseEventType evt, ushort nx, ushort ny, short wheelDelta)
        {
            if (!IsConnected) return;
            try
            {
                byte[] payload = new byte[7];
                payload[0] = (byte)evt;
                Buffer.BlockCopy(BitConverter.GetBytes(nx), 0, payload, 1, 2);
                Buffer.BlockCopy(BitConverter.GetBytes(ny), 0, payload, 3, 2);
                Buffer.BlockCopy(BitConverter.GetBytes(wheelDelta), 0, payload, 5, 2);
                _transport.SendPacket(PacketType.MouseEvent, payload);
            }
            catch { }
        }

        public void SendKey(RemoteKeyEventType evt, ushort vk, ushort scan, ushort unicodeChar)
        {
            if (!IsConnected) return;
            try
            {
                byte[] payload = new byte[7];
                payload[0] = (byte)evt;
                Buffer.BlockCopy(BitConverter.GetBytes(vk), 0, payload, 1, 2);
                Buffer.BlockCopy(BitConverter.GetBytes(scan), 0, payload, 3, 2);
                Buffer.BlockCopy(BitConverter.GetBytes(unicodeChar), 0, payload, 5, 2);
                _transport.SendPacket(PacketType.KeyEvent, payload);
            }
            catch { }
        }

        public void SendSpecialAction(RemoteSpecialAction action)
        {
            if (!IsConnected) return;
            try
            {
                _transport.SendPacket(PacketType.SpecialAction, new[] { (byte)action });
            }
            catch { }
        }

        public void PushClipboardToRemote(string text)
        {
            if (!IsConnected || text == null) return;
            try
            {
                _transport.SendPacket(PacketType.ClipboardSync, Encoding.UTF8.GetBytes(text));
            }
            catch { }
        }

        public void PullClipboardFromRemote()
        {
            if (!IsConnected) return;
            try
            {
                _transport.SendPacket(PacketType.ClipboardSync, Encoding.UTF8.GetBytes("__GET_CLIPBOARD__"));
            }
            catch { }
        }

        public void RenderLatestFrame(Graphics g, Rectangle destRect)
        {
            lock (_frameLock)
            {
                if (_canvasBitmap == null) return;
                g.DrawImage(_canvasBitmap, destRect);
            }
        }

        public Size GetCanvasSize()
        {
            lock (_frameLock)
            {
                return _canvasBitmap != null ? _canvasBitmap.Size : Size.Empty;
            }
        }

        private void ReceiveLoop()
        {
            string disconnectReason = "Đã ngắt kết nối.";
            try
            {
                while (_running && _transport != null && _transport.IsConnected)
                {
                    PacketFrame frame = _transport.ReceivePacket();
                    if (frame == null) break;

                    switch (frame.Type)
                    {
                        case PacketType.FrameFull:
                            HandleFullFrame(frame.Payload);
                            break;

                        case PacketType.FrameTiles:
                            HandleTilesFrame(frame.Payload);
                            break;

                        case PacketType.AudioChunk:
                            var audioHandler = AudioChunkReceived;
                            if (audioHandler != null && frame.Payload != null && frame.Payload.Length > 0)
                                audioHandler(frame.Payload);
                            break;

                        case PacketType.Pong:
                            if (frame.Payload.Length >= 8)
                            {
                                long sentMs = BitConverter.ToInt64(frame.Payload, 0);
                                long nowMs = Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency;
                                int rtt = (int)Math.Max(0, nowMs - sentMs);
                                _currentPingMs = rtt;
                            }
                            break;

                        case PacketType.ClipboardSync:
                            string clip = Encoding.UTF8.GetString(frame.Payload);
                            var cbHandler = ClipboardReceived;
                            if (cbHandler != null) cbHandler(clip);
                            break;

                        case PacketType.ChatMessage:
                            using (var br = new BinaryReader(new MemoryStream(frame.Payload)))
                            {
                                string msgId = BinaryPacketIO.ReadString(br);
                                string sName = BinaryPacketIO.ReadString(br);
                                string sId = BinaryPacketIO.ReadString(br);
                                string sAddr = BinaryPacketIO.ReadString(br);
                                int sPort = br.ReadUInt16();
                                br.ReadInt64();
                                string text = BinaryPacketIO.ReadString(br);
                                var ch = ChatReceived;
                                if (ch != null)
                                {
                                    ch(new ChatRecord
                                    {
                                        Id = msgId,
                                        PeerKey = sId,
                                        SenderName = sName,
                                        SenderAddress = sAddr,
                                        SenderPort = sPort,
                                        Text = text,
                                        IsOutgoing = false,
                                        Timestamp = DateTime.Now
                                    });
                                }
                            }
                            break;

                        case PacketType.Disconnect:
                            disconnectReason = "Máy đích đã đóng kết nối.";
                            _running = false;
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                if (_running) disconnectReason = "Mất kết nối: " + ex.Message;
            }
            finally
            {
                _running = false;
                var dh = Disconnected;
                if (dh != null) dh(disconnectReason);
            }
        }

        private void HandleFullFrame(byte[] payload)
        {
            if (payload.Length < 10) return;
            uint frameId = BitConverter.ToUInt32(payload, 0);
            // Send ACK immediately before JPEG decode/blit so WAN RTT pipeline stays full!
            SendAck(frameId);

            int w = BitConverter.ToUInt16(payload, 4);
            int h = BitConverter.ToUInt16(payload, 6);

            using (var ms = new MemoryStream(payload, 9, payload.Length - 9))
            using (var decoded = new Bitmap(ms))
            {
                lock (_frameLock)
                {
                    if (_canvasBitmap == null || _canvasBitmap.Width != w || _canvasBitmap.Height != h)
                    {
                        if (_canvasBitmap != null) _canvasBitmap.Dispose();
                        _canvasBitmap = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
                    }
                    using (var g = Graphics.FromImage(_canvasBitmap))
                    {
                        g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                        g.DrawImageUnscaled(decoded, 0, 0);
                    }
                }
            }

            Interlocked.Increment(ref _framesInWindow);
            var hUpd = FrameUpdated;
            if (hUpd != null) hUpd();
        }

        private void HandleTilesFrame(byte[] payload)
        {
            using (var br = new BinaryReader(new MemoryStream(payload)))
            {
                uint frameId = br.ReadUInt32();
                // Send ACK immediately before JPEG decode/blit so WAN RTT pipeline stays full!
                SendAck(frameId);

                int w = br.ReadUInt16();
                int h = br.ReadUInt16();
                br.ReadByte();
                int tileCount = br.ReadUInt16();

                lock (_frameLock)
                {
                    if (_canvasBitmap == null || _canvasBitmap.Width != w || _canvasBitmap.Height != h)
                    {
                        if (_canvasBitmap != null) _canvasBitmap.Dispose();
                        _canvasBitmap = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
                    }

                    using (var g = Graphics.FromImage(_canvasBitmap))
                    {
                        g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                        for (int i = 0; i < tileCount; i++)
                        {
                            int tx = br.ReadUInt16();
                            int ty = br.ReadUInt16();
                            int tw = br.ReadUInt16();
                            int th = br.ReadUInt16();
                            int len = br.ReadInt32();
                            byte[] jpeg = br.ReadBytes(len);
                            using (var tms = new MemoryStream(jpeg))
                            using (var tileBmp = new Bitmap(tms))
                            {
                                g.DrawImage(tileBmp, tx, ty, tw, th);
                            }
                        }
                    }
                }

                Interlocked.Increment(ref _framesInWindow);
                var hUpd = FrameUpdated;
                if (hUpd != null) hUpd();
            }
        }

        private void SendAck(uint frameId)
        {
            try
            {
                _transport.SendPacket(PacketType.FrameAck, BitConverter.GetBytes(frameId));
            }
            catch { }
        }

        private void PingLoop()
        {
            while (_running && _transport != null && _transport.IsConnected)
            {
                try
                {
                    long nowMs = Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency;
                    _transport.SendPacket(PacketType.Ping, BitConverter.GetBytes(nowMs));

                    long nowTicks = Stopwatch.GetTimestamp();
                    double sec = (double)(nowTicks - _lastStatsTicks) / Stopwatch.Frequency;
                    if (sec >= 1.0)
                    {
                        int frames = Interlocked.Exchange(ref _framesInWindow, 0);
                        long totalBytes = _transport.TotalBytesReceived;
                        long deltaBytes = totalBytes - _lastBytesRead;
                        _lastBytesRead = totalBytes;
                        _lastStatsTicks = nowTicks;

                        _currentFps = (int)Math.Round(frames / sec);
                        _currentKbPerSec = (int)Math.Round((deltaBytes / 1024.0) / sec);

                        Size sz = GetCanvasSize();
                        var sh = StatsUpdated;
                        if (sh != null)
                        {
                            sh(new ConnectionStats
                            {
                                Fps = _currentFps,
                                PingMs = _currentPingMs,
                                KbPerSec = _currentKbPerSec,
                                ScreenWidth = sz.Width,
                                ScreenHeight = sz.Height,
                                IsInternetTunnel = _transport.IsWebSocket
                            });
                        }
                    }
                }
                catch
                {
                    break;
                }
                for (int i = 0; i < 10 && _running; i++) Thread.Sleep(100);
            }
        }

        public void Dispose()
        {
            _running = false;
            try
            {
                if (_transport != null && _transport.IsConnected)
                    _transport.SendPacket(PacketType.Disconnect, new byte[0]);
            }
            catch { }
            try { if (_transport != null) _transport.Dispose(); } catch { }
            lock (_frameLock)
            {
                if (_canvasBitmap != null) { _canvasBitmap.Dispose(); _canvasBitmap = null; }
            }
        }
    }
}
