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
        public event Action<IncomingChatEventArgs> ChatMessageReceived;

        public bool IsListening { get { return _running; } }
        public int ListeningPort { get; private set; }

        public RemoteHostServer(AppConfig config)
        {
            _config = config;
        }

        public void Start()
        {
            if (_running) return;
            _running = true;
            ListeningPort = _config.Port;

            _listener = new TcpListener(IPAddress.Any, ListeningPort);
            _listener.Start(32);

            _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "HostAccept" };
            _acceptThread.Start();

            StartLanDiscovery();
            Log("Host sẵn sàng tại cổng " + ListeningPort + " (TCP trực tiếp + WebSocket)");
        }

        private void StartLanDiscovery()
        {
            try
            {
                int udpPort = ListeningPort + 1;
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

        public void SendDiscoveryProbe()
        {
            try
            {
                if (_udpListener == null) return;
                byte[] data = Encoding.UTF8.GetBytes("PRMT_PROBE:" + _config.MachineId);
                _udpListener.Send(data, data.Length, new IPEndPoint(IPAddress.Broadcast, ListeningPort + 1));
                BroadcastBeaconOnce();
            }
            catch { }
        }

        private void BroadcastBeaconOnce()
        {
            try
            {
                if (_udpListener == null) return;
                var serializer = new JavaScriptSerializer();
                var payload = new Dictionary<string, object>
                {
                    { "t", "PRMT_BEACON" },
                    { "id", _config.MachineId },
                    { "name", _config.MachineName },
                    { "port", ListeningPort },
                    { "ts", NetworkHelpers.GetTailscaleIp() }
                };
                byte[] bytes = Encoding.UTF8.GetBytes(serializer.Serialize(payload));
                _udpListener.Send(bytes, bytes.Length, new IPEndPoint(IPAddress.Broadcast, ListeningPort + 1));
            }
            catch { }
        }

        private void UdpBeaconLoop()
        {
            while (_running)
            {
                BroadcastBeaconOnce();
                for (int i = 0; i < 30 && _running; i++) Thread.Sleep(100);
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
                    if (!text.StartsWith("{")) continue;

                    var dict = serializer.Deserialize<Dictionary<string, object>>(text);
                    if (dict == null || !dict.ContainsKey("t") || Convert.ToString(dict["t"]) != "PRMT_BEACON")
                        continue;

                    string id = dict.ContainsKey("id") ? Convert.ToString(dict["id"]) : "";
                    if (string.IsNullOrEmpty(id) || id == _config.MachineId) continue;

                    var peer = new DiscoveredPeer
                    {
                        MachineId = id,
                        MachineName = dict.ContainsKey("name") ? Convert.ToString(dict["name"]) : remoteEp.Address.ToString(),
                        IpAddress = remoteEp.Address.ToString(),
                        TailscaleIp = dict.ContainsKey("ts") ? Convert.ToString(dict["ts"]) : "",
                        Port = dict.ContainsKey("port") ? Convert.ToInt32(dict["port"]) : ListeningPort,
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
                    // Treat as HTTP / WebSocket upgrade
                    transport = HandleHttpOrWebSocketUpgrade(client, stream, peek);
                    if (transport == null)
                    {
                        client.Close();
                        return;
                    }
                }

                client.ReceiveTimeout = 0; // Streaming mode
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
            // Read HTTP headers up to 16KB until \r\n\r\n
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

                // Normal browser visit -> friendly status page
                string html =
                    "<!doctype html><html><head><meta charset='utf-8'><title>PassionRemote Host</title>" +
                    "<style>body{font-family:Segoe UI,sans-serif;background:#0f172a;color:#e2e8f0;display:flex;align-items:center;justify-content:center;height:100vh;margin:0}" +
                    ".card{background:#1e293b;padding:28px 36px;border-radius:16px;border:1px solid #334155;max-width:460px;text-align:center}" +
                    "h2{margin:0 0 10px;color:#38bdf8}p{margin:6px 0;color:#94a3b8;line-height:1.5}</style></head>" +
                    "<body><div class='card'><h2>PassionRemote Đang Hoạt Động</h2>" +
                    "<p>Máy chủ: <b>" + WebUtility.HtmlEncode(_config.MachineName) + "</b></p>" +
                    "<p>Hãy dán địa chỉ này cùng mã PIN vào ứng dụng <b>PassionRemote.exe</b> để kết nối điều khiển hoặc gửi tin nhắn.</p>" +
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

        internal void NotifyRemoteCount()
        {
            int count = 0;
            lock (_sessionsLock)
            {
                foreach (var s in _activeSessions)
                    if (s.IsAuthenticatedRemote) count++;
            }
            var h = ActiveRemoteCountChanged;
            if (h != null) h(count);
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

            public bool IsAuthenticatedRemote { get; private set; }

            public ActiveHostSession(RemoteHostServer server, AppConfig config, IRemoteTransport transport)
            {
                _server = server;
                _config = config;
                _transport = transport;
            }

            public void Run()
            {
                // 1. Expect Hello
                PacketFrame hello = _transport.ReceivePacket();
                if (hello == null || hello.Type != PacketType.Hello) return;

                byte[] clientNonce;
                using (var br = new BinaryReader(new MemoryStream(hello.Payload)))
                {
                    _mode = (SessionMode)br.ReadByte();
                    _clientName = BinaryPacketIO.ReadString(br);
                    _clientId = BinaryPacketIO.ReadString(br);
                    int nLen = br.ReadInt32();
                    clientNonce = br.ReadBytes(nLen);
                }

                // Determine if PIN is required
                bool isDirectLan = !_transport.IsWebSocket && NetworkHelpers.IsPrivateLanAddress(_transport.RemoteIp);
                bool authRequired = true;
                if (_mode == SessionMode.QuickMessage && isDirectLan && _config.AllowLanMessagesWithoutPin)
                {
                    authRequired = false;
                }

                byte[] hostNonce = CryptoHelper.GenerateRandomBytes(16);

                // 2. Send Challenge
                using (var ms = new MemoryStream())
                using (var bw = new BinaryWriter(ms))
                {
                    BinaryPacketIO.WriteString(bw, _config.MachineName);
                    BinaryPacketIO.WriteString(bw, _config.MachineId);
                    bw.Write(hostNonce.Length);
                    bw.Write(hostNonce);
                    bw.Write((byte)(authRequired ? 1 : 0));
                    _transport.SendPacket(PacketType.Challenge, ms.ToArray());
                }

                // 3. Verify AuthResponse if required
                byte[] sessionKey = null;
                if (authRequired)
                {
                    PacketFrame authPkt = _transport.ReceivePacket();
                    if (authPkt == null || authPkt.Type != PacketType.AuthResponse) return;

                    byte[] expected = CryptoHelper.ComputeAuthHmac(_config.Pin, hostNonce, clientNonce);
                    if (!CryptoHelper.FixedTimeEquals(expected, authPkt.Payload))
                    {
                        SendAuthResult(false, "Sai mã PIN kết nối");
                        _server.Log("Từ chối kết nối sai PIN từ " + _clientName + " (" + _transport.RemoteLabel + ")");
                        return;
                    }
                    sessionKey = CryptoHelper.DeriveSessionKey(_config.Pin, hostNonce, clientNonce);
                }

                SendAuthResult(true, "OK");

                // Enable AES-256 session encryption right after AuthResult!
                if (sessionKey != null)
                {
                    _transport.EnableEncryption(sessionKey);
                }

                if (_mode == SessionMode.RemoteDesktop)
                {
                    IsAuthenticatedRemote = true;
                    _server.NotifyRemoteCount();
                    _server.Log("Đã kết nối Remote từ " + _clientName + " (" + _transport.RemoteLabel + ")");
                    _streamThread = new Thread(StreamLoop) { IsBackground = true, Name = "HostStream" };
                    _streamThread.Start();
                }

                // 4. Receive Loop
                while (_running && _transport.IsConnected)
                {
                    PacketFrame frame = _transport.ReceivePacket();
                    if (frame == null) break;
                    HandlePacket(frame);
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

                    case PacketType.ClipboardSync:
                        if (IsAuthenticatedRemote)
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

                    // Send ChatAck immediately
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

                            // ACK pacing: max 2 frames in-flight so latency never builds up
                            if (sent > acked && (sent - acked) >= 2)
                            {
                                long age = sw.ElapsedMilliseconds - Volatile.Read(ref _lastFrameSentTicks);
                                if (age < 1200)
                                {
                                    Thread.Sleep(5);
                                    continue;
                                }
                                // Stale ack timeout -> allow recovery frame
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

            public void Dispose()
            {
                _running = false;
                try { _transport.Dispose(); } catch { }
            }
        }
    }
}
