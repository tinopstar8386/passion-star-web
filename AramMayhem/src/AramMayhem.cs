using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: AssemblyTitle("Aram Mayhem")]
[assembly: AssemblyProduct("Aram Mayhem")]
[assembly: AssemblyDescription("Aram Mayhem - PeakBuild ARAM Advisor")]
[assembly: AssemblyCompany("Passion Star")]
[assembly: AssemblyVersion("2.0.0.0")]
[assembly: AssemblyFileVersion("2.0.0.0")]

namespace AramMayhemDesktop
{
    internal static class NativeMethods
    {
        public const int SW_SHOW = 5;
        public const int SW_RESTORE = 9;
        public const int WM_CLOSE = 0x0010;
        public const int WM_SETICON = 0x0080;
        public const int ICON_SMALL = 0;
        public const int ICON_BIG = 1;

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc enumProc, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("kernel32.dll")]
        public static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool PostMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr BeginUpdateResource(string pFileName, bool bDeleteExistingResources);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool UpdateResource(IntPtr hUpdate, IntPtr lpType, IntPtr lpName, ushort wLanguage, byte[] lpData, uint cbData);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool EndUpdateResource(IntPtr hUpdate, bool fDiscard);
    }

    internal static class PeBrandPatcher
    {
        private static void WriteAlignedWordString(MemoryStream ms, string s)
        {
            byte[] bytes = Encoding.Unicode.GetBytes((s ?? "") + "\0");
            ms.Write(bytes, 0, bytes.Length);
            while ((ms.Position % 4) != 0) ms.WriteByte(0);
        }

        private static byte[] BuildStringEntry(string key, string val)
        {
            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                string valNull = (val ?? "") + "\0";
                bw.Write((ushort)0);
                bw.Write((ushort)valNull.Length);
                bw.Write((ushort)1);
                WriteAlignedWordString(ms, key);
                byte[] vBytes = Encoding.Unicode.GetBytes(valNull);
                ms.Write(vBytes, 0, vBytes.Length);
                while ((ms.Position % 4) != 0) ms.WriteByte(0);
                byte[] res = ms.ToArray();
                BitConverter.GetBytes((ushort)res.Length).CopyTo(res, 0);
                return res;
            }
        }

        private static byte[] BuildStringTable(string langCodePage, Dictionary<string, string> entries)
        {
            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((ushort)0);
                bw.Write((ushort)0);
                bw.Write((ushort)1);
                WriteAlignedWordString(ms, langCodePage);
                foreach (KeyValuePair<string, string> kv in entries)
                {
                    byte[] child = BuildStringEntry(kv.Key, kv.Value);
                    ms.Write(child, 0, child.Length);
                }
                byte[] res = ms.ToArray();
                BitConverter.GetBytes((ushort)res.Length).CopyTo(res, 0);
                return res;
            }
        }

        private static byte[] BuildStringFileInfo(Dictionary<string, string> entries)
        {
            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((ushort)0);
                bw.Write((ushort)0);
                bw.Write((ushort)1);
                WriteAlignedWordString(ms, "StringFileInfo");
                byte[] tbl = BuildStringTable("040904b0", entries);
                ms.Write(tbl, 0, tbl.Length);
                byte[] res = ms.ToArray();
                BitConverter.GetBytes((ushort)res.Length).CopyTo(res, 0);
                return res;
            }
        }

        private static byte[] BuildVarFileInfo()
        {
            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((ushort)0);
                bw.Write((ushort)0);
                bw.Write((ushort)1);
                WriteAlignedWordString(ms, "VarFileInfo");

                using (MemoryStream vms = new MemoryStream())
                using (BinaryWriter vbw = new BinaryWriter(vms))
                {
                    vbw.Write((ushort)0);
                    vbw.Write((ushort)4);
                    vbw.Write((ushort)0);
                    WriteAlignedWordString(vms, "Translation");
                    vbw.Write((ushort)0x0409);
                    vbw.Write((ushort)0x04B0);
                    byte[] vChild = vms.ToArray();
                    BitConverter.GetBytes((ushort)vChild.Length).CopyTo(vChild, 0);
                    ms.Write(vChild, 0, vChild.Length);
                }

                byte[] res = ms.ToArray();
                BitConverter.GetBytes((ushort)res.Length).CopyTo(res, 0);
                return res;
            }
        }

        private static byte[] BuildVersionResourceBytes(string productName, string fileDesc, string exeFileName)
        {
            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write((ushort)0);
                bw.Write((ushort)52);
                bw.Write((ushort)0);
                WriteAlignedWordString(ms, "VS_VERSION_INFO");

                bw.Write((uint)0xFEEF04BD);
                bw.Write((uint)0x00010000);
                bw.Write((uint)0x00020000);
                bw.Write((uint)0x00000000);
                bw.Write((uint)0x00020000);
                bw.Write((uint)0x00000000);
                bw.Write((uint)0x0000003F);
                bw.Write((uint)0x00000000);
                bw.Write((uint)0x00040004);
                bw.Write((uint)0x00000001);
                bw.Write((uint)0x00000000);
                bw.Write((uint)0x00000000);
                bw.Write((uint)0x00000000);

                Dictionary<string, string> fields = new Dictionary<string, string>();
                fields["CompanyName"] = "Passion Star";
                fields["FileDescription"] = fileDesc;
                fields["FileVersion"] = "2.0.0.0";
                fields["InternalName"] = "AramMayhem";
                fields["LegalCopyright"] = "Passion Star";
                fields["OriginalFilename"] = exeFileName;
                fields["ProductName"] = productName;
                fields["ProductVersion"] = "2.0.0.0";

                byte[] sfi = BuildStringFileInfo(fields);
                ms.Write(sfi, 0, sfi.Length);
                byte[] vfi = BuildVarFileInfo();
                ms.Write(vfi, 0, vfi.Length);

                byte[] res = ms.ToArray();
                BitConverter.GetBytes((ushort)res.Length).CopyTo(res, 0);
                return res;
            }
        }

        public static bool PatchExecutableBranding(string targetExePath, string icoPath, string productName, string fileDescription)
        {
            if (!File.Exists(targetExePath) || !File.Exists(icoPath)) return false;
            try
            {
                byte[] icoData = File.ReadAllBytes(icoPath);
                if (icoData.Length < 22) return false;
                ushort count = BitConverter.ToUInt16(icoData, 4);
                if (count == 0 || icoData.Length < 6 + count * 16) return false;

                IntPtr hUpdate = NativeMethods.BeginUpdateResource(targetExePath, false);
                if (hUpdate == IntPtr.Zero) return false;

                bool commit = false;
                try
                {
                    using (MemoryStream grpMs = new MemoryStream())
                    using (BinaryWriter grpBw = new BinaryWriter(grpMs))
                    {
                        grpBw.Write(BitConverter.ToUInt16(icoData, 0));
                        grpBw.Write(BitConverter.ToUInt16(icoData, 2));
                        grpBw.Write(count);

                        for (int i = 0; i < count; i++)
                        {
                            int entryOff = 6 + i * 16;
                            uint imgSize = BitConverter.ToUInt32(icoData, entryOff + 8);
                            uint imgOff = BitConverter.ToUInt32(icoData, entryOff + 12);
                            if (imgOff + imgSize > icoData.Length) throw new Exception("Invalid ICO frame");

                            byte[] frame = new byte[imgSize];
                            Buffer.BlockCopy(icoData, (int)imgOff, frame, 0, (int)imgSize);
                            NativeMethods.UpdateResource(hUpdate, new IntPtr(3), new IntPtr(i + 1), 1033, frame, imgSize);

                            grpMs.Write(icoData, entryOff, 12);
                            grpBw.Write((ushort)(i + 1));
                        }

                        byte[] grpBytes = grpMs.ToArray();
                        NativeMethods.UpdateResource(hUpdate, new IntPtr(14), new IntPtr(1), 1033, grpBytes, (uint)grpBytes.Length);
                    }

                    byte[] verBytes = BuildVersionResourceBytes(productName, fileDescription, Path.GetFileName(targetExePath));
                    NativeMethods.UpdateResource(hUpdate, new IntPtr(16), new IntPtr(1), 1033, verBytes, (uint)verBytes.Length);
                    commit = true;
                }
                finally
                {
                    NativeMethods.EndUpdateResource(hUpdate, !commit);
                }
                return commit;
            }
            catch
            {
                return false;
            }
        }
    }

    internal sealed class MayhemControllerForm : Form
    {
        public const string MUTEX_NAME = "Local\\AramMayhem_SingleInstance_v1";
        public const string WAKE_EVENT_NAME = "Local\\AramMayhem_WakeEvent_v1";

        private readonly string appDir;
        private readonly string aramDir;
        private readonly string iconPath;
        private readonly int serverPort;
        private readonly string baseUrl;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };

        private Process nodeProcess;
        private EmbeddedMayhemHttpServer fallbackServer;
        private Process browserProcess;
        private IntPtr appHwnd = IntPtr.Zero;
        private DateTime launchTimeUtc = DateTime.UtcNow;
        private bool usingStandaloneElectron = false;
        private volatile bool isShuttingDown = false;

        private NotifyIcon trayIcon;
        private Icon loadedTrayIcon;
        private Icon loadedBigIcon;
        private ContextMenuStrip trayMenu;

        private System.Windows.Forms.Timer monitorTimer;
        private System.Windows.Forms.Timer startupTimer;
        private Thread wakeListenerThread;
        private EventWaitHandle wakeEvent;
        private readonly object syncLock = new object();

        public MayhemControllerForm()
        {
            ResolveDirectories(out appDir, out aramDir);
            string crystalIco = Path.Combine(aramDir, "electron\\assets\\icon.ico");
            iconPath = File.Exists(crystalIco) ? crystalIco : Path.Combine(appDir, "icon\\2fa.ico");

            ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            WindowState = FormWindowState.Normal;
            Opacity = 0;
            Width = 1;
            Height = 1;
            Left = -32000;
            Top = -32000;
            Text = "Aram Mayhem Controller";

            serverPort = PickOrReuseServerPort();
            baseUrl = "http://127.0.0.1:" + serverPort;

            SetupTrayIcon();
            StartWakeListener();

            startupTimer = new System.Windows.Forms.Timer { Interval = 40 };
            startupTimer.Tick += delegate
            {
                startupTimer.Stop();
                startupTimer.Dispose();
                Hide();
                StartDesktopApp();
            };
            startupTimer.Start();

            FormClosing += delegate { ShutdownAll(false); };
        }

        private static void ResolveDirectories(out string repoRoot, out string aramFolder)
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            DirectoryInfo parentInfo = Directory.GetParent(exeDir);
            string parentDir = parentInfo != null ? parentInfo.FullName : exeDir;

            if (File.Exists(Path.Combine(exeDir, "index.html")) && Directory.Exists(Path.Combine(exeDir, "electron")))
            {
                aramFolder = exeDir;
                repoRoot = File.Exists(Path.Combine(parentDir, "server\\server.mjs")) ? parentDir : exeDir;
                return;
            }
            if (Directory.Exists(Path.Combine(exeDir, "AramMayhem")) && File.Exists(Path.Combine(exeDir, "AramMayhem\\index.html")))
            {
                repoRoot = exeDir;
                aramFolder = Path.Combine(exeDir, "AramMayhem");
                return;
            }
            repoRoot = exeDir;
            aramFolder = exeDir;
        }

        private void SetupTrayIcon()
        {
            if (File.Exists(iconPath))
            {
                try
                {
                    loadedTrayIcon = new Icon(iconPath, 16, 16);
                    loadedBigIcon = new Icon(iconPath, 32, 32);
                }
                catch
                {
                    loadedTrayIcon = SystemIcons.Application;
                    loadedBigIcon = SystemIcons.Application;
                }
            }
            else
            {
                loadedTrayIcon = SystemIcons.Application;
                loadedBigIcon = SystemIcons.Application;
            }

            trayMenu = new ContextMenuStrip();

            ToolStripMenuItem menuOpen = new ToolStripMenuItem("Mở Aram Mayhem");
            menuOpen.Font = new Font(menuOpen.Font, FontStyle.Bold);
            menuOpen.Click += delegate { ShowAppWindow(); };

            ToolStripMenuItem menuShortcut = new ToolStripMenuItem("Tạo lối tắt Aram Mayhem ngoài Desktop");
            menuShortcut.Click += delegate { CreateDesktopShortcut(true); };

            ToolStripMenuItem menuExit = new ToolStripMenuItem("Thoát Aram Mayhem");
            menuExit.Click += delegate { ShutdownAll(true); };

            trayMenu.Items.Add(menuOpen);
            trayMenu.Items.Add(menuShortcut);
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add(menuExit);

            trayIcon = new NotifyIcon
            {
                Icon = loadedTrayIcon,
                Text = "Aram Mayhem",
                ContextMenuStrip = trayMenu,
                Visible = true
            };
            trayIcon.MouseClick += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ShowAppWindow();
            };
        }

        private void StartWakeListener()
        {
            try
            {
                bool created;
                wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WAKE_EVENT_NAME, out created);
                wakeListenerThread = new Thread(delegate()
                {
                    while (!isShuttingDown)
                    {
                        try
                        {
                            if (wakeEvent.WaitOne(1000))
                            {
                                if (isShuttingDown) break;
                                SafeBeginInvoke(delegate { ShowAppWindow(); });
                            }
                        }
                        catch { Thread.Sleep(500); }
                    }
                });
                wakeListenerThread.IsBackground = true;
                wakeListenerThread.Start();
            }
            catch { }
        }

        private int PickOrReuseServerPort()
        {
            HashSet<int> activePorts = GetActiveListeningPorts();
            for (int port = 3225; port <= 3235; port++)
            {
                if (activePorts.Contains(port) && CheckHealthEndpoint(port)) return port;
            }
            for (int port = 3225; port <= 3235; port++)
            {
                if (!activePorts.Contains(port) && IsPortAvailable(port)) return port;
            }
            return 3225;
        }

        private HashSet<int> GetActiveListeningPorts()
        {
            HashSet<int> set = new HashSet<int>();
            try
            {
                IPGlobalProperties props = IPGlobalProperties.GetIPGlobalProperties();
                IPEndPoint[] listeners = props.GetActiveTcpListeners();
                for (int i = 0; i < listeners.Length; i++) set.Add(listeners[i].Port);
            }
            catch { }
            return set;
        }

        private bool IsPortAvailable(int port)
        {
            try
            {
                TcpListener probe = new TcpListener(IPAddress.Loopback, port);
                probe.Start();
                probe.Stop();
                return true;
            }
            catch { return false; }
        }

        private bool CheckHealthEndpoint(int port)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + port + "/api/mayhem/health");
                req.Method = "GET";
                req.Proxy = null;
                req.Timeout = 450;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream()))
                {
                    string body = sr.ReadToEnd();
                    return body.IndexOf("passion-mayhem-desktop", StringComparison.OrdinalIgnoreCase) >= 0
                        && body.IndexOf("\"apiVersion\":3", StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch { return false; }
        }

        private sealed class NodeRuntimeCandidate
        {
            public string ExePath;
            public bool UseElectronAsNode;
        }

        private void AddRuntimeCandidate(List<NodeRuntimeCandidate> list, HashSet<string> seen, string exePath, bool useElectronAsNode)
        {
            if (string.IsNullOrEmpty(exePath)) return;
            try
            {
                string full = Path.GetFullPath(exePath.Trim().Trim('"'));
                if (!File.Exists(full)) return;
                string key = full.ToLowerInvariant() + "|" + (useElectronAsNode ? "1" : "0");
                if (seen.Add(key))
                {
                    list.Add(new NodeRuntimeCandidate { ExePath = full, UseElectronAsNode = useElectronAsNode });
                }
            }
            catch { }
        }

        private string TryExtractExeFromCmd(string cmdPath)
        {
            try
            {
                if (!File.Exists(cmdPath)) return null;
                string text = File.ReadAllText(cmdPath, Encoding.UTF8);
                Match quoted = Regex.Match(text, "\"([^\"]+?\\.exe)\"", RegexOptions.IgnoreCase);
                if (quoted.Success && File.Exists(quoted.Groups[1].Value)) return quoted.Groups[1].Value;
                Match unquoted = Regex.Match(text, @"([A-Za-z]:\\[^\s""']+?\.exe)", RegexOptions.IgnoreCase);
                if (unquoted.Success && File.Exists(unquoted.Groups[1].Value)) return unquoted.Groups[1].Value;
            }
            catch { }
            return null;
        }

        private List<NodeRuntimeCandidate> FindNodeRuntimes()
        {
            List<NodeRuntimeCandidate> list = new List<NodeRuntimeCandidate>();
            HashSet<string> seen = new HashSet<string>();

            string pf64 = Environment.GetEnvironmentVariable("ProgramW6432") ?? "";
            string pf = Environment.GetEnvironmentVariable("ProgramFiles") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pfx86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string commonPf64 = Environment.GetEnvironmentVariable("CommonProgramW6432") ?? "";
            string commonPf = Environment.GetEnvironmentVariable("CommonProgramFiles") ?? "";
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            AddRuntimeCandidate(list, seen, Path.Combine(pf64, "nodejs\\node.exe"), false);
            AddRuntimeCandidate(list, seen, Path.Combine(pf, "nodejs\\node.exe"), false);
            AddRuntimeCandidate(list, seen, Path.Combine(pfx86, "nodejs\\node.exe"), false);
            AddRuntimeCandidate(list, seen, "C:\\Program Files\\nodejs\\node.exe", false);
            AddRuntimeCandidate(list, seen, Path.Combine(localAppData, "Programs\\nodejs\\node.exe"), false);
            AddRuntimeCandidate(list, seen, Path.Combine(userProfile, ".volta\\bin\\node.exe"), false);
            AddRuntimeCandidate(list, seen, Path.Combine(userProfile, "scoop\\apps\\nodejs-lts\\current\\node.exe"), false);
            AddRuntimeCandidate(list, seen, Path.Combine(userProfile, "scoop\\apps\\nodejs\\current\\node.exe"), false);

            string[] nvmRoots = new string[] { Path.Combine(appData, "nvm"), Path.Combine(localAppData, "nvm") };
            for (int r = 0; r < nvmRoots.Length; r++)
            {
                try
                {
                    if (!Directory.Exists(nvmRoots[r])) continue;
                    string[] subDirs = Directory.GetDirectories(nvmRoots[r], "v*");
                    for (int s = 0; s < subDirs.Length; s++)
                    {
                        AddRuntimeCandidate(list, seen, Path.Combine(subDirs[s], "node.exe"), false);
                    }
                }
                catch { }
            }

            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            string[] dirs = pathEnv.Split(';');
            for (int i = 0; i < dirs.Length; i++)
            {
                string d = dirs[i].Trim();
                if (!string.IsNullOrEmpty(d)) AddRuntimeCandidate(list, seen, Path.Combine(d, "node.exe"), false);
            }

            string agyCmd = Path.Combine(appData, "Antigravity\\bin\\agy-node.cmd");
            AddRuntimeCandidate(list, seen, TryExtractExeFromCmd(agyCmd), true);
            AddRuntimeCandidate(list, seen, Path.Combine(localAppData, "Programs\\antigravity\\Antigravity.exe"), true);
            AddRuntimeCandidate(list, seen, Path.Combine(pf, "Antigravity\\Antigravity.exe"), true);
            AddRuntimeCandidate(list, seen, Path.Combine(localAppData, "Programs\\Microsoft VS Code\\Code.exe"), true);
            AddRuntimeCandidate(list, seen, Path.Combine(pf, "Microsoft VS Code\\Code.exe"), true);
            AddRuntimeCandidate(list, seen, Path.Combine(localAppData, "Programs\\cursor\\Cursor.exe"), true);

            AddRuntimeCandidate(list, seen, Path.Combine(pf64, "Adobe\\Adobe Creative Cloud Experience\\libs\\node.exe"), false);
            AddRuntimeCandidate(list, seen, Path.Combine(pf, "Adobe\\Adobe Creative Cloud Experience\\libs\\node.exe"), false);
            AddRuntimeCandidate(list, seen, "C:\\Program Files\\Adobe\\Adobe Creative Cloud Experience\\libs\\node.exe", false);
            AddRuntimeCandidate(list, seen, Path.Combine(commonPf64, "Adobe\\Creative Cloud Libraries\\libs\\node.exe"), false);
            AddRuntimeCandidate(list, seen, Path.Combine(commonPf, "Adobe\\Creative Cloud Libraries\\libs\\node.exe"), false);
            AddRuntimeCandidate(list, seen, "C:\\Program Files\\Common Files\\Adobe\\Creative Cloud Libraries\\libs\\node.exe", false);

            return list;
        }

        private string FindBrowserExecutable()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pfx86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

            string[] candidates = new string[]
            {
                Path.Combine(pfx86, "Microsoft\\Edge\\Application\\msedge.exe"),
                Path.Combine(pf, "Microsoft\\Edge\\Application\\msedge.exe"),
                Path.Combine(localAppData, "Microsoft\\Edge\\Application\\msedge.exe"),
                Path.Combine(pf, "Google\\Chrome\\Application\\chrome.exe"),
                Path.Combine(pfx86, "Google\\Chrome\\Application\\chrome.exe"),
                Path.Combine(localAppData, "Google\\Chrome\\Application\\chrome.exe")
            };
            for (int i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(candidates[i])) return candidates[i];
            }
            return null;
        }

        private string FindBlitzInstallDir()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string[] candidates = new string[]
            {
                Path.Combine(localAppData, "Programs\\Blitz"),
                Path.Combine(pf, "Blitz"),
                "C:\\Users\\AD\\AppData\\Local\\Programs\\Blitz"
            };
            for (int i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(Path.Combine(candidates[i], "Blitz.exe"))) return candidates[i];
            }
            return null;
        }

        private static void CopyFileIfChanged(string srcPath, string dstPath)
        {
            if (!File.Exists(srcPath)) return;
            FileInfo srcInfo = new FileInfo(srcPath);
            if (File.Exists(dstPath))
            {
                FileInfo dstInfo = new FileInfo(dstPath);
                if (dstInfo.Length == srcInfo.Length && Math.Abs((dstInfo.LastWriteTimeUtc - srcInfo.LastWriteTimeUtc).TotalSeconds) < 2.0)
                {
                    return;
                }
            }
            string dstDir = Path.GetDirectoryName(dstPath);
            if (!Directory.Exists(dstDir)) Directory.CreateDirectory(dstDir);
            File.Copy(srcPath, dstPath, true);
            try { File.SetLastWriteTimeUtc(dstPath, srcInfo.LastWriteTimeUtc); } catch { }
        }

        private static void MirrorDirectory(string srcDir, string dstDir)
        {
            if (!Directory.Exists(srcDir)) return;
            if (!Directory.Exists(dstDir)) Directory.CreateDirectory(dstDir);
            string[] files = Directory.GetFiles(srcDir);
            for (int i = 0; i < files.Length; i++)
            {
                CopyFileIfChanged(files[i], Path.Combine(dstDir, Path.GetFileName(files[i])));
            }
            string[] subDirs = Directory.GetDirectories(srcDir);
            for (int i = 0; i < subDirs.Length; i++)
            {
                MirrorDirectory(subDirs[i], Path.Combine(dstDir, Path.GetFileName(subDirs[i])));
            }
        }

        private static void KillProcessesByName(string procName)
        {
            try
            {
                Process[] procs = Process.GetProcessesByName(procName);
                for (int i = 0; i < procs.Length; i++)
                {
                    try
                    {
                        if (!procs[i].HasExited) procs[i].Kill();
                        procs[i].WaitForExit(1500);
                    }
                    catch { }
                    finally { try { procs[i].Dispose(); } catch { } }
                }
            }
            catch { }
        }

        private string EnsureStandaloneElectronRuntime()
        {
            string blitzDir = FindBlitzInstallDir();
            if (string.IsNullOrEmpty(blitzDir)) return null;

            string appSourceDir = Path.Combine(aramDir, "electron");
            if (!File.Exists(Path.Combine(appSourceDir, "package.json")) || !File.Exists(Path.Combine(appSourceDir, "src\\index.js")))
            {
                return null;
            }

            try
            {
                string runtimeDir = Path.Combine(aramDir, "runtime");
                Directory.CreateDirectory(runtimeDir);

                string srcExe = Path.Combine(blitzDir, "Blitz.exe");
                string targetExe = Path.Combine(runtimeDir, "AramMayhemApp.exe");

                bool needPatch = false;
                if (!File.Exists(targetExe))
                {
                    needPatch = true;
                }
                else
                {
                    FileInfo srcFi = new FileInfo(srcExe);
                    FileInfo dstFi = new FileInfo(targetExe);
                    if (dstFi.Length < srcFi.Length - 2000000L) needPatch = true;
                    try
                    {
                        FileVersionInfo vi = FileVersionInfo.GetVersionInfo(targetExe);
                        if (!string.Equals(vi.ProductName, "Aram Mayhem", StringComparison.Ordinal))
                        {
                            needPatch = true;
                        }
                    }
                    catch { needPatch = true; }
                }

                if (needPatch)
                {
                    KillProcessesByName("AramMayhemApp");
                    File.Copy(srcExe, targetExe, true);
                    PeBrandPatcher.PatchExecutableBranding(targetExe, iconPath, "Aram Mayhem", "Aram Mayhem");
                }

                string[] topFiles = Directory.GetFiles(blitzDir);
                for (int i = 0; i < topFiles.Length; i++)
                {
                    string fileName = Path.GetFileName(topFiles[i]);
                    if (fileName.Equals("Blitz.exe", StringComparison.OrdinalIgnoreCase)) continue;
                    if (fileName.Equals("Uninstall Blitz.exe", StringComparison.OrdinalIgnoreCase)) continue;
                    CopyFileIfChanged(topFiles[i], Path.Combine(runtimeDir, fileName));
                }

                MirrorDirectory(Path.Combine(blitzDir, "locales"), Path.Combine(runtimeDir, "locales"));

                string resDir = Path.Combine(runtimeDir, "resources");
                Directory.CreateDirectory(resDir);
                string staleAsar = Path.Combine(resDir, "app.asar");
                if (File.Exists(staleAsar))
                {
                    try { File.Delete(staleAsar); } catch { }
                }
                MirrorDirectory(appSourceDir, Path.Combine(resDir, "app"));

                return File.Exists(targetExe) ? targetExe : null;
            }
            catch { return null; }
        }

        private bool TryLaunchStandaloneElectron(string appUrl)
        {
            string appExe = EnsureStandaloneElectronRuntime();
            if (string.IsNullOrEmpty(appExe)) return false;

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = appExe,
                    Arguments = string.Format("--url=\"{0}\" --no-tray", appUrl),
                    WorkingDirectory = Path.GetDirectoryName(appExe),
                    UseShellExecute = false
                };
                browserProcess = Process.Start(psi);
                if (browserProcess != null)
                {
                    usingStandaloneElectron = true;
                    return true;
                }
            }
            catch { }
            return false;
        }

        private bool EnsureNodeServerRunning()
        {
            if (CheckHealthEndpoint(serverPort)) return true;

            string serverScript = Path.Combine(appDir, "server\\server.mjs");
            if (File.Exists(serverScript))
            {
                List<NodeRuntimeCandidate> runtimes = FindNodeRuntimes();
                for (int i = 0; i < runtimes.Count; i++)
                {
                    NodeRuntimeCandidate cand = runtimes[i];
                    ProcessStartInfo psi = new ProcessStartInfo
                    {
                        FileName = cand.ExePath,
                        Arguments = "\"" + serverScript + "\"",
                        WorkingDirectory = appDir,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WindowStyle = ProcessWindowStyle.Hidden
                    };
                    psi.EnvironmentVariables["PORT"] = serverPort.ToString();
                    if (cand.UseElectronAsNode) psi.EnvironmentVariables["ELECTRON_RUN_AS_NODE"] = "1";

                    Process proc = null;
                    try { proc = Process.Start(psi); }
                    catch { proc = null; }
                    if (proc == null) continue;

                    DateTime deadline = DateTime.UtcNow.AddSeconds(6);
                    while (DateTime.UtcNow < deadline)
                    {
                        if (CheckHealthEndpoint(serverPort))
                        {
                            nodeProcess = proc;
                            return true;
                        }
                        if (proc.HasExited) break;
                        Thread.Sleep(120);
                    }

                    try
                    {
                        if (!proc.HasExited) proc.Kill();
                        proc.Dispose();
                    }
                    catch { }
                }
            }

            return StartEmbeddedFallbackServer();
        }

        private bool StartEmbeddedFallbackServer()
        {
            try
            {
                if (fallbackServer != null)
                {
                    fallbackServer.Stop();
                    fallbackServer = null;
                }
                fallbackServer = new EmbeddedMayhemHttpServer(appDir, serverPort);
                fallbackServer.Start();

                DateTime deadline = DateTime.UtcNow.AddSeconds(3);
                while (DateTime.UtcNow < deadline)
                {
                    if (CheckHealthEndpoint(serverPort)) return true;
                    Thread.Sleep(50);
                }
            }
            catch { }
            return false;
        }

        private void StartDesktopApp()
        {
            if (!EnsureNodeServerRunning())
            {
                MessageBox.Show("Không thể khởi động máy chủ nội bộ trên cổng " + serverPort, "Aram Mayhem", MessageBoxButtons.OK, MessageBoxIcon.Error);
                ShutdownAll(true);
                return;
            }

            launchTimeUtc = DateTime.UtcNow;
            string pageRel = appDir.Equals(aramDir, StringComparison.OrdinalIgnoreCase)
                ? "/index.html?desktop=1"
                : "/AramMayhem/index.html?desktop=1";
            string targetUrl = baseUrl + pageRel;

            if (!TryLaunchStandaloneElectron(targetUrl))
            {
                string browserExe = FindBrowserExecutable();
                if (string.IsNullOrEmpty(browserExe))
                {
                    MessageBox.Show("Không tìm thấy Microsoft Edge hoặc Google Chrome.", "Aram Mayhem", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    ShutdownAll(true);
                    return;
                }

                string profileDir = Path.Combine(aramDir, ".tmp_aram_desktop_profile");
                if (!Directory.Exists(profileDir))
                {
                    try { Directory.CreateDirectory(profileDir); } catch { }
                }

                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = browserExe,
                    Arguments = string.Format("--app=\"{0}\" --user-data-dir=\"{1}\" --window-size=1420,860 --no-first-run --no-default-browser-check", targetUrl, profileDir),
                    WorkingDirectory = appDir,
                    UseShellExecute = false
                };

                try
                {
                    browserProcess = Process.Start(psi);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Không thể mở cửa sổ ứng dụng: " + ex.Message, "Aram Mayhem", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    ShutdownAll(true);
                    return;
                }
            }

            monitorTimer = new System.Windows.Forms.Timer { Interval = 350 };
            monitorTimer.Tick += MonitorWindowTick;
            monitorTimer.Start();
        }

        private void MonitorWindowTick(object sender, EventArgs e)
        {
            if (isShuttingDown) return;

            if (usingStandaloneElectron && browserProcess != null && browserProcess.HasExited)
            {
                ShutdownAll(true);
                return;
            }

            if (appHwnd == IntPtr.Zero || !NativeMethods.IsWindow(appHwnd))
            {
                if (appHwnd != IntPtr.Zero)
                {
                    ShutdownAll(true);
                    return;
                }

                IntPtr found = FindMayhemWindowHandle();
                if (found != IntPtr.Zero)
                {
                    appHwnd = found;
                    ApplyWindowIcons(appHwnd);
                }
                else if ((DateTime.UtcNow - launchTimeUtc).TotalSeconds > 20 && browserProcess != null && browserProcess.HasExited)
                {
                    ShutdownAll(true);
                }
            }
        }

        private IntPtr FindMayhemWindowHandle()
        {
            int targetPid = 0;
            try
            {
                if (browserProcess != null && !browserProcess.HasExited) targetPid = browserProcess.Id;
            }
            catch { targetPid = 0; }

            IntPtr pidMatched = IntPtr.Zero;
            IntPtr titleMatched = IntPtr.Zero;

            NativeMethods.EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                StringBuilder cls = new StringBuilder(64);
                NativeMethods.GetClassName(hWnd, cls, cls.Capacity);
                if (!cls.ToString().StartsWith("Chrome_WidgetWin", StringComparison.Ordinal)) return true;

                StringBuilder title = new StringBuilder(512);
                NativeMethods.GetWindowText(hWnd, title, title.Capacity);
                string titleStr = title.ToString();
                if (string.IsNullOrEmpty(titleStr) || titleStr.IndexOf("DevTools", StringComparison.OrdinalIgnoreCase) >= 0) return true;

                uint pid;
                NativeMethods.GetWindowThreadProcessId(hWnd, out pid);

                if (targetPid > 0 && (int)pid == targetPid)
                {
                    if (NativeMethods.IsWindowVisible(hWnd) || NativeMethods.IsIconic(hWnd))
                    {
                        pidMatched = hWnd;
                        return false;
                    }
                    return true;
                }

                if (usingStandaloneElectron) return true;

                if (NativeMethods.IsWindowVisible(hWnd) &&
                    (titleStr.IndexOf("Aram Mayhem", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     titleStr.IndexOf("127.0.0.1:" + serverPort, StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    titleMatched = hWnd;
                }
                return true;
            }, IntPtr.Zero);

            return pidMatched != IntPtr.Zero ? pidMatched : titleMatched;
        }

        private void ApplyWindowIcons(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero) return;
            try
            {
                if (loadedTrayIcon != null) NativeMethods.SendMessage(hWnd, NativeMethods.WM_SETICON, new IntPtr(NativeMethods.ICON_SMALL), loadedTrayIcon.Handle);
                if (loadedBigIcon != null) NativeMethods.SendMessage(hWnd, NativeMethods.WM_SETICON, new IntPtr(NativeMethods.ICON_BIG), loadedBigIcon.Handle);
            }
            catch { }
        }

        private void ShowAppWindow()
        {
            if (appHwnd == IntPtr.Zero || !NativeMethods.IsWindow(appHwnd))
            {
                appHwnd = FindMayhemWindowHandle();
            }
            if (appHwnd != IntPtr.Zero && NativeMethods.IsWindow(appHwnd))
            {
                NativeMethods.ShowWindow(appHwnd, NativeMethods.IsIconic(appHwnd) ? NativeMethods.SW_RESTORE : NativeMethods.SW_SHOW);
                uint fgThread = 0;
                uint pidTmp;
                IntPtr fgWnd = NativeMethods.GetForegroundWindow();
                if (fgWnd != IntPtr.Zero) fgThread = NativeMethods.GetWindowThreadProcessId(fgWnd, out pidTmp);
                uint curThread = NativeMethods.GetCurrentThreadId();
                if (fgThread != 0 && fgThread != curThread) NativeMethods.AttachThreadInput(curThread, fgThread, true);
                NativeMethods.SetForegroundWindow(appHwnd);
                if (fgThread != 0 && fgThread != curThread) NativeMethods.AttachThreadInput(curThread, fgThread, false);
            }
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    Dictionary<string, object> body = new Dictionary<string, object>();
                    body["triggerFocusApp"] = true;
                    HttpPostJson(baseUrl + "/api/mayhem/state", json.Serialize(body));
                }
                catch { }
            });
        }

        private void CreateDesktopShortcut(bool notifyUser)
        {
            try
            {
                string desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                string shortcutPath = Path.Combine(desktopPath, "Aram Mayhem.lnk");
                string exePath = Application.ExecutablePath;

                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                object shell = Activator.CreateInstance(shellType);
                object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
                Type shortcutType = shortcut.GetType();

                shortcutType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { exePath });
                shortcutType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { aramDir });
                shortcutType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { "Aram Mayhem - PeakBuild Advisor" });
                if (File.Exists(iconPath)) shortcutType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { iconPath + ",0" });
                shortcutType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);

                if (notifyUser && trayIcon != null)
                {
                    trayIcon.ShowBalloonTip(2500, "Aram Mayhem", "Đã tạo lối tắt Aram Mayhem ngoài Desktop!", ToolTipIcon.Info);
                }
            }
            catch (Exception ex)
            {
                if (notifyUser) MessageBox.Show("Không thể tạo Shortcut: " + ex.Message, "Aram Mayhem", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private static void HttpPostJson(string url, string payload)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(payload);
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "POST";
            req.Proxy = null;
            req.ContentType = "application/json; charset=utf-8";
            req.ContentLength = bytes.Length;
            req.Timeout = 3000;
            using (Stream reqStream = req.GetRequestStream()) reqStream.Write(bytes, 0, bytes.Length);
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse()) resp.Close();
        }

        private void SafeBeginInvoke(Action action)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(action); }
            catch { }
        }

        private void ShutdownAll(bool closeBrowserWindow)
        {
            lock (syncLock)
            {
                if (isShuttingDown) return;
                isShuttingDown = true;
            }
            try { if (monitorTimer != null) { monitorTimer.Stop(); monitorTimer.Dispose(); } } catch { }
            try { if (trayIcon != null) { trayIcon.Visible = false; trayIcon.Dispose(); } } catch { }
            if (closeBrowserWindow && appHwnd != IntPtr.Zero && NativeMethods.IsWindow(appHwnd))
            {
                try { NativeMethods.PostMessage(appHwnd, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero); } catch { }
            }
            if (browserProcess != null)
            {
                try { if (!browserProcess.HasExited) browserProcess.Kill(); browserProcess.Dispose(); } catch { }
            }
            if (nodeProcess != null)
            {
                try { if (!nodeProcess.HasExited) nodeProcess.Kill(); nodeProcess.Dispose(); } catch { }
            }
            if (fallbackServer != null)
            {
                try { fallbackServer.Stop(); } catch { }
                fallbackServer = null;
            }
            try { if (wakeEvent != null) wakeEvent.Close(); } catch { }
            try { Application.Exit(); } catch { }
        }
    }

    internal sealed class EmbeddedMayhemHttpServer
    {
        private const string GAS_TARGET_URL = "https://script.google.com/macros/s/AKfycbyTs0IMHFSOi9NH-UPPCq85oieHpM7w_dKE1WdJxj01vDB4ycdwPvo9udh8Df-Ashg_Fg/exec";
        private static readonly object tlsLock = new object();
        private static bool tlsConfigured = false;

        private static readonly Dictionary<string, string> MIME_TYPES = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { ".html", "text/html; charset=UTF-8" },
            { ".css", "text/css; charset=UTF-8" },
            { ".js", "application/javascript; charset=UTF-8" },
            { ".mjs", "application/javascript; charset=UTF-8" },
            { ".json", "application/json; charset=UTF-8" },
            { ".png", "image/png" },
            { ".jpg", "image/jpeg" },
            { ".jpeg", "image/jpeg" },
            { ".svg", "image/svg+xml" },
            { ".ico", "image/x-icon" },
            { ".webp", "image/webp" },
            { ".woff2", "font/woff2" }
        };

        private readonly string rootDir;
        private readonly int port;
        private readonly object stateLock = new object();
        private TcpListener listener;
        private Thread acceptThread;
        private volatile bool running = false;
        private long focusAppSeq = 0;
        private string recommendedItemPath = "";
        private long updatedAt = NowMs();

        public EmbeddedMayhemHttpServer(string appRootDir, int listenPort)
        {
            rootDir = appRootDir;
            port = listenPort;
            EnsureTlsConfigured();
        }

        private static long NowMs()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        private static JavaScriptSerializer CreateSerializer()
        {
            return new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };
        }

        private static void EnsureTlsConfigured()
        {
            if (tlsConfigured) return;
            lock (tlsLock)
            {
                if (tlsConfigured) return;
                try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072 | (SecurityProtocolType)768; } catch { }
                try { ServicePointManager.Expect100Continue = false; } catch { }
                try
                {
                    RemoteCertificateValidationCallback existing = ServicePointManager.ServerCertificateValidationCallback;
                    ServicePointManager.ServerCertificateValidationCallback = delegate(object sender, X509Certificate cert, X509Chain chain, SslPolicyErrors errors)
                    {
                        HttpWebRequest req = sender as HttpWebRequest;
                        if (req != null && req.Address != null && (req.Address.Host == "127.0.0.1" || req.Address.Host == "localhost"))
                        {
                            return true;
                        }
                        if (existing != null) return existing(sender, cert, chain, errors);
                        return errors == SslPolicyErrors.None;
                    };
                }
                catch { }
                tlsConfigured = true;
            }
        }

        public void Start()
        {
            if (running) return;
            running = true;
            listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            acceptThread = new Thread(AcceptLoop) { IsBackground = true };
            acceptThread.Start();
        }

        public void Stop()
        {
            running = false;
            try { if (listener != null) listener.Stop(); } catch { }
        }

        private void AcceptLoop()
        {
            while (running)
            {
                try
                {
                    TcpClient client = listener.AcceptTcpClient();
                    ThreadPool.QueueUserWorkItem(HandleClient, client);
                }
                catch
                {
                    if (!running) break;
                    Thread.Sleep(50);
                }
            }
        }

        private sealed class ParsedHttpRequest
        {
            public string Method;
            public string Path;
            public string Body;
        }

        private static int FindHeaderEnd(List<byte> buf)
        {
            for (int i = 0; i <= buf.Count - 4; i++)
            {
                if (buf[i] == 13 && buf[i + 1] == 10 && buf[i + 2] == 13 && buf[i + 3] == 10) return i;
            }
            return -1;
        }

        private static ParsedHttpRequest ReadHttpRequest(NetworkStream stream)
        {
            List<byte> buf = new List<byte>(4096);
            byte[] tmp = new byte[4096];
            int headerEnd = -1;

            while (headerEnd < 0)
            {
                int n = stream.Read(tmp, 0, tmp.Length);
                if (n <= 0) return null;
                for (int i = 0; i < n; i++) buf.Add(tmp[i]);
                headerEnd = FindHeaderEnd(buf);
                if (buf.Count > 1048576) return null;
            }

            string headerText = Encoding.ASCII.GetString(buf.ToArray(), 0, headerEnd);
            string[] lines = headerText.Split(new string[] { "\r\n" }, StringSplitOptions.None);
            if (lines.Length == 0) return null;

            string[] parts = lines[0].Split(' ');
            if (parts.Length < 2) return null;

            int contentLength = 0;
            bool expectContinue = false;
            for (int i = 1; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon <= 0) continue;
                string name = lines[i].Substring(0, colon).Trim();
                string val = lines[i].Substring(colon + 1).Trim();
                if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                {
                    int cl;
                    if (int.TryParse(val, out cl) && cl > 0) contentLength = Math.Min(cl, 32 * 1024 * 1024);
                }
                else if (name.Equals("Expect", StringComparison.OrdinalIgnoreCase) && val.IndexOf("100-continue", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    expectContinue = true;
                }
            }

            if (expectContinue)
            {
                byte[] cont = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");
                stream.Write(cont, 0, cont.Length);
            }

            int bodyStart = headerEnd + 4;
            int alreadyHave = buf.Count - bodyStart;
            byte[] bodyBytes = new byte[contentLength];
            if (contentLength > 0)
            {
                int copyLen = Math.Min(alreadyHave, contentLength);
                if (copyLen > 0) buf.CopyTo(bodyStart, bodyBytes, 0, copyLen);
                int offset = copyLen;
                while (offset < contentLength)
                {
                    int n = stream.Read(bodyBytes, offset, contentLength - offset);
                    if (n <= 0) break;
                    offset += n;
                }
            }

            string rawTarget = parts[1];
            int qIdx = rawTarget.IndexOf('?');
            string pathPart = qIdx >= 0 ? rawTarget.Substring(0, qIdx) : rawTarget;

            return new ParsedHttpRequest
            {
                Method = parts[0].ToUpperInvariant(),
                Path = pathPart,
                Body = contentLength > 0 ? Encoding.UTF8.GetString(bodyBytes) : ""
            };
        }

        private void HandleClient(object state)
        {
            TcpClient client = (TcpClient)state;
            try
            {
                client.ReceiveTimeout = 10000;
                client.SendTimeout = 10000;
                using (client)
                using (NetworkStream stream = client.GetStream())
                {
                    ParsedHttpRequest req = ReadHttpRequest(stream);
                    if (req == null) return;

                    if (req.Method == "OPTIONS")
                    {
                        WriteHttpResponse(stream, 204, "No Content", "text/plain; charset=UTF-8", new byte[0], false);
                        return;
                    }

                    if (req.Path == "/api/proxy" && req.Method == "POST")
                    {
                        SendJsonResponse(stream, 200, "OK", HandleGasProxy(req.Body));
                        return;
                    }

                    if (req.Path == "/api/mayhem/health" && req.Method == "GET")
                    {
                        Dictionary<string, object> health = new Dictionary<string, object>();
                        health["status"] = "ok";
                        health["app"] = "passion-mayhem-desktop";
                        health["apiVersion"] = 3;
                        health["features"] = new string[] { "focusApp", "liveClient", "importItemSet" };
                        health["port"] = port;
                        SendJsonResponse(stream, 200, "OK", health);
                        return;
                    }

                    if (req.Path == "/api/mayhem/live-client" && req.Method == "GET")
                    {
                        SendJsonResponse(stream, 200, "OK", FetchRiotLiveClient());
                        return;
                    }

                    if (req.Path == "/api/mayhem/import-item-set" && req.Method == "POST")
                    {
                        try
                        {
                            SendJsonResponse(stream, 200, "OK", ImportRecommendedItemSet(req.Body));
                        }
                        catch (Exception ex)
                        {
                            Dictionary<string, object> err = new Dictionary<string, object>();
                            err["status"] = "error";
                            err["message"] = ex.Message;
                            SendJsonResponse(stream, 400, "Bad Request", err);
                        }
                        return;
                    }

                    if (req.Path == "/api/mayhem/state" && req.Method == "GET")
                    {
                        lock (stateLock)
                        {
                            Dictionary<string, object> snap = new Dictionary<string, object>();
                            snap["focusAppSeq"] = focusAppSeq;
                            snap["recommendedItemPath"] = recommendedItemPath;
                            snap["updatedAt"] = updatedAt;
                            SendJsonResponse(stream, 200, "OK", snap);
                        }
                        return;
                    }

                    if (req.Path == "/api/mayhem/state" && req.Method == "POST")
                    {
                        JavaScriptSerializer js = CreateSerializer();
                        Dictionary<string, object> body = string.IsNullOrEmpty(req.Body)
                            ? new Dictionary<string, object>()
                            : (js.Deserialize<Dictionary<string, object>>(req.Body) ?? new Dictionary<string, object>());
                        lock (stateLock)
                        {
                            updatedAt = NowMs();
                            if (body.ContainsKey("triggerFocusApp") && body["triggerFocusApp"] != null && Convert.ToBoolean(body["triggerFocusApp"]))
                            {
                                focusAppSeq += 1;
                            }
                            Dictionary<string, object> resp = new Dictionary<string, object>();
                            resp["status"] = "ok";
                            resp["focusAppSeq"] = focusAppSeq;
                            SendJsonResponse(stream, 200, "OK", resp);
                        }
                        return;
                    }

                    TryServeStaticFile(stream, req.Path);
                }
            }
            catch { }
        }

        private List<string> DiscoverLeagueConfigDirs()
        {
            List<string> dirs = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string[] procNames = new string[] { "League of Legends", "LeagueClientUx", "LeagueClient" };
            for (int i = 0; i < procNames.Length; i++)
            {
                try
                {
                    Process[] procs = Process.GetProcessesByName(procNames[i]);
                    for (int j = 0; j < procs.Length; j++)
                    {
                        try
                        {
                            string exePath = procs[j].MainModule.FileName;
                            string dir = Path.GetDirectoryName(exePath);
                            while (!string.IsNullOrEmpty(dir))
                            {
                                string cfgDir = Path.Combine(dir, "Config");
                                if (Directory.Exists(cfgDir) && (File.Exists(Path.Combine(cfgDir, "game.cfg")) || File.Exists(Path.Combine(cfgDir, "PersistedSettings.json"))))
                                {
                                    if (seen.Add(cfgDir)) dirs.Add(cfgDir);
                                    break;
                                }
                                DirectoryInfo parent = Directory.GetParent(dir);
                                dir = parent != null ? parent.FullName : null;
                            }
                        }
                        catch { }
                        finally { try { procs[j].Dispose(); } catch { } }
                    }
                }
                catch { }
            }

            string[] drives = new string[] { "C:", "D:", "E:", "F:", "G:" };
            string[] subPaths = new string[] { "\\Riot Games\\League of Legends\\Config", "\\Games\\Riot Games\\League of Legends\\Config" };
            for (int d = 0; d < drives.Length; d++)
            {
                for (int sp = 0; sp < subPaths.Length; sp++)
                {
                    string candidate = drives[d] + subPaths[sp];
                    try { if (Directory.Exists(candidate) && seen.Add(candidate)) dirs.Add(candidate); }
                    catch { }
                }
            }
            return dirs;
        }

        private List<string> DiscoverLeagueRootDirs()
        {
            List<string> roots = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> cfgDirs = DiscoverLeagueConfigDirs();
            for (int i = 0; i < cfgDirs.Count; i++)
            {
                try
                {
                    DirectoryInfo p = Directory.GetParent(cfgDirs[i]);
                    if (p != null && Directory.Exists(p.FullName) && seen.Add(p.FullName)) roots.Add(p.FullName);
                }
                catch { }
            }
            return roots;
        }

        private static string ReadTextShared(string filePath)
        {
            using (FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (StreamReader sr = new StreamReader(fs, Encoding.UTF8))
            {
                return sr.ReadToEnd();
            }
        }

        private static string HttpGetBasicAuth(string url, string password, int timeoutMs)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Proxy = null;
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            string token = Convert.ToBase64String(Encoding.ASCII.GetBytes("riot:" + password));
            req.Headers[HttpRequestHeader.Authorization] = "Basic " + token;
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                return sr.ReadToEnd();
            }
        }

        private Dictionary<string, object> TryReadLcuSession(out string gameflowPhase)
        {
            gameflowPhase = "";
            List<string> roots = DiscoverLeagueRootDirs();
            for (int i = 0; i < roots.Count; i++)
            {
                string lockPath = Path.Combine(roots[i], "lockfile");
                if (!File.Exists(lockPath)) continue;
                try
                {
                    string[] parts = ReadTextShared(lockPath).Trim().Split(':');
                    if (parts.Length < 4) continue;
                    string lcuPort = parts[2].Trim();
                    string lcuPass = parts[3].Trim();
                    string proto = parts.Length >= 5 && !string.IsNullOrEmpty(parts[4].Trim()) ? parts[4].Trim() : "https";
                    string baseUri = proto + "://127.0.0.1:" + lcuPort;

                    JavaScriptSerializer js = CreateSerializer();
                    string phaseRaw = HttpGetBasicAuth(baseUri + "/lol-gameflow/v1/gameflow-phase", lcuPass, 900);
                    gameflowPhase = (phaseRaw ?? "").Trim().Trim('"');

                    if (gameflowPhase == "ChampSelect")
                    {
                        string csRaw = HttpGetBasicAuth(baseUri + "/lol-champ-select/v1/session", lcuPass, 900);
                        Dictionary<string, object> cs = js.Deserialize<Dictionary<string, object>>(csRaw);
                        if (cs != null)
                        {
                            long localCellId = cs.ContainsKey("localPlayerCellId") && cs["localPlayerCellId"] != null ? Convert.ToInt64(cs["localPlayerCellId"]) : -1;
                            int chosenChampId = 0;
                            IList myTeam = cs.ContainsKey("myTeam") ? cs["myTeam"] as IList : null;
                            if (myTeam != null)
                            {
                                for (int t = 0; t < myTeam.Count; t++)
                                {
                                    Dictionary<string, object> tm = myTeam[t] as Dictionary<string, object>;
                                    if (tm == null) continue;
                                    int cid = tm.ContainsKey("championId") && tm["championId"] != null ? Convert.ToInt32(tm["championId"]) : 0;
                                    int cintent = tm.ContainsKey("championPickIntent") && tm["championPickIntent"] != null ? Convert.ToInt32(tm["championPickIntent"]) : 0;
                                    long cellId = tm.ContainsKey("cellId") && tm["cellId"] != null ? Convert.ToInt64(tm["cellId"]) : -99;
                                    if (cellId == localCellId) chosenChampId = cid > 0 ? cid : cintent;
                                }
                            }

                            List<int> benchChamps = new List<int>();
                            IList benchRaw = cs.ContainsKey("benchChampions") ? cs["benchChampions"] as IList : null;
                            if (benchRaw != null)
                            {
                                for (int b = 0; b < benchRaw.Count; b++)
                                {
                                    Dictionary<string, object> bc = benchRaw[b] as Dictionary<string, object>;
                                    int bcId = bc != null && bc.ContainsKey("championId") && bc["championId"] != null
                                        ? Convert.ToInt32(bc["championId"])
                                        : (bc == null && benchRaw[b] != null ? Convert.ToInt32(benchRaw[b]) : 0);
                                    if (bcId > 0) benchChamps.Add(bcId);
                                }
                            }

                            Dictionary<string, object> res = new Dictionary<string, object>();
                            res["connected"] = true;
                            res["phase"] = "ChampSelect";
                            res["source"] = "lcu-lockfile";
                            res["championId"] = chosenChampId;
                            res["benchChampionIds"] = benchChamps.ToArray();
                            return res;
                        }
                    }
                    else if (!string.IsNullOrEmpty(gameflowPhase) && gameflowPhase != "None")
                    {
                        Dictionary<string, object> res = new Dictionary<string, object>();
                        res["connected"] = false;
                        res["phase"] = gameflowPhase;
                        res["source"] = "lcu-lockfile";
                        return res;
                    }
                }
                catch { }
            }
            return null;
        }

        private Dictionary<string, object> TryReadLatestR3dLogRoster()
        {
            bool gameProcRunning = false;
            try { gameProcRunning = Process.GetProcessesByName("League of Legends").Length > 0; } catch { }
            if (!gameProcRunning) return null;

            List<string> roots = DiscoverLeagueRootDirs();
            FileInfo newestLog = null;
            for (int i = 0; i < roots.Count; i++)
            {
                string gameLogsDir = Path.Combine(roots[i], "Logs\\GameLogs");
                if (!Directory.Exists(gameLogsDir)) continue;
                try
                {
                    foreach (string sub in Directory.GetDirectories(gameLogsDir))
                    {
                        foreach (string logFile in Directory.GetFiles(sub, "*_r3dlog.txt"))
                        {
                            FileInfo fi = new FileInfo(logFile);
                            if (newestLog == null || fi.LastWriteTimeUtc > newestLog.LastWriteTimeUtc) newestLog = fi;
                        }
                    }
                }
                catch { }
            }

            if (newestLog == null || (DateTime.UtcNow - newestLog.LastWriteTimeUtc).TotalMinutes > 45.0) return null;
            try
            {
                string content = ReadTextShared(newestLog.FullName);
                if (content.IndexOf("GAMESTATE_ENDGAME", StringComparison.Ordinal) >= 0 ||
                    content.IndexOf("GAMESTATE_EXIT", StringComparison.Ordinal) >= 0)
                {
                    return null;
                }

                Regex rx = new Regex(@"ROST\|\s+CONNECTION READY\s+\|\s+(TeamOrder|TeamChaos)\s+\d+\)\s+'([^']+)'(\s+\*\*LOCAL\*\*)?\s+-\s+Champion\(([^)]+)\)");
                MatchCollection matches = rx.Matches(content);
                if (matches.Count == 0) return null;

                string localChamp = "";
                for (int m = 0; m < matches.Count; m++)
                {
                    if (!string.IsNullOrEmpty(matches[m].Groups[3].Value))
                    {
                        localChamp = matches[m].Groups[4].Value;
                        break;
                    }
                }

                if (string.IsNullOrEmpty(localChamp)) return null;
                Dictionary<string, object> activeOut = new Dictionary<string, object>();
                activeOut["championName"] = localChamp;
                activeOut["rawChampionKey"] = localChamp;
                activeOut["level"] = 3;
                activeOut["currentGold"] = 1400.0;

                Dictionary<string, object> res = new Dictionary<string, object>();
                res["connected"] = true;
                res["phase"] = "LoadingScreen";
                res["source"] = "r3dlog";
                res["gameTime"] = 0.0;
                res["activePlayer"] = activeOut;
                return res;
            }
            catch { return null; }
        }

        private Dictionary<string, object> ImportRecommendedItemSet(string rawBody)
        {
            JavaScriptSerializer js = CreateSerializer();
            Dictionary<string, object> body = string.IsNullOrEmpty(rawBody)
                ? new Dictionary<string, object>()
                : js.Deserialize<Dictionary<string, object>>(rawBody);
            if (body == null) throw new Exception("Empty item set payload");

            List<string> cfgDirs = DiscoverLeagueConfigDirs();
            string targetCfg = cfgDirs.Count > 0 ? cfgDirs[0] : "";
            if (string.IsNullOrEmpty(targetCfg)) throw new Exception("Không tìm thấy thư mục Config của LMHT");

            string recDir = Path.Combine(targetCfg, "Global\\Recommended");
            Directory.CreateDirectory(recDir);
            string outPath = Path.Combine(recDir, "!!!aram-mayhem.json");

            string champKey = body.ContainsKey("championKey") && body["championKey"] != null ? Convert.ToString(body["championKey"]) : "any";
            string title = body.ContainsKey("title") && body["title"] != null ? Convert.ToString(body["title"]) : ("Aram Mayhem: " + champKey);
            IList blocksIn = body.ContainsKey("blocks") ? body["blocks"] as IList : null;

            List<object> blocksOut = new List<object>();
            if (blocksIn != null)
            {
                for (int bi = 0; bi < blocksIn.Count; bi++)
                {
                    Dictionary<string, object> blk = blocksIn[bi] as Dictionary<string, object>;
                    if (blk == null) continue;
                    string blkTitle = blk.ContainsKey("type") && blk["type"] != null ? Convert.ToString(blk["type"]) : "Gợi Ý Trang Bị";
                    IList itemsIn = blk.ContainsKey("items") ? blk["items"] as IList : null;
                    List<object> itemsOut = new List<object>();
                    if (itemsIn != null)
                    {
                        for (int ii = 0; ii < itemsIn.Count; ii++)
                        {
                            Dictionary<string, object> it = itemsIn[ii] as Dictionary<string, object>;
                            string itemId = (it != null && it.ContainsKey("id") ? Convert.ToString(it["id"]) : Convert.ToString(itemsIn[ii]) ?? "").Trim();
                            if (!Regex.IsMatch(itemId, @"^\d+$")) continue;
                            Dictionary<string, object> itEntry = new Dictionary<string, object>();
                            itEntry["id"] = itemId;
                            itEntry["count"] = 1;
                            itemsOut.Add(itEntry);
                        }
                    }
                    if (itemsOut.Count > 0)
                    {
                        Dictionary<string, object> bObj = new Dictionary<string, object>();
                        bObj["recMath"] = false;
                        bObj["minSummonerLevel"] = -1;
                        bObj["maxSummonerLevel"] = -1;
                        bObj["showIfSummonerSpell"] = "";
                        bObj["hideIfSummonerSpell"] = "";
                        bObj["type"] = blkTitle;
                        bObj["items"] = itemsOut.ToArray();
                        blocksOut.Add(bObj);
                    }
                }
            }

            Dictionary<string, object> itemSetDoc = new Dictionary<string, object>();
            itemSetDoc["title"] = title;
            itemSetDoc["championKey"] = champKey;
            itemSetDoc["map"] = "any";
            itemSetDoc["mode"] = "any";
            itemSetDoc["type"] = "custom";
            itemSetDoc["priority"] = true;
            itemSetDoc["sortrank"] = 1000000001;
            itemSetDoc["blocks"] = blocksOut.ToArray();

            File.WriteAllText(outPath, js.Serialize(itemSetDoc), new UTF8Encoding(false));
            lock (stateLock) { recommendedItemPath = outPath; }

            Dictionary<string, object> ok = new Dictionary<string, object>();
            ok["status"] = "ok";
            ok["path"] = outPath;
            ok["championKey"] = champKey;
            ok["blocksCount"] = blocksOut.Count;
            return ok;
        }

        private Dictionary<string, object> FetchRiotLiveClient()
        {
            Dictionary<string, object> fail = new Dictionary<string, object>();
            fail["connected"] = false;
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://127.0.0.1:2999/liveclientdata/allgamedata");
                req.Method = "GET";
                req.Proxy = null;
                req.Timeout = 1000;
                req.ReadWriteTimeout = 1000;

                string raw;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    raw = sr.ReadToEnd();
                }

                JavaScriptSerializer js = CreateSerializer();
                Dictionary<string, object> data = js.Deserialize<Dictionary<string, object>>(raw);
                Dictionary<string, object> gameData = data != null && data.ContainsKey("gameData") ? data["gameData"] as Dictionary<string, object> : null;
                Dictionary<string, object> active = data != null && data.ContainsKey("activePlayer") ? data["activePlayer"] as Dictionary<string, object> : null;
                IList allPlayersRaw = data != null && data.ContainsKey("allPlayers") ? data["allPlayers"] as IList : null;

                string activeSummoner = active != null && active.ContainsKey("summonerName") && active["summonerName"] != null ? Convert.ToString(active["summonerName"]) : "";
                string activeRiotId = active != null && active.ContainsKey("riotId") && active["riotId"] != null ? Convert.ToString(active["riotId"]) : "";
                string activeChamp = "";
                string activeRawKey = "";
                object[] activeItems = new object[0];

                if (allPlayersRaw != null)
                {
                    for (int i = 0; i < allPlayersRaw.Count; i++)
                    {
                        Dictionary<string, object> p = allPlayersRaw[i] as Dictionary<string, object>;
                        if (p == null) continue;
                        string pChamp = p.ContainsKey("championName") && p["championName"] != null ? Convert.ToString(p["championName"]) : "";
                        string pRawChamp = p.ContainsKey("rawChampionName") && p["rawChampionName"] != null ? Convert.ToString(p["rawChampionName"]) : "";
                        string pRawKey = pRawChamp.Replace("game_character_displayname_", "");
                        string pSum = p.ContainsKey("summonerName") && p["summonerName"] != null ? Convert.ToString(p["summonerName"]) : "";
                        string pRiot = p.ContainsKey("riotId") && p["riotId"] != null ? Convert.ToString(p["riotId"]) : "";

                        if (active != null && ((pSum == activeSummoner && !string.IsNullOrEmpty(pSum)) || (pRiot == activeRiotId && !string.IsNullOrEmpty(pRiot))))
                        {
                            activeChamp = pChamp;
                            activeRawKey = pRawKey;
                            List<object> itemsOut = new List<object>();
                            IList pItems = p.ContainsKey("items") ? p["items"] as IList : null;
                            if (pItems != null)
                            {
                                for (int j = 0; j < pItems.Count; j++)
                                {
                                    Dictionary<string, object> it = pItems[j] as Dictionary<string, object>;
                                    if (it == null) continue;
                                    Dictionary<string, object> itObj = new Dictionary<string, object>();
                                    itObj["itemID"] = it.ContainsKey("itemID") ? it["itemID"] : 0;
                                    itObj["displayName"] = it.ContainsKey("displayName") ? it["displayName"] : "";
                                    itemsOut.Add(itObj);
                                }
                            }
                            activeItems = itemsOut.ToArray();
                            break;
                        }
                    }
                }

                Dictionary<string, object> activeOut = new Dictionary<string, object>();
                activeOut["championName"] = activeChamp;
                activeOut["rawChampionKey"] = activeRawKey;
                activeOut["level"] = active != null && active.ContainsKey("level") && active["level"] != null ? Convert.ToInt32(active["level"]) : 1;
                activeOut["currentGold"] = active != null && active.ContainsKey("currentGold") && active["currentGold"] != null ? Convert.ToDouble(active["currentGold"]) : 0.0;
                activeOut["items"] = activeItems;

                Dictionary<string, object> resObj = new Dictionary<string, object>();
                resObj["connected"] = true;
                resObj["phase"] = "InGame";
                resObj["source"] = "live-client-2999";
                resObj["gameTime"] = gameData != null && gameData.ContainsKey("gameTime") && gameData["gameTime"] != null ? Convert.ToDouble(gameData["gameTime"]) : 0.0;
                resObj["activePlayer"] = activeOut;
                return resObj;
            }
            catch (Exception ex)
            {
                string lcuPhase;
                Dictionary<string, object> lcuRes = TryReadLcuSession(out lcuPhase);
                if (lcuRes != null && lcuRes.ContainsKey("connected") && Convert.ToBoolean(lcuRes["connected"])) return lcuRes;
                Dictionary<string, object> r3dRes = TryReadLatestR3dLogRoster();
                if (r3dRes != null) return r3dRes;
                if (lcuRes != null && lcuRes.ContainsKey("phase"))
                {
                    fail["phase"] = lcuRes["phase"];
                    fail["source"] = "lcu-lockfile";
                }
                fail["reason"] = ex.Message;
                return fail;
            }
        }

        private object ParseGasJson(string text, JavaScriptSerializer js)
        {
            try { return js.DeserializeObject(text); }
            catch
            {
                string clean = Regex.Replace(text ?? "", "<[^>]+>", " ").Trim();
                if (clean.Length > 120) clean = clean.Substring(0, 120);
                Dictionary<string, object> err = new Dictionary<string, object>();
                err["status"] = "error";
                err["message"] = "Lỗi từ Google: " + clean;
                return err;
            }
        }

        private object HandleGasProxy(string rawBody)
        {
            JavaScriptSerializer js = CreateSerializer();
            try
            {
                string requestBody = string.IsNullOrEmpty(rawBody) ? "{}" : rawBody;
                try
                {
                    object parsed = js.DeserializeObject(requestBody);
                    if (parsed is string) requestBody = (string)parsed;
                }
                catch { }

                string encodedReq = Uri.EscapeDataString(requestBody);
                if (encodedReq.Length <= 3500)
                {
                    try
                    {
                        HttpWebRequest getReq = (HttpWebRequest)WebRequest.Create(GAS_TARGET_URL + "?req=" + encodedReq);
                        getReq.Method = "GET";
                        getReq.Timeout = 20000;
                        using (HttpWebResponse resp = (HttpWebResponse)getReq.GetResponse())
                        using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                        {
                            object getData = ParseGasJson(sr.ReadToEnd(), js);
                            Dictionary<string, object> getDict = getData as Dictionary<string, object>;
                            if (getDict != null && getDict.ContainsKey("status"))
                            {
                                string st = Convert.ToString(getDict["status"]);
                                if (st == "success" || st == "error") return getData;
                            }
                        }
                    }
                    catch { }
                }

                byte[] bytes = Encoding.UTF8.GetBytes(requestBody);
                HttpWebRequest postReq = (HttpWebRequest)WebRequest.Create(GAS_TARGET_URL);
                postReq.Method = "POST";
                postReq.ContentType = "text/plain;charset=utf-8";
                postReq.ContentLength = bytes.Length;
                postReq.Timeout = 20000;
                using (Stream reqStream = postReq.GetRequestStream()) reqStream.Write(bytes, 0, bytes.Length);
                using (HttpWebResponse resp = (HttpWebResponse)postReq.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    return ParseGasJson(sr.ReadToEnd(), js);
                }
            }
            catch (Exception ex)
            {
                Dictionary<string, object> err = new Dictionary<string, object>();
                err["status"] = "error";
                err["message"] = ex.Message;
                return err;
            }
        }

        private void TryServeStaticFile(NetworkStream stream, string rawPath)
        {
            string decoded;
            try { decoded = Uri.UnescapeDataString(rawPath); }
            catch
            {
                WriteTextResponse(stream, 400, "Bad Request", "400 Bad Request");
                return;
            }

            if (decoded == "/" || decoded == "\\") decoded = "/AramMayhem/index.html";
            string rel = decoded.TrimStart('/', '\\').Replace('/', Path.DirectorySeparatorChar);
            string rootFull = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar);
            string filePath = Path.GetFullPath(Path.Combine(rootFull, rel));

            if (!filePath.Equals(rootFull, StringComparison.OrdinalIgnoreCase) &&
                !filePath.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                WriteTextResponse(stream, 403, "Forbidden", "403 Forbidden");
                return;
            }

            if (!File.Exists(filePath))
            {
                WriteTextResponse(stream, 404, "Not Found", "404 Not Found: " + decoded);
                return;
            }

            string ext = Path.GetExtension(filePath);
            string contentType;
            if (!MIME_TYPES.TryGetValue(ext, out contentType)) contentType = "application/octet-stream";
            WriteHttpResponse(stream, 200, "OK", contentType, File.ReadAllBytes(filePath), false);
        }

        private void SendJsonResponse(NetworkStream stream, int code, string statusText, object data)
        {
            string jsonText = CreateSerializer().Serialize(data);
            WriteHttpResponse(stream, code, statusText, "application/json; charset=UTF-8", Encoding.UTF8.GetBytes(jsonText), true);
        }

        private static void WriteTextResponse(NetworkStream stream, int code, string statusText, string text)
        {
            WriteHttpResponse(stream, code, statusText, "text/plain; charset=UTF-8", Encoding.UTF8.GetBytes(text ?? ""), false);
        }

        private static void WriteHttpResponse(NetworkStream stream, int code, string statusText, string contentType, byte[] bodyBytes, bool noStore)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendFormat("HTTP/1.1 {0} {1}\r\n", code, statusText);
            sb.AppendFormat("Content-Type: {0}\r\n", contentType);
            sb.AppendFormat("Content-Length: {0}\r\n", bodyBytes.Length);
            sb.Append("Access-Control-Allow-Origin: *\r\n");
            sb.Append("Access-Control-Allow-Methods: GET, POST, OPTIONS\r\n");
            sb.Append("Access-Control-Allow-Headers: Content-Type\r\n");
            if (noStore) sb.Append("Cache-Control: no-store\r\n");
            sb.Append("Connection: close\r\n\r\n");

            byte[] headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
            stream.Write(headerBytes, 0, headerBytes.Length);
            if (bodyBytes.Length > 0) stream.Write(bodyBytes, 0, bodyBytes.Length);
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            try { NativeMethods.SetProcessDPIAware(); } catch { }
            bool createdNew;
            using (Mutex mutex = new Mutex(true, MayhemControllerForm.MUTEX_NAME, out createdNew))
            {
                if (!createdNew)
                {
                    try
                    {
                        using (EventWaitHandle wake = EventWaitHandle.OpenExisting(MayhemControllerForm.WAKE_EVENT_NAME))
                        {
                            wake.Set();
                        }
                    }
                    catch { }
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MayhemControllerForm());
            }
        }
    }
}
