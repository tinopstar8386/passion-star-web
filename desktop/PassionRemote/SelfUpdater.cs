using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Windows.Forms;

namespace PassionRemote
{
    internal static class SelfUpdater
    {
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
                string launchArgs = relaunchMinimized ? " --minimized" : "";

                string script =
                    "@echo off\r\n" +
                    "setlocal\r\n" +
                    "timeout /t 1 /nobreak >nul\r\n" +
                    "set /a tries=0\r\n" +
                    ":retry\r\n" +
                    "move /y \"" + newExePath + "\" \"" + currentExe + "\" >nul 2>&1\r\n" +
                    "if errorlevel 1 (\r\n" +
                    "  set /a tries+=1\r\n" +
                    "  if %tries% LSS 20 (\r\n" +
                    "    timeout /t 1 /nobreak >nul\r\n" +
                    "    goto retry\r\n" +
                    "  )\r\n" +
                    "  goto cleanup\r\n" +
                    ")\r\n" +
                    "start \"\" \"" + currentExe + "\"" + launchArgs + "\r\n" +
                    ":cleanup\r\n" +
                    "del \"%~f0\" >nul 2>&1\r\n";

                File.WriteAllText(batPath, script, System.Text.Encoding.Default);

                var psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = "/c \"" + batPath + "\"",
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                Process.Start(psi);

                // Exit cleanly so the updater script can overwrite the .exe immediately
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
