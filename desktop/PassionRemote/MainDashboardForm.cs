using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace PassionRemote
{
    internal class MainDashboardForm : Form
    {
        private readonly AppConfig _config;
        private readonly RemoteHostServer _hostServer;
        private readonly CloudflareTunnelManager _tunnelManager;
        private readonly NotifyIcon _trayIcon;
        private readonly Icon _appIcon;

        private readonly Dictionary<string, DiscoveredPeer> _lanPeers = new Dictionary<string, DiscoveredPeer>();
        private readonly Dictionary<string, List<ChatRecord>> _chatHistories = new Dictionary<string, List<ChatRecord>>();
        private readonly Dictionary<string, MiniChatForm> _openChats = new Dictionary<string, MiniChatForm>();

        private Label _lblHostStatus;
        private Label _lblLanIp;
        private Label _lblPinValue;
        private RoundButton _btnTogglePin;
        private Label _lblTunnelStatus;
        private RoundButton _btnToggleTunnel;
        private RoundButton _btnCopyTunnel;
        private TextBox _txtConnectAddr;
        private TextBox _txtConnectPin;
        private FlowLayoutPanel _peersFlow;
        private PillDropdown _ddQuickTarget;
        private TextBox _txtQuickMsg;
        private Label _lblFooterLog;

        private bool _pinVisible = true;
        private bool _reallyExiting = false;
        private System.Windows.Forms.Timer _refreshTimer;

        public MainDashboardForm(AppConfig config, bool startMinimized)
        {
            _config = config;
            _appIcon = Theme.CreateAppIcon();
            _hostServer = new RemoteHostServer(_config);
            _tunnelManager = new CloudflareTunnelManager();

            Text = "PassionRemote — Điều khiển & Nhắn tin Máy tính";
            Size = new Size(920, 720);
            MinimumSize = new Size(860, 660);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.BgRoot;
            ForeColor = Theme.TextPrimary;
            Icon = _appIcon;
            NativeMethods.ApplyDarkTitleBar(Handle, true);

            BuildLayout();

            // System Tray setup
            _trayIcon = new NotifyIcon
            {
                Icon = _appIcon,
                Text = "PassionRemote — " + _config.MachineName,
                Visible = true,
                ContextMenuStrip = BuildTrayMenu()
            };
            _trayIcon.DoubleClick += (s, e) => RestoreFromTray();

            // Wire host server events
            _hostServer.StatusLog += msg => UpdateFooterLog(msg, Theme.TextSecondary);
            _hostServer.ActiveRemoteCountChanged += count =>
            {
                SafeUi(() =>
                {
                    if (count > 0)
                    {
                        _lblHostStatus.ForeColor = Theme.Warning;
                        _lblHostStatus.Text = "● Đang có " + count + " máy điều khiển máy này";
                    }
                    else
                    {
                        _lblHostStatus.ForeColor = Theme.Success;
                        _lblHostStatus.Text = "● Sẵn sàng nhận kết nối (Cổng " + _config.Port + ")";
                    }
                });
            };
            _hostServer.PeerDiscovered += peer =>
            {
                SafeUi(() =>
                {
                    bool isNew = !_lanPeers.ContainsKey(peer.MachineId);
                    _lanPeers[peer.MachineId] = peer;
                    if (isNew) RebuildPeersList();
                });
            };
            _hostServer.ChatMessageReceived += OnIncomingChat;

            // Wire Cloudflare Tunnel events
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
                    UpdateFooterLog("Đã mở kết nối Internet qua Cloudflare Edge VN ✓", Theme.Success);
                });
            };
            _tunnelManager.TunnelStopped += reason =>
            {
                SafeUi(() =>
                {
                    _lblTunnelStatus.Text = "Đang tắt — Bấm 'Bật Internet' để kết nối từ mạng khác / 4G";
                    _lblTunnelStatus.ForeColor = Theme.TextSecondary;
                    _btnToggleTunnel.Text = "Bật Internet";
                    _btnToggleTunnel.NormalColor = Theme.Indigo;
                    _btnToggleTunnel.HoverColor = Theme.IndigoHover;
                    _btnToggleTunnel.Enabled = true;
                    _btnCopyTunnel.Enabled = false;
                    _btnToggleTunnel.Invalidate();
                });
            };

            // Start local host server
            try
            {
                _hostServer.Start();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Không thể mở cổng " + _config.Port + ": " + ex.Message + "\nCó thể một bản PassionRemote khác đang chạy.",
                    "PassionRemote",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }

            _refreshTimer = new System.Windows.Forms.Timer { Interval = 5000 };
            _refreshTimer.Tick += (s, e) => RebuildPeersList();
            _refreshTimer.Start();

            RebuildPeersList();

            if (startMinimized)
            {
                Shown += (s, e) => { Hide(); };
            }
        }

        private void BuildLayout()
        {
            // Main container with padding
            var root = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(18, 14, 18, 14),
                BackColor = Theme.BgRoot
            };
            Controls.Add(root);

            // 1. HEADER BAR
            var headerPanel = new Panel { Location = new Point(18, 12), Size = new Size(868, 42), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            var lblLogo = new Label
            {
                Text = "PassionRemote",
                Font = Theme.FontBold(16f),
                ForeColor = Theme.TextPrimary,
                Location = new Point(0, 2),
                AutoSize = true
            };
            var lblBadge = new Label
            {
                Text = "LAN Trực Tiếp • Internet Cloudflare • Nhắn tin nhanh",
                Font = Theme.FontRegular(8.8f),
                ForeColor = Theme.TextSecondary,
                Location = new Point(176, 10),
                AutoSize = true
            };
            _lblHostStatus = new Label
            {
                Text = "● Sẵn sàng nhận kết nối (Cổng " + _config.Port + ")",
                Font = Theme.FontSemiBold(9f),
                ForeColor = Theme.Success,
                TextAlign = ContentAlignment.MiddleRight,
                Size = new Size(300, 24),
                Location = new Point(568, 8),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            headerPanel.Controls.AddRange(new Control[] { lblLogo, lblBadge, _lblHostStatus });

            // 2. THIS PC & INTERNET CARD
            var myPcCard = new CardPanel
            {
                Location = new Point(18, 60),
                Size = new Size(868, 148),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            string primaryIp = NetworkHelpers.GetPrimaryLanIp();
            string tsIp = NetworkHelpers.GetTailscaleIp();
            string ipDisplay = string.IsNullOrEmpty(tsIp)
                ? (primaryIp + ":" + _config.Port)
                : (primaryIp + "  |  Tailscale: " + tsIp);

            var lblMyPcTitle = new Label
            {
                Text = "MÁY TÍNH NÀY  •  " + _config.MachineName,
                Font = Theme.FontBold(8.5f),
                ForeColor = Theme.AccentHover,
                Location = new Point(16, 12),
                AutoSize = true,
                BackColor = Color.Transparent
            };

            var lblLanCaption = new Label
            {
                Text = "Địa chỉ mạng LAN / Wi-Fi:",
                Font = Theme.FontRegular(8.8f),
                ForeColor = Theme.TextSecondary,
                Location = new Point(16, 38),
                AutoSize = true,
                BackColor = Color.Transparent
            };
            _lblLanIp = new Label
            {
                Text = ipDisplay,
                Font = Theme.FontMono(11.5f),
                ForeColor = Theme.TextPrimary,
                Location = new Point(174, 35),
                Size = new Size(295, 24),
                BackColor = Color.Transparent
            };
            var btnCopyLan = new RoundButton
            {
                Text = "Chép LAN",
                Font = Theme.FontSemiBold(8.3f),
                NormalColor = Theme.BgElevated,
                HoverColor = Theme.Border,
                BorderColor = Theme.Border,
                Location = new Point(474, 33),
                Size = new Size(82, 28)
            };
            btnCopyLan.Click += (s, e) =>
            {
                CopyText(primaryIp, "Đã sao chép IP LAN: " + primaryIp);
            };

            // PIN Block on right side of card
            var lblPinCap = new Label
            {
                Text = "Mã PIN:",
                Font = Theme.FontRegular(8.8f),
                ForeColor = Theme.TextSecondary,
                Location = new Point(574, 38),
                AutoSize = true,
                BackColor = Color.Transparent
            };
            _lblPinValue = new Label
            {
                Text = FormatPin(_config.Pin),
                Font = Theme.FontMono(13.5f),
                ForeColor = Theme.Warning,
                Location = new Point(628, 33),
                Size = new Size(98, 28),
                BackColor = Color.Transparent
            };
            _btnTogglePin = new RoundButton
            {
                Text = "Ẩn",
                Font = Theme.FontSemiBold(8f),
                NormalColor = Theme.BgElevated,
                HoverColor = Theme.Border,
                BorderColor = Theme.Border,
                Location = new Point(730, 33),
                Size = new Size(44, 28)
            };
            _btnTogglePin.Click += (s, e) =>
            {
                _pinVisible = !_pinVisible;
                _lblPinValue.Text = _pinVisible ? FormatPin(_config.Pin) : "••• •••";
                _btnTogglePin.Text = _pinVisible ? "Ẩn" : "Hiện";
            };
            var btnNewPin = new RoundButton
            {
                Text = "Đổi PIN",
                Font = Theme.FontSemiBold(8f),
                NormalColor = Theme.BgElevated,
                HoverColor = Theme.Border,
                BorderColor = Theme.Border,
                Location = new Point(780, 33),
                Size = new Size(68, 28)
            };
            btnNewPin.Click += (s, e) =>
            {
                _config.Pin = AppConfig.GeneratePin(6);
                _config.Save();
                if (_pinVisible) _lblPinValue.Text = FormatPin(_config.Pin);
                UpdateFooterLog("Đã tạo mã PIN mới ✓", Theme.Success);
            };

            // Divider line
            var div = new Panel
            {
                Location = new Point(16, 74),
                Size = new Size(836, 1),
                BackColor = Theme.Border,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            // Internet Tunnel row
            var lblNetCap = new Label
            {
                Text = "Kết nối qua Internet (khác mạng / 4G):",
                Font = Theme.FontSemiBold(8.8f),
                ForeColor = Theme.TextPrimary,
                Location = new Point(16, 86),
                AutoSize = true,
                BackColor = Color.Transparent
            };
            _lblTunnelStatus = new Label
            {
                Text = "Đang tắt — Bấm 'Bật Internet' để kết nối từ mạng khác / 4G",
                Font = Theme.FontRegular(8.8f),
                ForeColor = Theme.TextSecondary,
                Location = new Point(16, 110),
                Size = new Size(570, 22),
                AutoEllipsis = true,
                BackColor = Color.Transparent
            };

            _btnCopyTunnel = new RoundButton
            {
                Text = "Chép Link + PIN",
                Font = Theme.FontSemiBold(8.4f),
                NormalColor = Theme.BgElevated,
                HoverColor = Theme.Border,
                BorderColor = Theme.Border,
                Location = new Point(604, 96),
                Size = new Size(122, 34),
                Enabled = false,
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            _btnCopyTunnel.Click += (s, e) =>
            {
                if (_tunnelManager.IsRunning)
                {
                    string info = _tunnelManager.PublicUrl + " | PIN: " + _config.Pin;
                    CopyText(_tunnelManager.PublicUrl, "Đã sao chép địa chỉ Internet (" + info + ")");
                }
            };

            _btnToggleTunnel = new RoundButton
            {
                Text = "Bật Internet",
                Font = Theme.FontBold(9f),
                NormalColor = Theme.Indigo,
                HoverColor = Theme.IndigoHover,
                Location = new Point(734, 96),
                Size = new Size(116, 34),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            _btnToggleTunnel.Click += (s, e) => ToggleInternetTunnel();

            myPcCard.Controls.AddRange(new Control[]
            {
                lblMyPcTitle, lblLanCaption, _lblLanIp, btnCopyLan,
                lblPinCap, _lblPinValue, _btnTogglePin, btnNewPin,
                div, lblNetCap, _lblTunnelStatus, _btnCopyTunnel, _btnToggleTunnel
            });

            // 3. MANUAL CONNECT BAR
            var connectCard = new CardPanel
            {
                Location = new Point(18, 220),
                Size = new Size(868, 72),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            var lblConnTitle = new Label
            {
                Text = "KẾT NỐI TRỰC TIẾP (NHẬP IP LAN HOẶC LINK INTERNET)",
                Font = Theme.FontBold(8f),
                ForeColor = Theme.TextSecondary,
                Location = new Point(16, 8),
                AutoSize = true,
                BackColor = Color.Transparent
            };

            _txtConnectAddr = new TextBox
            {
                Location = new Point(16, 31),
                Size = new Size(418, 28),
                Font = Theme.FontRegular(10f),
                BackColor = Theme.BgInput,
                ForeColor = Theme.TextPrimary,
                BorderStyle = BorderStyle.FixedSingle,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            SetupPlaceholder(_txtConnectAddr, "VD: 192.168.1.15 hoặc https://xxx.trycloudflare.com");

            _txtConnectPin = new TextBox
            {
                Location = new Point(444, 31),
                Size = new Size(140, 28),
                Font = Theme.FontMono(10.5f),
                BackColor = Theme.BgInput,
                ForeColor = Theme.TextPrimary,
                BorderStyle = BorderStyle.FixedSingle,
                TextAlign = HorizontalAlignment.Center,
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            SetupPlaceholder(_txtConnectPin, "Mã PIN");

            var btnConnRemote = new RoundButton
            {
                Text = "Điều khiển",
                Font = Theme.FontBold(9f),
                NormalColor = Theme.Accent,
                HoverColor = Theme.AccentHover,
                Location = new Point(594, 28),
                Size = new Size(124, 32),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            btnConnRemote.Click += (s, e) => ConnectManual(true);

            var btnConnChat = new RoundButton
            {
                Text = "Nhắn tin",
                Font = Theme.FontBold(9f),
                NormalColor = Theme.Indigo,
                HoverColor = Theme.IndigoHover,
                Location = new Point(726, 28),
                Size = new Size(124, 32),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            btnConnChat.Click += (s, e) => ConnectManual(false);

            connectCard.Controls.AddRange(new Control[]
            {
                lblConnTitle, _txtConnectAddr, _txtConnectPin, btnConnRemote, btnConnChat
            });

            // 4. DISCOVERED & SAVED PCS LIST
            var peersHeader = new Panel
            {
                Location = new Point(18, 302),
                Size = new Size(868, 30),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            var lblPeersTitle = new Label
            {
                Text = "MÁY TÍNH TRONG MẠNG LAN & ĐÃ LƯU",
                Font = Theme.FontBold(8.5f),
                ForeColor = Theme.TextSecondary,
                Location = new Point(2, 7),
                AutoSize = true
            };
            var btnScanLan = new RoundButton
            {
                Text = "Quét lại LAN",
                Font = Theme.FontSemiBold(8.2f),
                NormalColor = Theme.BgElevated,
                HoverColor = Theme.Border,
                BorderColor = Theme.Border,
                Location = new Point(766, 2),
                Size = new Size(102, 26),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            btnScanLan.Click += (s, e) =>
            {
                _hostServer.SendDiscoveryProbe();
                RebuildPeersList();
                UpdateFooterLog("Đang quét các máy chạy PassionRemote trong mạng LAN...", Theme.AccentHover);
            };
            peersHeader.Controls.AddRange(new Control[] { lblPeersTitle, btnScanLan });

            _peersFlow = new FlowLayoutPanel
            {
                Location = new Point(18, 334),
                Size = new Size(868, 174),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                BackColor = Theme.BgRoot
            };

            // 5. QUICK MESSAGE BAR (Sends toast directly to another PC!)
            var quickMsgCard = new CardPanel
            {
                Location = new Point(18, 518),
                Size = new Size(868, 76),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };

            var lblQuickCap = new Label
            {
                Text = "GỬI LỜI NHẮN NHANH (HIỆN THÔNG BÁO NỔI NGAY GÓC MÀN HÌNH MÁY NHẬN)",
                Font = Theme.FontBold(8f),
                ForeColor = Theme.AccentHover,
                Location = new Point(16, 8),
                AutoSize = true,
                BackColor = Color.Transparent
            };

            _ddQuickTarget = new PillDropdown
            {
                Location = new Point(16, 32),
                Size = new Size(210, 32)
            };

            _txtQuickMsg = new TextBox
            {
                Location = new Point(236, 34),
                Size = new Size(500, 28),
                Font = Theme.FontRegular(10f),
                BackColor = Theme.BgInput,
                ForeColor = Theme.TextPrimary,
                BorderStyle = BorderStyle.FixedSingle,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            SetupPlaceholder(_txtQuickMsg, "Nhập lời nhắn nhỏ rồi nhấn Enter...");
            _txtQuickMsg.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    SendQuickBarMessage();
                }
            };

            var btnSendQuick = new RoundButton
            {
                Text = "Gửi ngay",
                Font = Theme.FontBold(9f),
                NormalColor = Theme.Success,
                HoverColor = Color.FromArgb(52, 211, 153),
                Location = new Point(746, 32),
                Size = new Size(104, 32),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            btnSendQuick.Click += (s, e) => SendQuickBarMessage();

            quickMsgCard.Controls.AddRange(new Control[] { lblQuickCap, _ddQuickTarget, _txtQuickMsg, btnSendQuick });

            // 6. SETTINGS & FOOTER STRIP
            var settingsPanel = new Panel
            {
                Location = new Point(18, 602),
                Size = new Size(868, 64),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };

            int sx = 0;
            sx = AddSettingToggle(settingsPanel, sx, "Nhắn tin LAN không cần PIN", _config.AllowLanMessagesWithoutPin, v =>
            {
                _config.AllowLanMessagesWithoutPin = v;
                _config.Save();
            });
            sx = AddSettingToggle(settingsPanel, sx + 14, "Âm báo", _config.PlayNotificationSound, v =>
            {
                _config.PlayNotificationSound = v;
                _config.Save();
            });
            sx = AddSettingToggle(settingsPanel, sx + 14, "Ghim tin mới", _config.StickyToastByDefault, v =>
            {
                _config.StickyToastByDefault = v;
                _config.Save();
            });
            sx = AddSettingToggle(settingsPanel, sx + 14, "Cùng Windows", _config.AutoStartWithWindows, v =>
            {
                _config.AutoStartWithWindows = v;
                _config.Save();
                AppConfig.SetAutoStart(v, Application.ExecutablePath);
            });
            AddSettingToggle(settingsPanel, sx + 14, "Chạy ngầm khay", _config.MinimizeToTrayOnClose, v =>
            {
                _config.MinimizeToTrayOnClose = v;
                _config.Save();
            });

            _lblFooterLog = new Label
            {
                Text = "Mẹo: Chép file PassionRemote.exe sang máy tính thứ 2 và mở lên — 2 máy sẽ tự thấy nhau trong cùng mạng Wi-Fi/LAN!",
                Font = Theme.FontRegular(8.4f),
                ForeColor = Theme.TextMuted,
                Location = new Point(2, 36),
                Size = new Size(864, 22),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            settingsPanel.Controls.Add(_lblFooterLog);

            root.Controls.AddRange(new Control[]
            {
                headerPanel, myPcCard, connectCard, peersHeader, _peersFlow, quickMsgCard, settingsPanel
            });
        }

        private int AddSettingToggle(Panel parent, int x, string label, bool initial, Action<bool> onChange)
        {
            var sw = new ToggleSwitch { Location = new Point(x, 4), Checked = initial };
            sw.CheckedChanged += (s, e) => onChange(sw.Checked);
            var lbl = new Label
            {
                Text = label,
                Font = Theme.FontRegular(8.5f),
                ForeColor = Theme.TextSecondary,
                Location = new Point(x + 48, 7),
                AutoSize = true,
                Cursor = Cursors.Hand
            };
            lbl.Click += (s, e) => sw.Checked = !sw.Checked;
            parent.Controls.Add(sw);
            parent.Controls.Add(lbl);
            return x + 52 + TextRenderer.MeasureText(label, lbl.Font).Width;
        }

        private void SetupPlaceholder(TextBox tb, string placeholder)
        {
            tb.Tag = placeholder;
            tb.Text = placeholder;
            tb.ForeColor = Theme.TextMuted;
            tb.GotFocus += (s, e) =>
            {
                if (tb.Text == placeholder)
                {
                    tb.Text = "";
                    tb.ForeColor = Theme.TextPrimary;
                }
            };
            tb.LostFocus += (s, e) =>
            {
                if (string.IsNullOrWhiteSpace(tb.Text))
                {
                    tb.Text = placeholder;
                    tb.ForeColor = Theme.TextMuted;
                }
            };
        }

        private static string GetRealText(TextBox tb)
        {
            string ph = tb.Tag as string;
            string t = tb.Text.Trim();
            return (t == ph) ? "" : t;
        }

        private static string FormatPin(string pin)
        {
            if (string.IsNullOrEmpty(pin) || pin.Length != 6) return pin ?? "";
            return pin.Substring(0, 3) + " " + pin.Substring(3, 3);
        }

        private void ToggleInternetTunnel()
        {
            if (_tunnelManager.IsRunning)
            {
                _tunnelManager.StopTunnel();
            }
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

        private void ConnectManual(bool openRemote)
        {
            string addr = GetRealText(_txtConnectAddr);
            string pin = GetRealText(_txtConnectPin);
            if (string.IsNullOrWhiteSpace(addr))
            {
                UpdateFooterLog("Vui lòng nhập địa chỉ IP LAN hoặc link Internet của máy đích.", Theme.Warning);
                _txtConnectAddr.Focus();
                return;
            }

            if (openRemote)
            {
                OpenRemoteToPeer(addr, addr, _config.Port, pin);
            }
            else
            {
                if (!string.IsNullOrEmpty(pin))
                    _config.UpsertSavedPeer("", addr, addr, _config.Port, pin);
                OpenChatWithPeer(addr, addr, _config.Port);
            }
        }

        private void RebuildPeersList()
        {
            if (IsDisposed) return;

            var entries = new List<PeerEntry>();
            var seenAddresses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. Online LAN discovered peers first
            foreach (var p in _lanPeers.Values.OrderBy(x => x.MachineName))
            {
                if (!p.IsOnline) continue;
                var saved = _config.FindSavedPeer(p.MachineId) ?? _config.FindSavedPeer(p.IpAddress);
                entries.Add(new PeerEntry
                {
                    Id = p.MachineId,
                    Name = p.MachineName,
                    Address = p.IpAddress,
                    Port = p.Port,
                    IsOnlineLan = true,
                    HasSavedPin = saved != null && !string.IsNullOrEmpty(saved.SavedPin),
                    SavedPin = saved != null ? saved.SavedPin : "",
                    Pinned = saved != null && saved.Pinned
                });
                seenAddresses.Add(p.IpAddress);
            }

            // 2. Saved peers not currently in LAN discovery
            foreach (var sp in _config.SavedPeers.OrderByDescending(x => x.Pinned).ThenByDescending(x => x.LastSeenUtc))
            {
                if (seenAddresses.Contains(sp.Address)) continue;
                entries.Add(new PeerEntry
                {
                    Id = sp.Id,
                    Name = sp.Name,
                    Address = sp.Address,
                    Port = sp.Port,
                    IsOnlineLan = false,
                    HasSavedPin = !string.IsNullOrEmpty(sp.SavedPin),
                    SavedPin = sp.SavedPin,
                    Pinned = sp.Pinned
                });
                seenAddresses.Add(sp.Address);
            }

            // Refresh quick message dropdown
            var ddItems = new List<PillDropdownItem>();
            if (entries.Any(x => x.IsOnlineLan))
            {
                ddItems.Add(new PillDropdownItem("__ALL_LAN__", "Tất cả máy trong LAN", Theme.Success, null));
            }
            foreach (var e in entries)
            {
                ddItems.Add(new PillDropdownItem(e.Address, e.Name + " (" + e.Address + ")", e.IsOnlineLan ? Theme.Success : Theme.TextMuted, e));
            }
            if (ddItems.Count == 0)
            {
                ddItems.Add(new PillDropdownItem("__NONE__", "Chưa có máy nào...", Theme.TextMuted, null));
            }
            string prevKey = _ddQuickTarget.SelectedItem != null ? _ddQuickTarget.SelectedItem.Key : "";
            int selIdx = 0;
            for (int i = 0; i < ddItems.Count; i++)
            {
                if (ddItems[i].Key == prevKey) { selIdx = i; break; }
            }
            _ddQuickTarget.SetItems(ddItems, selIdx);

            // Rebuild visual cards
            _peersFlow.SuspendLayout();
            _peersFlow.Controls.Clear();

            int cardW = Math.Max(780, _peersFlow.ClientSize.Width - 22);

            if (entries.Count == 0)
            {
                var emptyCard = new CardPanel
                {
                    Size = new Size(cardW, 86),
                    FillColor = Theme.BgSurface,
                    BorderColor = Theme.Border,
                    Margin = new Padding(0, 4, 0, 4)
                };
                var lblEmpty = new Label
                {
                    Text = "Chưa tìm thấy máy tính nào khác đang mở PassionRemote trong cùng Wi-Fi/LAN.\n" +
                           "👉 Hãy mở file PassionRemote.exe trên máy kia (sẽ tự xuất hiện tại đây sau 1-3 giây), hoặc nhập IP / Link Internet ở ô phía trên.",
                    Font = Theme.FontRegular(9.3f),
                    ForeColor = Theme.TextSecondary,
                    Location = new Point(18, 18),
                    Size = new Size(cardW - 36, 52),
                    BackColor = Color.Transparent
                };
                emptyCard.Controls.Add(lblEmpty);
                _peersFlow.Controls.Add(emptyCard);
            }
            else
            {
                foreach (var entry in entries)
                {
                    _peersFlow.Controls.Add(CreatePeerRowCard(entry, cardW));
                }
            }

            _peersFlow.ResumeLayout();
        }

        private Control CreatePeerRowCard(PeerEntry entry, int width)
        {
            var card = new CardPanel
            {
                Size = new Size(width, 58),
                FillColor = Theme.BgSurface,
                BorderColor = entry.IsOnlineLan ? Color.FromArgb(40, 88, 120) : Theme.Border,
                Margin = new Padding(0, 0, 0, 8)
            };

            var dot = new Panel
            {
                Size = new Size(10, 10),
                Location = new Point(16, 24),
                BackColor = entry.IsOnlineLan ? Theme.Success : Theme.TextMuted
            };
            dot.Paint += (s, pe) =>
            {
                pe.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                pe.Graphics.Clear(card.FillColor);
                using (var br = new SolidBrush(entry.IsOnlineLan ? Theme.Success : Theme.TextMuted))
                    pe.Graphics.FillEllipse(br, 0, 0, 9, 9);
            };

            var lblName = new Label
            {
                Text = entry.Name + (entry.Pinned ? "  ★" : ""),
                Font = Theme.FontBold(10f),
                ForeColor = Theme.TextPrimary,
                Location = new Point(36, 9),
                Size = new Size(340, 20),
                BackColor = Color.Transparent
            };

            string sub = entry.Address + (entry.IsOnlineLan ? "  •  Trực tuyến LAN" : "  •  Đã lưu") +
                         (entry.HasSavedPin ? "  •  Đã nhớ PIN ✓" : "");
            var lblSub = new Label
            {
                Text = sub,
                Font = Theme.FontRegular(8.4f),
                ForeColor = Theme.TextSecondary,
                Location = new Point(36, 30),
                Size = new Size(440, 18),
                BackColor = Color.Transparent
            };

            var btnRemote = new RoundButton
            {
                Text = "Điều khiển",
                Font = Theme.FontSemiBold(8.8f),
                NormalColor = Theme.Accent,
                HoverColor = Theme.AccentHover,
                Location = new Point(width - 278, 13),
                Size = new Size(94, 32)
            };
            btnRemote.Click += (s, e) => OpenRemoteToPeer(entry.Name, entry.Address, entry.Port, entry.SavedPin);

            var btnChat = new RoundButton
            {
                Text = "Nhắn tin",
                Font = Theme.FontSemiBold(8.8f),
                NormalColor = Theme.Indigo,
                HoverColor = Theme.IndigoHover,
                Location = new Point(width - 176, 13),
                Size = new Size(84, 32)
            };
            btnChat.Click += (s, e) => OpenChatWithPeer(entry.Name, entry.Address, entry.Port);

            var btnPinOrDel = new RoundButton
            {
                Text = entry.IsOnlineLan ? (entry.Pinned ? "Bỏ ghim" : "Ghim") : "Xóa",
                Font = Theme.FontSemiBold(8.2f),
                NormalColor = Theme.BgElevated,
                HoverColor = entry.IsOnlineLan ? Theme.Border : Theme.Danger,
                BorderColor = Theme.Border,
                Location = new Point(width - 84, 13),
                Size = new Size(68, 32)
            };
            btnPinOrDel.Click += (s, e) =>
            {
                if (entry.IsOnlineLan)
                {
                    _config.UpsertSavedPeer(entry.Id, entry.Name, entry.Address, entry.Port, entry.SavedPin, !entry.Pinned);
                }
                else
                {
                    _config.SavedPeers.RemoveAll(x => string.Equals(x.Address, entry.Address, StringComparison.OrdinalIgnoreCase));
                    _config.Save();
                }
                RebuildPeersList();
            };

            card.Controls.AddRange(new Control[] { dot, lblName, lblSub, btnRemote, btnChat, btnPinOrDel });
            return card;
        }

        private void OpenRemoteToPeer(string name, string address, int port, string pin)
        {
            if (string.IsNullOrEmpty(pin))
            {
                var saved = _config.FindSavedPeer(address);
                if (saved != null && !string.IsNullOrEmpty(saved.SavedPin))
                    pin = saved.SavedPin;
            }
            if (string.IsNullOrEmpty(pin))
            {
                pin = PinPromptDialog.Show(this, name, address, "Nhập mã PIN 6 số đang hiện trên máy muốn điều khiển:");
                if (string.IsNullOrEmpty(pin)) return;
            }

            var viewer = new RemoteViewerForm(_config, name, address, port, pin, OpenChatWithPeer);
            viewer.Show();
        }

        private void OpenChatWithPeer(string name, string address, int port)
        {
            if (string.IsNullOrWhiteSpace(address)) return;
            string key = address.Trim().ToLowerInvariant();
            if (_openChats.ContainsKey(key) && !_openChats[key].IsDisposed)
            {
                var existing = _openChats[key];
                existing.Show();
                existing.BringToFront();
                existing.Activate();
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
                (pName, pAddr, pPort) => OpenRemoteToPeer(pName, pAddr, pPort, ""),
                sentRec => RecordChatHistory(key, sentRec));

            chatForm.FormClosed += (s, e) => _openChats.Remove(key);
            _openChats[key] = chatForm;
            chatForm.Show();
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
            if (list.Count > 200) list.RemoveAt(0);
        }

        private void SendQuickBarMessage()
        {
            string text = GetRealText(_txtQuickMsg);
            if (string.IsNullOrWhiteSpace(text)) return;

            var sel = _ddQuickTarget.SelectedItem;
            if (sel == null || sel.Key == "__NONE__")
            {
                UpdateFooterLog("Chưa có máy nhận nào. Hãy mở PassionRemote trên máy kia hoặc nhập IP ở phía trên!", Theme.Warning);
                return;
            }

            _txtQuickMsg.Text = "";
            string replyAddr = GetBestReplyAddress();

            if (sel.Key == "__ALL_LAN__")
            {
                var online = _lanPeers.Values.Where(x => x.IsOnline).ToList();
                UpdateFooterLog("Đang gửi lời nhắn tới " + online.Count + " máy trong LAN...", Theme.AccentHover);
                foreach (var p in online)
                {
                    var peerCopy = p;
                    var saved = _config.FindSavedPeer(peerCopy.IpAddress);
                    string pin = saved != null ? saved.SavedPin : "";
                    new Thread(() =>
                    {
                        var res = RemoteClientSession.SendQuickMessage(_config, peerCopy.IpAddress, peerCopy.Port, pin, text, replyAddr);
                        if (res.Success)
                        {
                            SafeUi(() =>
                            {
                                RecordChatHistory(peerCopy.IpAddress, new ChatRecord
                                {
                                    Id = AppConfig.GenerateId(10),
                                    PeerKey = peerCopy.IpAddress,
                                    SenderName = _config.MachineName,
                                    SenderAddress = peerCopy.IpAddress,
                                    SenderPort = peerCopy.Port,
                                    Text = text,
                                    IsOutgoing = true,
                                    Timestamp = DateTime.Now
                                });
                            });
                        }
                    }) { IsBackground = true }.Start();
                }
                UpdateFooterLog("Đã phát lời nhắn tới toàn bộ máy LAN ✓", Theme.Success);
                return;
            }

            var entry = sel.Tag as PeerEntry;
            if (entry == null) return;
            SendQuickReplyBackground(entry.Name, entry.Address, entry.Port, text);
        }

        private void SendQuickReplyBackground(string peerName, string address, int port, string text)
        {
            UpdateFooterLog("Đang gửi lời nhắn tới " + peerName + "...", Theme.AccentHover);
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
                        UpdateFooterLog("Đã gửi lời nhắn tới " + peerName + " ✓", Theme.Success);
                    }
                    else if (res.WrongPinOrAuthRequired)
                    {
                        string entered = PinPromptDialog.Show(this, peerName, address, "Máy đích yêu cầu PIN để nhận lời nhắn:");
                        if (!string.IsNullOrEmpty(entered))
                        {
                            _config.UpsertSavedPeer(res.RemoteHostId, peerName, address, port, entered);
                            SendQuickReplyBackground(peerName, address, port, text);
                        }
                    }
                    else
                    {
                        UpdateFooterLog("Gửi thất bại: " + res.ErrorMessage, Theme.Danger);
                    }
                });
            }) { IsBackground = true }.Start();
        }

        private void OnIncomingChat(IncomingChatEventArgs args)
        {
            SafeUi(() =>
            {
                var rec = args.Record;
                string key = (rec.SenderAddress ?? "").Trim().ToLowerInvariant();
                RecordChatHistory(key, rec);

                if (_config.PlayNotificationSound)
                {
                    NotificationSound.PlayChime();
                }

                // If MiniChat is already open and focused for this peer, just append directly
                if (_openChats.ContainsKey(key) && !_openChats[key].IsDisposed)
                {
                    _openChats[key].AppendMessageBubble(rec);
                    if (_openChats[key].ContainsFocus) return;
                }

                // Show sleek floating corner toast with inline Quick Reply!
                var toast = new ToastNotificationForm(
                    rec,
                    _config.StickyToastByDefault,
                    (sName, sAddr, sPort, replyText) => SendQuickReplyBackground(sName, sAddr, sPort, replyText),
                    (sName, sAddr, sPort) => OpenChatWithPeer(sName, sAddr, sPort));
                toast.Show();

                UpdateFooterLog("Nhận tin nhắn mới từ " + rec.SenderName + ": " + rec.Text, Theme.AccentHover);
            });
        }

        private ContextMenuStrip BuildTrayMenu()
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("Mở PassionRemote", null, (s, e) => RestoreFromTray());
            menu.Items.Add("Sao chép IP LAN & PIN", null, (s, e) =>
            {
                CopyText(NetworkHelpers.GetPrimaryLanIp() + " | PIN: " + _config.Pin, "Đã chép IP LAN & PIN");
            });
            menu.Items.Add("Bật / Tắt kết nối Internet", null, (s, e) => ToggleInternetTunnel());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Thoát hẳn PassionRemote", null, (s, e) => ExitCompletely());
            return menu;
        }

        private void RestoreFromTray()
        {
            Show();
            WindowState = FormWindowState.Normal;
            BringToFront();
            Activate();
        }

        private void ExitCompletely()
        {
            _reallyExiting = true;
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_reallyExiting && e.CloseReason == CloseReason.UserClosing && _config.MinimizeToTrayOnClose)
            {
                e.Cancel = true;
                Hide();
                _trayIcon.ShowBalloonTip(
                    2200,
                    "PassionRemote đang chạy ngầm",
                    "Vẫn sẵn sàng nhận kết nối điều khiển & lời nhắn nhỏ. Bấm đúp biểu tượng để mở lại.",
                    ToolTipIcon.Info);
                return;
            }

            if (_refreshTimer != null) _refreshTimer.Dispose();
            _tunnelManager.Dispose();
            _hostServer.Dispose();
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _appIcon.Dispose();
            base.OnFormClosing(e);
        }

        private void CopyText(string text, string logMsg)
        {
            try
            {
                Clipboard.SetText(text);
                UpdateFooterLog(logMsg, Theme.Success);
            }
            catch { }
        }

        private void UpdateFooterLog(string msg, Color color)
        {
            SafeUi(() =>
            {
                _lblFooterLog.ForeColor = color;
                _lblFooterLog.Text = "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg;
            });
        }

        private void SafeUi(Action action)
        {
            if (IsDisposed) return;
            try
            {
                if (InvokeRequired) BeginInvoke(action);
                else action();
            }
            catch { }
        }

        private class PeerEntry
        {
            public string Id { get; set; }
            public string Name { get; set; }
            public string Address { get; set; }
            public int Port { get; set; }
            public bool IsOnlineLan { get; set; }
            public bool HasSavedPin { get; set; }
            public string SavedPin { get; set; }
            public bool Pinned { get; set; }
        }
    }
}
