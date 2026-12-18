using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace PassionRemote
{
    internal class RemoteVersionInfo
    {
        public string Version { get; set; }
        public string Notes { get; set; }
        public string UpdatedAt { get; set; }
    }

    internal static class SelfUpdater
    {
        /// <summary>
        /// Registered by the active main form to gracefully close sockets, tunnels, tray icon,
        /// and single-instance mutex BEFORE self-update exits and relaunches.
        /// </summary>
        public static Action BeforeExitCleanup;

        public static int CompareVersions(string a, string b)
        {
            int[] pa = ParseVersionParts(a);
            int[] pb = ParseVersionParts(b);
            int len = Math.Max(pa.Length, pb.Length);
            for (int i = 0; i < len; i++)
            {
                int va = i < pa.Length ? pa[i] : 0;
                int vb = i < pb.Length ? pb[i] : 0;
                if (va != vb) return va.CompareTo(vb);
            }
            return 0;
        }

        public static bool IsNewerVersion(string remoteVersion, string currentVersion)
        {
            if (string.IsNullOrWhiteSpace(remoteVersion)) return false;
            return CompareVersions(remoteVersion, currentVersion) > 0;
        }

        private static int[] ParseVersionParts(string ver)
        {
            if (string.IsNullOrWhiteSpace(ver)) return new int[] { 0 };
            string clean = ver.Trim();
            if (clean.StartsWith("v", StringComparison.OrdinalIgnoreCase))
                clean = clean.Substring(1);
            int dash = clean.IndexOf('-');
            if (dash > 0) clean = clean.Substring(0, dash);
            string[] tokens = clean.Split('.');
            int[] parts = new int[tokens.Length];
            for (int i = 0; i < tokens.Length; i++)
            {
                int v;
                parts[i] = int.TryParse(tokens[i], out v) ? v : 0;
            }
            return parts;
        }

        /// <summary>
        /// Kiểm tra phiên bản mới nhất trên GitHub (chỉ dùng cho máy Host, Client không tự kiểm tra).
        /// </summary>
        public static RemoteVersionInfo FetchLatestRemoteVersion()
        {
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)12288 | SecurityProtocolType.Tls12;
                string url = AppRoleState.VersionManifestUrl + "?t=" + DateTime.UtcNow.Ticks;
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = 6500;
                req.ReadWriteTimeout = 6500;
                req.UserAgent = "PassionRemote-Updater/" + AppRoleState.AppVersion;
                req.Headers.Add("Cache-Control", "no-cache");

                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    string json = sr.ReadToEnd();
                    if (string.IsNullOrWhiteSpace(json)) return null;
                    var ser = new JavaScriptSerializer();
                    var dict = ser.Deserialize<Dictionary<string, object>>(json);
                    if (dict == null) return null;
                    string ver = dict.ContainsKey("version") ? Convert.ToString(dict["version"] ?? "").Trim() : "";
                    if (string.IsNullOrEmpty(ver)) return null;
                    return new RemoteVersionInfo
                    {
                        Version = ver,
                        Notes = dict.ContainsKey("notes") ? Convert.ToString(dict["notes"] ?? "").Trim() : "",
                        UpdatedAt = dict.ContainsKey("updatedAt") ? Convert.ToString(dict["updatedAt"] ?? "").Trim() : ""
                    };
                }
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Tải ngầm bản Host mới nhất + đồng bộ sẵn PassionRemote_Client.exe cạnh bên để đẩy qua LAN, rồi tự thay thế & khởi động lại.
        /// </summary>
        public static bool DownloadAndUpdateHostSilently(out string error)
        {
            error = "";
            try
            {
                byte[] hostBytes = DownloadLatestBinary(true);
                if (!ValidatePeBinary(hostBytes, out error))
                    return false;

                // Âm thầm tải sẵn PassionRemote_Client.exe cạnh file Host để đẩy qua LAN cho máy con
                try
                {
                    byte[] clientBytes = DownloadLatestBinary(false);
                    string cliErr;
                    if (ValidatePeBinary(clientBytes, out cliErr))
                    {
                        string hostDir = Path.GetDirectoryName(Application.ExecutablePath) ?? "";
                        if (!string.IsNullOrEmpty(hostDir))
                        {
                            string siblingClient = Path.Combine(hostDir, "PassionRemote_Client.exe");
                            string tmpClient = siblingClient + ".tmp";
                            File.WriteAllBytes(tmpClient, clientBytes);
                            if (File.Exists(siblingClient))
                            {
                                try { File.Delete(siblingClient); } catch { }
                            }
                            if (!File.Exists(siblingClient))
                                File.Move(tmpClient, siblingClient);
                            else
                                try { File.Delete(tmpClient); } catch { }
                        }
                    }
                }
                catch { }

                return ApplyUpdateBytesAndRestart(hostBytes, false, out error);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static bool ValidatePeBinary(byte[] bytes, out string error)
        {
            error = "";
            if (bytes == null || bytes.Length < 80 * 1024)
            {
                error = "Tệp cập nhật quá nhỏ hoặc bị lỗi.";
                return false;
            }
            if (bytes.Length > 25 * 1024 * 1024)
            {
                error = "Tệp cập nhật vượt quá 25 MB.";
                return false;
            }
            if (bytes[0] != (byte)'M' || bytes[1] != (byte)'Z')
            {
                error = "Tệp cập nhật không phải định dạng .exe hợp lệ.";
                return false;
            }
            return true;
        }

        public static byte[] DownloadLatestBinary(bool forHostBuild)
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)12288 | SecurityProtocolType.Tls12;
            string baseUrl = forHostBuild ? AppRoleState.HostUpdateUrl : AppRoleState.ClientUpdateUrl;
            string url = baseUrl + "?v=" + DateTime.UtcNow.Ticks;

            using (var wc = new WebClient())
            {
                wc.Headers.Add("User-Agent", "PassionRemote-Updater/" + AppRoleState.AppVersion);
                wc.Headers.Add("Cache-Control", "no-cache");
                return wc.DownloadData(url);
            }
        }

        public static bool ApplyUpdateBytesAndRestart(byte[] newExeBytes, bool relaunchMinimized, out string error)
        {
            if (!ValidatePeBinary(newExeBytes, out error))
                return false;

            try
            {
                string currentExe = Application.ExecutablePath;
                string newExePath = currentExe + ".new";
                File.WriteAllBytes(newExePath, newExeBytes);

                int pid = Process.GetCurrentProcess().Id;
                string batPath = Path.Combine(Path.GetTempPath(), "prmt_selfupdate_" + pid + ".cmd");
                string launchArgs = relaunchMinimized ? " --restarted --minimized" : " --restarted";

                // Wait for old PID to exit cleanly, replace exe, pause briefly so TCP port 45900 is released, then relaunch
                string script =
                    "@echo off\r\n" +
                    "setlocal\r\n" +
                    "set /a waitpid=0\r\n" +
                    ":waitexit\r\n" +
                    "tasklist /fi \"PID eq " + pid + "\" 2>nul | find \"" + pid + "\" >nul\r\n" +
                    "if not errorlevel 1 (\r\n" +
                    "  set /a waitpid+=1\r\n" +
                    "  if %waitpid% LSS 20 (\r\n" +
                    "    ping -n 2 127.0.0.1 >nul\r\n" +
                    "    goto waitexit\r\n" +
                    "  )\r\n" +
                    "  taskkill /f /pid " + pid + " >nul 2>&1\r\n" +
                    "  ping -n 2 127.0.0.1 >nul\r\n" +
                    ")\r\n" +
                    "set /a tries=0\r\n" +
                    ":retry\r\n" +
                    "move /y \"" + newExePath + "\" \"" + currentExe + "\" >nul 2>&1\r\n" +
                    "if errorlevel 1 (\r\n" +
                    "  set /a tries+=1\r\n" +
                    "  if %tries% LSS 25 (\r\n" +
                    "    ping -n 2 127.0.0.1 >nul\r\n" +
                    "    goto retry\r\n" +
                    "  )\r\n" +
                    "  goto cleanup\r\n" +
                    ")\r\n" +
                    "ping -n 2 127.0.0.1 >nul\r\n" +
                    "start \"\" \"" + currentExe + "\"" + launchArgs + "\r\n" +
                    ":cleanup\r\n" +
                    "del \"%~f0\" >nul 2>&1\r\n";

                File.WriteAllText(batPath, script, Encoding.Default);

                // Release listening sockets & mutex BEFORE spawning & exiting so port 45900 is free immediately
                try
                {
                    var cleanup = BeforeExitCleanup;
                    if (cleanup != null) cleanup();
                }
                catch { }
                Program.ReleaseSingleInstanceMutex();

                var psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = "/c \"" + batPath + "\"",
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                Process.Start(psi);

                Environment.Exit(0);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }
}
