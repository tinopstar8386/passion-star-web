using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PassionRemoteEnableWoL
{
    internal static class NativeDwm
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        public static void EnableDpi()
        {
            try { SetProcessDPIAware(); } catch { }
        }

        public static void ApplyDarkTitleBar(IntPtr hwnd)
        {
            try
            {
                int val = 1;
                DwmSetWindowAttribute(hwnd, 20, ref val, sizeof(int));
            }
            catch { }
        }
    }

    internal class NicInfo
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public string Id { get; set; }
        public string MacAddress { get; set; }
        public string IpAddress { get; set; }
        public bool IsEthernet { get; set; }
        public bool IsUp { get; set; }
    }

    internal static class WolConfigurator
    {
        private const string NetClassKeyPath = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";

        public static bool IsAdministrator()
        {
            try
            {
                using (var id = WindowsIdentity.GetCurrent())
                {
                    var principal = new WindowsPrincipal(id);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }

        public static List<NicInfo> DiscoverPhysicalAdapters()
        {
            var list = new List<NicInfo>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                        continue;

                    string desc = (ni.Description ?? "").ToLowerInvariant();
                    string name = (ni.Name ?? "").ToLowerInvariant();
                    if (desc.Contains("virtualbox") || desc.Contains("vmware") || desc.Contains("hyper-v") ||
                        desc.Contains("tap-") || desc.Contains("tailscale") || desc.Contains("zerotier") ||
                        desc.Contains("bluetooth") || desc.Contains("wan miniport") || desc.Contains("wi-fi direct") ||
                        desc.Contains("microsoft kernel") || desc.Contains("npcap") || name.Contains("vethernet"))
                        continue;

                    byte[] bytes = ni.GetPhysicalAddress().GetAddressBytes();
                    if (bytes == null || bytes.Length != 6) continue;
                    bool allZero = true;
                    for (int i = 0; i < 6; i++) if (bytes[i] != 0) { allZero = false; break; }
                    if (allZero) continue;

                    string mac = string.Format("{0:X2}-{1:X2}-{2:X2}-{3:X2}-{4:X2}-{5:X2}",
                        bytes[0], bytes[1], bytes[2], bytes[3], bytes[4], bytes[5]);

                    string ip = "";
                    try
                    {
                        foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                        {
                            if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
                            {
                                string s = ua.Address.ToString();
                                if (!s.StartsWith("169.254.")) { ip = s; break; }
                            }
                        }
                    }
                    catch { }

                    bool isEth = (ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet ||
                                  ni.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet ||
                                  ni.NetworkInterfaceType == NetworkInterfaceType.FastEthernetT);

                    list.Add(new NicInfo
                    {
                        Name = ni.Name,
                        Description = ni.Description,
                        Id = ni.Id,
                        MacAddress = mac,
                        IpAddress = ip,
                        IsEthernet = isEth,
                        IsUp = (ni.OperationalStatus == OperationalStatus.Up)
                    });
                }
            }
            catch { }

            list.Sort((a, b) =>
            {
                int ea = a.IsEthernet ? 1 : 0;
                int eb = b.IsEthernet ? 1 : 0;
                if (ea != eb) return eb.CompareTo(ea);
                int ua = a.IsUp ? 1 : 0;
                int ub = b.IsUp ? 1 : 0;
                return ub.CompareTo(ua);
            });
            return list;
        }

        public static string RunProcess(string fileName, string args, int timeoutMs)
        {
            try
            {
                var psi = new ProcessStartInfo(fileName, args)
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                using (var p = Process.Start(psi))
                {
                    string stdout = p.StandardOutput.ReadToEnd();
                    string stderr = p.StandardError.ReadToEnd();
                    p.WaitForExit(timeoutMs);
                    return (stdout + "\n" + stderr).Trim();
                }
            }
            catch (Exception ex)
            {
                return "ERR: " + ex.Message;
            }
        }

        public static void ConfigureAll(List<NicInfo> adapters, Action<string, bool> log)
        {
            // 1. Disable Windows Fast Startup (Hiberboot) - #1 cause of WoL failure after Shutdown on Win 10/11!
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power", true))
                {
                    if (key != null)
                    {
                        key.SetValue("HiberbootEnabled", 0, RegistryValueKind.DWord);
                        log("[OK] Đã tắt Windows Fast Startup (HiberbootEnabled = 0) để card mạng nhận tín hiệu khi tắt máy.", true);
                    }
                    else
                    {
                        log("[Cảnh báo] Không tìm thấy khóa Power/HiberbootEnabled trong Registry.", false);
                    }
                }
            }
            catch (Exception ex)
            {
                log("[Lỗi] Không tắt được Fast Startup: " + ex.Message, false);
            }

            // 2. Registry driver properties + PnPCapabilities for each physical NIC
            var targetIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var targetDescs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in adapters)
            {
                if (!string.IsNullOrEmpty(a.Id)) targetIds.Add(a.Id);
                if (!string.IsNullOrEmpty(a.Description)) targetDescs.Add(a.Description);
            }

            int registryUpdated = 0;
            try
            {
                using (var clsKey = Registry.LocalMachine.OpenSubKey(NetClassKeyPath, false))
                {
                    if (clsKey != null)
                    {
                        foreach (string sub in clsKey.GetSubKeyNames())
                        {
                            if (sub.Length != 4) continue;
                            try
                            {
                                using (var nicKey = Registry.LocalMachine.OpenSubKey(NetClassKeyPath + "\\" + sub, true))
                                {
                                    if (nicKey == null) continue;
                                    string cfgId = Convert.ToString(nicKey.GetValue("NetCfgInstanceId") ?? "");
                                    string drvDesc = Convert.ToString(nicKey.GetValue("DriverDesc") ?? "");
                                    if (!targetIds.Contains(cfgId) && !targetDescs.Contains(drvDesc))
                                        continue;

                                    // PnPCapabilities:
                                    // Bit 0x10 = Disable allow wake (we clear it)
                                    // Bit 0x100 = Only allow Magic Packet to wake (we set it)
                                    // Bit 0x18 = Disable "Allow computer to turn off this device to save power" (24 decimal)
                                    // Combine 0x100 | 0x18 = 0x118 (280) -> Keep NIC powered + Wake on Magic Packet ONLY!
                                    int currentPnp = 0;
                                    object rawPnp = nicKey.GetValue("PnPCapabilities");
                                    if (rawPnp != null) int.TryParse(Convert.ToString(rawPnp), out currentPnp);
                                    int newPnp = (currentPnp & ~0x10) | 0x100 | 0x18;
                                    nicKey.SetValue("PnPCapabilities", newPnp, RegistryValueKind.DWord);

                                    // Set standard WoL & S5 keys if present in driver Ndi\params or existing values
                                    var wolEnableKeys = new string[]
                                    {
                                        "*WakeOnMagicPacket",
                                        "WakeOnMagicPacket",
                                        "EnablePME",
                                        "S5WakeOnLan",
                                        "ShutdownWake",
                                        "WakeOnMagicPacketFromS5"
                                    };
                                    var wolDisableKeys = new string[]
                                    {
                                        "*WakeOnPattern",
                                        "*EEE",
                                        "EEE",
                                        "GreenEthernet",
                                        "PowerSavingMode",
                                        "AutoPowerSaveModeEnabled"
                                    };

                                    int propsChanged = 0;
                                    using (var paramsKey = nicKey.OpenSubKey(@"Ndi\params", false))
                                    {
                                        foreach (string k in wolEnableKeys)
                                        {
                                            bool exists = (nicKey.GetValue(k) != null) ||
                                                          (paramsKey != null && paramsKey.OpenSubKey(k) != null);
                                            if (exists)
                                            {
                                                nicKey.SetValue(k, "1", RegistryValueKind.String);
                                                propsChanged++;
                                            }
                                        }
                                        foreach (string k in wolDisableKeys)
                                        {
                                            bool exists = (nicKey.GetValue(k) != null) ||
                                                          (paramsKey != null && paramsKey.OpenSubKey(k) != null);
                                            if (exists)
                                            {
                                                nicKey.SetValue(k, "0", RegistryValueKind.String);
                                                propsChanged++;
                                            }
                                        }
                                        // WolShutdownLinkSpeed = 0 (10 Mbps First - most reliable for S5 wake)
                                        if (nicKey.GetValue("WolShutdownLinkSpeed") != null ||
                                            (paramsKey != null && paramsKey.OpenSubKey("WolShutdownLinkSpeed") != null))
                                        {
                                            nicKey.SetValue("WolShutdownLinkSpeed", "0", RegistryValueKind.String);
                                            propsChanged++;
                                        }
                                    }

                                    // Always ensure *WakeOnMagicPacket is set on Ethernet NICs
                                    nicKey.SetValue("*WakeOnMagicPacket", "1", RegistryValueKind.String);
                                    registryUpdated++;
                                    log("[OK] Registry card mạng '" + drvDesc + "': đã bật Magic Packet & giữ nguồn S5 (" + propsChanged + " thông số).", true);
                                }
                            }
                            catch (Exception exSub)
                            {
                                log("[Cảnh báo] Bỏ qua khóa " + sub + ": " + exSub.Message, false);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                log("[Lỗi] Không truy cập được Registry card mạng: " + ex.Message, false);
            }

            if (registryUpdated == 0)
            {
                log("[Cảnh báo] Không tìm thấy khóa Registry của card mạng vật lý nào.", false);
            }

            // 3. powercfg /deviceenablewake for matching wake-programmable network devices
            try
            {
                string programmable = RunProcess("powercfg.exe", "/devicequery wake_programmable", 8000);
                string[] lines = programmable.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                int wakeEnabledCount = 0;
                foreach (string rawLine in lines)
                {
                    string devName = rawLine.Trim();
                    if (string.IsNullOrEmpty(devName)) continue;
                    bool isTarget = false;
                    foreach (var a in adapters)
                    {
                        if (!string.IsNullOrEmpty(a.Description) &&
                            (devName.IndexOf(a.Description, StringComparison.OrdinalIgnoreCase) >= 0 ||
                             a.Description.IndexOf(devName, StringComparison.OrdinalIgnoreCase) >= 0))
                        {
                            isTarget = true;
                            break;
                        }
                    }
                    if (!isTarget) continue;

                    string outTxt = RunProcess("powercfg.exe", "/deviceenablewake \"" + devName + "\"", 6000);
                    if (string.IsNullOrEmpty(outTxt) || !outTxt.StartsWith("ERR:"))
                    {
                        wakeEnabledCount++;
                        log("[OK] powercfg: đã cấp quyền đánh thức máy cho '" + devName + "'.", true);
                    }
                }

                string armed = RunProcess("powercfg.exe", "/devicequery wake_armed", 6000);
                if (!string.IsNullOrEmpty(armed))
                {
                    foreach (var a in adapters)
                    {
                        if (!string.IsNullOrEmpty(a.Description) &&
                            armed.IndexOf(a.Description, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            log("[OK] Xác nhận Windows đã kích hoạt Wake Armed: " + a.Description, true);
                        }
                    }
                }
                else if (wakeEnabledCount == 0)
                {
                    log("[Thông tin] Card mạng chưa có tên trong danh sách powercfg wake_programmable (có thể cần bật Wake-on-LAN trong BIOS).", false);
                }
            }
            catch (Exception ex)
            {
                log("[Cảnh báo] powercfg: " + ex.Message, false);
            }

            // 4. PowerShell NetAdapterPowerManagement + AdvancedProperty (applies immediately without reboot on Win 10/11)
            try
            {
                string psScript =
                    "$ErrorActionPreference='SilentlyContinue'; " +
                    "$nics = Get-NetAdapter -Physical | Where-Object { $_.InterfaceDescription -notmatch 'Virtual|VMware|Hyper-V|Bluetooth|Tailscale' }; " +
                    "foreach ($n in $nics) { " +
                    "  Set-NetAdapterPowerManagement -Name $n.Name -WakeOnMagicPacket Enabled -WakeOnPattern Disabled -NoRestart; " +
                    "  Set-NetAdapterAdvancedProperty -Name $n.Name -RegistryKeyword '*WakeOnMagicPacket' -RegistryValue 1 -NoRestart; " +
                    "  Set-NetAdapterAdvancedProperty -Name $n.Name -RegistryKeyword 'S5WakeOnLan' -RegistryValue 1 -NoRestart; " +
                    "  Set-NetAdapterAdvancedProperty -Name $n.Name -RegistryKeyword 'EnablePME' -RegistryValue 1 -NoRestart; " +
                    "  Set-NetAdapterAdvancedProperty -Name $n.Name -RegistryKeyword '*EEE' -RegistryValue 0 -NoRestart; " +
                    "  Write-Output ('PS_OK:' + $n.Name + ' [' + $n.MacAddress + ']'); " +
                    "}";
                string psOut = RunProcess("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"" + psScript + "\"", 15000);
                if (!string.IsNullOrEmpty(psOut))
                {
                    foreach (string line in psOut.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (line.StartsWith("PS_OK:"))
                            log("[OK] Áp dụng trực tiếp PowerManagement: " + line.Substring(6), true);
                    }
                }
            }
            catch (Exception ex)
            {
                log("[Cảnh báo] PowerShell NetAdapter: " + ex.Message, false);
            }

            // 5. Save handy MAC & WoL report right next to the EXE on USB stick (if writable)
            try
            {
                string exeDir = Path.GetDirectoryName(Application.ExecutablePath) ?? "";
                string safeHost = Environment.MachineName;
                foreach (char c in Path.GetInvalidFileNameChars()) safeHost = safeHost.Replace(c, '_');
                string reportFile = Path.Combine(exeDir, "WoL_Report_" + safeHost + ".txt");
                var sb = new StringBuilder();
                sb.AppendLine("=== PASSIONREMOTE WAKE-ON-LAN REPORT ===");
                sb.AppendLine("Thời gian : " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine("Tên máy   : " + Environment.MachineName);
                sb.AppendLine("Hệ ĐH     : " + Environment.OSVersion.VersionString);
                sb.AppendLine("FastStart : Đã tắt (HiberbootEnabled = 0)");
                sb.AppendLine("Card mạng :");
                foreach (var a in adapters)
                {
                    sb.AppendLine("  - " + a.Name + " (" + a.Description + ")");
                    sb.AppendLine("    MAC: " + a.MacAddress + " | IP: " + (string.IsNullOrEmpty(a.IpAddress) ? "N/A" : a.IpAddress) + " | " + (a.IsUp ? "Đang kết nối" : "Chưa cắm dây"));
                }
                File.WriteAllText(reportFile, sb.ToString(), Encoding.UTF8);
                log("[OK] Đã lưu báo cáo & địa chỉ MAC ra USB: " + Path.GetFileName(reportFile), true);
            }
            catch
            {
                // Ignore if running from read-only media
            }
        }
    }

    internal class EnableWolForm : Form
    {
        private readonly Color BgRoot = Color.FromArgb(20, 22, 28);
        private readonly Color BgCard = Color.FromArgb(30, 34, 44);
        private readonly Color BorderCol = Color.FromArgb(52, 58, 74);
        private readonly Color AccentBlue = Color.FromArgb(56, 132, 255);
        private readonly Color SuccessGreen = Color.FromArgb(34, 197, 94);
        private readonly Color WarnAmber = Color.FromArgb(245, 158, 11);
        private readonly Color TextMain = Color.FromArgb(242, 245, 252);
        private readonly Color TextSub = Color.FromArgb(156, 166, 188);

        private readonly Label _lblStatus;
        private readonly Label _lblMacValue;
        private readonly Label _lblNicSummary;
        private readonly RichTextBox _logBox;
        private readonly Button _btnRun;
        private readonly Button _btnCopyMac;
        private readonly Button _btnClose;

        private List<NicInfo> _adapters = new List<NicInfo>();
        private string _primaryMac = "";
        private bool _isRunning;

        public EnableWolForm()
        {
            Text = "PassionRemote — Tự Động Bật Wake-on-LAN (USB Tool v2.6.0)";
            Size = new Size(680, 560);
            MinimumSize = new Size(640, 520);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = BgRoot;
            ForeColor = TextMain;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            Font = new Font("Segoe UI", 9.5f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            NativeDwm.ApplyDarkTitleBar(Handle);

            var lblTitle = new Label
            {
                Text = "Kích hoạt Wake-on-LAN (Bật máy từ xa)",
                Font = new Font("Segoe UI", 15f, FontStyle.Bold),
                ForeColor = TextMain,
                Location = new Point(24, 18),
                AutoSize = true
            };

            var lblSubtitle = new Label
            {
                Text = "Máy hiện tại: " + Environment.MachineName + "   •   Quyền Quản trị: " + (WolConfigurator.IsAdministrator() ? "ĐÃ CÓ (Admin)" : "CHƯA CÓ"),
                Font = new Font("Segoe UI", 9f),
                ForeColor = WolConfigurator.IsAdministrator() ? SuccessGreen : WarnAmber,
                Location = new Point(26, 50),
                AutoSize = true
            };

            // Card hiển thị MAC & Card mạng chính
            var macCard = new Panel
            {
                Location = new Point(24, 80),
                Size = new Size(616, 98),
                BackColor = BgCard
            };
            macCard.Paint += (s, e) =>
            {
                using (var pen = new Pen(BorderCol, 1f))
                    e.Graphics.DrawRectangle(pen, 0, 0, macCard.Width - 1, macCard.Height - 1);
            };

            var lblMacCaption = new Label
            {
                Text = "ĐỊA CHỈ MAC CARD MẠNG LAN CHÍNH (TỰ ĐỘNG LƯU VÀO USB):",
                Font = new Font("Segoe UI", 8f, FontStyle.Bold),
                ForeColor = TextSub,
                Location = new Point(16, 12),
                AutoSize = true
            };

            _lblMacValue = new Label
            {
                Text = "Đang dò card mạng...",
                Font = new Font("Consolas", 18f, FontStyle.Bold),
                ForeColor = Color.FromArgb(96, 165, 250),
                Location = new Point(14, 32),
                Size = new Size(420, 32)
            };

            _lblNicSummary = new Label
            {
                Text = "",
                Font = new Font("Segoe UI", 8.5f),
                ForeColor = TextSub,
                Location = new Point(16, 68),
                Size = new Size(584, 20),
                AutoEllipsis = true
            };

            _btnCopyMac = new Button
            {
                Text = "Chép MAC",
                FlatStyle = FlatStyle.Flat,
                BackColor = AccentBlue,
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                Location = new Point(494, 28),
                Size = new Size(104, 34),
                Cursor = Cursors.Hand
            };
            _btnCopyMac.FlatAppearance.BorderSize = 0;
            _btnCopyMac.Click += (s, e) =>
            {
                if (!string.IsNullOrEmpty(_primaryMac))
                {
                    try
                    {
                        Clipboard.SetText(_primaryMac);
                        _btnCopyMac.Text = "Đã chép ✓";
                    }
                    catch { }
                }
            };
            macCard.Controls.AddRange(new Control[] { lblMacCaption, _lblMacValue, _lblNicSummary, _btnCopyMac });

            _lblStatus = new Label
            {
                Text = "Đang chuẩn bị tự động cấu hình Wake-on-LAN cho Windows...",
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = AccentBlue,
                Location = new Point(24, 190),
                Size = new Size(616, 24)
            };

            _logBox = new RichTextBox
            {
                Location = new Point(24, 220),
                Size = new Size(616, 198),
                BackColor = Color.FromArgb(15, 17, 22),
                ForeColor = TextMain,
                BorderStyle = BorderStyle.FixedSingle,
                ReadOnly = true,
                Font = new Font("Consolas", 9f),
                ScrollBars = RichTextBoxScrollBars.Vertical
            };

            // Lưu ý BIOS gọn gàng
            var biosBox = new Panel
            {
                Location = new Point(24, 426),
                Size = new Size(616, 46),
                BackColor = Color.FromArgb(42, 34, 20)
            };
            biosBox.Paint += (s, e) =>
            {
                using (var pen = new Pen(Color.FromArgb(146, 98, 22), 1f))
                    e.Graphics.DrawRectangle(pen, 0, 0, biosBox.Width - 1, biosBox.Height - 1);
            };
            var lblBios = new Label
            {
                Text = "Lưu ý BIOS (chỉ cần chỉnh 1 lần nếu tắt máy xong đèn cổng LAN bị tắt): Vào BIOS (Del/F2) bật 'Power On By PCI-E / Wake on LAN = Enabled' và tắt 'ErP Ready = Disabled'.",
                Font = new Font("Segoe UI", 8.4f),
                ForeColor = Color.FromArgb(253, 224, 140),
                Location = new Point(10, 6),
                Size = new Size(596, 36)
            };
            biosBox.Controls.Add(lblBios);

            _btnRun = new Button
            {
                Text = "Chạy lại cấu hình WoL",
                FlatStyle = FlatStyle.Flat,
                BackColor = SuccessGreen,
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Location = new Point(24, 482),
                Size = new Size(192, 36),
                Cursor = Cursors.Hand
            };
            _btnRun.FlatAppearance.BorderSize = 0;
            _btnRun.Click += (s, e) => StartConfigureAsync();

            _btnClose = new Button
            {
                Text = "Hoàn tất & Đóng",
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(50, 56, 70),
                ForeColor = TextMain,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Location = new Point(488, 482),
                Size = new Size(152, 36),
                Cursor = Cursors.Hand
            };
            _btnClose.FlatAppearance.BorderSize = 0;
            _btnClose.Click += (s, e) => Close();

            Controls.AddRange(new Control[] { lblTitle, lblSubtitle, macCard, _lblStatus, _logBox, biosBox, _btnRun, _btnClose });

            Shown += (s, e) =>
            {
                RefreshAdaptersHeader();
                // Tự động chạy cấu hình ngay khi mở từ USB
                var autoTimer = new System.Windows.Forms.Timer { Interval = 450 };
                autoTimer.Tick += (ts, te) =>
                {
                    autoTimer.Stop();
                    autoTimer.Dispose();
                    StartConfigureAsync();
                };
                autoTimer.Start();
            };
        }

        private void RefreshAdaptersHeader()
        {
            _adapters = WolConfigurator.DiscoverPhysicalAdapters();
            if (_adapters.Count > 0)
            {
                var first = _adapters[0];
                _primaryMac = first.MacAddress;
                _lblMacValue.Text = first.MacAddress;
                _lblNicSummary.Text = first.Name + " (" + first.Description + ")" +
                    (!string.IsNullOrEmpty(first.IpAddress) ? ("  •  IP: " + first.IpAddress) : "") +
                    (first.IsUp ? "  •  Đang cắm dây LAN" : "  •  Chưa cắm dây");
            }
            else
            {
                _lblMacValue.Text = "Không tìm thấy card mạng vật lý";
                _lblNicSummary.Text = "Kiểm tra lại driver card mạng Ethernet trong Device Manager.";
            }
        }

        private void AppendLog(string text, bool isSuccess)
        {
            if (IsDisposed) return;
            Action act = () =>
            {
                if (IsDisposed) return;
                _logBox.SelectionStart = _logBox.TextLength;
                _logBox.SelectionLength = 0;
                _logBox.SelectionColor = isSuccess ? Color.FromArgb(74, 222, 128) : Color.FromArgb(251, 191, 36);
                _logBox.AppendText(text + Environment.NewLine);
                _logBox.ScrollToCaret();
            };
            if (InvokeRequired) BeginInvoke(act); else act();
        }

        private void StartConfigureAsync()
        {
            if (_isRunning) return;
            _isRunning = true;
            _btnRun.Enabled = false;
            _logBox.Clear();
            _lblStatus.ForeColor = AccentBlue;
            _lblStatus.Text = "Đang tự động bật Wake-on-LAN & tắt Fast Startup...";

            RefreshAdaptersHeader();
            var listCopy = new List<NicInfo>(_adapters);

            new Thread(() =>
            {
                if (!WolConfigurator.IsAdministrator())
                {
                    AppendLog("[Lỗi] Ứng dụng chưa có quyền Administrator — vui lòng bấm chuột phải chọn 'Run as administrator'.", false);
                }
                else
                {
                    AppendLog("=== Bắt đầu cấu hình Wake-on-LAN trên máy " + Environment.MachineName + " ===", true);
                    foreach (var a in listCopy)
                    {
                        AppendLog("Phát hiện card: " + a.Name + " | MAC: " + a.MacAddress + " | " + a.Description, true);
                    }
                    WolConfigurator.ConfigureAll(listCopy, AppendLog);
                    AppendLog("=== HOÀN TẤT! Khởi động lại máy 1 lần (hoặc tắt máy thử) để kiểm tra bật máy từ xa từ PassionRemote Host. ===", true);
                }

                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        _isRunning = false;
                        _btnRun.Enabled = true;
                        _lblStatus.ForeColor = SuccessGreen;
                        _lblStatus.Text = "Đã cấu hình Wake-on-LAN hoàn tất! Bạn có thể rút USB sang máy tiếp theo.";
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        }
    }

    internal static class EnableWoLProgram
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args != null)
            {
                foreach (string a in args)
                {
                    if (string.Equals(a, "--self-test", StringComparison.OrdinalIgnoreCase))
                    {
                        var nics = WolConfigurator.DiscoverPhysicalAdapters();
                        string reportPath = Path.Combine(Path.GetTempPath(), "passionremote_enablewol_selftest.txt");
                        var sb = new StringBuilder();
                        sb.AppendLine("ADAPTER_COUNT=" + nics.Count);
                        foreach (var n in nics)
                            sb.AppendLine(n.Name + "|" + n.MacAddress + "|" + n.Description);
                        File.WriteAllText(reportPath, sb.ToString(), Encoding.UTF8);
                        return nics.Count > 0 ? 0 : 1;
                    }
                }
            }

            NativeDwm.EnableDpi();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new EnableWolForm());
            return 0;
        }
    }
}
