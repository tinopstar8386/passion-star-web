using System;
using System.Collections.Generic;
using System.IO;
using System.Media;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace PassionRemote
{
    internal enum PacketType : byte
    {
        Hello = 0x01,
        Challenge = 0x02,
        AuthResponse = 0x03,
        AuthResult = 0x04,

        FrameFull = 0x10,
        FrameTiles = 0x11,
        FrameAck = 0x12,
        StreamSettings = 0x13,

        MouseEvent = 0x20,
        KeyEvent = 0x21,
        SpecialAction = 0x22,
        ClipboardSync = 0x23,

        ChatMessage = 0x30,
        ChatAck = 0x31,
        FileTransfer = 0x32,

        Ping = 0x40,
        Pong = 0x41,
        Disconnect = 0x50
    }

    internal enum SessionMode : byte
    {
        RemoteDesktop = 1,
        QuickMessage = 2
    }

    internal enum QualityPreset
    {
        UltraLan = 0,     // 82% quality, 100% scale, 45 fps
        Balanced = 1,     // 68% quality, 85% scale, 30 fps
        LowBandwidth = 2  // 48% quality, 65% scale, 20 fps
    }

    internal class SavedPeer
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Address { get; set; }
        public int Port { get; set; }
        public string SavedPin { get; set; }
        public bool Pinned { get; set; }
        public long LastSeenUtc { get; set; }
    }

    internal class DiscoveredPeer
    {
        public string MachineId { get; set; }
        public string MachineName { get; set; }
        public string IpAddress { get; set; }
        public string TailscaleIp { get; set; }
        public int Port { get; set; }
        public DateTime LastSeen { get; set; }
        public bool IsOnline
        {
            get { return (DateTime.UtcNow - LastSeen).TotalSeconds < 12; }
        }
    }

    internal class ChatRecord
    {
        public string Id { get; set; }
        public string PeerKey { get; set; }
        public string SenderName { get; set; }
        public string SenderAddress { get; set; }
        public int SenderPort { get; set; }
        public string Text { get; set; }
        public string FileName { get; set; }
        public string LocalFilePath { get; set; }
        public long FileSize { get; set; }
        public bool IsOutgoing { get; set; }
        public DateTime Timestamp { get; set; }
    }

    internal class AppConfig
    {
        public string MachineId { get; set; }
        public string MachineName { get; set; }
        public string Pin { get; set; }
        public int Port { get; set; }
        public bool AllowLanMessagesWithoutPin { get; set; }
        public bool PlayNotificationSound { get; set; }
        public bool MinimizeToTrayOnClose { get; set; }
        public bool AutoStartWithWindows { get; set; }
        public bool StickyToastByDefault { get; set; }
        public List<SavedPeer> SavedPeers { get; set; }

        public AppConfig()
        {
            MachineId = GenerateId(12);
            MachineName = Environment.MachineName;
            Pin = GeneratePin(6);
            Port = 45900;
            AllowLanMessagesWithoutPin = true;
            PlayNotificationSound = true;
            MinimizeToTrayOnClose = true;
            AutoStartWithWindows = false;
            StickyToastByDefault = false;
            SavedPeers = new List<SavedPeer>();
        }

        public static string AppDataDir
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "PassionRemote");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public static string ReceivedFilesDir
        {
            get
            {
                string dir = Path.Combine(AppDataDir, "ReceivedFiles");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public static string ConfigPath
        {
            get { return Path.Combine(AppDataDir, "config.json"); }
        }

        public static string GeneratePin(int digits)
        {
            byte[] buf = new byte[digits];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(buf);
            }
            var sb = new StringBuilder(digits);
            for (int i = 0; i < digits; i++)
            {
                sb.Append((buf[i] % 10).ToString());
            }
            return sb.ToString();
        }

        public static string GenerateId(int length)
        {
            const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            byte[] buf = new byte[length];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(buf);
            }
            var sb = new StringBuilder(length);
            for (int i = 0; i < length; i++)
            {
                sb.Append(chars[buf[i] % chars.Length]);
            }
            return sb.ToString();
        }

        public static AppConfig Load()
        {
            try
            {
                if (File.Exists(ConfigPath))
                {
                    string json = File.ReadAllText(ConfigPath, Encoding.UTF8);
                    var serializer = new JavaScriptSerializer();
                    var cfg = serializer.Deserialize<AppConfig>(json);
                    if (cfg != null)
                    {
                        if (string.IsNullOrWhiteSpace(cfg.MachineId)) cfg.MachineId = GenerateId(12);
                        if (string.IsNullOrWhiteSpace(cfg.MachineName)) cfg.MachineName = Environment.MachineName;
                        if (string.IsNullOrWhiteSpace(cfg.Pin)) cfg.Pin = GeneratePin(6);
                        if (cfg.Port < 1024 || cfg.Port > 65535) cfg.Port = 45900;
                        if (cfg.SavedPeers == null) cfg.SavedPeers = new List<SavedPeer>();
                        return cfg;
                    }
                }
            }
            catch { }

            var fresh = new AppConfig();
            fresh.Save();
            return fresh;
        }

        public void Save()
        {
            try
            {
                var serializer = new JavaScriptSerializer();
                string json = serializer.Serialize(this);
                File.WriteAllText(ConfigPath, json, Encoding.UTF8);
            }
            catch { }
        }

        public SavedPeer FindSavedPeer(string addressOrId)
        {
            if (string.IsNullOrWhiteSpace(addressOrId) || SavedPeers == null) return null;
            string key = addressOrId.Trim().ToLowerInvariant();
            foreach (var p in SavedPeers)
            {
                if ((p.Id != null && p.Id.ToLowerInvariant() == key) ||
                    (p.Address != null && p.Address.ToLowerInvariant() == key))
                {
                    return p;
                }
            }
            return null;
        }

        public void UpsertSavedPeer(string id, string name, string address, int port, string pin, bool? pinned = null)
        {
            if (SavedPeers == null) SavedPeers = new List<SavedPeer>();
            SavedPeer existing = null;
            foreach (var p in SavedPeers)
            {
                if ((!string.IsNullOrEmpty(id) && p.Id == id) ||
                    (!string.IsNullOrEmpty(address) && string.Equals(p.Address, address, StringComparison.OrdinalIgnoreCase)))
                {
                    existing = p;
                    break;
                }
            }

            if (existing == null)
            {
                existing = new SavedPeer
                {
                    Id = string.IsNullOrEmpty(id) ? GenerateId(8) : id,
                    Name = string.IsNullOrEmpty(name) ? address : name,
                    Address = address,
                    Port = port > 0 ? port : 45900,
                    SavedPin = pin ?? "",
                    Pinned = pinned ?? false,
                    LastSeenUtc = DateTime.UtcNow.Ticks
                };
                SavedPeers.Add(existing);
            }
            else
            {
                if (!string.IsNullOrEmpty(name)) existing.Name = name;
                if (!string.IsNullOrEmpty(address)) existing.Address = address;
                if (port > 0) existing.Port = port;
                if (pin != null) existing.SavedPin = pin;
                if (pinned.HasValue) existing.Pinned = pinned.Value;
                existing.LastSeenUtc = DateTime.UtcNow.Ticks;
            }
            Save();
        }

        public static void SetAutoStart(bool enable, string exePath)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (key == null) return;
                    if (enable)
                        key.SetValue("PassionRemote", "\"" + exePath + "\" --minimized");
                    else
                        key.DeleteValue("PassionRemote", false);
                }
            }
            catch { }
        }
    }

    internal static class NetworkHelpers
    {
        public static List<string> GetLocalLanIPv4Addresses()
        {
            var result = new List<string>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    string desc = (ni.Description ?? "").ToLowerInvariant();
                    string name = (ni.Name ?? "").ToLowerInvariant();
                    if (desc.Contains("virtualbox") || desc.Contains("vmware") || desc.Contains("hyper-v") || name.Contains("vethernet"))
                        continue;

                    var props = ni.GetIPProperties();
                    foreach (var ua in props.UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string ip = ua.Address.ToString();
                        if (ip.StartsWith("169.254.")) continue;
                        if (!result.Contains(ip)) result.Add(ip);
                    }
                }
            }
            catch { }
            return result;
        }

        public static string GetPrimaryLanIp()
        {
            try
            {
                using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0))
                {
                    socket.Connect("8.8.8.8", 65530);
                    var endPoint = socket.LocalEndPoint as IPEndPoint;
                    if (endPoint != null) return endPoint.Address.ToString();
                }
            }
            catch { }

            var ips = GetLocalLanIPv4Addresses();
            foreach (var ip in ips)
            {
                if (ip.StartsWith("192.168.") || ip.StartsWith("10.") || ip.StartsWith("172."))
                    return ip;
            }
            return ips.Count > 0 ? ips[0] : "127.0.0.1";
        }

        public static string GetTailscaleIp()
        {
            var ips = GetLocalLanIPv4Addresses();
            foreach (var ip in ips)
            {
                if (ip.StartsWith("100.")) return ip;
            }
            return "";
        }

        public static bool IsPrivateLanAddress(IPAddress addr)
        {
            if (addr == null) return false;
            if (IPAddress.IsLoopback(addr)) return true;
            if (addr.IsIPv4MappedToIPv6) addr = addr.MapToIPv4();
            if (addr.AddressFamily != AddressFamily.InterNetwork) return false;

            byte[] b = addr.GetAddressBytes();
            if (b[0] == 10) return true;
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
            if (b[0] == 192 && b[1] == 168) return true;
            if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return true; // Tailscale / CGNAT
            return false;
        }

        public static bool IsWebSocketAddress(string rawAddress)
        {
            if (string.IsNullOrWhiteSpace(rawAddress)) return false;
            string s = rawAddress.Trim().ToLowerInvariant();
            if (s.StartsWith("ws://") || s.StartsWith("wss://") || s.StartsWith("http://") || s.StartsWith("https://"))
                return true;
            if (s.Contains("trycloudflare.com") || s.Contains("ngrok") || s.Contains("/ws"))
                return true;

            // If it's a pure IPv4 address (optionally with :port), use direct TCP
            string hostPart = s;
            int colon = s.IndexOf(':');
            if (colon > 0) hostPart = s.Substring(0, colon);
            IPAddress parsed;
            if (IPAddress.TryParse(hostPart, out parsed))
                return false;

            // Domain name with dot -> treat as WSS tunnel unless user explicitly prefixed tcp://
            if (s.StartsWith("tcp://")) return false;
            return hostPart.Contains(".");
        }

        public static string NormalizeWebSocketUrl(string rawAddress)
        {
            string s = (rawAddress ?? "").Trim();
            if (s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                s = "wss://" + s.Substring(8);
            else if (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                s = "ws://" + s.Substring(7);
            else if (!s.StartsWith("wss://", StringComparison.OrdinalIgnoreCase) && !s.StartsWith("ws://", StringComparison.OrdinalIgnoreCase))
                s = "wss://" + s;

            s = s.TrimEnd('/');
            if (!s.EndsWith("/ws", StringComparison.OrdinalIgnoreCase))
                s += "/ws";
            return s;
        }
    }

    internal static class NotificationSound
    {
        private static byte[] _chimeWav;

        public static void PlayChime()
        {
            try
            {
                if (_chimeWav == null) _chimeWav = BuildSoftChimeWav();
                using (var ms = new MemoryStream(_chimeWav))
                using (var player = new SoundPlayer(ms))
                {
                    player.Play();
                }
            }
            catch
            {
                try { SystemSounds.Asterisk.Play(); } catch { }
            }
        }

        private static byte[] BuildSoftChimeWav()
        {
            // Pleasant two-note sine chime (C6 -> E6), ~280ms, 22050 Hz 16-bit mono PCM
            int sampleRate = 22050;
            int totalSamples = (int)(sampleRate * 0.32);
            short[] samples = new short[totalSamples];

            double freq1 = 1046.50; // C6
            double freq2 = 1318.51; // E6
            int split = (int)(sampleRate * 0.11);

            for (int i = 0; i < totalSamples; i++)
            {
                double t = (double)i / sampleRate;
                double val = 0;
                if (i < split)
                {
                    double env = Math.Sin(Math.PI * i / split) * Math.Exp(-t * 10.0);
                    val = Math.Sin(2.0 * Math.PI * freq1 * t) * env * 0.28;
                }
                else
                {
                    double t2 = (double)(i - split) / sampleRate;
                    double env = Math.Min(1.0, t2 / 0.012) * Math.Exp(-t2 * 11.5);
                    val = (Math.Sin(2.0 * Math.PI * freq2 * t2) + 0.25 * Math.Sin(2.0 * Math.PI * freq1 * t2)) * env * 0.28;
                }
                int s = (int)(val * 32767.0);
                if (s > 32767) s = 32767;
                if (s < -32768) s = -32768;
                samples[i] = (short)s;
            }

            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms))
            {
                int dataSize = samples.Length * 2;
                bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                bw.Write(36 + dataSize);
                bw.Write(Encoding.ASCII.GetBytes("WAVE"));
                bw.Write(Encoding.ASCII.GetBytes("fmt "));
                bw.Write(16);
                bw.Write((short)1); // PCM
                bw.Write((short)1); // Mono
                bw.Write(sampleRate);
                bw.Write(sampleRate * 2);
                bw.Write((short)2);
                bw.Write((short)16);
                bw.Write(Encoding.ASCII.GetBytes("data"));
                bw.Write(dataSize);
                for (int i = 0; i < samples.Length; i++)
                    bw.Write(samples[i]);
                return ms.ToArray();
            }
        }
    }
}
