using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PassionRemote
{
    /// <summary>
    /// AnyViewer V6-inspired 1-way Client Agent (PassionRemote_Client.exe).
    /// Supports System / Light / Dark themes, Temporary & Fixed Security Codes,
    /// Partner Approval Requests, 100% Silent Monitoring for Trợ lí, and 1-click Auto-Update.
    /// Hidden Admin Unlock: Ctrl+Shift+Alt+A or 5-click version label + hidden code.
    /// </summary>
    internal class ClientAgentForm : Form
    {
        private readonly AppConfig _config;
        private readonly RemoteHostServer _hostServer;
        private readonly CloudflareTunnelManager _tunnelManager;
        private readonly CloudSyncManager _cloudSync;
        private readonly NotifyIcon _trayIcon;
        private Icon _appIcon;

        private readonly Dictionary<string, List<ChatRecord>> _chatHistories = new Dictionary<string, List<ChatRecord>>();
        private readonly Dictionary<string, MiniChatForm> _openChats = new Dictionary<string, MiniChatForm>();

        private SidebarNavButton _navConnect;
        private SidebarNavButton _navMessages;
        private SidebarNavButton _navSettings;

        private Panel _pageConnect;
        private SeasonalBackdropPanel _connectBackdrop;
        private Panel _pageMessages;
        private Panel _pageSettings;

        private int _activeTab = 0;
        private int _activeSettingTab = 0; // 0: Bảo mật, 1: Mạng & Cloud, 2: Cơ bản

        private Label _lblDeviceCode;
        private Label _lblTempCode;
        private Label _lblFixedCodeBadge;
        private Label _lblConnState;
        private Label _lblTunnelStatus;
        private RoundButton _btnToggleTunnel;
        private RoundButton _btnCopyTunnel;
        private Label _lblLastMsg;
        private RoundButton _btnReplyLast;
        private Label _lblSecurityHint;

        private string _lastSenderName = "";
        private string _lastSenderAddress = "";
        private int _lastSenderPort = 45900;
        private string _discoveredHostLanIp = "";
        private int _discoveredHostPort = 45900;

        private bool _reallyExiting;
        private int _secretTapCount;
        private long _lastSecretTapTicks;
        private MainDashboardForm _elevatedAdminForm;
        private bool _allowShowDisplay = true;

        public ClientAgentForm(AppConfig config, bool startMinimized)
        {
            _config = config;
            // Client luôn dùng giao diện mặc định gọn sạch (theme lễ hội chỉ áp dụng cho máy Host)
            Theme.ApplyThemeMode(_config.ThemeMode, "Default");
            _appIcon = Theme.CreateAppIcon();

            _hostServer = new RemoteHostServer(_config);
            _tunnelManager = new CloudflareTunnelManager();
            _cloudSync = new CloudSyncManager(_config, _hostServer, _tunnelManager, false);

            Text = "PassionRemote — " + _config.MachineName;
            Size = new Size(680, 560);
            MinimumSize = new Size(600, 500);
            FormBorderStyle = FormBorderStyle.Sizable;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.BgRoot;
            ForeColor = Theme.TextPrimary;
            KeyPreview = true;
            DoubleBuffered = true;
            Icon = _appIcon;
            NativeMethods.ApplyDarkTitleBar(Handle, true, Theme.IsDarkTheme);

            BuildShell();

            _trayIcon = new NotifyIcon
            {
                Icon = _appIcon,
                Text = "PassionRemote Client — " + _config.MachineName,
                Visible = true,
                ContextMenuStrip = BuildTrayMenu()
            };
            _trayIcon.DoubleClick += (s, e) => RestoreFromTray();

            SelfUpdater.BeforeExitCleanup = () =>
            {
                try { _cloudSync.Dispose(); } catch { }
                try { _tunnelManager.Dispose(); } catch { }
                try { _hostServer.Dispose(); } catch { }
                try { if (_trayIcon != null) { _trayIcon.Visible = false; _trayIcon.Dispose(); } } catch { }
            };

            _hostServer.PartnerApprovalHandler = (reqName, reqAddr) =>
            {
                bool allowed = false;
                try
                {
                    if (!IsDisposed)
                    {
                        Invoke(new Action(() =>
                        {
                            allowed = PartnerApprovalDialog.Show(this, reqName, reqAddr);
                        }));
                    }
                }
                catch { }
                return allowed;
            };

            _hostServer.ActiveRemoteCountChanged += count =>
            {
                SafeUi(() =>
                {
                    if (_lblConnState == null) return;
                    if (count > 0)
                    {
                        _lblConnState.ForeColor = Theme.Warning;
                        _lblConnState.Text = "● Đang có phiên điều khiển từ xa (" + count + ")";
                    }
                    else
                    {
                        _lblConnState.ForeColor = Theme.Success;
                        _lblConnState.Text = "● Sẵn sàng kết nối • IP LAN: " + NetworkHelpers.GetPrimaryLanIp();
                    }
                });
            };
            _hostServer.ChatMessageReceived += OnIncomingChat;
            _hostServer.PeerDiscovered += peer =>
            {
                if (peer != null && peer.IsHostApp && !string.IsNullOrEmpty(peer.IpAddress))
                {
                    _discoveredHostLanIp = peer.IpAddress;
                    _discoveredHostPort = peer.Port > 0 ? peer.Port : _config.Port;
                }
            };
            _cloudSync.CloudChatReceived += OnIncomingChat;
            _cloudSync.CloudStatusLog += msg =>
            {
                // Ignore silent monitoring logs
                if (_tunnelManager.SilentMode) return;
                SafeUi(() =>
                {
                    if (_lblTunnelStatus != null && !_tunnelManager.IsRunning)
                        _lblTunnelStatus.Text = msg;
                });
            };

            _tunnelManager.StatusChanged += status =>
            {
                if (_tunnelManager.SilentMode) return;
                SafeUi(() =>
                {
                    if (_lblTunnelStatus != null)
                    {
                        _lblTunnelStatus.Text = status;
                        _lblTunnelStatus.ForeColor = _tunnelManager.IsRunning ? Theme.Success : Theme.TextSecondary;
                    }
                });
            };
            _tunnelManager.TunnelReady += url =>
            {
                _cloudSync.TriggerImmediateHeartbeat();
                if (_tunnelManager.SilentMode) return;
                SafeUi(() =>
                {
                    if (_lblTunnelStatus != null) { _lblTunnelStatus.Text = "Đang mở: " + url; _lblTunnelStatus.ForeColor = Theme.Success; }
                    if (_btnToggleTunnel != null)
                    {
                        _btnToggleTunnel.Text = "Tắt Internet";
                        _btnToggleTunnel.NormalColor = Theme.Danger;
                        _btnToggleTunnel.HoverColor = Color.FromArgb(185, 28, 28);
                        _btnToggleTunnel.Enabled = true;
                        _btnToggleTunnel.Invalidate();
                    }
                    if (_btnCopyTunnel != null) _btnCopyTunnel.Enabled = true;
                });
            };
            _tunnelManager.TunnelStopped += reason =>
            {
                if (_tunnelManager.SilentMode) return;
                SafeUi(() =>
                {
                    if (_lblTunnelStatus != null)
                    {
                        _lblTunnelStatus.Text = _config.EnableCloudSync
                            ? "Chế độ chờ thông minh — Tự bật khi Host kết nối từ xa"
                            : "Đang tắt (chỉ dùng trong LAN)";
                        _lblTunnelStatus.ForeColor = Theme.TextSecondary;
                    }
                    if (_btnToggleTunnel != null)
                    {
                        _btnToggleTunnel.Text = "Bật Internet";
                        _btnToggleTunnel.NormalColor = Theme.Accent;
                        _btnToggleTunnel.HoverColor = Theme.AccentHover;
                        _btnToggleTunnel.Enabled = true;
                        _btnToggleTunnel.Invalidate();
                    }
                    if (_btnCopyTunnel != null) _btnCopyTunnel.Enabled = false;
                });
            };

            try { _hostServer.Start(); }
            catch (Exception ex)
            {
                SafeUi(() =>
                {
                    if (_lblConnState != null)
                    {
                        _lblConnState.ForeColor = Theme.Warning;
                        _lblConnState.Text = "Cảnh báo cổng mạng: " + ex.Message;
                    }
                });
            }

            if (_config.EnableCloudSync) _cloudSync.Start();

            VisibleChanged += (s, e) => { if (_connectBackdrop != null) _connectBackdrop.SyncTimerWithHostVisibility(Visible); };
            Resize += (s, e) =>
            {
                if (WindowState == FormWindowState.Minimized)
                {
                    Hide();
                    ShowInTaskbar = false;
                }
            };
            SystemEvents.SessionEnding += OnWindowsSessionEnding;
            SwitchTab(0);
            if (startMinimized)
            {
                _allowShowDisplay = false;
                ShowInTaskbar = false;
            }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                // Vô hiệu hóa nút X (Close) & Alt+F4 trên cửa sổ Client để máy con không thể tự tắt ứng dụng
                const int CS_NOCLOSE = 0x200;
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= CS_NOCLOSE;
                return cp;
            }
        }

        protected override void SetVisibleCore(bool value)
        {
            if (!_allowShowDisplay)
            {
                if (!IsHandleCreated) CreateHandle();
                value = false;
            }
            base.SetVisibleCore(value);
        }

        private void RebuildThemeUi()
        {
            Theme.ApplyThemeMode(_config.ThemeMode, "Default");
            BackColor = Theme.BgRoot;
            ForeColor = Theme.TextPrimary;
            NativeMethods.ApplyDarkTitleBar(Handle, true, Theme.IsDarkTheme);

            int keepTab = _activeTab;
            int keepSet = _activeSettingTab;

            SuspendLayout();
            var oldControls = new List<Control>();
            foreach (Control c in Controls) oldControls.Add(c);
            Controls.Clear();
            foreach (var oc in oldControls) { try { oc.Dispose(); } catch { } }
            _connectBackdrop = null;

            BuildShell();
            _activeSettingTab = keepSet;
            SwitchTab(keepTab);
            ResumeLayout(true);
            PerformLayout();

            if (_connectBackdrop != null)
                _connectBackdrop.SyncTimerWithHostVisibility(Visible && keepTab == 0);

            Invalidate(true);
        }

        private void BuildShell()
        {
            // Left slim AnyViewer icon rail
            var sidebar = new Panel
            {
                Dock = DockStyle.Left,
                Width = 76,
                BackColor = Theme.BgSidebar
            };
            sidebar.Paint += (s, pe) =>
            {
                using (var pen = new Pen(Theme.Border, 1f))
                    pe.Graphics.DrawLine(pen, sidebar.Width - 1, 0, sidebar.Width - 1, sidebar.Height);
            };

            var lblBrand = new Label
            {
                Text = "Passion",
                Font = Theme.FontSemiBold(9.5f),
                ForeColor = Theme.TextPrimary,
                Location = new Point(0, 14),
                Size = new Size(75, 20),
                TextAlign = ContentAlignment.MiddleCenter,
                BackColor = Color.Transparent
            };

            var lblVer = new Label
            {
                Text = "v" + AppRoleState.AppVersion,
                Font = Theme.FontRegular(7.8f),
                ForeColor = Theme.TextMuted,
                Location = new Point(0, 34),
                Size = new Size(75, 16),
                TextAlign = ContentAlignment.MiddleCenter,
                BackColor = Color.Transparent,
                Cursor = Cursors.Hand
            };
            lblVer.MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) OnSecretVersionTapped(); };

            var wifiPanel = new Panel { Location = new Point(26, 54), Size = new Size(22, 18), BackColor = Color.Transparent };
            wifiPanel.Paint += (s, pe) => VectorIconRenderer.Draw(pe.Graphics, VectorIconKind.WifiSignal, new RectangleF(1, 0, 20, 18), Theme.Accent);

            var avatar = new Panel { Location = new Point(18, 82), Size = new Size(40, 40), BackColor = Color.Transparent, Cursor = Cursors.Hand };
            avatar.Paint += (s, pe) => VectorIconRenderer.DrawPassionStarAppIcon(pe.Graphics, new RectangleF(0, 0, 40, 40), false);
            avatar.MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) OnSecretVersionTapped(); };

            _navConnect = new SidebarNavButton { Text = "Kết nối", IconKind = VectorIconKind.NavConnect, Location = new Point(2, 138), Size = new Size(72, 58) };
            _navMessages = new SidebarNavButton { Text = "Tin nhắn", IconKind = VectorIconKind.NavMessages, Location = new Point(2, 204), Size = new Size(72, 58) };
            _navSettings = new SidebarNavButton { Text = "Cài đặt", IconKind = VectorIconKind.NavSettings, Location = new Point(2, 270), Size = new Size(72, 58) };

            _navConnect.Click += (s, e) => SwitchTab(0);
            _navMessages.Click += (s, e) => SwitchTab(1);
            _navSettings.Click += (s, e) => SwitchTab(2);

            sidebar.Controls.AddRange(new Control[] { lblBrand, lblVer, wifiPanel, avatar, _navConnect, _navMessages, _navSettings });

            var content = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgRoot };
            _pageConnect = BuildConnectPage();
            _pageMessages = BuildMessagesPage();
            _pageSettings = BuildSettingsPage();
            content.Controls.AddRange(new Control[] { _pageConnect, _pageMessages, _pageSettings });

            Controls.Add(content);
            Controls.Add(sidebar);
        }

        private void SwitchTab(int idx)
        {
            _activeTab = idx;
            _navConnect.Active = (idx == 0);
            _navMessages.Active = (idx == 1);
            _navSettings.Active = (idx == 2);

            _pageConnect.Visible = (idx == 0);
            _pageMessages.Visible = (idx == 1);
            _pageSettings.Visible = (idx == 2);
            if (_connectBackdrop != null) _connectBackdrop.SyncTimerWithHostVisibility(Visible && idx == 0);
        }

        // ============================================================
        // TAB 0: ACCEPT CONTROL (CLIENT MẶC ĐỊNH — 0% CHỚP + 0% CẮT MÉP)
        // ============================================================
        private Panel BuildConnectPage()
        {
            var page = new SeasonalBackdropPanel { Dock = DockStyle.Fill, BackColor = Theme.BgRoot };
            _connectBackdrop = page;

            var infoBlock = new AntiFlickerPanel { Size = new Size(340, 286), BackColor = Theme.BgRoot };

            infoBlock.Controls.Add(new Label
            {
                Text = "Chấp nhận điều khiển",
                Font = Theme.FontSemiBold(15.5f),
                ForeColor = Theme.TextPrimary,
                Location = new Point(0, 0),
                Size = new Size(340, 32),
                TextAlign = ContentAlignment.MiddleCenter,
                BackColor = Theme.BgRoot
            });

            infoBlock.Controls.Add(new Label
            {
                Text = "ID thiết bị này:",
                Font = Theme.FontRegular(9f),
                ForeColor = Theme.TextSecondary,
                Location = new Point(0, 42),
                Size = new Size(340, 20),
                BackColor = Theme.BgRoot
            });

            _lblDeviceCode = new Label
            {
                Text = AppConfig.FormatDeviceCode(_config.DeviceCode),
                Font = new Font("Segoe UI", 22f, FontStyle.Bold),
                ForeColor = Theme.TextPrimary,
                Location = new Point(0, 64),
                Size = new Size(240, 42),
                BackColor = Theme.BgRoot
            };

            var btnCopyId = new AntiFlickerPanel { Location = new Point(246, 72), Size = new Size(28, 28), Cursor = Cursors.Hand, BackColor = Theme.BgRoot };
            btnCopyId.Paint += (s, pe) => VectorIconRenderer.Draw(pe.Graphics, VectorIconKind.CopyDoc, new RectangleF(3, 3, 22, 22), Theme.Accent);
            btnCopyId.Click += (s, e) =>
            {
                CopySafe(AppConfig.FormatDeviceCode(_config.DeviceCode) + " | PIN: " + _config.Pin + " | IP: " + NetworkHelpers.GetPrimaryLanIp());
                if (_lblConnState != null) { _lblConnState.ForeColor = Theme.Accent; _lblConnState.Text = "✓ Đã sao chép ID & mã bảo mật tạm thời"; }
            };

            infoBlock.Controls.Add(new Label
            {
                Text = "Mã bảo mật tạm thời:",
                Font = Theme.FontRegular(9f),
                ForeColor = Theme.TextSecondary,
                Location = new Point(0, 114),
                Size = new Size(340, 20),
                BackColor = Theme.BgRoot
            });

            _lblTempCode = new Label
            {
                Text = _config.Pin,
                Font = new Font("Segoe UI", 15f, FontStyle.Bold),
                ForeColor = Theme.TextPrimary,
                Location = new Point(0, 136),
                Size = new Size(160, 32),
                BackColor = Theme.BgRoot
            };

            var btnRefreshPin = RoundButton.CreateOutlineBlue("Đổi mã", 72, 26);
            btnRefreshPin.Font = Theme.FontSemiBold(8.2f);
            btnRefreshPin.Location = new Point(168, 139);
            btnRefreshPin.Click += (s, e) =>
            {
                _config.Pin = AppConfig.GenerateTempSecurityCode(6);
                _config.Save();
                _lblTempCode.Text = _config.Pin;
            };

            var btnCopyPin = RoundButton.CreateSecondary("Chép", 58, 26);
            btnCopyPin.Font = Theme.FontSemiBold(8.2f);
            btnCopyPin.Location = new Point(246, 139);
            btnCopyPin.Click += (s, e) => CopySafe(_config.Pin);

            bool hasFixed = _config.EnableFixedSecurityCode && !string.IsNullOrWhiteSpace(_config.SecurityCode);
            _lblFixedCodeBadge = new Label
            {
                Text = hasFixed
                    ? "● Mã bảo mật cố định: ĐÃ BẬT (Bấm để đổi)"
                    : "○ Mã bảo mật cố định: Chưa đặt — Bấm để cài đặt",
                Font = Theme.FontSemiBold(8.6f),
                ForeColor = hasFixed ? Theme.Accent : Theme.TextSecondary,
                Location = new Point(0, 182),
                Size = new Size(340, 24),
                Cursor = Cursors.Hand,
                BackColor = Theme.BgRoot
            };
            _lblFixedCodeBadge.Click += (s, e) => { _activeSettingTab = 0; RebuildThemeUi(); SwitchTab(2); };

            infoBlock.Controls.Add(new Label
            {
                Text = "Trạng thái chấp nhận điều khiển:",
                Font = Theme.FontRegular(8.6f),
                ForeColor = Theme.TextSecondary,
                Location = new Point(0, 218),
                Size = new Size(340, 20),
                BackColor = Theme.BgRoot
            });

            var iconStrip = new AntiFlickerPanel { Location = new Point(0, 242), Size = new Size(340, 34), BackColor = Theme.BgRoot };
            iconStrip.Paint += (s, pe) =>
            {
                var kinds = new[] { VectorIconKind.OneClickControl, VectorIconKind.ShieldCheck, VectorIconKind.WifiSignal, VectorIconKind.QuickMessage };
                bool[] states = new[] { _config.AllowPartnerApprovalRequest, hasFixed, _config.EnableCloudSync, true };
                for (int i = 0; i < kinds.Length; i++)
                {
                    int x = i * 44;
                    VectorIconRenderer.Draw(pe.Graphics, kinds[i], new RectangleF(x, 4, 20, 20), states[i] ? Theme.TextPrimary : Theme.TextMuted);
                    if (states[i])
                    {
                        using (var br = new SolidBrush(Theme.Accent))
                            pe.Graphics.FillRectangle(br, x + 5, 28, 10, 2);
                    }
                }
            };

            infoBlock.Controls.AddRange(new Control[] { _lblDeviceCode, btnCopyId, _lblTempCode, btnRefreshPin, btnCopyPin, _lblFixedCodeBadge, iconStrip });

            var footerWrap = new AntiFlickerPanel { Dock = DockStyle.Bottom, Height = 44, BackColor = Theme.BgRoot };

            _lblConnState = new Label
            {
                Text = "● Sẵn sàng kết nối • IP LAN: " + NetworkHelpers.GetPrimaryLanIp() + " • " + _config.MachineName,
                Font = Theme.FontRegular(8.5f),
                ForeColor = Theme.Success,
                Dock = DockStyle.Top,
                Height = 22,
                TextAlign = ContentAlignment.MiddleCenter,
                BackColor = Theme.BgRoot
            };

            var lblBottomVer = new Label
            {
                Text = "PassionRemote Client v" + AppRoleState.AppVersion + " • " + Screen.AllScreens.Length + " màn hình",
                Font = Theme.FontRegular(7.8f),
                ForeColor = Theme.TextMuted,
                Dock = DockStyle.Bottom,
                Height = 18,
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand,
                BackColor = Theme.BgRoot
            };
            lblBottomVer.MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) OnSecretVersionTapped(); };

            footerWrap.Controls.Add(_lblConnState);
            footerWrap.Controls.Add(lblBottomVer);

            Action layoutCenter = () =>
            {
                int w = page.ClientSize.Width;
                int cx = Math.Max(16, (w - 340) / 2);
                infoBlock.Location = new Point(cx, 168);
                float logoW = 196f, logoH = 152f;
                page.SetLogoSlots(new FloatingLogoSlot
                {
                    Bounds = new RectangleF((w - logoW) / 2f, 12f, logoW, logoH),
                    IsStartVariant = false,
                    PhaseOffset = 0.0
                });
            };
            page.Resize += (s, e) => layoutCenter();

            page.Controls.Add(infoBlock);
            page.Controls.Add(footerWrap);
            layoutCenter();
            return page;
        }

        // ============================================================
        // TAB 1: MESSAGES
        // ============================================================
        private Panel BuildMessagesPage()
        {
            var page = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgRoot, Padding = new Padding(26, 22, 26, 20), Visible = false };
            page.Controls.Add(new Label { Text = "Tin nhắn từ Máy Chủ", Font = Theme.FontBold(13.5f), ForeColor = Theme.TextPrimary, Dock = DockStyle.Top, Height = 34 });

            var card = new CardPanel { Dock = DockStyle.Top, Height = 150, Padding = new Padding(18) };
            _lblLastMsg = new Label
            {
                Text = string.IsNullOrEmpty(_lastSenderName)
                    ? "Chưa có lời nhắn nào. Tin nhắn mới từ Host sẽ hiện gọn góc màn hình và tự mờ sau 2 giây."
                    : ("Tin gần nhất từ " + _lastSenderName),
                Font = Theme.FontRegular(9.5f),
                ForeColor = Theme.TextSecondary,
                Dock = DockStyle.Top,
                Height = 72,
                BackColor = Color.Transparent
            };

            _btnReplyLast = new RoundButton
            {
                Text = "Mở cửa sổ Chat",
                NormalColor = Theme.Accent,
                HoverColor = Theme.AccentHover,
                Size = new Size(150, 34),
                Location = new Point(18, 96),
                Enabled = !string.IsNullOrEmpty(_lastSenderAddress)
            };
            _btnReplyLast.Click += (s, e) => { if (!string.IsNullOrEmpty(_lastSenderAddress)) OpenChatWithPeer(_lastSenderName, _lastSenderAddress, _lastSenderPort); };

            card.Controls.Add(_btnReplyLast);
            card.Controls.Add(_lblLastMsg);
            page.Controls.Add(card);
            card.BringToFront();
            return page;
        }

        // ============================================================
        // TAB 2: SETTINGS (AnyViewer Two-Pane Settings matching Image 6!)
        // ============================================================
        private Panel BuildSettingsPage()
        {
            var page = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgRoot, Visible = false };

            // Left Settings sub-nav
            var subNav = new Panel { Dock = DockStyle.Left, Width = 148, BackColor = Theme.BgSubNav, Padding = new Padding(0, 18, 0, 12) };
            subNav.Paint += (s, pe) =>
            {
                using (var pen = new Pen(Theme.Border, 1f))
                    pe.Graphics.DrawLine(pen, subNav.Width - 1, 0, subNav.Width - 1, subNav.Height);
            };

            var lblSetTitle = new Label
            {
                Text = "Cài đặt",
                Font = Theme.FontBold(13.5f),
                ForeColor = Theme.TextPrimary,
                Location = new Point(18, 18),
                Size = new Size(120, 30),
                BackColor = Color.Transparent
            };
            subNav.Controls.Add(lblSetTitle);

            var rightHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgRoot, Padding = new Padding(26, 22, 26, 18), AutoScroll = true };

            string[] names = new[] { "Bảo mật", "Mạng & Cloud", "Cơ bản" };
            var subBtns = new List<Label>();
            Action<int> selectSub = idx =>
            {
                _activeSettingTab = idx;
                for (int i = 0; i < subBtns.Count; i++)
                {
                    subBtns[i].BackColor = (i == idx) ? Theme.BgSelected : Color.Transparent;
                    subBtns[i].ForeColor = (i == idx) ? Theme.Accent : Theme.TextSecondary;
                }
                rightHost.Controls.Clear();
                if (idx == 0) rightHost.Controls.Add(BuildSecuritySettingsPane());
                else if (idx == 1) rightHost.Controls.Add(BuildNetworkSettingsPane());
                else rightHost.Controls.Add(BuildBasicSettingsPane());
            };

            for (int i = 0; i < names.Length; i++)
            {
                int idx = i;
                var item = new Label
                {
                    Text = names[i],
                    UseMnemonic = false,
                    Font = Theme.FontSemiBold(9.5f),
                    ForeColor = Theme.TextSecondary,
                    Location = new Point(0, 64 + i * 38),
                    Size = new Size(147, 36),
                    Padding = new Padding(18, 0, 0, 0),
                    TextAlign = ContentAlignment.MiddleLeft,
                    Cursor = Cursors.Hand
                };
                item.Click += (s, e) => selectSub(idx);
                subBtns.Add(item);
                subNav.Controls.Add(item);
            }

            page.Controls.Add(rightHost);
            page.Controls.Add(subNav);

            selectSub(_activeSettingTab);
            return page;
        }

        private Control BuildSecuritySettingsPane()
        {
            var p = new Panel { Dock = DockStyle.Top, AutoSize = true, BackColor = Color.Transparent };
            int y = 0;

            var swFixed = new ToggleSwitch { Location = new Point(0, y), Checked = _config.EnableFixedSecurityCode };
            var lblFixed = new Label
            {
                Text = "Đặt Mã bảo mật cố định (Mã đặc biệt)",
                Font = Theme.FontSemiBold(9.5f),
                ForeColor = Theme.TextPrimary,
                Location = new Point(52, y + 2),
                AutoSize = true,
                Cursor = Cursors.Hand
            };
            lblFixed.Click += (s, e) => swFixed.Checked = !swFixed.Checked;
            y += 30;

            var lblDesc = new Label
            {
                Text = "Khi đặt mã này, máy Host Admin nhập đúng mã sẽ kết nối ngay không cần hỏi.\nNếu máy Host không biết mã, Host phải gửi yêu cầu hoặc nhập mã PIN tạm thời.",
                Font = Theme.FontRegular(8.5f),
                ForeColor = Theme.TextSecondary,
                Location = new Point(0, y),
                Size = new Size(400, 38)
            };
            y += 44;

            var txtSec = new TextBox
            {
                Text = _config.SecurityCode ?? "",
                Location = new Point(0, y),
                Size = new Size(270, 30),
                Font = Theme.FontMono(10.5f),
                BackColor = Theme.BgInput,
                ForeColor = Theme.TextPrimary,
                BorderStyle = BorderStyle.FixedSingle,
                UseSystemPasswordChar = true
            };

            var btnSaveSec = RoundButton.CreateOutlineBlue("Lưu", 78, 30);
            btnSaveSec.Location = new Point(278, y - 1);

            var btnShowSec = RoundButton.CreateSecondary("Hiện", 56, 30);
            btnShowSec.Font = Theme.FontSemiBold(8.2f);
            btnShowSec.Location = new Point(362, y - 1);
            btnShowSec.Click += (s, e) =>
            {
                txtSec.UseSystemPasswordChar = !txtSec.UseSystemPasswordChar;
                btnShowSec.Text = txtSec.UseSystemPasswordChar ? "Hiện" : "Ẩn";
            };
            y += 38;

            _lblSecurityHint = new Label
            {
                Text = _config.EnableFixedSecurityCode && !string.IsNullOrWhiteSpace(_config.SecurityCode)
                    ? "● Đang bật Mã bảo mật cố định."
                    : "○ Chưa đặt Mã bảo mật cố định.",
                Font = Theme.FontRegular(8.4f),
                ForeColor = (_config.EnableFixedSecurityCode && !string.IsNullOrWhiteSpace(_config.SecurityCode)) ? Theme.Success : Theme.TextMuted,
                Location = new Point(0, y),
                Size = new Size(400, 22)
            };
            y += 36;

            swFixed.CheckedChanged += (s, e) =>
            {
                _config.EnableFixedSecurityCode = swFixed.Checked;
                _config.Save();
                UpdateFixedCodeLabels();
            };

            btnSaveSec.Click += (s, e) =>
            {
                string code = txtSec.Text.Trim();
                _config.SecurityCode = code;
                _config.EnableFixedSecurityCode = !string.IsNullOrEmpty(code);
                swFixed.Checked = _config.EnableFixedSecurityCode;
                _config.Save();
                UpdateFixedCodeLabels();
                _lblSecurityHint.ForeColor = Theme.Success;
                _lblSecurityHint.Text = _config.EnableFixedSecurityCode
                    ? "✓ Đã lưu Mã bảo mật cố định!"
                    : "✓ Đã tắt Mã bảo mật cố định.";
            };

            var swApprove = new ToggleSwitch { Location = new Point(0, y), Checked = _config.AllowPartnerApprovalRequest };
            swApprove.CheckedChanged += (s, e) => { _config.AllowPartnerApprovalRequest = swApprove.Checked; _config.Save(); };
            var lblApprove = new Label
            {
                Text = "Cho phép nhận yêu cầu kết nối (hiện nút Chấp nhận / Từ chối)",
                Font = Theme.FontRegular(9.2f),
                ForeColor = Theme.TextPrimary,
                Location = new Point(52, y + 2),
                Size = new Size(360, 24),
                Cursor = Cursors.Hand
            };
            lblApprove.Click += (s, e) => swApprove.Checked = !swApprove.Checked;

            p.Controls.AddRange(new Control[] { swFixed, lblFixed, lblDesc, txtSec, btnSaveSec, btnShowSec, _lblSecurityHint, swApprove, lblApprove });
            return p;
        }

        private void UpdateFixedCodeLabels()
        {
            bool hasFixed = _config.EnableFixedSecurityCode && !string.IsNullOrWhiteSpace(_config.SecurityCode);
            if (_lblFixedCodeBadge != null)
            {
                _lblFixedCodeBadge.Text = hasFixed
                    ? "● Mã bảo mật cố định: ĐÃ BẬT (Bấm để đổi)"
                    : "○ Mã bảo mật cố định: Chưa đặt — Bấm để cài đặt";
                _lblFixedCodeBadge.ForeColor = hasFixed ? Theme.Accent : Theme.TextSecondary;
            }
            if (_lblSecurityHint != null)
            {
                _lblSecurityHint.ForeColor = hasFixed ? Theme.Success : Theme.TextMuted;
                _lblSecurityHint.Text = hasFixed ? "● Đang bật Mã bảo mật cố định." : "○ Chưa đặt Mã bảo mật cố định.";
            }
        }

        private Control BuildNetworkSettingsPane()
        {
            var p = new Panel { Dock = DockStyle.Top, AutoSize = true, BackColor = Color.Transparent };
            int y = 0;

            var swCloud = new ToggleSwitch { Location = new Point(0, y), Checked = _config.EnableCloudSync };
            swCloud.CheckedChanged += (s, e) => { _config.EnableCloudSync = swCloud.Checked; _config.Save(); if (swCloud.Checked) _cloudSync.Start(); };
            var lblCloud = new Label { Text = "Đồng bộ Cloud tự động (kết nối khác mạng LAN)", Font = Theme.FontSemiBold(9.3f), ForeColor = Theme.TextPrimary, Location = new Point(52, y + 2), AutoSize = true, Cursor = Cursors.Hand };
            lblCloud.Click += (s, e) => swCloud.Checked = !swCloud.Checked;
            y += 38;

            p.Controls.Add(new Label { Text = "Mã nhóm Cloud (phải khớp với máy Host để nhận diện nhau):", Font = Theme.FontRegular(8.8f), ForeColor = Theme.TextSecondary, Location = new Point(0, y), Size = new Size(400, 20) });
            y += 24;

            var txtRoom = new TextBox { Text = _config.CloudRoomKey ?? "PASSIONSTAR-8386", Location = new Point(0, y), Size = new Size(290, 30), Font = Theme.FontMono(10f), BackColor = Theme.BgInput, ForeColor = Theme.TextPrimary, BorderStyle = BorderStyle.FixedSingle };
            var btnSaveRoom = RoundButton.CreateOutlineBlue("Lưu", 78, 30);
            btnSaveRoom.Location = new Point(298, y - 1);
            btnSaveRoom.Click += (s, e) =>
            {
                string rk = txtRoom.Text.Trim();
                if (string.IsNullOrEmpty(rk)) return;
                _config.CloudRoomKey = rk;
                _config.Save();
                _cloudSync.TriggerImmediateHeartbeat();
                if (_lblTunnelStatus != null) { _lblTunnelStatus.ForeColor = Theme.Success; _lblTunnelStatus.Text = "✓ Đã lưu Mã nhóm Cloud: " + rk; }
            };
            y += 46;

            p.Controls.Add(new Label { Text = "Đường hầm Internet dự phòng (Cloudflare Tunnel):", Font = Theme.FontSemiBold(9.2f), ForeColor = Theme.TextPrimary, Location = new Point(0, y), Size = new Size(400, 20) });
            y += 22;

            _lblTunnelStatus = new Label
            {
                Text = _tunnelManager.IsRunning && !_tunnelManager.SilentMode ? ("Đang mở: " + _tunnelManager.PublicUrl) : "Chế độ chờ thông minh — Tự bật khi Host kết nối từ xa",
                Font = Theme.FontRegular(8.5f),
                ForeColor = Theme.TextSecondary,
                Location = new Point(0, y),
                Size = new Size(400, 22),
                AutoEllipsis = true
            };
            y += 28;

            _btnToggleTunnel = new RoundButton
            {
                Text = (_tunnelManager.IsRunning && !_tunnelManager.SilentMode) ? "Tắt Internet" : "Bật Internet",
                NormalColor = (_tunnelManager.IsRunning && !_tunnelManager.SilentMode) ? Theme.Danger : Theme.Accent,
                HoverColor = (_tunnelManager.IsRunning && !_tunnelManager.SilentMode) ? Color.FromArgb(185, 28, 28) : Theme.AccentHover,
                Location = new Point(0, y),
                Size = new Size(116, 32)
            };
            _btnToggleTunnel.Click += (s, e) => ToggleInternetTunnel();

            _btnCopyTunnel = RoundButton.CreateSecondary("Chép Link", 98, 32);
            _btnCopyTunnel.Location = new Point(124, y);
            _btnCopyTunnel.Enabled = _tunnelManager.IsRunning && !_tunnelManager.SilentMode;
            _btnCopyTunnel.Click += (s, e) => { if (_tunnelManager.IsRunning) CopySafe(_tunnelManager.PublicUrl + " | PIN: " + _config.Pin); };

            p.Controls.AddRange(new Control[] { swCloud, lblCloud, txtRoom, btnSaveRoom, _lblTunnelStatus, _btnToggleTunnel, _btnCopyTunnel });
            return p;
        }

        private Control BuildBasicSettingsPane()
        {
            var p = new Panel { Dock = DockStyle.Top, AutoSize = true, BackColor = Color.Transparent };
            int y = 0;

            p.Controls.Add(new Label { Text = "Tên thiết bị", Font = Theme.FontRegular(9f), ForeColor = Theme.TextSecondary, Location = new Point(0, y), Size = new Size(380, 20) });
            y += 24;

            var txtName = new TextBox { Text = _config.MachineName, Location = new Point(0, y), Size = new Size(290, 30), Font = Theme.FontRegular(10f), BackColor = Theme.BgInput, ForeColor = Theme.TextPrimary, BorderStyle = BorderStyle.FixedSingle };
            var btnSaveName = RoundButton.CreateOutlineBlue("Lưu", 78, 30);
            btnSaveName.Location = new Point(298, y - 1);
            btnSaveName.Click += (s, e) =>
            {
                string nn = txtName.Text.Trim();
                if (string.IsNullOrEmpty(nn)) return;
                _config.MachineName = nn;
                _config.Save();
                Text = "PassionRemote — " + nn;
                if (_trayIcon != null) _trayIcon.Text = "PassionRemote Client — " + nn;
                _hostServer.BroadcastBeaconOnce();
                _cloudSync.TriggerImmediateHeartbeat();
                if (_lblConnState != null) _lblConnState.Text = "● Đã lưu tên thiết bị: " + nn;
            };
            y += 46;

            // Theme selector (matching Image 6!)
            p.Controls.Add(new Label { Text = "Giao diện (Theme)", Font = Theme.FontRegular(9f), ForeColor = Theme.TextSecondary, Location = new Point(0, y), Size = new Size(380, 20) });
            y += 24;

            var ddTheme = new PillDropdown { Location = new Point(0, y), Size = new Size(290, 32), ShowDot = false };
            int selIdx = string.Equals(_config.ThemeMode, "Light", StringComparison.OrdinalIgnoreCase) ? 1
                : (string.Equals(_config.ThemeMode, "Dark", StringComparison.OrdinalIgnoreCase) ? 2 : 0);
            ddTheme.SetItems(new[]
            {
                new PillDropdownItem("System", "Theo hệ thống (System default)", Theme.Accent, "System"),
                new PillDropdownItem("Light", "Chế độ sáng (Light mode)", Theme.Accent, "Light"),
                new PillDropdownItem("Dark", "Chế độ tối (Dark mode)", Theme.Accent, "Dark")
            }, selIdx);
            ddTheme.SelectionChanged += item =>
            {
                _config.ThemeMode = Convert.ToString(item.Tag);
                _config.Save();
                RebuildThemeUi();
            };
            y += 48;

            y = AddSettingToggle(p, y, "Khởi động cùng Windows", _config.AutoStartWithWindows, v => { _config.AutoStartWithWindows = v; _config.Save(); AppConfig.SetAutoStart(v, Application.ExecutablePath); });
            y = AddSettingToggle(p, y, "Phát âm thanh khi có tin nhắn từ Host", _config.PlayNotificationSound, v => { _config.PlayNotificationSound = v; _config.Save(); });

            y += 12;
            var lblUpdateInfo = new Label
            {
                Text = "Phiên bản v" + AppRoleState.AppVersion + " • Cập nhật tự động ngầm từ máy Host (không hiện thông báo trên máy con).",
                Font = Theme.FontRegular(8.5f),
                ForeColor = Theme.TextMuted,
                Location = new Point(0, y),
                Size = new Size(400, 34)
            };

            p.Controls.AddRange(new Control[] { txtName, btnSaveName, ddTheme, lblUpdateInfo });
            return p;
        }

        private int AddSettingToggle(Panel parent, int y, string label, bool initial, Action<bool> onChange)
        {
            var sw = new ToggleSwitch { Location = new Point(0, y), Checked = initial };
            sw.CheckedChanged += (s, e) => onChange(sw.Checked);
            var lbl = new Label { Text = label, Font = Theme.FontRegular(9.2f), ForeColor = Theme.TextPrimary, Location = new Point(52, y + 2), Size = new Size(340, 22), Cursor = Cursors.Hand };
            lbl.Click += (s, e) => sw.Checked = !sw.Checked;
            parent.Controls.Add(sw);
            parent.Controls.Add(lbl);
            return y + 34;
        }

        private void SelfUpdateThisClient(RoundButton btn)
        {
            btn.Enabled = false;
            btn.Text = "Đang tải...";
            new Thread(() =>
            {
                try
                {
                    byte[] bytes = null;
                    string sourceUsed = "";

                    if (string.IsNullOrEmpty(_discoveredHostLanIp))
                    {
                        _hostServer.SendDiscoveryProbe();
                        Thread.Sleep(600);
                    }

                    string hostIp = !string.IsNullOrEmpty(_discoveredHostLanIp)
                        ? _discoveredHostLanIp
                        : (!string.IsNullOrEmpty(_lastSenderAddress) && !_lastSenderAddress.StartsWith("cloud://", StringComparison.OrdinalIgnoreCase) ? _lastSenderAddress : "");

                    if (!string.IsNullOrEmpty(hostIp))
                    {
                        try
                        {
                            using (var wc = new System.Net.WebClient())
                            {
                                string lanUrl = "http://" + hostIp + ":" + _discoveredHostPort + "/update/client.exe?t=" + DateTime.UtcNow.Ticks;
                                bytes = wc.DownloadData(lanUrl);
                                sourceUsed = "LAN Host (" + hostIp + ")";
                            }
                        }
                        catch { bytes = null; }
                    }

                    if (bytes == null)
                    {
                        bytes = SelfUpdater.DownloadLatestBinary(false);
                        sourceUsed = "Internet";
                    }

                    string err;
                    if (!SelfUpdater.ApplyUpdateBytesAndRestart(bytes, false, out err))
                    {
                        SafeUi(() =>
                        {
                            btn.Enabled = true;
                            btn.Text = "↻ Cập nhật bản mới nhất";
                            MessageBox.Show(this, "Không thể cập nhật từ " + sourceUsed + ": " + err, "PassionRemote Client", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        });
                    }
                }
                catch (Exception ex)
                {
                    SafeUi(() =>
                    {
                        btn.Enabled = true;
                        btn.Text = "↻ Cập nhật bản mới nhất";
                        MessageBox.Show(this, "Không tìm thấy bản cập nhật mới:\n" + ex.Message, "PassionRemote Client", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    });
                }
            }) { IsBackground = true }.Start();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.Shift | Keys.Alt | Keys.A) ||
                keyData == (Keys.Control | Keys.Shift | Keys.Alt | Keys.H))
            {
                TriggerHiddenAdminUnlock();
                return true;
            }
            if (keyData == (Keys.Control | Keys.Shift | Keys.Alt | Keys.Q) ||
                keyData == (Keys.Control | Keys.Shift | Keys.Alt | Keys.X))
            {
                TriggerHiddenAdminExit();
                return true;
            }
            if (keyData == (Keys.Alt | Keys.F4))
            {
                Hide();
                ShowInTaskbar = false;
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void TriggerHiddenAdminExit()
        {
            if (HiddenAdminUnlockDialog.ShowAndVerify(
                this,
                _config,
                "Thoát ẩn PassionRemote Client",
                "Nhập mã quản trị để tắt hẳn PassionRemote trên máy này:",
                "Thoát hẳn"))
            {
                _reallyExiting = true;
                Close();
            }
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
            if (_elevatedAdminForm != null && !_elevatedAdminForm.IsDisposed) { _elevatedAdminForm.Show(); _elevatedAdminForm.BringToFront(); return; }

            if (HiddenAdminUnlockDialog.ShowAndVerify(this, _config))
            {
                AppRoleState.IsRuntimeAdminUnlocked = true;
                Hide();
                _elevatedAdminForm = new MainDashboardForm(
                    _config, false, _hostServer, _tunnelManager, _cloudSync,
                    () =>
                    {
                        SafeUi(() =>
                        {
                            _elevatedAdminForm = null;
                            if (!IsDisposed && !_reallyExiting)
                            {
                                RebuildThemeUi();
                                Show();
                                BringToFront();
                            }
                        });
                    },
                    () =>
                    {
                        SafeUi(() =>
                        {
                            _reallyExiting = true;
                            Close();
                        });
                    });
                _elevatedAdminForm.Show();
            }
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
                if (_lblLastMsg != null)
                {
                    _lblLastMsg.ForeColor = Theme.TextPrimary;
                    _lblLastMsg.Text = rec.SenderName + " (" + rec.Timestamp.ToString("HH:mm") + "): " + rec.Text;
                }
                if (_btnReplyLast != null) _btnReplyLast.Enabled = true;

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
            if (_openChats.ContainsKey(key) && !_openChats[key].IsDisposed) { _openChats[key].Show(); _openChats[key].BringToFront(); return; }

            List<ChatRecord> history;
            if (!_chatHistories.TryGetValue(key, out history)) { history = new List<ChatRecord>(); _chatHistories[key] = history; }

            var chatForm = new MiniChatForm(
                _config, name, address, port, history, GetBestReplyAddress, null,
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
                    ok = _cloudSync.SendCloudMessage(address.Substring(8), text);
                else
                {
                    var saved = _config.FindSavedPeer(address);
                    var res = RemoteClientSession.SendQuickMessage(_config, address, port, saved != null ? saved.SavedPin : "", text, GetBestReplyAddress());
                    ok = res.Success;
                }

                if (ok)
                {
                    SafeUi(() =>
                    {
                        var rec = new ChatRecord { Id = AppConfig.GenerateId(10), PeerKey = address, SenderName = _config.MachineName, SenderAddress = address, SenderPort = port, Text = text, IsOutgoing = true, Timestamp = DateTime.Now };
                        RecordChatHistory(address, rec);
                        string key = address.Trim().ToLowerInvariant();
                        if (_openChats.ContainsKey(key) && !_openChats[key].IsDisposed) _openChats[key].AppendMessageBubble(rec);
                    });
                }
            }) { IsBackground = true }.Start();
        }

        private void RecordChatHistory(string peerAddrKey, ChatRecord rec)
        {
            string key = (peerAddrKey ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(key)) return;
            List<ChatRecord> list;
            if (!_chatHistories.TryGetValue(key, out list)) { list = new List<ChatRecord>(); _chatHistories[key] = list; }
            list.Add(rec);
        }

        private void ToggleInternetTunnel()
        {
            _tunnelManager.SilentMode = false;
            if (_tunnelManager.IsRunning) _tunnelManager.StopTunnel();
            else
            {
                _btnToggleTunnel.Enabled = false;
                _btnToggleTunnel.Text = "Đang bật...";
                int actualPort = _hostServer.ListeningPort > 0 ? _hostServer.ListeningPort : _config.Port;
                _tunnelManager.StartTunnelAsync(actualPort);
            }
        }

        private string GetBestReplyAddress()
        {
            if (_tunnelManager.IsRunning && !string.IsNullOrEmpty(_tunnelManager.PublicUrl)) return _tunnelManager.PublicUrl;
            return NetworkHelpers.GetPrimaryLanIp();
        }

        private ContextMenuStrip BuildTrayMenu()
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("Mở PassionRemote Client", null, (s, e) => RestoreFromTray());
            menu.Items.Add("Sao chép ID & mã bảo mật", null, (s, e) => CopySafe(AppConfig.FormatDeviceCode(_config.DeviceCode) + " | PIN: " + _config.Pin));

            // Ẩn hoàn toàn nút Thoát đối với người dùng thường; chỉ hiện khi chủ máy giữ Ctrl+Shift lúc bấm chuột phải vào icon khay
            var sepAdmin = new ToolStripSeparator { Visible = false };
            var itemAdminExit = new ToolStripMenuItem("Thoát hẳn (Quản trị)...", null, (s, e) =>
            {
                RestoreFromTray();
                TriggerHiddenAdminExit();
            }) { Visible = false };
            menu.Items.Add(sepAdmin);
            menu.Items.Add(itemAdminExit);

            menu.Opening += (s, e) =>
            {
                bool adminHeld = (Control.ModifierKeys & (Keys.Control | Keys.Shift)) == (Keys.Control | Keys.Shift);
                sepAdmin.Visible = adminHeld;
                itemAdminExit.Visible = adminHeld;
            };
            return menu;
        }

        private void RestoreFromTray()
        {
            if (_elevatedAdminForm != null && !_elevatedAdminForm.IsDisposed) { _elevatedAdminForm.Show(); _elevatedAdminForm.BringToFront(); return; }
            _allowShowDisplay = true;
            ShowInTaskbar = true;
            Show(); WindowState = FormWindowState.Normal; BringToFront(); Activate();
        }

        private void OnWindowsSessionEnding(object sender, SessionEndingEventArgs e)
        {
            try { _hostServer.BroadcastOfflineBye(); } catch { }
            try { _cloudSync.PublishOfflineNow(); } catch { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Khóa thoát hoàn toàn đối với người dùng máy Client: chỉ cho phép thoát khi Admin xác thực ẩn hoặc Windows tắt máy
            if (!_reallyExiting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                ShowInTaskbar = false;
                return;
            }

            try { SystemEvents.SessionEnding -= OnWindowsSessionEnding; } catch { }
            if (_elevatedAdminForm != null && !_elevatedAdminForm.IsDisposed) { try { _elevatedAdminForm.Close(); } catch { } }
            try { _hostServer.BroadcastOfflineBye(); } catch { }
            try { _cloudSync.PublishOfflineNow(); } catch { }
            _cloudSync.Dispose();
            _tunnelManager.Dispose();
            _hostServer.Dispose();
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            if (_appIcon != null) _appIcon.Dispose();
            base.OnFormClosing(e);
        }

        private static void CopySafe(string text) { try { Clipboard.SetText(text); } catch { } }
        private void SafeUi(Action action) { if (IsDisposed) return; try { if (InvokeRequired) BeginInvoke(action); else action(); } catch { } }
    }
}
