using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace PassionRemote
{
    /// <summary>
    /// Locked-down 1-way LAN & Cloud Agent UI (PassionRemote_Client.exe).
    /// Stays lightweight & asleep (no permanent tunnel); wakes on demand when Host requests Snapshot or Connect!
    /// Includes discreet hidden admin unlock (Ctrl+Shift+Alt+A or 5-click version label + hidden code).
    /// </summary>
    internal class ClientAgentForm : Form
    {
        private readonly AppConfig _config;
        private readonly RemoteHostServer _hostServer;
        private readonly CloudflareTunnelManager _tunnelManager;
        private readonly CloudSyncManager _cloudSync;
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
            _cloudSync = new CloudSyncManager(_config, _hostServer, _tunnelManager, false);

            Text = "PassionRemote Client — " + _config.MachineName;
            Size = new Size(496, 610);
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
                        _lblConnState.Text = _config.EnableCloudSync
                            ? "● Sẵn sàng (LAN + Cloud Chờ — Chỉ mở kết nối khi Máy Chủ gọi)"
                            : "● Đang trực tuyến LAN — Sẵn sàng nhận kết nối từ Máy Chủ";
                    }
                });
            };
            _hostServer.ChatMessageReceived += OnIncomingChat;
            _cloudSync.CloudChatReceived += OnIncomingChat;
            _cloudSync.CloudStatusLog += msg =>
            {
                SafeUi(() =>
                {
                    if (_lblTunnelStatus != null && !_tunnelManager.IsRunning)
                    {
                        _lblTunnelStatus.Text = msg;
                    }
                });
            };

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
                    _lblTunnelStatus.Text = "Đang mở Internet: " + url;
                    _lblTunnelStatus.ForeColor = Theme.Success;
                    _btnToggleTunnel.Text = "Tắt Internet";
                    _btnToggleTunnel.NormalColor = Color.FromArgb(185, 28, 28);
                    _btnToggleTunnel.HoverColor = Theme.Danger;
                    _btnToggleTunnel.Enabled = true;
                    _btnCopyTunnel.Enabled = true;
                    _btnToggleTunnel.Invalidate();
                    _cloudSync.TriggerImmediateHeartbeat();
                });
            };
            _tunnelManager.TunnelStopped += reason =>
            {
                SafeUi(() =>
                {
                    _lblTunnelStatus.Text = _config.EnableCloudSync
                        ? "Chế độ chờ thông minh — Tự bật khi Máy Chủ bấm Kết nối từ xa"
                        : "Đang tắt (chỉ dùng trong mạng Wi-Fi / LAN)";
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

            if (_config.EnableCloudSync)
            {
                _cloudSync.Start();
            }

            if (startMinimized)
            {
                Shown += (s, e) => Hide();
            }
        }

        private void BuildLayout()
        {
            var lblBrand = new Label
            {
                Text = "PassionRemote",
                Font = Theme.FontBold(15f),
                ForeColor = Theme.AccentHover,
                Location = new Point(22, 14),
                AutoSize = true
            };
            var lblRole = new Label
            {
                Text = "MÁY KẾT NỐI (1 CHIỀU)",
                Font = Theme.FontSemiBold(8f),
                ForeColor = Theme.TextMuted,
                Location = new Point(178, 22),
                AutoSize = true
            };

            _lblConnState = new Label
            {
                Text = _config.EnableCloudSync
                    ? "● Sẵn sàng (LAN + Cloud Chờ — Chỉ mở kết nối khi Máy Chủ gọi)"
                    : "● Đang trực tuyến LAN — Sẵn sàng nhận kết nối từ Máy Chủ",
                Font = Theme.FontSemiBold(8.4f),
                ForeColor = Theme.Success,
                Location = new Point(22, 44),
                Size = new Size(440, 20)
            };

            // Card 1: Device Identity + Rename + PIN
            var idCard = new CardPanel { Location = new Point(20, 72), Size = new Size(440, 186) };

            var lblNameCap = new Label { Text = "TÊN GỢI NHỚ CỦA MÁY NÀY", Font = Theme.FontBold(7.8f), ForeColor = Theme.TextMuted, Location = new Point(16, 12), AutoSize = true, BackColor = Color.Transparent };
            _lblMachineName = new Label { Text = _config.MachineName, Font = Theme.FontBold(13.5f), ForeColor = Theme.TextPrimary, Location = new Point(16, 30), Size = new Size(304, 26), AutoEllipsis = true, BackColor = Color.Transparent };

            var btnRename = new RoundButton
            {
                Text = "Đổi tên",
                Font = Theme.FontSemiBold(8.4f),
                NormalColor = Theme.BgElevated,
                HoverColor = Theme.Border,
                BorderColor = Theme.Border,
                Location = new Point(346, 26),
                Size = new Size(78, 28)
            };
            btnRename.Click += (s, e) => RenameThisComputer();

            var div1 = new Panel { Location = new Point(16, 66), Size = new Size(408, 1), BackColor = Theme.Border };

            var lblIdCap = new Label { Text = "Mã thiết bị (ID):", Font = Theme.FontRegular(8.6f), ForeColor = Theme.TextSecondary, Location = new Point(16, 78), AutoSize = true, BackColor = Color.Transparent };
            _lblDeviceCode = new Label { Text = AppConfig.FormatDeviceCode(_config.DeviceCode), Font = Theme.FontMono(11.5f), ForeColor = Theme.AccentHover, Location = new Point(126, 75), Size = new Size(160, 24), BackColor = Color.Transparent };

            var lblIpCap = new Label { Text = "Địa chỉ IP LAN:", Font = Theme.FontRegular(8.6f), ForeColor = Theme.TextSecondary, Location = new Point(16, 106), AutoSize = true, BackColor = Color.Transparent };
            _lblLanIp = new Label { Text = NetworkHelpers.GetPrimaryLanIp(), Font = Theme.FontMono(10.5f), ForeColor = Theme.TextPrimary, Location = new Point(126, 104), Size = new Size(180, 22), BackColor = Color.Transparent };

            var btnCopyInfo = new RoundButton { Text = "Sao chép", Font = Theme.FontSemiBold(8.2f), NormalColor = Theme.BgElevated, HoverColor = Theme.Border, BorderColor = Theme.Border, Location = new Point(346, 86), Size = new Size(78, 28) };
            btnCopyInfo.Click += (s, e) => CopySafe(NetworkHelpers.GetPrimaryLanIp() + " | ID: " + AppConfig.FormatDeviceCode(_config.DeviceCode) + " | PIN: " + _config.Pin);

            var lblPinCap = new Label { Text = "Mã PIN kết nối:", Font = Theme.FontRegular(8.6f), ForeColor = Theme.TextSecondary, Location = new Point(16, 142), AutoSize = true, BackColor = Color.Transparent };
            _lblPinValue = new Label { Text = FormatPin(_config.Pin), Font = Theme.FontMono(14f), ForeColor = Theme.Warning, Location = new Point(126, 137), Size = new Size(110, 28), BackColor = Color.Transparent };

            var btnHidePin = new RoundButton { Text = "Ẩn", Font = Theme.FontSemiBold(8f), NormalColor = Theme.BgElevated, HoverColor = Theme.Border, BorderColor = Theme.Border, Location = new Point(288, 138), Size = new Size(50, 28) };
            btnHidePin.Click += (s, e) =>
            {
                _pinVisible = !_pinVisible;
                _lblPinValue.Text = _pinVisible ? FormatPin(_config.Pin) : "••• •••";
                btnHidePin.Text = _pinVisible ? "Ẩn" : "Hiện";
            };
            var btnNewPin = new RoundButton { Text = "Đổi PIN", Font = Theme.FontSemiBold(8f), NormalColor = Theme.BgElevated, HoverColor = Theme.Border, BorderColor = Theme.Border, Location = new Point(344, 138), Size = new Size(80, 28) };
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

            // Card 2: Smart Cloud + On-Demand Internet Tunnel
            var netCard = new CardPanel { Location = new Point(20, 270), Size = new Size(440, 108) };
            var lblNetTitle = new Label { Text = "KẾT NỐI TỪ XA QUA INTERNET (TỰ ĐỘNG THEO YÊU CẦU)", Font = Theme.FontBold(7.8f), ForeColor = Theme.AccentHover, Location = new Point(16, 12), AutoSize = true, BackColor = Color.Transparent };
            _lblTunnelStatus = new Label
            {
                Text = _config.EnableCloudSync
                    ? "Chế độ chờ thông minh — Tự bật khi Máy Chủ bấm Kết nối từ xa"
                    : "Đang tắt Cloud Sync (chỉ dùng trong mạng Wi-Fi / LAN)",
                Font = Theme.FontRegular(8.5f),
                ForeColor = Theme.TextSecondary,
                Location = new Point(16, 33),
                Size = new Size(408, 22),
                AutoEllipsis = true,
                BackColor = Color.Transparent
            };

            _btnToggleTunnel = new RoundButton { Text = "Bật Internet", Font = Theme.FontBold(8.5f), NormalColor = Theme.Indigo, HoverColor = Theme.IndigoHover, Location = new Point(16, 62), Size = new Size(116, 30) };
            _btnToggleTunnel.Click += (s, e) => ToggleInternetTunnel();

            _btnCopyTunnel = new RoundButton { Text = "Chép Link + PIN", Font = Theme.FontSemiBold(8.3f), NormalColor = Theme.BgElevated, HoverColor = Theme.Border, BorderColor = Theme.Border, Location = new Point(140, 62), Size = new Size(122, 30), Enabled = false };
            _btnCopyTunnel.Click += (s, e) =>
            {
                if (_tunnelManager.IsRunning)
                    CopySafe(_tunnelManager.PublicUrl + " | PIN: " + _config.Pin);
            };

            var swCloud = new ToggleSwitch { Location = new Point(282, 65), Checked = _config.EnableCloudSync };
            swCloud.CheckedChanged += (s, e) =>
            {
                _config.EnableCloudSync = swCloud.Checked;
                _config.Save();
                if (swCloud.Checked) _cloudSync.Start();
            };
            var lblSwCloud = new Label { Text = "Cloud Tự Động", Font = Theme.FontRegular(8.4f), ForeColor = Theme.TextPrimary, Location = new Point(330, 68), AutoSize = true, BackColor = Color.Transparent };

            netCard.Controls.AddRange(new Control[] { lblNetTitle, _lblTunnelStatus, _btnToggleTunnel, _btnCopyTunnel, swCloud, lblSwCloud });

            // Card 3: Messages from Host
            var msgCard = new CardPanel { Location = new Point(20, 390), Size = new Size(440, 92) };
            var lblMsgTitle = new Label { Text = "LỜI NHẮN TỪ MÁY CHỦ", Font = Theme.FontBold(7.8f), ForeColor = Theme.AccentHover, Location = new Point(16, 10), AutoSize = true, BackColor = Color.Transparent };
            _lblLastMsg = new Label { Text = "Chưa có lời nhắn nào. Khi Máy Chủ gửi tin sẽ hiện thông báo nổi góc màn hình.", Font = Theme.FontRegular(8.6f), ForeColor = Theme.TextSecondary, Location = new Point(16, 30), Size = new Size(316, 48), BackColor = Color.Transparent };
            _btnReplyLast = new RoundButton { Text = "Mở Chat", Font = Theme.FontSemiBold(8.4f), NormalColor = Theme.Accent, HoverColor = Theme.AccentHover, Location = new Point(340, 34), Size = new Size(84, 30), Enabled = false };
            _btnReplyLast.Click += (s, e) =>
            {
                if (!string.IsNullOrEmpty(_lastSenderAddress))
                    OpenChatWithPeer(_lastSenderName, _lastSenderAddress, _lastSenderPort);
            };
            msgCard.Controls.AddRange(new Control[] { lblMsgTitle, _lblLastMsg, _btnReplyLast });

            // Bottom Compact Toggles
            var swAuto = new ToggleSwitch { Location = new Point(22, 496), Checked = _config.AutoStartWithWindows };
            swAuto.CheckedChanged += (s, e) => { _config.AutoStartWithWindows = swAuto.Checked; _config.Save(); AppConfig.SetAutoStart(swAuto.Checked, Application.ExecutablePath); };
            var lblAuto = new Label { Text = "Cùng Windows", Font = Theme.FontRegular(8.5f), ForeColor = Theme.TextSecondary, Location = new Point(70, 499), AutoSize = true };

            var swSound = new ToggleSwitch { Location = new Point(186, 496), Checked = _config.PlayNotificationSound };
            swSound.CheckedChanged += (s, e) => { _config.PlayNotificationSound = swSound.Checked; _config.Save(); };
            var lblSound = new Label { Text = "Âm báo", Font = Theme.FontRegular(8.5f), ForeColor = Theme.TextSecondary, Location = new Point(234, 499), AutoSize = true };

            var swTray = new ToggleSwitch { Location = new Point(310, 496), Checked = _config.MinimizeToTrayOnClose };
            swTray.CheckedChanged += (s, e) => { _config.MinimizeToTrayOnClose = swTray.Checked; _config.Save(); };
            var lblTray = new Label { Text = "Chạy ngầm khay", Font = Theme.FontRegular(8.5f), ForeColor = Theme.TextSecondary, Location = new Point(358, 499), AutoSize = true };

            // Discreet Version Footer (Secret 5-click trigger for Hidden Admin Unlock!)
            var lblVersion = new Label
            {
                Text = "PassionRemote Client v2.1",
                Font = Theme.FontRegular(8f),
                ForeColor = Color.FromArgb(71, 85, 105),
                Location = new Point(20, 534),
                Size = new Size(440, 22),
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
                    _cloudSync,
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
                "Tên mới sẽ hiển thị ngay trên máy Host Chủ (cả LAN & Internet):",
                _config.MachineName);
            if (string.IsNullOrWhiteSpace(newName)) return;

            _config.MachineName = newName;
            _config.Save();
            _lblMachineName.Text = newName;
            Text = "PassionRemote Client — " + newName;
            _trayIcon.Text = "PassionRemote Client — " + newName;
            _hostServer.BroadcastBeaconOnce();
            _cloudSync.TriggerImmediateHeartbeat();
        }

        private void OnIncomingChat(IncomingChatEventArgs args)
        {
            SafeUi(() =>
            {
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

            var chatForm = new MiniChatForm(
                _config,
                name,
                address,
                port,
                history,
                GetBestReplyAddress,
                null,
                sentRec => RecordChatHistory(key, sentRec),
                address.StartsWith("cloud://", StringComparison.OrdinalIgnoreCase)
                    ? (Func<string, bool>)(txt => _cloudSync.SendCloudMessage(address.Substring(8), txt))
                    : null);

            chatForm.FormClosed += (s, e) => _openChats.Remove(key);
            _openChats[key] = chatForm;
            chatForm.Show();
        }

        private void SendQuickReplyBackground(string peerName, string address, int port, string text)
        {
            new Thread(() =>
            {
                bool ok = false;
                if (!string.IsNullOrEmpty(address) && address.StartsWith("cloud://", StringComparison.OrdinalIgnoreCase))
                {
                    ok = _cloudSync.SendCloudMessage(address.Substring(8), text);
                }
                else
                {
                    var saved = _config.FindSavedPeer(address);
                    string pin = saved != null ? saved.SavedPin : "";
                    var res = RemoteClientSession.SendQuickMessage(_config, address, port, pin, text, GetBestReplyAddress());
                    ok = res.Success;
                }

                if (ok)
                {
                    SafeUi(() =>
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
                    });
                }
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
                _trayIcon.ShowBalloonTip(2000, "PassionRemote Client đang chạy ngầm", "Sẵn sàng nhận ảnh chụp / kết nối / lời nhắn từ Máy Chủ.", ToolTipIcon.Info);
                return;
            }

            if (_elevatedAdminForm != null && !_elevatedAdminForm.IsDisposed)
            {
                try { _elevatedAdminForm.Close(); } catch { }
            }
            _cloudSync.Dispose();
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
