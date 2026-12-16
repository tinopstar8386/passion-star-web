using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace PassionRemote
{
    /// <summary>
    /// Locked-down 1-way LAN Agent UI (PassionRemote_Client.exe).
    /// Only receives remote control, screen view, files, and messages from Host.
    /// Includes discreet hidden admin unlock (Ctrl+Shift+Alt+A or 5-click version label + hidden code).
    /// </summary>
    internal class ClientAgentForm : Form
    {
        private readonly AppConfig _config;
        private readonly RemoteHostServer _hostServer;
        private readonly CloudflareTunnelManager _tunnelManager;
        private readonly NotifyIcon _trayIcon;
        private readonly Icon _appIcon;

        private readonly Dictionary<string, List<ChatRecord>> _chatHistories = new Dictionary<string, List<ChatRecord>>();
        private readonly Dictionary<string, MiniChatForm> _openChats = new Dictionary<string, MiniChatForm>();

        private Label _lblMachineName;
        private Label _lblDeviceCode;
        private Label _lblLanIp;
        private Label _lblPinValue;
        private Label _lblConnState;
        private Label _lblTunnelStatus;
        private RoundButton _btnToggleTunnel;
        private RoundButton _btnCopyTunnel;
        private Label _lblLastMsg;
        private RoundButton _btnReplyLast;

        private string _lastSenderName = "";
        private string _lastSenderAddress = "";
        private int _lastSenderPort = 45900;

        private bool _pinVisible = true;
        private bool _reallyExiting;
        private int _secretTapCount;
        private long _lastSecretTapTicks;
        private MainDashboardForm _elevatedAdminForm;

        public ClientAgentForm(AppConfig config, bool startMinimized)
        {
            _config = config;
            _appIcon = Theme.CreateAppIcon();
            _hostServer = new RemoteHostServer(_config);
            _tunnelManager = new CloudflareTunnelManager();

            Text = "PassionRemote Client — " + _config.MachineName;
            Size = new Size(490, 590);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.BgRoot;
            ForeColor = Theme.TextPrimary;
            KeyPreview = true;
            Icon = _appIcon;
            NativeMethods.ApplyDarkTitleBar(Handle, true);

            BuildLayout();

            _trayIcon = new NotifyIcon
            {
                Icon = _appIcon,
                Text = "PassionRemote Client — " + _config.MachineName,
                Visible = true,
                ContextMenuStrip = BuildTrayMenu()
            };
            _trayIcon.DoubleClick += (s, e) => RestoreFromTray();

            _hostServer.ActiveRemoteCountChanged += count =>
            {
                SafeUi(() =>
                {
                    if (count > 0)
                    {
                        _lblConnState.ForeColor = Theme.Warning;
                        _lblConnState.Text = "● Máy Chủ đang kết nối màn hình máy này (" + count + ")";
                    }
                    else
                    {
                        _lblConnState.ForeColor = Theme.Success;
                        _lblConnState.Text = "● Đang trực tuyến — Sẵn sàng nhận kết nối từ Máy Chủ";
                    }
                });
            };
            _hostServer.ChatMessageReceived += OnIncomingChat;

            _tunnelManager.StatusChanged += status =>
            {
                SafeUi(() =>
                {
                    _lblTunnelStatus.Text = status;
                    _lblTunnelStatus.ForeColor = _tunnelManager.IsRunning ? Theme.Success : Theme.TextSecondary;
                });
            };
            _tunnelManager.TunnelReady += url =>
            {
                SafeUi(() =>
                {
                    _lblTunnelStatus.Text = url;
                    _lblTunnelStatus.ForeColor = Theme.Success;
                    _btnToggleTunnel.Text = "Tắt Internet";
                    _btnToggleTunnel.NormalColor = Color.FromArgb(185, 28, 28);
                    _btnToggleTunnel.HoverColor = Theme.Danger;
                    _btnToggleTunnel.Enabled = true;
                    _btnCopyTunnel.Enabled = true;
                    _btnToggleTunnel.Invalidate();
                });
            };
            _tunnelManager.TunnelStopped += reason =>
            {
                SafeUi(() =>
                {
                    _lblTunnelStatus.Text = "Đang tắt (chỉ dùng trong mạng Wi-Fi / LAN)";
                    _lblTunnelStatus.ForeColor = Theme.TextSecondary;
                    _btnToggleTunnel.Text = "Bật Internet";
                    _btnToggleTunnel.NormalColor = Theme.Indigo;
                    _btnToggleTunnel.HoverColor = Theme.IndigoHover;
                    _btnToggleTunnel.Enabled = true;
                    _btnCopyTunnel.Enabled = false;
                    _btnToggleTunnel.Invalidate();
                });
            };

            try
            {
                _hostServer.Start();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Không thể mở cổng " + _config.Port + ": " + ex.Message,
                    "PassionRemote Client",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }

            if (startMinimized)
            {
                Shown += (s, e) => Hide();
            }
        }

        private void BuildLayout()
        {
            // Header
            var lblBrand = new Label
            {
                Text = "PassionRemote",
                Font = Theme.FontBold(15f),
                ForeColor = Theme.AccentHover,
                Location = new Point(22, 16),
                AutoSize = true
            };
            var lblRole = new Label
            {
                Text = "MÁY KẾT NỐI (1 CHIỀU)",
                Font = Theme.FontSemiBold(8f),
                ForeColor = Theme.TextMuted,
                Location = new Point(178, 24),
                AutoSize = true
            };

            _lblConnState = new Label
            {
                Text = "● Đang trực tuyến — Sẵn sàng nhận kết nối từ Máy Chủ",
                Font = Theme.FontSemiBold(8.6f),
                ForeColor = Theme.Success,
                Location = new Point(22, 46),
                Size = new Size(430, 20)
            };

            // Card 1: Device Identity + Rename + PIN
            var idCard = new CardPanel { Location = new Point(20, 74), Size = new Size(434, 186) };

            var lblNameCap = new Label { Text = "TÊN GỢI NHỚ CỦA MÁY NÀY", Font = Theme.FontBold(7.8f), ForeColor = Theme.TextMuted, Location = new Point(16, 12), AutoSize = true, BackColor = Color.Transparent };
            _lblMachineName = new Label { Text = _config.MachineName, Font = Theme.FontBold(13.5f), ForeColor = Theme.TextPrimary, Location = new Point(16, 30), Size = new Size(300, 26), AutoEllipsis = true, BackColor = Color.Transparent };

            var btnRename = new RoundButton
            {
                Text = "Đổi tên",
                Font = Theme.FontSemiBold(8.4f),
                NormalColor = Theme.BgElevated,
                HoverColor = Theme.Border,
                BorderColor = Theme.Border,
                Location = new Point(340, 26),
                Size = new Size(78, 28)
            };
            btnRename.Click += (s, e) => RenameThisComputer();

            var div1 = new Panel { Location = new Point(16, 66), Size = new Size(402, 1), BackColor = Theme.Border };

            var lblIdCap = new Label { Text = "Mã thiết bị (ID):", Font = Theme.FontRegular(8.6f), ForeColor = Theme.TextSecondary, Location = new Point(16, 78), AutoSize = true, BackColor = Color.Transparent };
            _lblDeviceCode = new Label { Text = AppConfig.FormatDeviceCode(_config.DeviceCode), Font = Theme.FontMono(11.5f), ForeColor = Theme.AccentHover, Location = new Point(126, 75), Size = new Size(160, 24), BackColor = Color.Transparent };

            var lblIpCap = new Label { Text = "Địa chỉ IP LAN:", Font = Theme.FontRegular(8.6f), ForeColor = Theme.TextSecondary, Location = new Point(16, 106), AutoSize = true, BackColor = Color.Transparent };
            _lblLanIp = new Label { Text = NetworkHelpers.GetPrimaryLanIp(), Font = Theme.FontMono(10.5f), ForeColor = Theme.TextPrimary, Location = new Point(126, 104), Size = new Size(180, 22), BackColor = Color.Transparent };

            var btnCopyInfo = new RoundButton { Text = "Sao chép", Font = Theme.FontSemiBold(8.2f), NormalColor = Theme.BgElevated, HoverColor = Theme.Border, BorderColor = Theme.Border, Location = new Point(340, 86), Size = new Size(78, 28) };
            btnCopyInfo.Click += (s, e) => CopySafe(NetworkHelpers.GetPrimaryLanIp() + " | ID: " + AppConfig.FormatDeviceCode(_config.DeviceCode) + " | PIN: " + _config.Pin);

            var lblPinCap = new Label { Text = "Mã PIN kết nối:", Font = Theme.FontRegular(8.6f), ForeColor = Theme.TextSecondary, Location = new Point(16, 142), AutoSize = true, BackColor = Color.Transparent };
            _lblPinValue = new Label { Text = FormatPin(_config.Pin), Font = Theme.FontMono(14f), ForeColor = Theme.Warning, Location = new Point(126, 137), Size = new Size(110, 28), BackColor = Color.Transparent };

            var btnHidePin = new RoundButton { Text = "Ẩn", Font = Theme.FontSemiBold(8f), NormalColor = Theme.BgElevated, HoverColor = Theme.Border, BorderColor = Theme.Border, Location = new Point(282, 138), Size = new Size(50, 28) };
            btnHidePin.Click += (s, e) =>
            {
                _pinVisible = !_pinVisible;
                _lblPinValue.Text = _pinVisible ? FormatPin(_config.Pin) : "••• •••";
                btnHidePin.Text = _pinVisible ? "Ẩn" : "Hiện";
            };
            var btnNewPin = new RoundButton { Text = "Đổi PIN", Font = Theme.FontSemiBold(8f), NormalColor = Theme.BgElevated, HoverColor = Theme.Border, BorderColor = Theme.Border, Location = new Point(338, 138), Size = new Size(80, 28) };
            btnNewPin.Click += (s, e) =>
            {
                _config.Pin = AppConfig.GeneratePin(6);
                _config.Save();
                if (_pinVisible) _lblPinValue.Text = FormatPin(_config.Pin);
            };

            idCard.Controls.AddRange(new Control[]
            {
                lblNameCap, _lblMachineName, btnRename, div1,
                lblIdCap, _lblDeviceCode, lblIpCap, _lblLanIp, btnCopyInfo,
                lblPinCap, _lblPinValue, btnHidePin, btnNewPin
            });

            // Card 2: Optional Internet Access
            var netCard = new CardPanel { Location = new Point(20, 272), Size = new Size(434, 98) };
            var lblNetTitle = new Label { Text = "KẾT NỐI TỪ XA QUA INTERNET (KHI KHÁC MẠNG)", Font = Theme.FontBold(7.8f), ForeColor = Theme.TextSecondary, Location = new Point(16, 12), AutoSize = true, BackColor = Color.Transparent };
            _lblTunnelStatus = new Label { Text = "Đang tắt (chỉ dùng trong mạng Wi-Fi / LAN)", Font = Theme.FontRegular(8.6f), ForeColor = Theme.TextSecondary, Location = new Point(16, 32), Size = new Size(402, 20), AutoEllipsis = true, BackColor = Color.Transparent };

            _btnToggleTunnel = new RoundButton { Text = "Bật Internet", Font = Theme.FontBold(8.6f), NormalColor = Theme.Indigo, HoverColor = Theme.IndigoHover, Location = new Point(16, 56), Size = new Size(124, 30) };
            _btnToggleTunnel.Click += (s, e) => ToggleInternetTunnel();

            _btnCopyTunnel = new RoundButton { Text = "Chép Link + PIN", Font = Theme.FontSemiBold(8.4f), NormalColor = Theme.BgElevated, HoverColor = Theme.Border, BorderColor = Theme.Border, Location = new Point(148, 56), Size = new Size(126, 30), Enabled = false };
            _btnCopyTunnel.Click += (s, e) =>
            {
                if (_tunnelManager.IsRunning)
                    CopySafe(_tunnelManager.PublicUrl + " | PIN: " + _config.Pin);
            };
            netCard.Controls.AddRange(new Control[] { lblNetTitle, _lblTunnelStatus, _btnToggleTunnel, _btnCopyTunnel });

            // Card 3: Messages from Host
            var msgCard = new CardPanel { Location = new Point(20, 382), Size = new Size(434, 90) };
            var lblMsgTitle = new Label { Text = "LỜI NHẮN TỪ MÁY CHỦ", Font = Theme.FontBold(7.8f), ForeColor = Theme.AccentHover, Location = new Point(16, 10), AutoSize = true, BackColor = Color.Transparent };
            _lblLastMsg = new Label { Text = "Chưa có lời nhắn nào. Khi Máy Chủ gửi tin sẽ hiện thông báo nổi góc màn hình.", Font = Theme.FontRegular(8.6f), ForeColor = Theme.TextSecondary, Location = new Point(16, 30), Size = new Size(310, 46), BackColor = Color.Transparent };
            _btnReplyLast = new RoundButton { Text = "Mở Chat", Font = Theme.FontSemiBold(8.4f), NormalColor = Theme.Accent, HoverColor = Theme.AccentHover, Location = new Point(334, 34), Size = new Size(84, 30), Enabled = false };
            _btnReplyLast.Click += (s, e) =>
            {
                if (!string.IsNullOrEmpty(_lastSenderAddress))
                    OpenChatWithPeer(_lastSenderName, _lastSenderAddress, _lastSenderPort);
            };
            msgCard.Controls.AddRange(new Control[] { lblMsgTitle, _lblLastMsg, _btnReplyLast });

            // Bottom Compact Toggles
            var swAuto = new ToggleSwitch { Location = new Point(22, 484), Checked = _config.AutoStartWithWindows };
            swAuto.CheckedChanged += (s, e) => { _config.AutoStartWithWindows = swAuto.Checked; _config.Save(); AppConfig.SetAutoStart(swAuto.Checked, Application.ExecutablePath); };
            var lblAuto = new Label { Text = "Cùng Windows", Font = Theme.FontRegular(8.5f), ForeColor = Theme.TextSecondary, Location = new Point(70, 487), AutoSize = true };

            var swSound = new ToggleSwitch { Location = new Point(182, 484), Checked = _config.PlayNotificationSound };
            swSound.CheckedChanged += (s, e) => { _config.PlayNotificationSound = swSound.Checked; _config.Save(); };
            var lblSound = new Label { Text = "Âm báo", Font = Theme.FontRegular(8.5f), ForeColor = Theme.TextSecondary, Location = new Point(230, 487), AutoSize = true };

            var swTray = new ToggleSwitch { Location = new Point(304, 484), Checked = _config.MinimizeToTrayOnClose };
            swTray.CheckedChanged += (s, e) => { _config.MinimizeToTrayOnClose = swTray.Checked; _config.Save(); };
            var lblTray = new Label { Text = "Chạy ngầm khay", Font = Theme.FontRegular(8.5f), ForeColor = Theme.TextSecondary, Location = new Point(352, 487), AutoSize = true };

            // Discreet Version Footer (Secret 5-click trigger for Hidden Admin Unlock!)
            var lblVersion = new Label
            {
                Text = "PassionRemote Client v2.0",
                Font = Theme.FontRegular(8f),
                ForeColor = Color.FromArgb(71, 85, 105),
                Location = new Point(20, 520),
                Size = new Size(434, 22),
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Default
            };
            lblVersion.Click += (s, e) => OnSecretVersionTapped();

            Controls.AddRange(new Control[]
            {
                lblBrand, lblRole, _lblConnState, idCard, netCard, msgCard,
                swAuto, lblAuto, swSound, lblSound, swTray, lblTray, lblVersion
            });
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // Secret shortcut: Ctrl + Shift + Alt + A opens hidden admin unlock dialog!
            if (keyData == (Keys.Control | Keys.Shift | Keys.Alt | Keys.A))
            {
                TriggerHiddenAdminUnlock();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void OnSecretVersionTapped()
        {
            long now = Stopwatch.GetTimestamp();
            double elapsedSec = (double)(now - _lastSecretTapTicks) / Stopwatch.Frequency;
            _lastSecretTapTicks = now;

            if (elapsedSec > 2.5) _secretTapCount = 1;
            else _secretTapCount++;

            if (_secretTapCount >= 5)
            {
                _secretTapCount = 0;
                TriggerHiddenAdminUnlock();
            }
        }

        private void TriggerHiddenAdminUnlock()
        {
            if (_elevatedAdminForm != null && !_elevatedAdminForm.IsDisposed)
            {
                _elevatedAdminForm.Show();
                _elevatedAdminForm.BringToFront();
                return;
            }

            if (HiddenAdminUnlockDialog.ShowAndVerify(this, _config))
            {
                AppRoleState.IsRuntimeAdminUnlocked = true;
                Hide();
                _elevatedAdminForm = new MainDashboardForm(
                    _config,
                    false,
                    _hostServer,
                    _tunnelManager,
                    () =>
                    {
                        SafeUi(() =>
                        {
                            _elevatedAdminForm = null;
                            if (!IsDisposed && !_reallyExiting)
                            {
                                _lblMachineName.Text = _config.MachineName;
                                Show();
                                BringToFront();
                            }
                        });
                    });
                _elevatedAdminForm.Show();
            }
        }

        private void RenameThisComputer()
        {
            string newName = RenameDeviceDialog.Show(
                this,
                "Đổi tên gợi nhớ cho máy tính này",
                "Tên mới sẽ hiển thị ngay trên máy Host Chủ trong mạng LAN:",
                _config.MachineName);
            if (string.IsNullOrWhiteSpace(newName)) return;

            _config.MachineName = newName;
            _config.Save();
            _lblMachineName.Text = newName;
            Text = "PassionRemote Client — " + newName;
            _trayIcon.Text = "PassionRemote Client — " + newName;
            _hostServer.BroadcastBeaconOnce();
        }

        private void OnIncomingChat(IncomingChatEventArgs args)
        {
            SafeUi(() =>
            {
                // If admin window is currently open, it handles its own toast/chat
                if (_elevatedAdminForm != null && !_elevatedAdminForm.IsDisposed && _elevatedAdminForm.Visible)
                    return;

                var rec = args.Record;
                string key = (rec.SenderAddress ?? "").Trim().ToLowerInvariant();
                RecordChatHistory(key, rec);

                _lastSenderName = rec.SenderName;
                _lastSenderAddress = rec.SenderAddress;
                _lastSenderPort = rec.SenderPort;
                _lblLastMsg.ForeColor = Theme.TextPrimary;
                _lblLastMsg.Text = rec.SenderName + " (" + rec.Timestamp.ToString("HH:mm") + "): " + rec.Text;
                _btnReplyLast.Enabled = true;

                if (_config.PlayNotificationSound) NotificationSound.PlayChime();

                if (_openChats.ContainsKey(key) && !_openChats[key].IsDisposed)
                {
                    _openChats[key].AppendMessageBubble(rec);
                    if (_openChats[key].ContainsFocus) return;
                }

                var toast = new ToastNotificationForm(
                    rec,
                    _config.StickyToastByDefault,
                    (sName, sAddr, sPort, replyText) => SendQuickReplyBackground(sName, sAddr, sPort, replyText),
                    (sName, sAddr, sPort) => OpenChatWithPeer(sName, sAddr, sPort));
                toast.Show();
            });
        }

        private void OpenChatWithPeer(string name, string address, int port)
        {
            if (string.IsNullOrWhiteSpace(address)) return;
            string key = address.Trim().ToLowerInvariant();
            if (_openChats.ContainsKey(key) && !_openChats[key].IsDisposed)
            {
                _openChats[key].Show();
                _openChats[key].BringToFront();
                return;
            }

            List<ChatRecord> history;
            if (!_chatHistories.TryGetValue(key, out history))
            {
                history = new List<ChatRecord>();
                _chatHistories[key] = history;
            }

            // Note: openRemoteCallback is NULL on locked-down Client so staff cannot launch Remote Control!
            var chatForm = new MiniChatForm(
                _config,
                name,
                address,
                port,
                history,
                GetBestReplyAddress,
                null,
                sentRec => RecordChatHistory(key, sentRec));

            chatForm.FormClosed += (s, e) => _openChats.Remove(key);
            _openChats[key] = chatForm;
            chatForm.Show();
        }

        private void SendQuickReplyBackground(string peerName, string address, int port, string text)
        {
            var saved = _config.FindSavedPeer(address);
            string pin = saved != null ? saved.SavedPin : "";
            string replyAddr = GetBestReplyAddress();

            new Thread(() =>
            {
                var res = RemoteClientSession.SendQuickMessage(_config, address, port, pin, text, replyAddr);
                SafeUi(() =>
                {
                    if (res.Success)
                    {
                        var rec = new ChatRecord
                        {
                            Id = AppConfig.GenerateId(10),
                            PeerKey = address,
                            SenderName = _config.MachineName,
                            SenderAddress = address,
                            SenderPort = port,
                            Text = text,
                            IsOutgoing = true,
                            Timestamp = DateTime.Now
                        };
                        RecordChatHistory(address, rec);
                        string key = address.Trim().ToLowerInvariant();
                        if (_openChats.ContainsKey(key) && !_openChats[key].IsDisposed)
                            _openChats[key].AppendMessageBubble(rec);
                    }
                });
            }) { IsBackground = true }.Start();
        }

        private void RecordChatHistory(string peerAddrKey, ChatRecord rec)
        {
            string key = (peerAddrKey ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(key)) return;
            List<ChatRecord> list;
            if (!_chatHistories.TryGetValue(key, out list))
            {
                list = new List<ChatRecord>();
                _chatHistories[key] = list;
            }
            list.Add(rec);
        }

        private void ToggleInternetTunnel()
        {
            if (_tunnelManager.IsRunning) _tunnelManager.StopTunnel();
            else
            {
                _btnToggleTunnel.Enabled = false;
                _btnToggleTunnel.Text = "Đang bật...";
                _tunnelManager.StartTunnelAsync(_config.Port);
            }
        }

        private string GetBestReplyAddress()
        {
            if (_tunnelManager.IsRunning && !string.IsNullOrEmpty(_tunnelManager.PublicUrl))
                return _tunnelManager.PublicUrl;
            return NetworkHelpers.GetPrimaryLanIp();
        }

        private ContextMenuStrip BuildTrayMenu()
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("Mở PassionRemote Client", null, (s, e) => RestoreFromTray());
            menu.Items.Add("Sao chép IP LAN & PIN", null, (s, e) => CopySafe(NetworkHelpers.GetPrimaryLanIp() + " | PIN: " + _config.Pin));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Thoát hẳn", null, (s, e) => { _reallyExiting = true; Close(); });
            return menu;
        }

        private void RestoreFromTray()
        {
            if (_elevatedAdminForm != null && !_elevatedAdminForm.IsDisposed)
            {
                _elevatedAdminForm.Show();
                _elevatedAdminForm.BringToFront();
                return;
            }
            Show();
            WindowState = FormWindowState.Normal;
            BringToFront();
            Activate();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_reallyExiting && e.CloseReason == CloseReason.UserClosing && _config.MinimizeToTrayOnClose)
            {
                e.Cancel = true;
                Hide();
                _trayIcon.ShowBalloonTip(2000, "PassionRemote Client đang chạy ngầm", "Sẵn sàng nhận kết nối & lời nhắn từ Máy Chủ.", ToolTipIcon.Info);
                return;
            }

            if (_elevatedAdminForm != null && !_elevatedAdminForm.IsDisposed)
            {
                try { _elevatedAdminForm.Close(); } catch { }
            }
            _tunnelManager.Dispose();
            _hostServer.Dispose();
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _appIcon.Dispose();
            base.OnFormClosing(e);
        }

        private static string FormatPin(string pin)
        {
            if (string.IsNullOrEmpty(pin) || pin.Length != 6) return pin ?? "";
            return pin.Substring(0, 3) + " " + pin.Substring(3, 3);
        }

        private static void CopySafe(string text)
        {
            try { Clipboard.SetText(text); } catch { }
        }

        private void SafeUi(Action action)
        {
            if (IsDisposed) return;
            try { if (InvokeRequired) BeginInvoke(action); else action(); } catch { }
        }
    }
}
