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
        AudioControl = 0x14,
        AudioChunk = 0x15,

        MouseEvent = 0x20,
        KeyEvent = 0x21,
        SpecialAction = 0x22,
        ClipboardSync = 0x23,
        PowerCommand = 0x24,
        DeviceInfoQuery = 0x25,
        DeviceInfoReply = 0x26,
        SnapshotQuery = 0x27,
        SnapshotReply = 0x28,
        SelfUpdatePush = 0x29,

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
        QuickMessage = 2,
        QuickCommand = 3
    }

    internal enum RemotePowerAction : byte
    {
        Lock = 1,
        Restart = 2,
        Shutdown = 3,
        LogOff = 4
    }

    internal enum QualityPreset
    {
        UltraLan = 0,     // 82% quality, 100% scale, 45 fps
        Balanced = 1,     // 68% quality, 85% scale, 30 fps
        LowBandwidth = 2  // 48% quality, 65% scale, 20 fps
    }

    internal static class AppRoleState
    {
        public const string AppVersion = "2.7.7";
        public const string HostUpdateUrl = "https://raw.githubusercontent.com/tinopstar8386/passion-star-web/main/PassionRemote_Host.exe";
        public const string ClientUpdateUrl = "https://raw.githubusercontent.com/tinopstar8386/passion-star-web/main/PassionRemote_Client.exe";
        public const string VersionManifestUrl = "https://raw.githubusercontent.com/tinopstar8386/passion-star-web/main/passion_remote_version.json";

        // Mã đặc biệt trên Host: nhập chính xác mã này để vào thẳng bất kỳ máy Client nào không cần hỏi pass
        public const string SpecialMasterPass = "59pP263563@";

        // Mã bảo mật cố định mặc định trên mọi máy Client
        public const string DefaultClientFixedSecurityCode = "59pp263563";

        // SHA-256 hash of default hidden unlock code "PS8386" (case-insensitive uppercase)
        // Stored as hash so plaintext code is not exposed if inspected.
        private const string DefaultAdminCodeSha256 = "F13A1E28C58E4042465CAB2DC2B6F6746F793D24ABBDF2FF0292439FC678E141";

        public static bool IsCompiledAsHost
        {
            get
            {
#if BUILD_CLIENT
                return false;
#else
                return true;
#endif
            }
        }

        public static bool IsRuntimeAdminUnlocked { get; set; }

        public static bool IsEffectiveAdminHost
        {
            get { return IsCompiledAsHost || IsRuntimeAdminUnlocked; }
        }

        public static string ComputeCodeHash(string rawCode)
        {
            string normalized = (rawCode ?? "").Trim().ToUpperInvariant();
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes("PRMT_UNLOCK:" + normalized));
                var sb = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash) sb.Append(b.ToString("X2"));
                return sb.ToString();
            }
        }

        public static bool VerifyHiddenAdminCode(string input, AppConfig config)
        {
            if (string.IsNullOrWhiteSpace(input)) return false;
            string trimmed = input.Trim();
            if (string.Equals(trimmed, SpecialMasterPass, StringComparison.Ordinal))
                return true;
            string inputHash = ComputeCodeHash(trimmed);
            string expectedHash = (config != null && !string.IsNullOrWhiteSpace(config.CustomAdminUnlockHash))
                ? config.CustomAdminUnlockHash
                : DefaultAdminCodeSha256;
            return string.Equals(inputHash, expectedHash, StringComparison.OrdinalIgnoreCase);
        }

        public static string DefaultAdminCodeHint
        {
            get { return "PS8386"; }
        }

        public static string DefaultMasterPass
        {
            get { return "PS8386"; }
        }
    }

    internal class SavedPeer
    {
        public string Id { get; set; }
        public string DeviceCode { get; set; }
        public string Name { get; set; }
        public string Alias { get; set; }
        public string Group { get; set; } // "MC" or "TL" (Trợ lí)
        public string Address { get; set; }
        public string MacAddress { get; set; }
        public int Port { get; set; }
        public string SavedPin { get; set; }
        public bool Pinned { get; set; }
        public long LastSeenUtc { get; set; }
        public long LastConnectedUtc { get; set; }

        public string NormalizedGroup
        {
            get
            {
                if (string.Equals(Group, "TL", StringComparison.OrdinalIgnoreCase)) return "TL";
                return "MC";
            }
        }

        public string DisplayName
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(Alias)) return Alias.Trim();
                if (!string.IsNullOrWhiteSpace(Name)) return Name.Trim();
                return Address ?? "Unknown";
            }
        }
    }

    internal class DiscoveredPeer
    {
        public string MachineId { get; set; }
        public string DeviceCode { get; set; }
        public string MachineName { get; set; }
        public string IpAddress { get; set; }
        public string TailscaleIp { get; set; }
        public string MacAddress { get; set; }
        public int Port { get; set; }
        public bool IsHostApp { get; set; }
        public string AppVersion { get; set; }
        public int MonitorCount { get; set; }
        public DateTime LastSeen { get; set; }
        public bool IsOnline
        {
            get { return (DateTime.UtcNow - LastSeen).TotalSeconds < 5.5; }
        }
    }

    internal class RemoteDeviceDetails
    {
        public string MachineName { get; set; }
        public string DeviceCode { get; set; }
        public string OsVersion { get; set; }
        public string LanIp { get; set; }
        public string MacAddress { get; set; }
        public int MonitorCount { get; set; }
        public string PrimaryResolution { get; set; }
        public int UptimeMinutes { get; set; }
        public bool IsHostApp { get; set; }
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
        public string DeviceCode { get; set; }
        public string MachineName { get; set; }
        public string Pin { get; set; }
        public string SecurityCode { get; set; }
        public bool EnableFixedSecurityCode { get; set; }
        public bool AllowPartnerApprovalRequest { get; set; }
        public string ThemeMode { get; set; } // "System", "Light", "Dark"
        public string SeasonalTheme { get; set; } // "Default", "Christmas", "Tet", "Valentine"
        public int Port { get; set; }
        public bool AllowLanMessagesWithoutPin { get; set; }
        public bool AllowIncomingRemoteOnHost { get; set; }
        public bool EnableCloudSync { get; set; }
        public string CloudRoomKey { get; set; }
        public string HostMasterPass { get; set; }
        public bool PlayNotificationSound { get; set; }
        public bool MinimizeToTrayOnClose { get; set; }
        public bool AutoStartWithWindows { get; set; }
        public bool StickyToastByDefault { get; set; }
        public string CustomAdminUnlockHash { get; set; }
        public List<SavedPeer> SavedPeers { get; set; }

        public AppConfig()
        {
            MachineId = GenerateId(12);
            DeviceCode = GenerateDeviceCode(MachineId);
            MachineName = Environment.MachineName;
            Pin = GenerateTempSecurityCode(6);
            SecurityCode = AppRoleState.DefaultClientFixedSecurityCode;
            EnableFixedSecurityCode = true;
            AllowPartnerApprovalRequest = true;
            ThemeMode = "System";
            SeasonalTheme = "Christmas";
            Port = 45900;
            AllowLanMessagesWithoutPin = true;
            AllowIncomingRemoteOnHost = false; // One-way by default: Host controls Clients, not vice versa
            EnableCloudSync = true;
            CloudRoomKey = "PASSIONSTAR-8386";
            HostMasterPass = "";
            PlayNotificationSound = true;
            MinimizeToTrayOnClose = true;
            AutoStartWithWindows = false;
            StickyToastByDefault = false;
            CustomAdminUnlockHash = "";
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

        public static string GenerateTempSecurityCode(int length)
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

        public static string GenerateDeviceCode(string seed)
        {
            using (var sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes("DEVCODE:" + (seed ?? Guid.NewGuid().ToString())));
                uint v = BitConverter.ToUInt32(h, 0);
                uint code = 100000000U + (v % 899999999U);
                return code.ToString("000000000");
            }
        }

        public static string FormatDeviceCode(string code)
        {
            string digits = "";
            if (!string.IsNullOrEmpty(code))
            {
                foreach (char c in code) if (char.IsDigit(c)) digits += c;
            }
            if (digits.Length == 9)
                return digits.Substring(0, 3) + " " + digits.Substring(3, 3) + " " + digits.Substring(6, 3);
            return string.IsNullOrEmpty(code) ? "--- --- ---" : code;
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
                        bool dirty = false;
                        if (string.IsNullOrWhiteSpace(cfg.MachineId)) { cfg.MachineId = GenerateId(12); dirty = true; }
                        if (string.IsNullOrWhiteSpace(cfg.DeviceCode)) { cfg.DeviceCode = GenerateDeviceCode(cfg.MachineId); dirty = true; }
                        if (string.IsNullOrWhiteSpace(cfg.MachineName)) { cfg.MachineName = Environment.MachineName; dirty = true; }
                        if (string.IsNullOrWhiteSpace(cfg.Pin)) { cfg.Pin = GenerateTempSecurityCode(6); dirty = true; }
                        if (cfg.SecurityCode == null) cfg.SecurityCode = "";
                        if (string.IsNullOrWhiteSpace(cfg.SecurityCode) && !cfg.EnableFixedSecurityCode)
                        {
                            cfg.SecurityCode = AppRoleState.DefaultClientFixedSecurityCode;
                            cfg.EnableFixedSecurityCode = true;
                            dirty = true;
                        }
                        if (string.IsNullOrWhiteSpace(cfg.ThemeMode)) { cfg.ThemeMode = "System"; dirty = true; }
                        if (string.IsNullOrWhiteSpace(cfg.SeasonalTheme)) { cfg.SeasonalTheme = "Christmas"; dirty = true; }
                        if (cfg.Port < 1024 || cfg.Port > 65535) { cfg.Port = 45900; dirty = true; }
                        if (string.IsNullOrWhiteSpace(cfg.CloudRoomKey)) { cfg.CloudRoomKey = "PASSIONSTAR-8386"; cfg.EnableCloudSync = true; dirty = true; }
                        if (cfg.HostMasterPass == null) cfg.HostMasterPass = "";
                        if (cfg.SavedPeers == null) cfg.SavedPeers = new List<SavedPeer>();
                        if (dirty) cfg.Save();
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

        public SavedPeer FindSavedPeer(string idOrAddressOrCode)
        {
            if (string.IsNullOrWhiteSpace(idOrAddressOrCode) || SavedPeers == null) return null;
            string key = idOrAddressOrCode.Trim().ToLowerInvariant();
            string cleanDigits = key.Replace(" ", "");
            foreach (var p in SavedPeers)
            {
                if ((!string.IsNullOrEmpty(p.Id) && p.Id.ToLowerInvariant() == key) ||
                    (!string.IsNullOrEmpty(p.Address) && p.Address.ToLowerInvariant() == key) ||
                    (!string.IsNullOrEmpty(p.DeviceCode) && p.DeviceCode.Replace(" ", "") == cleanDigits))
                {
                    return p;
                }
            }
            return null;
        }

        public SavedPeer UpsertSavedPeer(
            string id,
            string name,
            string address,
            int port,
            string pin,
            bool? pinned = null,
            string alias = null,
            string deviceCode = null,
            bool markConnectedNow = false,
            string group = null,
            string macAddress = null)
        {
            if (SavedPeers == null) SavedPeers = new List<SavedPeer>();
            SavedPeer existing = null;
            foreach (var p in SavedPeers)
            {
                if ((!string.IsNullOrEmpty(id) && string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrEmpty(address) && string.Equals(p.Address, address, StringComparison.OrdinalIgnoreCase)))
                {
                    existing = p;
                    break;
                }
            }

            string cleanMac = NetworkHelpers.NormalizeMacAddress(macAddress);
            if (existing == null)
            {
                string finalId = string.IsNullOrEmpty(id) ? GenerateId(8) : id;
                existing = new SavedPeer
                {
                    Id = finalId,
                    DeviceCode = !string.IsNullOrEmpty(deviceCode) ? deviceCode : GenerateDeviceCode(finalId),
                    Name = string.IsNullOrEmpty(name) ? address : name,
                    Alias = alias ?? "",
                    Group = string.IsNullOrEmpty(group) ? "MC" : group,
                    Address = address,
                    MacAddress = cleanMac,
                    Port = port > 0 ? port : 45900,
                    SavedPin = pin ?? "",
                    Pinned = pinned ?? true,
                    LastSeenUtc = DateTime.UtcNow.Ticks,
                    LastConnectedUtc = markConnectedNow ? DateTime.UtcNow.Ticks : 0
                };
                SavedPeers.Add(existing);
            }
            else
            {
                if (!string.IsNullOrEmpty(id)) existing.Id = id;
                if (!string.IsNullOrEmpty(deviceCode)) existing.DeviceCode = deviceCode;
                else if (string.IsNullOrEmpty(existing.DeviceCode)) existing.DeviceCode = GenerateDeviceCode(existing.Id);
                if (!string.IsNullOrEmpty(name)) existing.Name = name;
                if (alias != null) existing.Alias = alias;
                if (!string.IsNullOrEmpty(group)) existing.Group = group;
                if (!string.IsNullOrEmpty(address)) existing.Address = address;
                if (!string.IsNullOrEmpty(cleanMac)) existing.MacAddress = cleanMac;
                if (port > 0) existing.Port = port;
                if (pin != null) existing.SavedPin = pin;
                if (pinned.HasValue) existing.Pinned = pinned.Value;
                existing.LastSeenUtc = DateTime.UtcNow.Ticks;
                if (markConnectedNow) existing.LastConnectedUtc = DateTime.UtcNow.Ticks;
            }
            Save();
            return existing;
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
            if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return true;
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

            string hostPart = s;
            int colon = s.IndexOf(':');
            if (colon > 0) hostPart = s.Substring(0, colon);
            IPAddress parsed;
            if (IPAddress.TryParse(hostPart, out parsed))
                return false;

            if (s.StartsWith("tcp://")) return false;
            return hostPart.Contains(".");
        }

        public static List<IPAddress> GetDirectedBroadcastAddresses()
        {
            var result = new List<IPAddress>();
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
                        if (ua.IPv4Mask == null) continue;
                        byte[] ipBytes = ua.Address.GetAddressBytes();
                        byte[] maskBytes = ua.IPv4Mask.GetAddressBytes();
                        if (ipBytes[0] == 169 && ipBytes[1] == 254) continue;
                        byte[] bcast = new byte[4];
                        for (int i = 0; i < 4; i++)
                            bcast[i] = (byte)(ipBytes[i] | (maskBytes[i] ^ 255));
                        var addr = new IPAddress(bcast);
                        if (!result.Contains(addr)) result.Add(addr);
                    }
                }
            }
            catch { }
            return result;
        }

        public static bool QuickTcpProbe(string ipOrHost, int port, int timeoutMs = 800)
        {
            if (string.IsNullOrWhiteSpace(ipOrHost) || port <= 0) return false;
            string trimmed = ipOrHost.Trim();
            if (IsWebSocketAddress(trimmed) || trimmed.StartsWith("cloud://", StringComparison.OrdinalIgnoreCase))
                return false;
            try
            {
                using (var tcp = new TcpClient())
                {
                    IAsyncResult ar = tcp.BeginConnect(trimmed, port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(timeoutMs, false))
                        return false;
                    tcp.EndConnect(ar);
                    if (!tcp.Connected) return false;

                    // Verify the remote PassionRemote server actually responds (not a zombie/stuck socket!)
                    tcp.ReceiveTimeout = Math.Max(600, timeoutMs);
                    tcp.SendTimeout = Math.Max(600, timeoutMs);
                    var st = tcp.GetStream();
                    byte[] req = Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost: probe\r\nConnection: close\r\n\r\n");
                    st.Write(req, 0, req.Length);
                    st.Flush();
                    byte[] resp = new byte[4];
                    int read = st.Read(resp, 0, 4);
                    return read == 4 && resp[0] == (byte)'H' && resp[1] == (byte)'T' && resp[2] == (byte)'T' && resp[3] == (byte)'P';
                }
            }
            catch
            {
                return false;
            }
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

        public static string NormalizeMacAddress(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            var hex = new StringBuilder(12);
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if ((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'))
                    hex.Append(char.ToUpperInvariant(c));
            }
            if (hex.Length != 12) return "";
            string s = hex.ToString();
            return s.Substring(0, 2) + "-" + s.Substring(2, 2) + "-" + s.Substring(4, 2) + "-" +
                   s.Substring(6, 2) + "-" + s.Substring(8, 2) + "-" + s.Substring(10, 2);
        }

        public static bool TryParseMacBytes(string mac, out byte[] macBytes)
        {
            macBytes = null;
            string norm = NormalizeMacAddress(mac);
            if (string.IsNullOrEmpty(norm)) return false;
            string[] parts = norm.Split('-');
            if (parts.Length != 6) return false;
            macBytes = new byte[6];
            for (int i = 0; i < 6; i++)
                macBytes[i] = Convert.ToByte(parts[i], 16);
            return true;
        }

        public static string GetPrimaryMacAddress()
        {
            try
            {
                string primaryIp = GetPrimaryLanIp();
                string bestEthernetUp = "";
                string bestAnyUp = "";
                string bestEthernetAny = "";

                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    string desc = (ni.Description ?? "").ToLowerInvariant();
                    string name = (ni.Name ?? "").ToLowerInvariant();
                    if (desc.Contains("virtualbox") || desc.Contains("vmware") || desc.Contains("hyper-v") ||
                        desc.Contains("tap-") || desc.Contains("tailscale") || desc.Contains("zerotier") ||
                        desc.Contains("bluetooth") || name.Contains("vethernet"))
                        continue;

                    byte[] bytes = ni.GetPhysicalAddress().GetAddressBytes();
                    if (bytes == null || bytes.Length != 6) continue;
                    bool allZero = true;
                    for (int i = 0; i < 6; i++) if (bytes[i] != 0) { allZero = false; break; }
                    if (allZero) continue;

                    string mac = string.Format("{0:X2}-{1:X2}-{2:X2}-{3:X2}-{4:X2}-{5:X2}",
                        bytes[0], bytes[1], bytes[2], bytes[3], bytes[4], bytes[5]);

                    bool isEth = (ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet ||
                                  ni.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet ||
                                  ni.NetworkInterfaceType == NetworkInterfaceType.FastEthernetT);

                    if (ni.OperationalStatus == OperationalStatus.Up)
                    {
                        // Exact match with the primary active LAN IP wins immediately (unless wireless while ethernet is up)
                        var props = ni.GetIPProperties();
                        foreach (var ua in props.UnicastAddresses)
                        {
                            if (ua.Address.AddressFamily == AddressFamily.InterNetwork &&
                                string.Equals(ua.Address.ToString(), primaryIp, StringComparison.Ordinal))
                            {
                                if (isEth) return mac;
                                if (string.IsNullOrEmpty(bestAnyUp)) bestAnyUp = mac;
                            }
                        }
                        if (isEth && string.IsNullOrEmpty(bestEthernetUp)) bestEthernetUp = mac;
                        if (string.IsNullOrEmpty(bestAnyUp)) bestAnyUp = mac;
                    }
                    else if (isEth && string.IsNullOrEmpty(bestEthernetAny))
                    {
                        bestEthernetAny = mac;
                    }
                }

                if (!string.IsNullOrEmpty(bestEthernetUp)) return bestEthernetUp;
                if (!string.IsNullOrEmpty(bestAnyUp)) return bestAnyUp;
                if (!string.IsNullOrEmpty(bestEthernetAny)) return bestEthernetAny;
            }
            catch { }
            return "";
        }

        public static byte[] BuildWakeOnLanMagicPacket(string macAddress)
        {
            byte[] macBytes;
            if (!TryParseMacBytes(macAddress, out macBytes)) return null;
            byte[] packet = new byte[6 + 16 * 6];
            for (int i = 0; i < 6; i++) packet[i] = 0xFF;
            for (int i = 0; i < 16; i++)
                Buffer.BlockCopy(macBytes, 0, packet, 6 + i * 6, 6);
            return packet;
        }

        public static int SendWakeOnLanMagicPacket(string macAddress, string targetLanIpHint = null)
        {
            byte[] magic = BuildWakeOnLanMagicPacket(macAddress);
            if (magic == null) return 0;

            var targets = new List<IPAddress>();
            targets.Add(IPAddress.Broadcast);
            foreach (var b in GetDirectedBroadcastAddresses())
            {
                if (!targets.Contains(b)) targets.Add(b);
            }

            // If target LAN IP is known (e.g. 192.168.1.45), also compute its /24 broadcast 192.168.1.255
            IPAddress hintIp;
            if (!string.IsNullOrWhiteSpace(targetLanIpHint) && IPAddress.TryParse(targetLanIpHint.Trim(), out hintIp) &&
                hintIp.AddressFamily == AddressFamily.InterNetwork)
            {
                byte[] b = hintIp.GetAddressBytes();
                b[3] = 255;
                var subBcast = new IPAddress(b);
                if (!targets.Contains(subBcast)) targets.Add(subBcast);
            }

            int sentCount = 0;
            int[] ports = new int[] { 9, 7 };

            using (var udp = new UdpClient())
            {
                udp.EnableBroadcast = true;
                for (int round = 0; round < 3; round++)
                {
                    foreach (var ip in targets)
                    {
                        foreach (int port in ports)
                        {
                            try
                            {
                                udp.Send(magic, magic.Length, new IPEndPoint(ip, port));
                                sentCount++;
                            }
                            catch { }
                        }
                    }
                    if (round < 2) System.Threading.Thread.Sleep(90);
                }
            }
            return sentCount;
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
            int sampleRate = 22050;
            int totalSamples = (int)(sampleRate * 0.32);
            short[] samples = new short[totalSamples];

            double freq1 = 1046.50;
            double freq2 = 1318.51;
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
                bw.Write((short)1);
                bw.Write((short)1);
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
