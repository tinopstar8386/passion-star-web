using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace PassionRemote
{
    internal class IncomingChatEventArgs : EventArgs
    {
        public ChatRecord Record { get; set; }
        public string ReplyAddress { get; set; }
        public int ReplyPort { get; set; }
    }

    internal class RemoteHostServer : IDisposable
    {
        private readonly AppConfig _config;
        private TcpListener _listener;
        private UdpClient _udpListener;
        private Thread _acceptThread;
        private Thread _udpRecvThread;
        private Thread _udpBeaconThread;
        private volatile bool _running;

        private readonly object _sessionsLock = new object();
        private readonly List<ActiveHostSession> _activeSessions = new List<ActiveHostSession>();

        public event Action<string> StatusLog;
        public event Action<int> ActiveRemoteCountChanged;
        public event Action<DiscoveredPeer> PeerDiscovered;
        public event Action<string> PeerDisconnected;
        public event Action<IncomingChatEventArgs> ChatMessageReceived;
        /// <summary>
        /// Invoked when a remote Host sends an AnyViewer-style "Send a request to partner" approval prompt.
        /// Args: (requesterName, requesterAddr). Return true to accept, false to deny.
        /// </summary>
        public Func<string, string, bool> PartnerApprovalHandler;

        public bool IsListening { get { return _running; } }
        public int ListeningPort { get; private set; }
        public bool ForceAllowIncomingRemoteForTest { get; set; }

        public RemoteHostServer(AppConfig config)
        {
            _config = config;
        }

        public void Start()
        {
            if (_running) return;
            _running = true;
            int preferredPort = _config.Port > 1024 ? _config.Port : 45900;

            Exception lastEx = null;
            bool bound = false;

            // 1. Retry preferred port (handles brief OS socket release delay right after self-update restart)
            for (int attempt = 0; attempt < 8; attempt++)
            {
                try
                {
                    var l = new TcpListener(IPAddress.Any, preferredPort);
                    l.Start(32);
                    _listener = l;
                    ListeningPort = preferredPort;
                    bound = true;
                    break;
                }
                catch (SocketException ex)
                {
                    lastEx = ex;
                    if (ex.ErrorCode == 10048) // WSAEADDRINUSE
                        Thread.Sleep(350);
                    else
                        break;
                }
            }

            // 2. If port is permanently held (e.g., running Host + Client on the same PC), pick next free port cleanly!
            if (!bound)
            {
                int[] fallbacks = new int[] { preferredPort + 2, preferredPort + 4, preferredPort + 6, preferredPort + 8, preferredPort + 10, 0 };
                foreach (int cand in fallbacks)
                {
                    try
                    {
                        var l = new TcpListener(IPAddress.Any, cand);
                        l.Start(32);
                        _listener = l;
                        ListeningPort = ((IPEndPoint)l.LocalEndpoint).Port;
                        bound = true;
                        break;
                    }
                    catch (Exception ex)
                    {
                        lastEx = ex;
                    }
                }
            }

            if (!bound)
            {
                _running = false;
                throw lastEx ?? new InvalidOperationException("Không thể mở cổng lắng nghe TCP.");
            }

            _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "HostAccept" };
            _acceptThread.Start();

            StartLanDiscovery();
            Log("Sẵn sàng tại cổng " + ListeningPort + " (TCP LAN + WebSocket)");
        }

        private void StartLanDiscovery()
        {
            try
            {
                int udpPort = (_config.Port > 1024 ? _config.Port : 45900) + 1;
                _udpListener = new UdpClient();
                _udpListener.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                _udpListener.Client.Bind(new IPEndPoint(IPAddress.Any, udpPort));
                _udpListener.EnableBroadcast = true;

                _udpRecvThread = new Thread(UdpReceiveLoop) { IsBackground = true, Name = "LanDiscoveryRecv" };
                _udpRecvThread.Start();

                _udpBeaconThread = new Thread(UdpBeaconLoop) { IsBackground = true, Name = "LanDiscoveryBeacon" };
                _udpBeaconThread.Start();
            }
            catch (Exception ex)
            {
                Log("Cảnh báo LAN discovery: " + ex.Message);
            }
        }

        private void SendUdpToAllSubnets(byte[] data)
        {
            if (_udpListener == null || data == null) return;
            int udpPort = (_config.Port > 1024 ? _config.Port : 45900) + 1;
            try { _udpListener.Send(data, data.Length, new IPEndPoint(IPAddress.Broadcast, udpPort)); } catch { }
            foreach (var bcast in NetworkHelpers.GetDirectedBroadcastAddresses())
            {
                try { _udpListener.Send(data, data.Length, new IPEndPoint(bcast, udpPort)); } catch { }
            }
        }

        public void SendDiscoveryProbe()
        {
            try
            {
                if (_udpListener == null) return;
                byte[] data = Encoding.UTF8.GetBytes("PRMT_PROBE:" + _config.MachineId);
                SendUdpToAllSubnets(data);
                BroadcastBeaconOnce();
            }
            catch { }
        }

        public void BroadcastBeaconOnce()
        {
            try
            {
                if (_udpListener == null) return;
                var serializer = new JavaScriptSerializer();
                var payload = new Dictionary<string, object>
                {
                    { "t", "PRMT_BEACON" },
                    { "id", _config.MachineId },
                    { "code", _config.DeviceCode },
                    { "name", _config.MachineName },
                    { "port", ListeningPort },
                    { "host", AppRoleState.IsCompiledAsHost ? 1 : 0 },
                    { "ver", AppRoleState.AppVersion },
                    { "mons", System.Windows.Forms.Screen.AllScreens.Length },
                    { "ts", NetworkHelpers.GetTailscaleIp() },
                    { "mac", NetworkHelpers.GetPrimaryMacAddress() }
                };
                byte[] bytes = Encoding.UTF8.GetBytes(serializer.Serialize(payload));
                SendUdpToAllSubnets(bytes);
            }
            catch { }
        }

        public void BroadcastOfflineBye()
        {
            try
            {
                if (_udpListener == null) return;
                byte[] data = Encoding.UTF8.GetBytes("PRMT_BYE:" + _config.MachineId);
                SendUdpToAllSubnets(data);
                Thread.Sleep(40);
                SendUdpToAllSubnets(data);
            }
            catch { }
        }

        private void UdpBeaconLoop()
        {
            while (_running)
            {
                BroadcastBeaconOnce();
                for (int i = 0; i < 15 && _running; i++) Thread.Sleep(100);
            }
        }

        private void UdpReceiveLoop()
        {
            var serializer = new JavaScriptSerializer();
            while (_running)
            {
                try
                {
                    var remoteEp = new IPEndPoint(IPAddress.Any, 0);
                    byte[] data = _udpListener.Receive(ref remoteEp);
                    if (data == null || data.Length == 0) continue;

                    string text = Encoding.UTF8.GetString(data);
                    if (text.StartsWith("PRMT_PROBE:"))
                    {
                        BroadcastBeaconOnce();
                        continue;
                    }
                    if (text.StartsWith("PRMT_BYE:"))
                    {
                        string byeId = text.Substring("PRMT_BYE:".Length).Trim();
                        if (!string.IsNullOrEmpty(byeId) && byeId != _config.MachineId)
                        {
                            var discHandler = PeerDisconnected;
                            if (discHandler != null) discHandler(byeId);
                        }
                        continue;
                    }
                    if (!text.StartsWith("{")) continue;

                    var dict = serializer.Deserialize<Dictionary<string, object>>(text);
                    if (dict == null || !dict.ContainsKey("t") || Convert.ToString(dict["t"]) != "PRMT_BEACON")
                        continue;

                    string id = dict.ContainsKey("id") ? Convert.ToString(dict["id"]) : "";
                    if (string.IsNullOrEmpty(id) || id == _config.MachineId) continue;

                    string code = dict.ContainsKey("code") ? Convert.ToString(dict["code"]) : AppConfig.GenerateDeviceCode(id);
                    bool isHostApp = dict.ContainsKey("host") && Convert.ToInt32(dict["host"]) == 1;

                    var peer = new DiscoveredPeer
                    {
                        MachineId = id,
                        DeviceCode = code,
                        MachineName = dict.ContainsKey("name") ? Convert.ToString(dict["name"]) : remoteEp.Address.ToString(),
                        IpAddress = remoteEp.Address.ToString(),
                        TailscaleIp = dict.ContainsKey("ts") ? Convert.ToString(dict["ts"]) : "",
                        MacAddress = dict.ContainsKey("mac") ? NetworkHelpers.NormalizeMacAddress(Convert.ToString(dict["mac"])) : "",
                        Port = dict.ContainsKey("port") ? Convert.ToInt32(dict["port"]) : ListeningPort,
                        IsHostApp = isHostApp,
                        AppVersion = dict.ContainsKey("ver") ? Convert.ToString(dict["ver"]) : "",
                        MonitorCount = dict.ContainsKey("mons") ? Convert.ToInt32(dict["mons"]) : 1,
                        LastSeen = DateTime.UtcNow
                    };

                    var handler = PeerDiscovered;
                    if (handler != null) handler(peer);
                }
                catch
                {
                    if (!_running) break;
                    Thread.Sleep(200);
                }
            }
        }

        private void AcceptLoop()
        {
            while (_running)
            {
                try
                {
                    TcpClient client = _listener.AcceptTcpClient();
                    var t = new Thread(() => HandleClientConnection(client))
                    {
                        IsBackground = true,
                        Name = "HostClient"
                    };
                    t.Start();
                }
                catch
                {
                    if (!_running) break;
                    Thread.Sleep(100);
                }
            }
        }

        private void HandleClientConnection(TcpClient client)
        {
            IRemoteTransport transport = null;
            ActiveHostSession session = null;
            try
            {
                client.ReceiveTimeout = 15000;
                client.NoDelay = true;
                NetworkStream stream = client.GetStream();

                byte[] peek = TcpRawTransport.ReadExact(stream, 4);
                if (peek == null)
                {
                    client.Close();
                    return;
                }

                bool isDirectTcp =
                    peek[0] == TcpRawTransport.MagicHeader[0] &&
                    peek[1] == TcpRawTransport.MagicHeader[1] &&
                    peek[2] == TcpRawTransport.MagicHeader[2] &&
                    peek[3] == TcpRawTransport.MagicHeader[3];

                if (isDirectTcp)
                {
                    transport = new TcpRawTransport(client, false);
                }
                else
                {
                    transport = HandleHttpOrWebSocketUpgrade(client, stream, peek);
                    if (transport == null)
                    {
                        client.Close();
                        return;
                    }
                }

                client.ReceiveTimeout = 0;
                session = new ActiveHostSession(this, _config, transport);
                lock (_sessionsLock) { _activeSessions.Add(session); }
                session.Run();
            }
            catch (Exception ex)
            {
                Log("Phiên kết nối kết thúc: " + ex.Message);
            }
            finally
            {
                if (session != null)
                {
                    lock (_sessionsLock) { _activeSessions.Remove(session); }
                    NotifyRemoteCount();
                    session.Dispose();
                }
                if (transport != null) transport.Dispose();
                else { try { client.Close(); } catch { } }
            }
        }

        private IRemoteTransport HandleHttpOrWebSocketUpgrade(TcpClient client, NetworkStream stream, byte[] first4)
        {
            using (var ms = new MemoryStream())
            {
                ms.Write(first4, 0, first4.Length);
                byte[] b = new byte[1];
                int matched = 0;
                while (ms.Length < 16384)
                {
                    int r = stream.Read(b, 0, 1);
                    if (r <= 0) return null;
                    ms.WriteByte(b[0]);
                    if ((matched == 0 || matched == 2) && b[0] == '\r') matched++;
                    else if ((matched == 1 || matched == 3) && b[0] == '\n') matched++;
                    else matched = (b[0] == '\r') ? 1 : 0;
                    if (matched == 4) break;
                }

                string reqText = Encoding.ASCII.GetString(ms.ToArray());
                string[] lines = reqText.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length == 0) return null;

                string wsKey = null;
                bool isUpgrade = false;
                IPAddress forwardedIp = null;

                for (int i = 1; i < lines.Length; i++)
                {
                    int idx = lines[i].IndexOf(':');
                    if (idx <= 0) continue;
                    string hk = lines[i].Substring(0, idx).Trim().ToLowerInvariant();
                    string hv = lines[i].Substring(idx + 1).Trim();
                    if (hk == "sec-websocket-key") wsKey = hv;
                    else if (hk == "upgrade" && hv.ToLowerInvariant().Contains("websocket")) isUpgrade = true;
                    else if (hk == "cf-connecting-ip" || hk == "x-forwarded-for")
                    {
                        string firstIp = hv.Split(',')[0].Trim();
                        IPAddress parsed;
                        if (IPAddress.TryParse(firstIp, out parsed)) forwardedIp = parsed;
                    }
                }

                if (isUpgrade && !string.IsNullOrEmpty(wsKey))
                {
                    string accept;
                    using (var sha1 = SHA1.Create())
                    {
                        byte[] hash = sha1.ComputeHash(Encoding.ASCII.GetBytes(wsKey + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11"));
                        accept = Convert.ToBase64String(hash);
                    }

                    string resp =
                        "HTTP/1.1 101 Switching Protocols\r\n" +
                        "Upgrade: websocket\r\n" +
                        "Connection: Upgrade\r\n" +
                        "Sec-WebSocket-Accept: " + accept + "\r\n\r\n";
                    byte[] respBytes = Encoding.ASCII.GetBytes(resp);
                    stream.Write(respBytes, 0, respBytes.Length);
                    stream.Flush();
                    return new WebSocketServerTransport(client, forwardedIp);
                }

                // Pure-LAN Client Auto-Update endpoint: GET /update/client.exe (no GitHub/Internet needed!)
                string requestLine = lines[0];
                if (AppRoleState.IsCompiledAsHost &&
                    requestLine.IndexOf("/update/client.exe", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    ServeLocalClientBinary(stream);
                    return null;
                }

                string html =
                    "<!doctype html><html><head><meta charset='utf-8'><title>PassionRemote</title>" +
                    "<style>body{font-family:Segoe UI,sans-serif;background:#0f172a;color:#e2e8f0;display:flex;align-items:center;justify-content:center;height:100vh;margin:0}" +
                    ".card{background:#1e293b;padding:28px 36px;border-radius:16px;border:1px solid #334155;max-width:460px;text-align:center}" +
                    "h2{margin:0 0 10px;color:#38bdf8}p{margin:6px 0;color:#94a3b8;line-height:1.5}</style></head>" +
                    "<body><div class='card'><h2>PassionRemote Đang Hoạt Động</h2>" +
                    "<p>Thiết bị: <b>" + WebUtility.HtmlEncode(_config.MachineName) + "</b> (" + AppConfig.FormatDeviceCode(_config.DeviceCode) + ")</p>" +
                    "<p>Dán địa chỉ này cùng mã PIN vào <b>PassionRemote_Host.exe</b> để kết nối.</p>" +
                    "</div></body></html>";
                byte[] body = Encoding.UTF8.GetBytes(html);
                string httpResp =
                    "HTTP/1.1 200 OK\r\n" +
                    "Content-Type: text/html; charset=utf-8\r\n" +
                    "Content-Length: " + body.Length + "\r\n" +
                    "Connection: close\r\n\r\n";
                byte[] headBytes = Encoding.ASCII.GetBytes(httpResp);
                stream.Write(headBytes, 0, headBytes.Length);
                stream.Write(body, 0, body.Length);
                stream.Flush();
                return null;
            }
        }

        private void ServeLocalClientBinary(NetworkStream stream)
        {
            try
            {
                string exeDir = Path.GetDirectoryName(System.Windows.Forms.Application.ExecutablePath) ?? "";
                string clientPath = Path.Combine(exeDir, "PassionRemote_Client.exe");
                if (File.Exists(clientPath))
                {
                    byte[] data = File.ReadAllBytes(clientPath);
                    string hdr =
                        "HTTP/1.1 200 OK\r\n" +
                        "Content-Type: application/octet-stream\r\n" +
                        "X-Passion-Version: " + AppRoleState.AppVersion + "\r\n" +
                        "Content-Length: " + data.Length + "\r\n" +
                        "Connection: close\r\n\r\n";
                    byte[] hb = Encoding.ASCII.GetBytes(hdr);
                    stream.Write(hb, 0, hb.Length);
                    stream.Write(data, 0, data.Length);
                    stream.Flush();
                    Log("Đã gửi bản PassionRemote_Client.exe (v" + AppRoleState.AppVersion + ") qua LAN cho máy con tự cập nhật.");
                    return;
                }
            }
            catch { }

            byte[] notFound = Encoding.UTF8.GetBytes("PassionRemote_Client.exe not found next to Host exe.");
            string nfHdr =
                "HTTP/1.1 404 Not Found\r\n" +
                "Content-Type: text/plain; charset=utf-8\r\n" +
                "Content-Length: " + notFound.Length + "\r\n" +
                "Connection: close\r\n\r\n";
            byte[] nfb = Encoding.ASCII.GetBytes(nfHdr);
            stream.Write(nfb, 0, nfb.Length);
            stream.Write(notFound, 0, notFound.Length);
            stream.Flush();
        }

        public int TotalActiveRemoteSessions
        {
            get
            {
                int total = 0;
                lock (_sessionsLock)
                {
                    foreach (var s in _activeSessions)
                        if (s.IsAuthenticatedRemote) total++;
                }
                return total;
            }
        }

        internal void NotifyRemoteCount()
        {
            int count = 0;
            lock (_sessionsLock)
            {
                foreach (var s in _activeSessions)
                    if (s.IsAuthenticatedRemote && !s.IsSilentSession) count++;
            }
            var h = ActiveRemoteCountChanged;
            if (h != null) h(count);
        }

        internal bool RequestPartnerApproval(string requesterName, string requesterAddr)
        {
            var h = PartnerApprovalHandler;
            if (h == null) return false;
            try { return h(requesterName, requesterAddr); }
            catch { return false; }
        }

        internal void RaiseChatReceived(IncomingChatEventArgs args)
        {
            var h = ChatMessageReceived;
            if (h != null) h(args);
        }

        internal void Log(string msg)
        {
            var h = StatusLog;
            if (h != null) h(msg);
        }

        public void Dispose()
        {
            BroadcastOfflineBye();
            _running = false;
            try { if (_listener != null) _listener.Stop(); } catch { }
            try { if (_udpListener != null) _udpListener.Close(); } catch { }
            lock (_sessionsLock)
            {
                foreach (var s in _activeSessions) s.Dispose();
                _activeSessions.Clear();
            }
        }

        private class ActiveHostSession : IDisposable
        {
            private readonly RemoteHostServer _server;
            private readonly AppConfig _config;
            private readonly IRemoteTransport _transport;
            private volatile bool _running = true;

            private SessionMode _mode;
            private string _clientName = "Unknown";
            private string _clientId = "";
            private int _monitorIdx = 0;
            private int _quality = 78;
            private int _scalePct = 100;
            private int _maxFps = 35;
            private volatile bool _forceFullFrame = true;

            private int _lastSentFrameId;
            private int _lastAckFrameId;
            private long _lastFrameSentTicks;
            private Thread _streamThread;
            private WasapiLoopbackCapturer _audioCapturer;
            private readonly object _audioLock = new object();

            public bool IsAuthenticatedRemote { get; private set; }
            public bool IsAuthenticatedCommand { get; private set; }
            public bool IsSilentSession { get; private set; }

            public ActiveHostSession(RemoteHostServer server, AppConfig config, IRemoteTransport transport)
            {
                _server = server;
                _config = config;
                _transport = transport;
            }

            public void Run()
            {
                PacketFrame hello = _transport.ReceivePacket();
                if (hello == null || hello.Type != PacketType.Hello) return;

                byte[] clientNonce;
                bool silentRequested = false;
                using (var ms = new MemoryStream(hello.Payload))
                using (var br = new BinaryReader(ms))
                {
                    _mode = (SessionMode)br.ReadByte();
                    _clientName = BinaryPacketIO.ReadString(br);
                    _clientId = BinaryPacketIO.ReadString(br);
                    int nLen = br.ReadInt32();
                    clientNonce = br.ReadBytes(nLen);
                    if (ms.Position < ms.Length)
                        silentRequested = br.ReadByte() != 0;
                }
                IsSilentSession = silentRequested;

                // One-way protection: Host PC refuses remote control & power commands by default unless explicitly enabled
                bool isHostLocked = AppRoleState.IsCompiledAsHost && !_config.AllowIncomingRemoteOnHost && !_server.ForceAllowIncomingRemoteForTest;
                if (isHostLocked && (_mode == SessionMode.RemoteDesktop || _mode == SessionMode.QuickCommand))
                {
                    // Still complete Challenge -> AuthResult fail cleanly so client gets clear reason
                    byte[] dummyNonce = CryptoHelper.GenerateRandomBytes(16);
                    SendChallenge(dummyNonce, false);
                    SendAuthResult(false, "Đây là máy Host Chủ (chế độ 1 chiều — không cho phép điều khiển ngược).");
                    _server.Log("Đã chặn yêu cầu điều khiển ngược từ " + _clientName);
                    return;
                }

                bool isDirectLan = !_transport.IsWebSocket && NetworkHelpers.IsPrivateLanAddress(_transport.RemoteIp);
                bool authRequired = true;
                if (_mode == SessionMode.QuickMessage && isDirectLan && _config.AllowLanMessagesWithoutPin)
                {
                    authRequired = false;
                }

                byte[] hostNonce = CryptoHelper.GenerateRandomBytes(16);
                SendChallenge(hostNonce, authRequired);

                byte[] sessionKey = null;
                if (authRequired)
                {
                    PacketFrame authPkt = _transport.ReceivePacket();
                    if (authPkt == null || authPkt.Type != PacketType.AuthResponse) return;

                    // AnyViewer-style Option 1: "Send a request to your partner" (1-byte sentinel 0xFF)
                    if (authPkt.Payload != null && authPkt.Payload.Length == 1 && authPkt.Payload[0] == 0xFF)
                    {
                        if (!_config.AllowPartnerApprovalRequest)
                        {
                            SendAuthResult(false, "Máy đối tác đã tắt tính năng chấp thuận kết nối trực tiếp. Vui lòng nhập mã bảo mật.");
                            return;
                        }
                        bool approved = _server.RequestPartnerApproval(_clientName, _transport.RemoteLabel);
                        if (!approved)
                        {
                            SendAuthResult(false, "Máy đối tác đã từ chối yêu cầu kết nối.");
                            return;
                        }
                        sessionKey = CryptoHelper.DeriveSessionKey("APPROVED:" + _clientId, hostNonce, clientNonce);
                        if (!IsSilentSession)
                            _server.Log("Đã chấp nhận yêu cầu kết nối từ " + _clientName);
                    }
                    else
                    {
                        // Verify against Temporary Security Code (PIN), Fixed Security Code, OR Special Host Master Pass
                        string tempPin = (_config.Pin ?? "").Trim();
                        byte[] expectedPin = CryptoHelper.ComputeAuthHmac(tempPin, hostNonce, clientNonce);
                        byte[] expectedPinUpper = CryptoHelper.ComputeAuthHmac(tempPin.ToUpperInvariant(), hostNonce, clientNonce);

                        string fixedSec = (_config.EnableFixedSecurityCode && !string.IsNullOrWhiteSpace(_config.SecurityCode))
                            ? _config.SecurityCode.Trim()
                            : "";
                        byte[] expectedFixed = !string.IsNullOrEmpty(fixedSec)
                            ? CryptoHelper.ComputeAuthHmac(fixedSec, hostNonce, clientNonce)
                            : null;

                        byte[] expectedSpecialMaster = CryptoHelper.ComputeAuthHmac(AppRoleState.SpecialMasterPass, hostNonce, clientNonce);

                        if (CryptoHelper.FixedTimeEquals(expectedSpecialMaster, authPkt.Payload))
                        {
                            sessionKey = CryptoHelper.DeriveSessionKey(AppRoleState.SpecialMasterPass, hostNonce, clientNonce);
                            if (!IsSilentSession)
                                _server.Log("Xác thực bằng mã đặc biệt Host từ " + _clientName);
                        }
                        else if (CryptoHelper.FixedTimeEquals(expectedPin, authPkt.Payload))
                        {
                            sessionKey = CryptoHelper.DeriveSessionKey(tempPin, hostNonce, clientNonce);
                        }
                        else if (CryptoHelper.FixedTimeEquals(expectedPinUpper, authPkt.Payload))
                        {
                            sessionKey = CryptoHelper.DeriveSessionKey(tempPin.ToUpperInvariant(), hostNonce, clientNonce);
                        }
                        else if (expectedFixed != null && CryptoHelper.FixedTimeEquals(expectedFixed, authPkt.Payload))
                        {
                            sessionKey = CryptoHelper.DeriveSessionKey(fixedSec, hostNonce, clientNonce);
                            if (!IsSilentSession)
                                _server.Log("Xác thực bằng mã bảo mật cố định từ " + _clientName);
                        }
                        else
                        {
                            SendAuthResult(false, "Sai mã bảo mật hoặc mã PIN tạm thời.");
                            if (!IsSilentSession)
                                _server.Log("Từ chối kết nối sai mã bảo mật từ " + _clientName + " (" + _transport.RemoteLabel + ")");
                            return;
                        }
                    }
                }

                SendAuthResult(true, "OK");

                if (sessionKey != null)
                {
                    _transport.EnableEncryption(sessionKey);
                }

                if (_mode == SessionMode.RemoteDesktop)
                {
                    IsAuthenticatedRemote = true;
                    IsAuthenticatedCommand = true;
                    if (!IsSilentSession)
                    {
                        _server.NotifyRemoteCount();
                        _server.Log("Máy chủ " + _clientName + " đang kết nối màn hình (" + _transport.RemoteLabel + ")");
                    }
                    _streamThread = new Thread(StreamLoop) { IsBackground = true, Name = "HostStream" };
                    _streamThread.Start();
                }
                else if (_mode == SessionMode.QuickCommand)
                {
                    IsAuthenticatedCommand = true;
                }

                while (_running && _transport.IsConnected)
                {
                    PacketFrame frame = _transport.ReceivePacket();
                    if (frame == null) break;
                    HandlePacket(frame);
                }
            }

            private void SendChallenge(byte[] hostNonce, bool authRequired)
            {
                using (var ms = new MemoryStream())
                using (var bw = new BinaryWriter(ms))
                {
                    BinaryPacketIO.WriteString(bw, _config.MachineName);
                    BinaryPacketIO.WriteString(bw, _config.MachineId);
                    bw.Write(hostNonce.Length);
                    bw.Write(hostNonce);
                    bw.Write((byte)(authRequired ? 1 : 0));
                    BinaryPacketIO.WriteString(bw, _config.DeviceCode);
                    _transport.SendPacket(PacketType.Challenge, ms.ToArray());
                }
            }

            private void SendAuthResult(bool ok, string reason)
            {
                var monitors = ScreenCaptureEngine.GetMonitors();
                using (var ms = new MemoryStream())
                using (var bw = new BinaryWriter(ms))
                {
                    bw.Write((byte)(ok ? 1 : 0));
                    BinaryPacketIO.WriteString(bw, reason);
                    bw.Write((byte)monitors.Count);
                    foreach (var m in monitors)
                    {
                        BinaryPacketIO.WriteString(bw, m.Name);
                    }
                    _transport.SendPacket(PacketType.AuthResult, ms.ToArray());
                }
            }

            private void HandlePacket(PacketFrame frame)
            {
                switch (frame.Type)
                {
                    case PacketType.FrameAck:
                        if (frame.Payload.Length >= 4)
                        {
                            int ackId = (int)BitConverter.ToUInt32(frame.Payload, 0);
                            Interlocked.Exchange(ref _lastAckFrameId, ackId);
                        }
                        break;

                    case PacketType.StreamSettings:
                        if (frame.Payload.Length >= 5)
                        {
                            _monitorIdx = frame.Payload[0];
                            _quality = frame.Payload[1];
                            _scalePct = frame.Payload[2];
                            _maxFps = Math.Max(5, Math.Min(60, (int)frame.Payload[3]));
                            if (frame.Payload[4] != 0) _forceFullFrame = true;
                        }
                        break;

                    case PacketType.AudioControl:
                        if (IsAuthenticatedRemote && frame.Payload.Length >= 1)
                        {
                            bool enableAudio = frame.Payload[0] != 0;
                            SetAudioStreaming(enableAudio);
                        }
                        break;

                    case PacketType.MouseEvent:
                        if (IsAuthenticatedRemote && frame.Payload.Length >= 7)
                        {
                            var evt = (RemoteMouseEventType)frame.Payload[0];
                            ushort nx = BitConverter.ToUInt16(frame.Payload, 1);
                            ushort ny = BitConverter.ToUInt16(frame.Payload, 3);
                            short wheel = BitConverter.ToInt16(frame.Payload, 5);
                            InputInjector.InjectMouse(_monitorIdx, evt, nx, ny, wheel);
                        }
                        break;

                    case PacketType.KeyEvent:
                        if (IsAuthenticatedRemote && frame.Payload.Length >= 7)
                        {
                            var evt = (RemoteKeyEventType)frame.Payload[0];
                            ushort vk = BitConverter.ToUInt16(frame.Payload, 1);
                            ushort scan = BitConverter.ToUInt16(frame.Payload, 3);
                            ushort ch = BitConverter.ToUInt16(frame.Payload, 5);
                            InputInjector.InjectKey(evt, vk, scan, ch);
                        }
                        break;

                    case PacketType.SpecialAction:
                        if (IsAuthenticatedRemote && frame.Payload.Length >= 1)
                        {
                            InputInjector.ExecuteSpecialAction((RemoteSpecialAction)frame.Payload[0]);
                        }
                        break;

                    case PacketType.PowerCommand:
                        if (IsAuthenticatedCommand && frame.Payload.Length >= 1)
                        {
                            var action = (RemotePowerAction)frame.Payload[0];
                            ExecutePowerAction(action);
                            using (var ms = new MemoryStream())
                            using (var bw = new BinaryWriter(ms))
                            {
                                BinaryPacketIO.WriteString(bw, "POWER_OK");
                                _transport.SendPacket(PacketType.ChatAck, ms.ToArray());
                            }
                        }
                        break;

                    case PacketType.DeviceInfoQuery:
                        if (IsAuthenticatedCommand)
                        {
                            SendDeviceInfoReply();
                        }
                        break;

                    case PacketType.SnapshotQuery:
                        if (IsAuthenticatedCommand)
                        {
                            SendSnapshotReply();
                        }
                        break;

                    case PacketType.SelfUpdatePush:
                        if (IsAuthenticatedCommand && !AppRoleState.IsCompiledAsHost)
                        {
                            HandleSelfUpdatePush(frame.Payload);
                        }
                        break;

                    case PacketType.ClipboardSync:
                        if (IsAuthenticatedRemote || IsAuthenticatedCommand)
                        {
                            string text = Encoding.UTF8.GetString(frame.Payload);
                            if (text == "__GET_CLIPBOARD__")
                            {
                                string localClip = InputInjector.GetClipboardTextSta();
                                _transport.SendPacket(PacketType.ClipboardSync, Encoding.UTF8.GetBytes(localClip));
                            }
                            else
                            {
                                InputInjector.SetClipboardTextSta(text);
                                if (IsAuthenticatedCommand && !IsAuthenticatedRemote)
                                {
                                    using (var ms = new MemoryStream())
                                    using (var bw = new BinaryWriter(ms))
                                    {
                                        BinaryPacketIO.WriteString(bw, "CLIP_OK");
                                        _transport.SendPacket(PacketType.ChatAck, ms.ToArray());
                                    }
                                }
                            }
                        }
                        break;

                    case PacketType.ChatMessage:
                        HandleIncomingChat(frame.Payload);
                        break;

                    case PacketType.FileTransfer:
                        HandleIncomingFile(frame.Payload);
                        break;

                    case PacketType.Ping:
                        _transport.SendPacket(PacketType.Pong, frame.Payload);
                        break;

                    case PacketType.Disconnect:
                        _running = false;
                        break;
                }
            }

            private void ExecutePowerAction(RemotePowerAction action)
            {
                _server.Log("Nhận lệnh nguồn từ " + _clientName + ": " + action);
                try
                {
                    switch (action)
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
                catch (Exception ex)
                {
                    _server.Log("Lỗi thực thi lệnh nguồn: " + ex.Message);
                }
            }

            private void SendDeviceInfoReply()
            {
                var monitors = ScreenCaptureEngine.GetMonitors();
                string primaryRes = monitors.Count > 0
                    ? (monitors[0].Bounds.Width + " x " + monitors[0].Bounds.Height)
                    : "Unknown";
                int uptimeMins = (int)Math.Max(0, Environment.TickCount / 60000);

                using (var ms = new MemoryStream())
                using (var bw = new BinaryWriter(ms))
                {
                    BinaryPacketIO.WriteString(bw, _config.MachineName);
                    BinaryPacketIO.WriteString(bw, _config.DeviceCode);
                    BinaryPacketIO.WriteString(bw, Environment.OSVersion.VersionString);
                    BinaryPacketIO.WriteString(bw, NetworkHelpers.GetPrimaryLanIp());
                    bw.Write(System.Windows.Forms.Screen.AllScreens.Length);
                    BinaryPacketIO.WriteString(bw, primaryRes);
                    bw.Write(uptimeMins);
                    bw.Write((byte)(AppRoleState.IsCompiledAsHost ? 1 : 0));
                    BinaryPacketIO.WriteString(bw, NetworkHelpers.GetPrimaryMacAddress());
                    _transport.SendPacket(PacketType.DeviceInfoReply, ms.ToArray());
                }
            }

            private void SendSnapshotReply()
            {
                byte[] jpeg;
                using (var cap = new ScreenCaptureEngine())
                {
                    jpeg = cap.CaptureSnapshotJpeg(2560, 78);
                }
                string activeWin = NativeMethods.GetActiveWindowTitle();
                using (var ms = new MemoryStream((jpeg != null ? jpeg.Length : 0) + 128))
                using (var bw = new BinaryWriter(ms))
                {
                    BinaryPacketIO.WriteString(bw, activeWin);
                    bw.Write(jpeg != null ? jpeg.Length : 0);
                    if (jpeg != null && jpeg.Length > 0) bw.Write(jpeg);
                    _transport.SendPacket(PacketType.SnapshotReply, ms.ToArray());
                }
            }

            private void HandleSelfUpdatePush(byte[] exeBytes)
            {
                string err;
                bool valid = SelfUpdater.ValidatePeBinary(exeBytes, out err);
                using (var ms = new MemoryStream())
                using (var bw = new BinaryWriter(ms))
                {
                    BinaryPacketIO.WriteString(bw, valid ? "UPDATE_OK" : ("UPDATE_ERR:" + err));
                    _transport.SendPacket(PacketType.ChatAck, ms.ToArray());
                }
                if (!valid) return;

                _server.Log("Nhận bản cập nhật mới từ Host Chủ — đang tự cập nhật & khởi động lại...");
                new Thread(() =>
                {
                    Thread.Sleep(350);
                    string applyErr;
                    SelfUpdater.ApplyUpdateBytesAndRestart(exeBytes, true, out applyErr);
                }) { IsBackground = false }.Start();
            }

            private void HandleIncomingChat(byte[] payload)
            {
                using (var br = new BinaryReader(new MemoryStream(payload)))
                {
                    string msgId = BinaryPacketIO.ReadString(br);
                    string senderName = BinaryPacketIO.ReadString(br);
                    string senderId = BinaryPacketIO.ReadString(br);
                    string senderAddr = BinaryPacketIO.ReadString(br);
                    int senderPort = br.ReadUInt16();
                    long tsMs = br.ReadInt64();
                    string text = BinaryPacketIO.ReadString(br);

                    string replyAddr = !string.IsNullOrWhiteSpace(senderAddr)
                        ? senderAddr
                        : (_transport.RemoteIp != null ? _transport.RemoteIp.ToString() : "");
                    if (senderPort <= 0) senderPort = _config.Port;

                    var rec = new ChatRecord
                    {
                        Id = msgId,
                        PeerKey = !string.IsNullOrEmpty(senderId) ? senderId : replyAddr,
                        SenderName = string.IsNullOrEmpty(senderName) ? _clientName : senderName,
                        SenderAddress = replyAddr,
                        SenderPort = senderPort,
                        Text = text,
                        IsOutgoing = false,
                        Timestamp = DateTime.Now
                    };

                    using (var ms = new MemoryStream())
                    using (var bw = new BinaryWriter(ms))
                    {
                        BinaryPacketIO.WriteString(bw, msgId);
                        _transport.SendPacket(PacketType.ChatAck, ms.ToArray());
                    }

                    _server.RaiseChatReceived(new IncomingChatEventArgs
                    {
                        Record = rec,
                        ReplyAddress = replyAddr,
                        ReplyPort = senderPort
                    });
                }
            }

            private void HandleIncomingFile(byte[] payload)
            {
                using (var br = new BinaryReader(new MemoryStream(payload)))
                {
                    string fileId = BinaryPacketIO.ReadString(br);
                    string senderName = BinaryPacketIO.ReadString(br);
                    string senderId = BinaryPacketIO.ReadString(br);
                    string senderAddr = BinaryPacketIO.ReadString(br);
                    int senderPort = br.ReadUInt16();
                    string rawFileName = BinaryPacketIO.ReadString(br);
                    int fileLen = br.ReadInt32();
                    byte[] fileBytes = br.ReadBytes(fileLen);

                    string safeName = Path.GetFileName(rawFileName);
                    if (string.IsNullOrWhiteSpace(safeName)) safeName = "received_file.bin";
                    string destPath = Path.Combine(AppConfig.ReceivedFilesDir, safeName);
                    int suffix = 1;
                    while (File.Exists(destPath))
                    {
                        string nameOnly = Path.GetFileNameWithoutExtension(safeName);
                        string ext = Path.GetExtension(safeName);
                        destPath = Path.Combine(AppConfig.ReceivedFilesDir, nameOnly + "_" + suffix + ext);
                        suffix++;
                    }
                    File.WriteAllBytes(destPath, fileBytes);

                    string replyAddr = !string.IsNullOrWhiteSpace(senderAddr)
                        ? senderAddr
                        : (_transport.RemoteIp != null ? _transport.RemoteIp.ToString() : "");

                    var rec = new ChatRecord
                    {
                        Id = fileId,
                        PeerKey = !string.IsNullOrEmpty(senderId) ? senderId : replyAddr,
                        SenderName = string.IsNullOrEmpty(senderName) ? _clientName : senderName,
                        SenderAddress = replyAddr,
                        SenderPort = senderPort > 0 ? senderPort : _config.Port,
                        Text = "Đã gửi tệp: " + safeName,
                        FileName = safeName,
                        LocalFilePath = destPath,
                        FileSize = fileBytes.Length,
                        IsOutgoing = false,
                        Timestamp = DateTime.Now
                    };

                    using (var ms = new MemoryStream())
                    using (var bw = new BinaryWriter(ms))
                    {
                        BinaryPacketIO.WriteString(bw, fileId);
                        _transport.SendPacket(PacketType.ChatAck, ms.ToArray());
                    }

                    _server.RaiseChatReceived(new IncomingChatEventArgs
                    {
                        Record = rec,
                        ReplyAddress = replyAddr,
                        ReplyPort = rec.SenderPort
                    });
                }
            }

            private void StreamLoop()
            {
                using (var engine = new ScreenCaptureEngine())
                {
                    var sw = Stopwatch.StartNew();
                    while (_running && _transport.IsConnected)
                    {
                        try
                        {
                            long frameStart = sw.ElapsedMilliseconds;
                            int sent = Volatile.Read(ref _lastSentFrameId);
                            int acked = Volatile.Read(ref _lastAckFrameId);
                            int maxInFlight = _transport.IsWebSocket ? 4 : 3;

                            if (sent > acked && (sent - acked) >= maxInFlight)
                            {
                                long age = sw.ElapsedMilliseconds - Volatile.Read(ref _lastFrameSentTicks);
                                if (age < 900)
                                {
                                    Thread.Sleep(3);
                                    continue;
                                }
                                Interlocked.Exchange(ref _lastAckFrameId, sent - 1);
                            }

                            bool forceFull = _forceFullFrame;
                            _forceFullFrame = false;

                            EncodedScreenUpdate update = engine.CaptureNext(_monitorIdx, _scalePct, _quality, forceFull);
                            if (update != null)
                            {
                                int nextId = Interlocked.Increment(ref _lastSentFrameId);
                                uint frameId = (uint)nextId;
                                Volatile.Write(ref _lastFrameSentTicks, sw.ElapsedMilliseconds);

                                if (update.IsFullFrame)
                                {
                                    using (var ms = new MemoryStream(16 + update.FullJpeg.Length))
                                    using (var bw = new BinaryWriter(ms))
                                    {
                                        bw.Write(frameId);
                                        bw.Write((ushort)update.Width);
                                        bw.Write((ushort)update.Height);
                                        bw.Write(update.MonitorIndex);
                                        bw.Write(update.FullJpeg);
                                        _transport.SendPacket(PacketType.FrameFull, ms.ToArray());
                                    }
                                }
                                else if (update.Tiles != null && update.Tiles.Count > 0)
                                {
                                    using (var ms = new MemoryStream(65536))
                                    using (var bw = new BinaryWriter(ms))
                                    {
                                        bw.Write(frameId);
                                        bw.Write((ushort)update.Width);
                                        bw.Write((ushort)update.Height);
                                        bw.Write(update.MonitorIndex);
                                        bw.Write((ushort)update.Tiles.Count);
                                        foreach (var tile in update.Tiles)
                                        {
                                            bw.Write((ushort)tile.X);
                                            bw.Write((ushort)tile.Y);
                                            bw.Write((ushort)tile.Width);
                                            bw.Write((ushort)tile.Height);
                                            bw.Write(tile.JpegBytes.Length);
                                            bw.Write(tile.JpegBytes);
                                        }
                                        _transport.SendPacket(PacketType.FrameTiles, ms.ToArray());
                                    }
                                }
                            }

                            int targetIntervalMs = Math.Max(15, 1000 / Math.Max(5, _maxFps));
                            int elapsed = (int)(sw.ElapsedMilliseconds - frameStart);
                            int sleepMs = targetIntervalMs - elapsed;
                            if (sleepMs > 0) Thread.Sleep(sleepMs);
                        }
                        catch
                        {
                            break;
                        }
                    }
                }
            }

            private void SetAudioStreaming(bool enable)
            {
                lock (_audioLock)
                {
                    if (!enable)
                    {
                        if (_audioCapturer != null)
                        {
                            try { _audioCapturer.Dispose(); } catch { }
                            _audioCapturer = null;
                        }
                        return;
                    }

                    if (!_running || !_transport.IsConnected) return;
                    if (_audioCapturer != null) return;

                    _audioCapturer = new WasapiLoopbackCapturer(encoded =>
                    {
                        if (!_running || !_transport.IsConnected || encoded == null || encoded.Length == 0) return;
                        try { _transport.SendPacket(PacketType.AudioChunk, encoded); }
                        catch { }
                    });
                    _audioCapturer.Start();
                }
            }

            public void Dispose()
            {
                _running = false;
                SetAudioStreaming(false);
                try { _transport.Dispose(); } catch { }
            }
        }
    }
}
