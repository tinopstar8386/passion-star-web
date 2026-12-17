using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PassionRemote
{
    internal class PacketFrame
    {
        public PacketType Type { get; set; }
        public byte[] Payload { get; set; }
    }

    internal static class CryptoHelper
    {
        public static byte[] GenerateRandomBytes(int count)
        {
            byte[] buf = new byte[count];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(buf);
            }
            return buf;
        }

        public static byte[] ComputeAuthHmac(string pin, byte[] hostNonce, byte[] clientNonce)
        {
            byte[] key = Encoding.UTF8.GetBytes(pin ?? "");
            byte[] msg = new byte[hostNonce.Length + clientNonce.Length];
            Buffer.BlockCopy(hostNonce, 0, msg, 0, hostNonce.Length);
            Buffer.BlockCopy(clientNonce, 0, msg, hostNonce.Length, clientNonce.Length);
            using (var hmac = new HMACSHA256(key))
            {
                return hmac.ComputeHash(msg);
            }
        }

        public static byte[] DeriveSessionKey(string pin, byte[] hostNonce, byte[] clientNonce)
        {
            byte[] key = Encoding.UTF8.GetBytes("PRMT-AES256:" + (pin ?? ""));
            byte[] msg = new byte[hostNonce.Length + clientNonce.Length];
            Buffer.BlockCopy(hostNonce, 0, msg, 0, hostNonce.Length);
            Buffer.BlockCopy(clientNonce, 0, msg, hostNonce.Length, clientNonce.Length);
            using (var hmac = new HMACSHA256(key))
            {
                return hmac.ComputeHash(msg); // 32 bytes for AES-256
            }
        }

        public static bool FixedTimeEquals(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        public static byte[] EncryptAes(byte[] key, byte[] plaintext)
        {
            using (var aes = new AesCryptoServiceProvider())
            {
                aes.KeySize = 256;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = key;
                aes.GenerateIV();

                using (var ms = new MemoryStream())
                {
                    ms.Write(aes.IV, 0, 16);
                    using (var cs = new CryptoStream(ms, aes.CreateEncryptor(), CryptoStreamMode.Write))
                    {
                        cs.Write(plaintext, 0, plaintext.Length);
                        cs.FlushFinalBlock();
                    }
                    return ms.ToArray();
                }
            }
        }

        public static byte[] DecryptAes(byte[] key, byte[] ciphertext)
        {
            if (ciphertext == null || ciphertext.Length < 17)
                throw new CryptographicException("Invalid encrypted packet length");

            byte[] iv = new byte[16];
            Buffer.BlockCopy(ciphertext, 0, iv, 0, 16);

            using (var aes = new AesCryptoServiceProvider())
            {
                aes.KeySize = 256;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = key;
                aes.IV = iv;

                using (var ms = new MemoryStream())
                {
                    using (var cs = new CryptoStream(ms, aes.CreateDecryptor(), CryptoStreamMode.Write))
                    {
                        cs.Write(ciphertext, 16, ciphertext.Length - 16);
                        cs.FlushFinalBlock();
                    }
                    return ms.ToArray();
                }
            }
        }
    }

    internal interface IRemoteTransport : IDisposable
    {
        bool IsConnected { get; }
        bool IsWebSocket { get; }
        string RemoteLabel { get; }
        IPAddress RemoteIp { get; }
        void EnableEncryption(byte[] sessionKey);
        void SendPacket(PacketType type, byte[] payload);
        PacketFrame ReceivePacket();
        long TotalBytesSent { get; }
        long TotalBytesReceived { get; }
    }

    internal abstract class EncryptedTransportBase : IRemoteTransport
    {
        protected readonly object SendLock = new object();
        protected byte[] SessionKey;
        protected long _bytesSent;
        protected long _bytesReceived;

        public abstract bool IsConnected { get; }
        public abstract bool IsWebSocket { get; }
        public string RemoteLabel { get; protected set; }
        public IPAddress RemoteIp { get; protected set; }
        public long TotalBytesSent { get { return Interlocked.Read(ref _bytesSent); } }
        public long TotalBytesReceived { get { return Interlocked.Read(ref _bytesReceived); } }

        public void EnableEncryption(byte[] sessionKey)
        {
            SessionKey = sessionKey;
        }

        public void SendPacket(PacketType type, byte[] payload)
        {
            if (payload == null) payload = new byte[0];
            byte[] raw = new byte[1 + payload.Length];
            raw[0] = (byte)type;
            if (payload.Length > 0)
                Buffer.BlockCopy(payload, 0, raw, 1, payload.Length);

            byte[] wire = (SessionKey != null) ? CryptoHelper.EncryptAes(SessionKey, raw) : raw;
            lock (SendLock)
            {
                SendRawMessage(wire);
                Interlocked.Add(ref _bytesSent, wire.Length + 4);
            }
        }

        public PacketFrame ReceivePacket()
        {
            byte[] wire = ReceiveRawMessage();
            if (wire == null || wire.Length == 0) return null;
            Interlocked.Add(ref _bytesReceived, wire.Length + 4);

            byte[] raw = (SessionKey != null) ? CryptoHelper.DecryptAes(SessionKey, wire) : wire;
            if (raw.Length < 1) return null;

            byte[] payload = new byte[raw.Length - 1];
            if (payload.Length > 0)
                Buffer.BlockCopy(raw, 1, payload, 0, payload.Length);

            return new PacketFrame
            {
                Type = (PacketType)raw[0],
                Payload = payload
            };
        }

        protected abstract void SendRawMessage(byte[] data);
        protected abstract byte[] ReceiveRawMessage();
        public abstract void Dispose();
    }

    internal class TcpRawTransport : EncryptedTransportBase
    {
        public static readonly byte[] MagicHeader = new byte[] { 0x50, 0x52, 0x4D, 0x54 }; // "PRMT"
        private const int MaxPacketBytes = 32 * 1024 * 1024; // 32 MB

        private readonly TcpClient _client;
        private readonly NetworkStream _stream;
        private bool _disposed;

        public TcpRawTransport(TcpClient client, bool sendMagic)
        {
            _client = client;
            _client.NoDelay = true;
            _client.ReceiveBufferSize = 262144;
            _client.SendBufferSize = 262144;
            _stream = client.GetStream();

            var ep = client.Client.RemoteEndPoint as IPEndPoint;
            if (ep != null)
            {
                RemoteIp = ep.Address;
                RemoteLabel = ep.Address.ToString() + ":" + ep.Port;
            }
            else
            {
                RemoteLabel = "TCP";
            }

            if (sendMagic)
            {
                _stream.Write(MagicHeader, 0, 4);
                _stream.Flush();
            }
        }

        public override bool IsConnected
        {
            get { return !_disposed && _client != null && _client.Connected; }
        }

        public override bool IsWebSocket { get { return false; } }

        protected override void SendRawMessage(byte[] data)
        {
            if (_disposed) throw new ObjectDisposedException("TcpRawTransport");
            int len = data.Length;
            byte[] header = new byte[4];
            header[0] = (byte)(len >> 24);
            header[1] = (byte)(len >> 16);
            header[2] = (byte)(len >> 8);
            header[3] = (byte)(len & 0xFF);
            _stream.Write(header, 0, 4);
            _stream.Write(data, 0, len);
        }

        protected override byte[] ReceiveRawMessage()
        {
            byte[] header = ReadExact(_stream, 4);
            if (header == null) return null;
            int len = (header[0] << 24) | (header[1] << 16) | (header[2] << 8) | header[3];
            if (len <= 0 || len > MaxPacketBytes)
                throw new IOException("Invalid TCP frame length: " + len);
            return ReadExact(_stream, len);
        }

        public static byte[] ReadExact(Stream stream, int count)
        {
            byte[] buf = new byte[count];
            int offset = 0;
            while (offset < count)
            {
                int read = stream.Read(buf, offset, count - offset);
                if (read <= 0) return null;
                offset += read;
            }
            return buf;
        }

        public override void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _stream.Dispose(); } catch { }
            try { _client.Close(); } catch { }
        }
    }

    internal class WebSocketServerTransport : EncryptedTransportBase
    {
        private const int MaxPacketBytes = 32 * 1024 * 1024;
        private readonly TcpClient _client;
        private readonly NetworkStream _stream;
        private bool _disposed;

        public WebSocketServerTransport(TcpClient client, IPAddress forwardedIp)
        {
            _client = client;
            _client.NoDelay = true;
            _client.ReceiveBufferSize = 262144;
            _client.SendBufferSize = 262144;
            _stream = client.GetStream();

            var ep = client.Client.RemoteEndPoint as IPEndPoint;
            RemoteIp = forwardedIp ?? (ep != null ? ep.Address : IPAddress.Loopback);
            RemoteLabel = "WS:" + RemoteIp;
        }

        public override bool IsConnected
        {
            get { return !_disposed && _client != null && _client.Connected; }
        }

        public override bool IsWebSocket { get { return true; } }

        protected override void SendRawMessage(byte[] data)
        {
            SendWsFrame(0x82, data); // FIN + Binary opcode
        }

        private void SendWsFrame(byte firstByte, byte[] data)
        {
            if (_disposed) throw new ObjectDisposedException("WebSocketServerTransport");
            int len = data != null ? data.Length : 0;

            using (var ms = new MemoryStream(10 + len))
            {
                ms.WriteByte(firstByte);
                if (len < 126)
                {
                    ms.WriteByte((byte)len);
                }
                else if (len <= 65535)
                {
                    ms.WriteByte(126);
                    ms.WriteByte((byte)(len >> 8));
                    ms.WriteByte((byte)(len & 0xFF));
                }
                else
                {
                    ms.WriteByte(127);
                    ulong ulen = (ulong)len;
                    for (int i = 7; i >= 0; i--)
                        ms.WriteByte((byte)((ulen >> (i * 8)) & 0xFF));
                }

                if (len > 0) ms.Write(data, 0, len);
                byte[] buf = ms.ToArray();
                _stream.Write(buf, 0, buf.Length);
            }
        }

        protected override byte[] ReceiveRawMessage()
        {
            using (var messageBuffer = new MemoryStream())
            {
                while (true)
                {
                    byte[] h2 = TcpRawTransport.ReadExact(_stream, 2);
                    if (h2 == null) return null;

                    bool fin = (h2[0] & 0x80) != 0;
                    int opcode = h2[0] & 0x0F;
                    bool masked = (h2[1] & 0x80) != 0;
                    ulong payloadLen = (ulong)(h2[1] & 0x7F);

                    if (payloadLen == 126)
                    {
                        byte[] ext = TcpRawTransport.ReadExact(_stream, 2);
                        if (ext == null) return null;
                        payloadLen = (ulong)((ext[0] << 8) | ext[1]);
                    }
                    else if (payloadLen == 127)
                    {
                        byte[] ext = TcpRawTransport.ReadExact(_stream, 8);
                        if (ext == null) return null;
                        payloadLen = 0;
                        for (int i = 0; i < 8; i++) payloadLen = (payloadLen << 8) | ext[i];
                    }

                    if (payloadLen > MaxPacketBytes)
                        throw new IOException("WebSocket frame too large: " + payloadLen);

                    byte[] maskKey = null;
                    if (masked)
                    {
                        maskKey = TcpRawTransport.ReadExact(_stream, 4);
                        if (maskKey == null) return null;
                    }

                    byte[] payload = payloadLen > 0 ? TcpRawTransport.ReadExact(_stream, (int)payloadLen) : new byte[0];
                    if (payload == null) return null;

                    if (masked && maskKey != null)
                    {
                        for (int i = 0; i < payload.Length; i++)
                            payload[i] = (byte)(payload[i] ^ maskKey[i & 3]);
                    }

                    if (opcode == 0x08) // Close
                    {
                        try
                        {
                            lock (SendLock) { SendWsFrame(0x88, new byte[0]); }
                        }
                        catch { }
                        return null;
                    }
                    if (opcode == 0x09) // Ping -> Pong
                    {
                        lock (SendLock) { SendWsFrame(0x8A, payload); }
                        continue;
                    }
                    if (opcode == 0x0A) // Pong
                    {
                        continue;
                    }

                    if (payload.Length > 0)
                    {
                        if (messageBuffer.Length + payload.Length > MaxPacketBytes)
                            throw new IOException("Fragmented WebSocket message too large");
                        messageBuffer.Write(payload, 0, payload.Length);
                    }

                    if (fin)
                    {
                        return messageBuffer.ToArray();
                    }
                }
            }
        }

        public override void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _stream.Dispose(); } catch { }
            try { _client.Close(); } catch { }
        }
    }

    internal class WebSocketClientTransport : EncryptedTransportBase
    {
        private readonly ClientWebSocket _ws;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private bool _disposed;

        private WebSocketClientTransport(ClientWebSocket ws, string label)
        {
            _ws = ws;
            RemoteLabel = label;
            RemoteIp = IPAddress.None;
        }

        public static WebSocketClientTransport Connect(string url, int timeoutMs)
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)12288 | SecurityProtocolType.Tls12;
            Exception lastEx = null;
            int maxAttempts = url.IndexOf("127.0.0.1", StringComparison.OrdinalIgnoreCase) >= 0 ? 1 : 3;
            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                var ws = new ClientWebSocket();
                try
                {
                    ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(12);
                    using (var cts = new CancellationTokenSource(timeoutMs))
                    {
                        ws.ConnectAsync(new Uri(url), cts.Token).GetAwaiter().GetResult();
                    }
                    return new WebSocketClientTransport(ws, url);
                }
                catch (Exception ex)
                {
                    lastEx = ex;
                    try { ws.Dispose(); } catch { }
                    if (attempt < maxAttempts)
                        Thread.Sleep(attempt == 1 ? 1200 : 2200);
                }
            }
            throw lastEx ?? new IOException("Không thể kết nối WebSocket tới máy đích.");
        }

        public override bool IsConnected
        {
            get { return !_disposed && _ws != null && _ws.State == WebSocketState.Open; }
        }

        public override bool IsWebSocket { get { return true; } }

        protected override void SendRawMessage(byte[] data)
        {
            if (_disposed || _ws.State != WebSocketState.Open)
                throw new IOException("WebSocket not connected");
            _ws.SendAsync(new ArraySegment<byte>(data), WebSocketMessageType.Binary, true, _cts.Token)
                .GetAwaiter().GetResult();
        }

        protected override byte[] ReceiveRawMessage()
        {
            byte[] chunk = new byte[65536];
            using (var ms = new MemoryStream())
            {
                while (true)
                {
                    var res = _ws.ReceiveAsync(new ArraySegment<byte>(chunk), _cts.Token).GetAwaiter().GetResult();
                    if (res.MessageType == WebSocketMessageType.Close)
                        return null;
                    if (res.Count > 0)
                        ms.Write(chunk, 0, res.Count);
                    if (res.EndOfMessage)
                        return ms.ToArray();
                }
            }
        }

        public override void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _cts.Cancel(); } catch { }
            try
            {
                if (_ws.State == WebSocketState.Open)
                    _ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None).Wait(500);
            }
            catch { }
            try { _ws.Dispose(); } catch { }
            try { _cts.Dispose(); } catch { }
        }
    }

    internal static class BinaryPacketIO
    {
        public static void WriteString(BinaryWriter bw, string value)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value ?? "");
            bw.Write(bytes.Length);
            if (bytes.Length > 0) bw.Write(bytes);
        }

        public static string ReadString(BinaryReader br)
        {
            int len = br.ReadInt32();
            if (len <= 0) return "";
            if (len > 4 * 1024 * 1024) throw new IOException("String too long");
            byte[] bytes = br.ReadBytes(len);
            return Encoding.UTF8.GetString(bytes);
        }
    }
}
