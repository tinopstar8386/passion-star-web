using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace PassionRemote
{
    /// <summary>
    /// PassionRemote Host v2.4 — AnyViewer V6-inspired UI/UX with System/Light/Dark themes,
    /// Two-Column Connect Hero, Separate MC & Trợ lí Menus (Silent Monitoring for Trợ lí),
    /// LAN-First Fast Probing, AnyViewer Security Code + Partner Approval, and 1-Click Auto-Update.
    /// </summary>
    internal class MainDashboardForm : Form
    {
        private readonly AppConfig _config;
        private readonly RemoteHostServer _hostServer;
        private readonly CloudflareTunnelManager _tunnelManager;
        private readonly CloudSyncManager _cloudSync;
        private readonly bool _ownsServices;
        private readonly Action _onRelockToClient;
        private readonly Action _onForceExitClient;

        private readonly NotifyIcon _trayIcon;
        private Icon _appIcon;

        private readonly Dictionary<string, DiscoveredPeer> _lanPeers = new Dictionary<string, DiscoveredPeer>();
        private readonly Dictionary<string, CloudDeviceRecord> _cloudPeers = new Dictionary<string, CloudDeviceRecord>();
        private readonly Dictionary<string, SnapshotCacheEntry> _snapshots = new Dictionary<string, SnapshotCacheEntry>();
        private readonly Dictionary<string, List<ChatRecord>> _chatHistories = new Dictionary<string, List<ChatRecord>>();
        private readonly Dictionary<string, MiniChatForm> _openChats = new Dictionary<string, MiniChatForm>();

        private SidebarNavButton _navConnect;
        private SidebarNavButton _navMc;
        private SidebarNavButton _navAssistant;
        private SidebarNavButton _navMonitor;
        private SidebarNavButton _navMessages;
        private SidebarNavButton _navSettings;

        private Panel _pageConnect;
        private SeasonalBackdropPanel _connectBackdrop;
        private Panel _pageDevices;
        private Panel _pageMonitor;
        private Panel _pageMessages;
        private Panel _pageSettings;

        private int _activeTab = 1; // Default to Máy MC (tab 1) or Kết nối (tab 0)
        private int _activeSettingSubTab = 3; // 0: Bảo mật, 1: Mạng & Cloud, 2: Cập nhật, 3: Cơ bản
        private string _activeDeviceMenuGroup = "MC";
        private string _monitorGroupFilter = "ALL";

        // Connect Hero Page (AnyViewer Image 5 & 7)
        private Label _lblHeroMyId;
        private Label _lblHeroTempPin;
        private TextBox _txtPartnerId;
        private ModernRadioButton _rbStartRemote;
        private ModernRadioButton _rbStartView;
        private ModernRadioButton _rbStartFile;

        // Devices Page
        private Label _lblMenuGroupHeader;
        private TextBox _txtSearchDevices;
        private FlowLayoutPanel _deviceListFlow;
        private bool _myDevicesExpanded = true;
        private bool _recentExpanded = true;
        private string _selectedDeviceKey = "__SELF__";
        private List<DeviceRowModel> _currentDeviceModels = new List<DeviceRowModel>();

        private Label _lblDetailName;
        private RoundButton _btnDetailRename;
        private RoundButton _btnSecurityBadge;
        private Label _lblDetailSub;
        private Label _lblDetailActiveWin;
        private RoundButton _btnTagMc;
        private RoundButton _btnTagTl;
        private Label _lblSilentBadge;
        private TableLayoutPanel _remoteActionsTable;
        private Panel _selfInfoContainer;
        private DashedDropZonePanel _dropZone;
        private Label _lblDetailFeedback;

        // Monitor Wall Page (Live Stream on demand, manual Connect/Reconnect, auto-disconnect on leave)
        private FlowLayoutPanel _monitorGridFlow;
        private Label _lblMonitorSummary;
        private RoundButton _btnMonConnectAll;
        private RoundButton _btnMonDisconnectAll;
        private RoundButton _btnMonFilterAll;
        private RoundButton _btnMonFilterMc;
        private RoundButton _btnMonFilterTl;
        private RoundButton _btnMonLayoutSize;
        private bool _monitorLargeCards = false;
        private string _lastMonitorWallStructureSig = "";
        private readonly Dictionary<string, MonitorLiveTileState> _monitorTiles = new Dictionary<string, MonitorLiveTileState>(StringComparer.OrdinalIgnoreCase);

        // Messages Page
        private PillDropdown _ddMsgTarget;
        private TextBox _txtQuickBroadcast;
        private FlowLayoutPanel _inboxFlow;

        // Settings Page refs
        private Label _lblConnectTunnel;
        private RoundButton _btnToggleTunnel;
        private RoundButton _btnCopyTunnel;
        private Label _lblUpdateStatus;
        private Label _lblFooterStatus;

        // Host-only auto-update banner (Client never shows update notifications)
        private Panel _updateBanner;
        private Label _lblUpdateBannerText;
        private RoundButton _btnBannerUpdateNow;
        private RemoteVersionInfo _pendingRemoteUpdate;
        private bool _updateBannerDismissed;
        private volatile bool _isHostUpdating;
        private string _lastDevicesUiSignature = "";

        private bool _reallyExiting;
        private System.Windows.Forms.Timer _refreshTimer;

        public MainDashboardForm(
            AppConfig config,
            bool startMinimized,
            RemoteHostServer sharedServer = null,
            CloudflareTunnelManager sharedTunnel = null,
            CloudSyncManager sharedCloud = null,
            Action onRelockToClient = null,
            Action onForceExitClient = null)
        {
            _config = config;
            Theme.ApplyThemeMode(_config.ThemeMode, _config.SeasonalTheme);

            _onRelockToClient = onRelockToClient;
            _onForceExitClient = onForceExitClient;
            _ownsServices = (sharedServer == null);
            _hostServer = sharedServer ?? new RemoteHostServer(_config);
            _tunnelManager = sharedTunnel ?? new CloudflareTunnelManager();
            _cloudSync = sharedCloud ?? new CloudSyncManager(_config, _hostServer, _tunnelManager, true);
            _appIcon = Theme.CreateAppIcon();

            Text = AppRoleState.IsCompiledAsHost
                ? "PassionRemote Host v" + AppRoleState.AppVersion + " — Quản lý Máy MC & Trợ lí"
                : "PassionRemote [Chế độ Quản trị]";
            Size = new Size(1060, 690);
            MinimumSize = new Size(860, 580);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.BgRoot;
            ForeColor = Theme.TextPrimary;
            Icon = _appIcon;
            DoubleBuffered = true;
            NativeMethods.ApplyDarkTitleBar(Handle, true, Theme.IsDarkTheme);

            BuildShellLayout();

            if (_ownsServices)
            {
                _trayIcon = new NotifyIcon
                {
                    Icon = _appIcon,
                    Text = "PassionRemote Host — " + _config.MachineName,
                    Visible = true,
                    ContextMenuStrip = BuildTrayMenu()
                };
                _trayIcon.DoubleClick += (s, e) => RestoreFromTray();

                SelfUpdater.BeforeExitCleanup = () =>
                {
                    try { DisconnectAllMonitorLiveSessions("Cập nhật ứng dụng"); } catch { }
                    try { if (_refreshTimer != null) _refreshTimer.Dispose(); } catch { }
                    try { _cloudSync.Dispose(); } catch { }
                    try { _tunnelManager.Dispose(); } catch { }
                    try { _hostServer.Dispose(); } catch { }
                    try { if (_trayIcon != null) { _trayIcon.Visible = false; _trayIcon.Dispose(); } } catch { }
                };
            }

            HookServerAndCloudEvents();

            if (_ownsServices)
            {
                try { _hostServer.Start(); }
                catch (Exception ex)
                {
                    SetFooter("Cảnh báo cổng mạng: " + ex.Message, Theme.Warning);
                }
                if (_config.EnableCloudSync) _cloudSync.Start();
            }
            else
            {
                _hostServer.SendDiscoveryProbe();
                new Thread(() => _cloudSync.FetchAllDevicesNow()) { IsBackground = true }.Start();
            }

            _refreshTimer = new System.Windows.Forms.Timer { Interval = 2000 };
            _refreshTimer.Tick += (s, e) => RefreshDevicesUi(false);
            _refreshTimer.Start();

            VisibleChanged += (s, e) =>
            {
                _cloudSync.IsHostWindowVisible = Visible;
                if (_connectBackdrop != null) _connectBackdrop.SyncTimerWithHostVisibility(Visible);
                if (!Visible)
                    DisconnectAllMonitorLiveSessions("Đã ngắt kết nối khi ẩn xuống khay hệ thống");
            };
            Resize += (s, e) =>
            {
                if (WindowState == FormWindowState.Minimized)
                    DisconnectAllMonitorLiveSessions("Đã ngắt kết nối khi thu nhỏ cửa sổ");
                else if (_pageMonitor != null && _pageMonitor.Visible)
                    ResizeMonitorWallLayout();
            };

            SwitchTab(0); // Start on AnyViewer-style Connect hero (or user can switch to Máy MC / Trợ lí)
            RefreshDevicesUi(true);

            // Chỉ bản Host mới tự kiểm tra & thông báo khi có phiên bản mới (Client không bao giờ thông báo)
            if (AppRoleState.IsCompiledAsHost && _ownsServices)
            {
                Shown += (s, e) => CheckForHostUpdateBackground();
            }

            if (startMinimized && _ownsServices)
            {
                Shown += (s, e) => Hide();
            }
        }

        private void RebuildThemeUi()
        {
            DisconnectAllMonitorLiveSessions("Đổi giao diện");
            Theme.ApplyThemeMode(_config.ThemeMode, _config.SeasonalTheme);
            BackColor = Theme.BgRoot;
            ForeColor = Theme.TextPrimary;
            NativeMethods.ApplyDarkTitleBar(Handle, true, Theme.IsDarkTheme);

            int keepTab = _activeTab;
            int keepSetSub = _activeSettingSubTab;

            SuspendLayout();
            var oldControls = new List<Control>();
            foreach (Control c in Controls) oldControls.Add(c);
            Controls.Clear();
            foreach (var oc in oldControls) { try { oc.Dispose(); } catch { } }
            _connectBackdrop = null;

            BuildShellLayout();
            _activeSettingSubTab = keepSetSub;
            SwitchTab(keepTab);
            RefreshDevicesUi();
            ResumeLayout(true);
            PerformLayout();

            // Khởi động lại ngay vòng lặp bay lơ lửng & hiệu ứng lễ hội sau khi tạo lại UI!
            if (_connectBackdrop != null)
                _connectBackdrop.SyncTimerWithHostVisibility(Visible && keepTab == 0);

            Invalidate(true);
        }

        private void HookServerAndCloudEvents()
        {
            _hostServer.StatusLog += msg => SetFooter(msg, Theme.TextSecondary);
            _hostServer.PeerDiscovered += peer =>
            {
                SafeUi(() =>
                {
                    bool isNew = !_lanPeers.ContainsKey(peer.MachineId) ||
                                 _lanPeers[peer.MachineId].MachineName != peer.MachineName ||
                                 _lanPeers[peer.MachineId].IpAddress != peer.IpAddress ||
                                 _lanPeers[peer.MachineId].Port != peer.Port ||
                                 _lanPeers[peer.MachineId].AppVersion != peer.AppVersion;
                    _lanPeers[peer.MachineId] = peer;

                    var saved = _config.FindSavedPeer(peer.MachineId);
                    if (saved != null && (saved.Address != peer.IpAddress || saved.Port != peer.Port || saved.Name != peer.MachineName || saved.DeviceCode != peer.DeviceCode || (!string.IsNullOrEmpty(peer.MacAddress) && saved.MacAddress != peer.MacAddress)))
                    {
                        saved.Address = peer.IpAddress;
                        if (peer.Port > 0) saved.Port = peer.Port;
                        saved.Name = peer.MachineName;
                        if (!string.IsNullOrEmpty(peer.DeviceCode)) saved.DeviceCode = peer.DeviceCode;
                        if (!string.IsNullOrEmpty(peer.MacAddress)) saved.MacAddress = peer.MacAddress;
                        saved.LastSeenUtc = DateTime.UtcNow.Ticks;
                        _config.Save();
                    }
                    else if (saved == null && !string.IsNullOrEmpty(peer.MacAddress))
                    {
                        _config.UpsertSavedPeer(peer.MachineId, peer.MachineName, peer.IpAddress, peer.Port, null, true, null, peer.DeviceCode, false, null, peer.MacAddress);
                    }
                    if (isNew) RefreshDevicesUi(true);
                });
            };
            _hostServer.PeerDisconnected += peerId =>
            {
                if (string.IsNullOrEmpty(peerId)) return;
                SafeUi(() =>
                {
                    bool changed = _lanPeers.Remove(peerId);
                    CloudDeviceRecord cp;
                    if (_cloudPeers.TryGetValue(peerId, out cp))
                    {
                        cp.IsOfflineFlag = true;
                        cp.LastSeenUnixMs = 0;
                        changed = true;
                    }
                    if (changed)
                    {
                        RefreshDevicesUi(true);
                        if (_pageMonitor != null && _pageMonitor.Visible) RebuildMonitorWall();
                    }
                });
            };
            _hostServer.ChatMessageReceived += OnIncomingChat;

            _cloudSync.CloudDevicesUpdated += list =>
            {
                SafeUi(() =>
                {
                    foreach (var rec in list)
                    {
                        _cloudPeers[rec.MachineId] = rec;
                        if (!string.IsNullOrEmpty(rec.MacAddress))
                        {
                            var saved = _config.FindSavedPeer(rec.MachineId);
                            if (saved != null && saved.MacAddress != rec.MacAddress)
                            {
                                saved.MacAddress = rec.MacAddress;
                                _config.Save();
                            }
                            else if (saved == null)
                            {
                                _config.UpsertSavedPeer(rec.MachineId, rec.MachineName, !string.IsNullOrEmpty(rec.LanIp) ? rec.LanIp : ("cloud://" + rec.MachineId), rec.Port, null, true, null, rec.DeviceCode, false, null, rec.MacAddress);
                            }
                        }
                        if (rec.SnapshotJpeg != null && rec.SnapshotJpeg.Length > 0)
                        {
                            SnapshotCacheEntry cur;
                            if (!_snapshots.TryGetValue(rec.MachineId, out cur) || rec.SnapTimeLocal > cur.CapturedAt)
                            {
                                _snapshots[rec.MachineId] = new SnapshotCacheEntry
                                {
                                    JpegBytes = rec.SnapshotJpeg,
                                    ActiveWindow = rec.ActiveWindow,
                                    CapturedAt = rec.SnapTimeLocal,
                                    ViaCloud = true
                                };
                            }
                        }
                    }
                    RefreshDevicesUi();
                    if (_pageMonitor != null && _pageMonitor.Visible) RebuildMonitorWall();
                });
            };
            _cloudSync.CloudChatReceived += OnIncomingChat;
            _cloudSync.CloudStatusLog += msg => SetFooter(msg, Theme.TextSecondary);

            _tunnelManager.StatusChanged += status =>
            {
                SafeUi(() =>
                {
                    if (_lblConnectTunnel != null)
                    {
                        _lblConnectTunnel.Text = status;
                        _lblConnectTunnel.ForeColor = _tunnelManager.IsRunning ? Theme.Success : Theme.TextSecondary;
                    }
                });
            };
            _tunnelManager.TunnelReady += url =>
            {
                SafeUi(() =>
                {
                    if (_lblConnectTunnel != null) { _lblConnectTunnel.Text = url; _lblConnectTunnel.ForeColor = Theme.Success; }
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
                SafeUi(() =>
                {
                    if (_lblConnectTunnel != null) { _lblConnectTunnel.Text = "Đang tắt — Cloud Sync đã hoạt động tự động"; _lblConnectTunnel.ForeColor = Theme.TextSecondary; }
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
        }

        private void BuildShellLayout()
        {
            var statusBar = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 26,
                BackColor = Theme.BgSubNav,
                Padding = new Padding(14, 3, 14, 3)
            };
            statusBar.Paint += (s, pe) =>
            {
                using (var pen = new Pen(Theme.Border, 1f))
                    pe.Graphics.DrawLine(pen, 0, 0, statusBar.Width, 0);
            };
            _lblFooterStatus = new Label
            {
                Text = "PassionRemote Host v" + AppRoleState.AppVersion + " • Tự động ưu tiên LAN tốc độ cao trước khi dùng Internet.",
                Font = Theme.FontRegular(8.2f),
                ForeColor = Theme.TextSecondary,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft
            };
            statusBar.Controls.Add(_lblFooterStatus);

            // Slim AnyViewer Left Icon Rail (76px)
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
                Location = new Point(0, 12),
                Size = new Size(75, 20),
                TextAlign = ContentAlignment.MiddleCenter,
                BackColor = Color.Transparent
            };
            var lblVer = new Label
            {
                Text = AppRoleState.IsCompiledAsHost ? ("v" + AppRoleState.AppVersion) : "ADMIN*",
                Font = Theme.FontRegular(7.6f),
                ForeColor = Theme.TextMuted,
                Location = new Point(0, 32),
                Size = new Size(75, 16),
                TextAlign = ContentAlignment.MiddleCenter,
                BackColor = Color.Transparent
            };

            var wifiPanel = new Panel { Location = new Point(26, 50), Size = new Size(22, 18), BackColor = Color.Transparent };
            wifiPanel.Paint += (s, pe) => VectorIconRenderer.Draw(pe.Graphics, VectorIconKind.WifiSignal, new RectangleF(1, 0, 20, 18), Theme.Accent);

            var avatar = new Panel { Location = new Point(18, 74), Size = new Size(40, 40), BackColor = Color.Transparent };
            avatar.Paint += (s, pe) => VectorIconRenderer.DrawPassionStarAppIcon(pe.Graphics, new RectangleF(0, 0, 40, 40), true);

            _navConnect = new SidebarNavButton { Text = "Kết nối", IconKind = VectorIconKind.NavConnect, Location = new Point(2, 126), Size = new Size(72, 56) };
            _navMc = new SidebarNavButton { Text = "Máy MC", IconKind = VectorIconKind.NavMc, Location = new Point(2, 188), Size = new Size(72, 56) };
            _navAssistant = new SidebarNavButton { Text = "Trợ lí", IconKind = VectorIconKind.NavAssistant, Location = new Point(2, 250), Size = new Size(72, 56) };
            _navMonitor = new SidebarNavButton { Text = "Giám sát", IconKind = VectorIconKind.NavMonitor, Location = new Point(2, 312), Size = new Size(72, 56) };
            _navMessages = new SidebarNavButton { Text = "Tin nhắn", IconKind = VectorIconKind.NavMessages, Location = new Point(2, 374), Size = new Size(72, 56) };
            _navSettings = new SidebarNavButton { Text = "Cài đặt", IconKind = VectorIconKind.NavSettings, Location = new Point(2, 436), Size = new Size(72, 56) };

            _navConnect.Click += (s, e) => SwitchTab(0);
            _navMc.Click += (s, e) => SwitchTab(1);
            _navAssistant.Click += (s, e) => SwitchTab(2);
            _navMonitor.Click += (s, e) => SwitchTab(3);
            _navMessages.Click += (s, e) => SwitchTab(4);
            _navSettings.Click += (s, e) => SwitchTab(5);

            sidebar.Controls.AddRange(new Control[]
            {
                lblBrand, lblVer, wifiPanel, avatar,
                _navConnect, _navMc, _navAssistant, _navMonitor, _navMessages, _navSettings
            });

            if (!AppRoleState.IsCompiledAsHost && _onRelockToClient != null)
            {
                if (_onForceExitClient != null)
                {
                    var btnExitClient = new RoundButton
                    {
                        Text = "Tắt hẳn",
                        Font = Theme.FontSemiBold(7.8f),
                        NormalColor = Theme.BgElevated,
                        HoverColor = Theme.Danger,
                        ForeColor = Theme.TextSecondary,
                        BorderColor = Theme.Border,
                        Dock = DockStyle.Bottom,
                        Height = 30
                    };
                    btnExitClient.Click += (s, e) =>
                    {
                        AppRoleState.IsRuntimeAdminUnlocked = false;
                        _reallyExiting = true;
                        Close();
                        _onForceExitClient();
                    };
                    sidebar.Controls.Add(btnExitClient);
                }

                var btnLockBack = new RoundButton
                {
                    Text = "Khóa",
                    Font = Theme.FontSemiBold(8f),
                    NormalColor = Theme.Danger,
                    HoverColor = Color.FromArgb(185, 28, 28),
                    Dock = DockStyle.Bottom,
                    Height = 32
                };
                btnLockBack.Click += (s, e) => RelockBackToClient();
                sidebar.Controls.Add(btnLockBack);
            }

            var contentHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgRoot };

            _pageConnect = BuildConnectHeroPage();
            _pageDevices = BuildDevicesPage();
            _pageMonitor = BuildMonitorWallPage();
            _pageMessages = BuildMessagesPage();
            _pageSettings = BuildSettingsPage();

            contentHost.Controls.AddRange(new Control[] { _pageConnect, _pageDevices, _pageMonitor, _pageMessages, _pageSettings });

            _updateBanner = BuildHostUpdateBanner();
            contentHost.Controls.Add(_updateBanner);

            Controls.Add(contentHost);
            Controls.Add(sidebar);
            Controls.Add(statusBar);
        }

        private Panel BuildHostUpdateBanner()
        {
            var banner = new Panel
            {
                Dock = DockStyle.Top,
                Height = 42,
                BackColor = Theme.BgSelected,
                Visible = (_pendingRemoteUpdate != null && !_updateBannerDismissed),
                Padding = new Padding(16, 6, 12, 6)
            };
            banner.Paint += (s, pe) =>
            {
                using (var pen = new Pen(Theme.Accent, 1f))
                    pe.Graphics.DrawLine(pen, 0, banner.Height - 1, banner.Width, banner.Height - 1);
            };

            var btnDismiss = new Label
            {
                Text = "✕",
                Font = Theme.FontSemiBold(9.5f),
                ForeColor = Theme.TextSecondary,
                Dock = DockStyle.Right,
                Width = 30,
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand,
                BackColor = Color.Transparent
            };
            btnDismiss.Click += (s, e) =>
            {
                _updateBannerDismissed = true;
                banner.Visible = false;
            };

            _btnBannerUpdateNow = new RoundButton
            {
                Text = _isHostUpdating ? "Đang cập nhật..." : "Cập nhật ngay",
                NormalColor = Theme.Accent,
                HoverColor = Theme.AccentHover,
                Dock = DockStyle.Right,
                Width = 132,
                Enabled = !_isHostUpdating,
                Margin = new Padding(8, 0, 8, 0)
            };
            _btnBannerUpdateNow.Click += (s, e) => StartSilentHostUpdate();

            _lblUpdateBannerText = new Label
            {
                Text = FormatUpdateBannerText(_pendingRemoteUpdate),
                Font = Theme.FontSemiBold(9.2f),
                ForeColor = Theme.TextPrimary,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                BackColor = Color.Transparent
            };

            banner.Controls.Add(_lblUpdateBannerText);
            banner.Controls.Add(_btnBannerUpdateNow);
            banner.Controls.Add(btnDismiss);
            return banner;
        }

        private string FormatUpdateBannerText(RemoteVersionInfo info)
        {
            if (info == null || string.IsNullOrEmpty(info.Version))
                return "Có bản cập nhật mới cho PassionRemote Host — Bấm Cập nhật ngay để tự cập nhật ngầm.";
            string notePart = !string.IsNullOrEmpty(info.Notes) ? (" • " + info.Notes) : "";
            return "Có bản Host mới v" + info.Version + " (đang dùng v" + AppRoleState.AppVersion + ")" + notePart;
        }

        private void CheckForHostUpdateBackground()
        {
            if (!AppRoleState.IsCompiledAsHost || !_ownsServices) return;
            new Thread(() =>
            {
                try
                {
                    Thread.Sleep(1200);
                    var info = SelfUpdater.FetchLatestRemoteVersion();
                    if (info != null && SelfUpdater.IsNewerVersion(info.Version, AppRoleState.AppVersion))
                    {
                        SafeUi(() =>
                        {
                            _pendingRemoteUpdate = info;
                            if (_updateBanner != null && !_updateBanner.IsDisposed && !_updateBannerDismissed)
                            {
                                _lblUpdateBannerText.Text = FormatUpdateBannerText(info);
                                _updateBanner.Visible = true;
                            }
                            if (_lblUpdateStatus != null && !_lblUpdateStatus.IsDisposed)
                            {
                                _lblUpdateStatus.ForeColor = Theme.Accent;
                                _lblUpdateStatus.Text = "Có bản Host mới v" + info.Version + " (hiện tại v" + AppRoleState.AppVersion + ") — Bấm 'Cập nhật máy Host này' để cập nhật ngầm.";
                            }
                            SetFooter("Có bản Host mới v" + info.Version + " — Bấm 'Cập nhật ngay' trên thanh thông báo để tự cập nhật ngầm.", Theme.Accent);
                            if (!Visible && _trayIcon != null)
                            {
                                try
                                {
                                    _trayIcon.ShowBalloonTip(4500, "PassionRemote Host có bản mới v" + info.Version, "Mở Host và bấm Cập nhật ngay để tự cập nhật ngầm.", ToolTipIcon.Info);
                                }
                                catch { }
                            }
                        });
                    }
                }
                catch { }
            }) { IsBackground = true }.Start();
        }

        private void SwitchTab(int idx)
        {
            int prevTab = _activeTab;
            if (prevTab == 3 && idx != 3)
            {
                DisconnectAllMonitorLiveSessions("Đã ngắt kết nối khi thoát mục Giám sát");
            }

            _activeTab = idx;
            _navConnect.Active = (idx == 0);
            _navMc.Active = (idx == 1);
            _navAssistant.Active = (idx == 2);
            _navMonitor.Active = (idx == 3);
            _navMessages.Active = (idx == 4);
            _navSettings.Active = (idx == 5);

            _pageConnect.Visible = (idx == 0);
            _pageDevices.Visible = (idx == 1 || idx == 2);
            _pageMonitor.Visible = (idx == 3);
            _pageMessages.Visible = (idx == 4);
            _pageSettings.Visible = (idx == 5);
            if (_connectBackdrop != null) _connectBackdrop.SyncTimerWithHostVisibility(Visible && idx == 0);

            if (idx == 1)
            {
                _activeDeviceMenuGroup = "MC";
                if (_lblMenuGroupHeader != null) _lblMenuGroupHeader.Text = "Danh sách Máy MC";
                RefreshDevicesUi();
            }
            else if (idx == 2)
            {
                _activeDeviceMenuGroup = "TL";
                if (_lblMenuGroupHeader != null) _lblMenuGroupHeader.Text = "Danh sách Máy Trợ lí (Ngầm)";
                RefreshDevicesUi();
            }
            else if (idx == 3)
            {
                // Vào mục Giám sát KHÔNG bao giờ tự động kết nối — người dùng tự bấm Kết nối / Reconnect
                RebuildMonitorWall(true);
            }
            else if (idx == 4)
            {
                RefreshMessagesDropdown();
            }
        }

        // ============================================================
        // TAB 0: TRANG CHÍNH KẾT NỐI (LOGO BAY LƠ LỬNG 0% CẮT MÉP + 0% CHỚP)
        // ============================================================
        private Panel BuildConnectHeroPage()
        {
            var page = new SeasonalBackdropPanel { Dock = DockStyle.Fill, BackColor = Theme.BgRoot, DrawCenterDivider = true };
            _connectBackdrop = page;

            // Thanh chọn nhanh 4 chủ đề lễ hội ở góc trên bên phải (nền đặc chống chớp)
            var seasonBar = new AntiFlickerPanel
            {
                Size = new Size(254, 28),
                BackColor = Theme.BgRoot
            };
            var seasonOpts = new[]
            {
                new[] { "Default", "Mặc định" },
                new[] { "Christmas", "Noel" },
                new[] { "Tet", "Tết" },
                new[] { "Valentine", "14/2" }
            };
            int sx = 0;
            foreach (var opt in seasonOpts)
            {
                string key = opt[0];
                string label = opt[1];
                bool active = string.Equals(_config.SeasonalTheme, key, StringComparison.OrdinalIgnoreCase);
                int pw = (key == "Default") ? 74 : 54;
                var pill = new RoundButton
                {
                    Text = label,
                    Font = Theme.FontSemiBold(8.1f),
                    Location = new Point(sx, 2),
                    Size = new Size(pw, 24),
                    CornerRadius = 12,
                    NormalColor = active ? Theme.Accent : Theme.BgElevated,
                    HoverColor = active ? Theme.AccentHover : Theme.BgSelected,
                    ForeColor = active ? Color.White : Theme.TextSecondary,
                    BorderColor = active ? Theme.Accent : Theme.Border
                };
                pill.Click += (s, e) =>
                {
                    if (string.Equals(_config.SeasonalTheme, key, StringComparison.OrdinalIgnoreCase)) return;
                    _config.SeasonalTheme = key;
                    _config.Save();
                    RebuildThemeUi();
                };
                seasonBar.Controls.Add(pill);
                sx += pw + 5;
            }

            // ---- CỘT TRÁI: Vùng chức năng tĩnh (nền đặc + DoubleBuffered -> 0% chớp!) ----
            var leftControls = new AntiFlickerPanel { Size = new Size(330, 290), BackColor = Theme.BgRoot };

            leftControls.Controls.Add(new Label
            {
                Text = "Thiết bị này (Host)",
                Font = Theme.FontSemiBold(15f),
                ForeColor = Theme.TextPrimary,
                Location = new Point(0, 0),
                Size = new Size(330, 30),
                TextAlign = ContentAlignment.MiddleCenter,
                BackColor = Theme.BgRoot
            });

            leftControls.Controls.Add(new Label
            {
                Text = "ID thiết bị này:",
                Font = Theme.FontRegular(9f),
                ForeColor = Theme.TextSecondary,
                Location = new Point(26, 46),
                Size = new Size(280, 20),
                BackColor = Theme.BgRoot
            });

            _lblHeroMyId = new Label
            {
                Text = AppConfig.FormatDeviceCode(_config.DeviceCode),
                Font = new Font("Segoe UI", 22f, FontStyle.Bold),
                ForeColor = Theme.TextPrimary,
                Location = new Point(24, 68),
                Size = new Size(230, 42),
                BackColor = Theme.BgRoot
            };

            var btnCopyHeroId = new AntiFlickerPanel { Location = new Point(260, 77), Size = new Size(28, 28), Cursor = Cursors.Hand, BackColor = Theme.BgRoot };
            btnCopyHeroId.Paint += (s, pe) => VectorIconRenderer.Draw(pe.Graphics, VectorIconKind.CopyDoc, new RectangleF(3, 3, 22, 22), Theme.Accent);
            btnCopyHeroId.Click += (s, e) => CopyText(AppConfig.FormatDeviceCode(_config.DeviceCode) + " | IP: " + NetworkHelpers.GetPrimaryLanIp(), "Đã sao chép ID thiết bị Host ✓");

            leftControls.Controls.Add(new Label
            {
                Text = "Mã bảo mật tạm thời:",
                Font = Theme.FontRegular(9f),
                ForeColor = Theme.TextSecondary,
                Location = new Point(26, 124),
                Size = new Size(280, 20),
                BackColor = Theme.BgRoot
            });

            _lblHeroTempPin = new Label
            {
                Text = _config.Pin,
                Font = new Font("Segoe UI", 14.5f, FontStyle.Bold),
                ForeColor = Theme.TextPrimary,
                Location = new Point(26, 146),
                Size = new Size(150, 30),
                BackColor = Theme.BgRoot
            };

            var btnNewHeroPin = RoundButton.CreateOutlineBlue("Đổi mã", 72, 26);
            btnNewHeroPin.Font = Theme.FontSemiBold(8.2f);
            btnNewHeroPin.Location = new Point(184, 149);
            btnNewHeroPin.Click += (s, e) => { _config.Pin = AppConfig.GenerateTempSecurityCode(6); _config.Save(); _lblHeroTempPin.Text = _config.Pin; };

            leftControls.Controls.Add(new Label
            {
                Text = "IP LAN: " + NetworkHelpers.GetPrimaryLanIp() + "  •  Nhóm Cloud: " + _config.CloudRoomKey,
                Font = Theme.FontRegular(8.5f),
                ForeColor = Theme.TextMuted,
                Location = new Point(26, 196),
                Size = new Size(286, 22),
                AutoEllipsis = true,
                BackColor = Theme.BgRoot
            });

            var statusIcons = new AntiFlickerPanel { Location = new Point(26, 230), Size = new Size(280, 34), BackColor = Theme.BgRoot };
            statusIcons.Paint += (s, pe) =>
            {
                var kinds = new[] { VectorIconKind.OneClickControl, VectorIconKind.ShieldCheck, VectorIconKind.WifiSignal, VectorIconKind.QuickMessage };
                bool[] on = new[] { !_config.AllowIncomingRemoteOnHost, HasActiveMasterPass(), _config.EnableCloudSync, true };
                for (int i = 0; i < kinds.Length; i++)
                {
                    int x = i * 44;
                    VectorIconRenderer.Draw(pe.Graphics, kinds[i], new RectangleF(x, 4, 20, 20), on[i] ? Theme.TextPrimary : Theme.TextMuted);
                    if (on[i])
                    {
                        using (var br = new SolidBrush(Theme.Accent))
                            pe.Graphics.FillRectangle(br, x + 5, 28, 10, 2);
                    }
                }
            };

            leftControls.Controls.AddRange(new Control[] { _lblHeroMyId, btnCopyHeroId, _lblHeroTempPin, btnNewHeroPin, statusIcons });

            // ---- CỘT PHẢI: Vùng điều khiển tĩnh (nền đặc + DoubleBuffered -> 0% chớp!) ----
            var rightControls = new AntiFlickerPanel { Size = new Size(340, 290), BackColor = Theme.BgRoot };

            rightControls.Controls.Add(new Label
            {
                Text = "Bắt đầu điều khiển",
                Font = Theme.FontSemiBold(15f),
                ForeColor = Theme.TextPrimary,
                Location = new Point(0, 0),
                Size = new Size(340, 30),
                TextAlign = ContentAlignment.MiddleCenter,
                BackColor = Theme.BgRoot
            });

            rightControls.Controls.Add(new Label
            {
                Text = "ID máy đối tác / IP LAN / Link Internet:",
                Font = Theme.FontRegular(9f),
                ForeColor = Theme.TextSecondary,
                Location = new Point(14, 46),
                Size = new Size(312, 20),
                BackColor = Theme.BgRoot
            });

            _txtPartnerId = new TextBox
            {
                Location = new Point(14, 72),
                Size = new Size(312, 34),
                Font = Theme.FontRegular(10.5f),
                BackColor = Theme.BgInput,
                ForeColor = Theme.TextPrimary,
                BorderStyle = BorderStyle.FixedSingle
            };
            SetupPlaceholder(_txtPartnerId, "Nhập ID 9 số, IP LAN (192.168...) hoặc Link");
            _txtPartnerId.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ConnectFromHero(); }
            };

            _rbStartRemote = new ModernRadioButton { Text = "Điều khiển từ xa", GroupTag = "hero_mode", Location = new Point(14, 120), Size = new Size(142, 26), Checked = true };
            _rbStartView = new ModernRadioButton { Text = "Chỉ xem", GroupTag = "hero_mode", Location = new Point(160, 120), Size = new Size(88, 26) };
            _rbStartFile = new ModernRadioButton { Text = "Nhắn tin", GroupTag = "hero_mode", Location = new Point(248, 120), Size = new Size(86, 26) };

            var btnConnectNow = new RoundButton
            {
                Text = "Kết nối",
                Font = Theme.FontSemiBold(10f),
                NormalColor = Theme.Accent,
                HoverColor = Theme.AccentHover,
                CornerRadius = 6,
                Location = new Point(14, 166),
                Size = new Size(312, 40)
            };
            btnConnectNow.Click += (s, e) => ConnectFromHero();

            var btnGoDevices = RoundButton.CreateSecondary("Mở danh sách Máy MC & Trợ lí →", 312, 34);
            btnGoDevices.Location = new Point(14, 220);
            btnGoDevices.Click += (s, e) => SwitchTab(1);

            rightControls.Controls.AddRange(new Control[] { _txtPartnerId, _rbStartRemote, _rbStartView, _rbStartFile, btnConnectNow, btnGoDevices });

            Action layoutColumns = () =>
            {
                int w = page.ClientSize.Width;
                int h = page.ClientSize.Height;
                int half = w / 2;
                int totalBlockH = 156 + 286;
                int startY = Math.Max(48, (h - totalBlockH) / 2);

                int leftX = Math.Max(14, (half - leftControls.Width) / 2);
                int rightX = half + Math.Max(14, (half - rightControls.Width) / 2);

                leftControls.Location = new Point(leftX, startY + 156);
                rightControls.Location = new Point(rightX, startY + 156);
                seasonBar.Location = new Point(Math.Max(14, w - seasonBar.Width - 72), 20);

                // Vẽ trực tiếp 2 Logo bay lơ lửng ngay trên nền double-buffer phía trên 2 cột!
                float logoW = 196f, logoH = 152f;
                float lLogoX = leftX + (leftControls.Width - logoW) / 2f;
                float rLogoX = rightX + (rightControls.Width - logoW) / 2f;
                page.SetLogoSlots(
                    new FloatingLogoSlot { Bounds = new RectangleF(lLogoX, startY, logoW, logoH), IsStartVariant = false, PhaseOffset = 0.0 },
                    new FloatingLogoSlot { Bounds = new RectangleF(rLogoX, startY, logoW, logoH), IsStartVariant = true, PhaseOffset = 1.4 }
                );
            };
            page.Resize += (s, e) => layoutColumns();

            page.Controls.Add(seasonBar);
            page.Controls.Add(leftControls);
            page.Controls.Add(rightControls);
            layoutColumns();
            return page;
        }

        private void ConnectFromHero()
        {
            string raw = GetRealText(_txtPartnerId);
            if (string.IsNullOrWhiteSpace(raw))
            {
                SetFooter("Vui lòng nhập ID thiết bị 9 số hoặc địa chỉ IP LAN.", Theme.Warning);
                _txtPartnerId.Focus();
                return;
            }

            bool openChat = _rbStartFile.Checked;
            bool viewOnly = _rbStartView.Checked;

            string cleanDigits = raw.Replace(" ", "");
            var matchModel = _currentDeviceModels.FirstOrDefault(m => !m.IsSelf && ((m.DeviceCode ?? "").Replace(" ", "") == cleanDigits || string.Equals(m.Address, raw, StringComparison.OrdinalIgnoreCase)));
            if (matchModel != null)
            {
                if (openChat) OpenChatToDeviceSmart(matchModel);
                else ConnectToDeviceSmart(matchModel, viewOnly);
                return;
            }

            if (openChat)
            {
                OpenChatWithPeer(raw, raw, _config.Port, null);
                return;
            }

            string secret = HasActiveMasterPass() ? _config.HostMasterPass.Trim() : "";
            if (string.IsNullOrEmpty(secret))
            {
                var ch = ConnectionRequestDialog.Show(this, raw);
                if (!ch.Confirmed) return;
                secret = ch.RequestPartnerApproval ? RemoteClientSession.PartnerApprovalToken : ch.SecurityCode;
                OpenRemoteToPeer(raw, raw, _config.Port, secret, viewOnly, false, !ch.RequestPartnerApproval && ch.RememberCode);
            }
            else
            {
                OpenRemoteToPeer(raw, raw, _config.Port, secret, viewOnly, false, false);
            }
        }

        // ============================================================
        // TAB 1 & 2: SEPARATE DEVICE MENUS (MÁY MC / MÁY TRỢ LÍ)
        // ============================================================
        private Panel BuildDevicesPage()
        {
            var page = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgRoot, Visible = false };

            var split = new SplitContainer
            {
                Size = new Size(960, 600),
                Dock = DockStyle.Fill,
                BackColor = Theme.Border,
                SplitterWidth = 1,
                FixedPanel = FixedPanel.Panel1,
                Panel1MinSize = 250,
                Panel2MinSize = 440,
                SplitterDistance = 318
            };
            split.Panel1.BackColor = Theme.BgSubNav;
            split.Panel2.BackColor = Theme.BgRoot;
            split.Panel1.Padding = new Padding(12, 14, 10, 10);
            split.Panel2.Padding = new Padding(24, 16, 24, 14);
            Shown += (s, e) =>
            {
                try { split.SplitterDistance = Math.Max(280, Math.Min(340, (int)(ClientSize.Width * 0.32))); } catch { }
            };

            _lblMenuGroupHeader = new Label
            {
                Text = "Danh sách Máy MC",
                Font = Theme.FontBold(11.5f),
                ForeColor = Theme.TextPrimary,
                Dock = DockStyle.Top,
                Height = 26
            };

            var searchBar = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 38,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = Color.Transparent,
                Margin = new Padding(0, 4, 0, 6)
            };
            searchBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            searchBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80f));
            searchBar.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _txtSearchDevices = new TextBox
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 5, 6, 5),
                Font = Theme.FontRegular(9.3f),
                BackColor = Theme.BgInput,
                ForeColor = Theme.TextPrimary,
                BorderStyle = BorderStyle.FixedSingle
            };
            SetupPlaceholder(_txtSearchDevices, "Tìm tên máy, ID, IP...");
            _txtSearchDevices.TextChanged += (s, e) => RefreshDevicesUi();

            var btnScan = RoundButton.CreateSecondary("Làm mới", 74, 28);
            btnScan.Font = Theme.FontSemiBold(8.3f);
            btnScan.Dock = DockStyle.Fill;
            btnScan.Margin = new Padding(2, 4, 0, 4);
            btnScan.Click += (s, e) =>
            {
                _hostServer.SendDiscoveryProbe();
                new Thread(() => _cloudSync.FetchAllDevicesNow()) { IsBackground = true }.Start();
                RefreshDevicesUi();
                SetFooter("Đang đồng bộ danh sách thiết bị (LAN + Cloud)...", Theme.Accent);
            };
            searchBar.Controls.Add(_txtSearchDevices, 0, 0);
            searchBar.Controls.Add(btnScan, 1, 0);

            _deviceListFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                BackColor = Theme.BgSubNav,
                Padding = new Padding(0, 6, 4, 8)
            };
            _deviceListFlow.SizeChanged += (s, e) => ResizeDeviceListRows();

            split.Panel1.Controls.Add(_deviceListFlow);
            split.Panel1.Controls.Add(searchBar);
            split.Panel1.Controls.Add(_lblMenuGroupHeader);

            // Right Detail Panel
            var rightRoot = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 6,
                BackColor = Theme.BgRoot
            };
            rightRoot.RowStyles.Add(new RowStyle(SizeType.Absolute, 42f)); // Header
            rightRoot.RowStyles.Add(new RowStyle(SizeType.Absolute, 22f)); // Status
            rightRoot.RowStyles.Add(new RowStyle(SizeType.Absolute, 20f)); // Active Win
            rightRoot.RowStyles.Add(new RowStyle(SizeType.Absolute, 36f)); // Group Switcher
            rightRoot.RowStyles.Add(new RowStyle(SizeType.Absolute, 22f)); // Silent indicator for Trợ lí
            rightRoot.RowStyles.Add(new RowStyle(SizeType.Percent, 100f)); // Action Body

            var headerTbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, BackColor = Color.Transparent };
            headerTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 152f));
            headerTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            headerTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 86f));
            headerTbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _btnSecurityBadge = new RoundButton
            {
                Text = GetSecurityBadgeText(),
                Font = Theme.FontSemiBold(8.2f),
                NormalColor = HasActiveMasterPass() ? Theme.BgSelected : Theme.BgElevated,
                HoverColor = Theme.BgSelected,
                BorderColor = HasActiveMasterPass() ? Theme.Accent : Theme.Border,
                ForeColor = HasActiveMasterPass() ? Theme.Accent : Theme.TextSecondary,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 5, 6, 5)
            };
            _btnSecurityBadge.Click += (s, e) => PromptQuickAdminSecurityCode();

            _lblDetailName = new Label
            {
                Text = _config.MachineName,
                Font = Theme.FontBold(16.5f),
                ForeColor = Theme.TextPrimary,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                AutoEllipsis = true
            };

            _btnDetailRename = RoundButton.CreateSecondary("Đổi tên", 80, 28);
            _btnDetailRename.Font = Theme.FontSemiBold(8.4f);
            _btnDetailRename.Dock = DockStyle.Fill;
            _btnDetailRename.Margin = new Padding(6, 5, 0, 5);
            _btnDetailRename.Click += (s, e) => RenameSelectedDevice();

            headerTbl.Controls.Add(_btnSecurityBadge, 0, 0);
            headerTbl.Controls.Add(_lblDetailName, 1, 0);
            headerTbl.Controls.Add(_btnDetailRename, 2, 0);

            _lblDetailSub = new Label { Text = "", Font = Theme.FontSemiBold(8.8f), ForeColor = Theme.TextSecondary, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, AutoEllipsis = true };
            _lblDetailActiveWin = new Label { Text = "", Font = Theme.FontRegular(8.3f), ForeColor = Theme.TextMuted, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, AutoEllipsis = true };

            var groupBar = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Color.Transparent, Padding = new Padding(0, 3, 0, 0) };
            var lblGrpCap = new Label { Text = "Phân loại:", Font = Theme.FontRegular(8.6f), ForeColor = Theme.TextSecondary, AutoSize = true, Margin = new Padding(0, 6, 8, 0) };
            _btnTagMc = new RoundButton { Text = "Máy MC", Font = Theme.FontSemiBold(8.4f), Size = new Size(92, 26), CornerRadius = 6, Margin = new Padding(0, 2, 6, 0) };
            _btnTagTl = new RoundButton { Text = "Máy Trợ lí", Font = Theme.FontSemiBold(8.4f), Size = new Size(98, 26), CornerRadius = 6, Margin = new Padding(0, 2, 0, 0) };
            _btnTagMc.Click += (s, e) => SetSelectedDeviceGroup("MC");
            _btnTagTl.Click += (s, e) => SetSelectedDeviceGroup("TL");
            groupBar.Controls.AddRange(new Control[] { lblGrpCap, _btnTagMc, _btnTagTl });
            groupBar.SizeChanged += (s, e) =>
            {
                int totalW = lblGrpCap.Width + _btnTagMc.Width + _btnTagTl.Width + 24;
                int leftPad = Math.Max(0, (groupBar.ClientSize.Width - totalW) / 2);
                groupBar.Padding = new Padding(leftPad, 3, 0, 0);
            };

            _lblSilentBadge = new Label
            {
                Text = "",
                Font = Theme.FontSemiBold(8.2f),
                ForeColor = Theme.Success,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                AutoEllipsis = true
            };

            var bodyHost = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Padding = new Padding(0, 4, 0, 0) };

            _remoteActionsTable = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, BackColor = Color.Transparent };
            _remoteActionsTable.RowStyles.Add(new RowStyle(SizeType.Percent, 62f));
            _remoteActionsTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 44f));
            _remoteActionsTable.RowStyles.Add(new RowStyle(SizeType.Percent, 38f));
            _remoteActionsTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 24f));

            var gridPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 2, BackColor = Color.Transparent, Margin = new Padding(0, 0, 0, 8) };
            for (int c = 0; c < 3; c++) gridPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
            for (int r = 0; r < 2; r++) gridPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

            var tileControl = new ActionTileButton { Text = "Điều khiển", SubCaption = "Remote control", IconKind = VectorIconKind.OneClickControl, IconColor = Theme.Accent, Dock = DockStyle.Fill, Margin = new Padding(6) };
            var tileView = new ActionTileButton { Text = "Xem màn hình", SubCaption = "Chỉ quan sát (Ngầm)", IconKind = VectorIconKind.ViewScreen, IconColor = Theme.Accent, Dock = DockStyle.Fill, Margin = new Padding(6) };
            var tileSnap = new ActionTileButton { Text = "Chụp màn hình", SubCaption = "Ngầm • Đa màn hình", IconKind = VectorIconKind.SnapshotCamera, IconColor = Theme.Success, Dock = DockStyle.Fill, Margin = new Padding(6) };
            var tileFile = new ActionTileButton { Text = "Gửi tệp", SubCaption = "File transfer", IconKind = VectorIconKind.FileTransfer, IconColor = Theme.Accent, Dock = DockStyle.Fill, Margin = new Padding(6) };
            var tileMsg = new ActionTileButton { Text = "Nhắn tin", SubCaption = "LAN & Internet", IconKind = VectorIconKind.QuickMessage, IconColor = Theme.Accent, Dock = DockStyle.Fill, Margin = new Padding(6) };
            var tileProps = new ActionTileButton { Text = "Thuộc tính", SubCaption = "Tên / Mã bảo mật", IconKind = VectorIconKind.Properties, IconColor = Theme.TextSecondary, Dock = DockStyle.Fill, Margin = new Padding(6) };

            tileControl.Click += (s, e) => ActionOpenRemote(false);
            tileView.Click += (s, e) => ActionOpenRemote(true);
            tileSnap.Click += (s, e) => ActionSnapshotSelectedDevice();
            tileFile.Click += (s, e) => ActionBrowseAndSendFile();
            tileMsg.Click += (s, e) => ActionOpenChat();
            tileProps.Click += (s, e) => ActionOpenProperties();

            gridPanel.Controls.Add(tileControl, 0, 0);
            gridPanel.Controls.Add(tileView, 1, 0);
            gridPanel.Controls.Add(tileSnap, 2, 0);
            gridPanel.Controls.Add(tileFile, 0, 1);
            gridPanel.Controls.Add(tileMsg, 1, 1);
            gridPanel.Controls.Add(tileProps, 2, 1);

            var powerRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, BackColor = Color.Transparent, Margin = new Padding(4, 2, 4, 6) };
            powerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
            powerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
            powerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
            powerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
            powerRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            var btnWakeUp = new RoundButton
            {
                Text = "Bật máy (WoL)",
                Font = Theme.FontSemiBold(8.5f),
                NormalColor = Theme.Success,
                HoverColor = Color.FromArgb(52, 211, 153),
                ForeColor = Color.White,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 5, 0)
            };
            btnWakeUp.Click += (s, e) => ActionWakeUpSelectedDevice();

            var btnLock = RoundButton.CreateSecondary("Khóa màn hình");
            btnLock.Dock = DockStyle.Fill;
            btnLock.Margin = new Padding(2, 0, 5, 0);
            btnLock.Click += (s, e) => ExecuteRemotePowerAction(RemotePowerAction.Lock, "Khóa màn hình");

            var ddPower = new PillDropdown { PrefixLabel = "Nguồn (Power)", ShowSelectionInText = false, Dock = DockStyle.Fill, Margin = new Padding(2, 0, 5, 0) };
            ddPower.SetItems(new[]
            {
                new PillDropdownItem("restart", "Khởi động lại (Restart)", Theme.Warning, RemotePowerAction.Restart),
                new PillDropdownItem("shutdown", "Tắt máy (Shutdown)", Theme.Danger, RemotePowerAction.Shutdown),
                new PillDropdownItem("logoff", "Đăng xuất (Log off)", Theme.Accent, RemotePowerAction.LogOff)
            });
            ddPower.SelectionChanged += item => ExecuteRemotePowerAction((RemotePowerAction)item.Tag, item.Label);

            var btnUpdateClient = RoundButton.CreateOutlineBlue("↑ Cập nhật Client");
            btnUpdateClient.Dock = DockStyle.Fill;
            btnUpdateClient.Margin = new Padding(2, 0, 0, 0);
            btnUpdateClient.Click += (s, e) => PushUpdateToSelectedDevice();

            powerRow.Controls.Add(btnWakeUp, 0, 0);
            powerRow.Controls.Add(btnLock, 1, 0);
            powerRow.Controls.Add(ddPower, 2, 0);
            powerRow.Controls.Add(btnUpdateClient, 3, 0);

            _dropZone = new DashedDropZonePanel { Dock = DockStyle.Fill, Margin = new Padding(4, 4, 4, 4) };
            _dropZone.BrowseClicked += () => ActionBrowseAndSendFile();
            _dropZone.FilesDropped += files => { if (files != null && files.Length > 0) SendFileToSelectedDevice(files[0]); };

            _lblDetailFeedback = new Label { Text = "", Font = Theme.FontRegular(8.4f), ForeColor = Theme.Success, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter };

            _remoteActionsTable.Controls.Add(gridPanel, 0, 0);
            _remoteActionsTable.Controls.Add(powerRow, 0, 1);
            _remoteActionsTable.Controls.Add(_dropZone, 0, 2);
            _remoteActionsTable.Controls.Add(_lblDetailFeedback, 0, 3);

            // Self info card
            _selfInfoContainer = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Padding = new Padding(8, 12, 8, 10), Visible = false };
            var selfCard = new CardPanel { Dock = DockStyle.Top, Height = 250, Padding = new Padding(22) };
            var selfTbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = Color.Transparent };
            selfTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 28f));
            selfTbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            selfTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 42f));

            selfTbl.Controls.Add(new Label { Text = "Máy Host Chủ — Quản lý Máy MC & Trợ lí", Font = Theme.FontBold(11.5f), ForeColor = Theme.Accent, Dock = DockStyle.Fill, BackColor = Color.Transparent }, 0, 0);
            selfTbl.Controls.Add(new Label
            {
                Text = "• Các máy thuộc mục [Trợ lí] được chụp ảnh & xem màn hình hoàn toàn ngầm (không hiện bất kỳ thông báo hay trạng thái nào trên máy Trợ lí).\n\n" +
                       "• Tự động dò kết nối LAN dây / Wi-Fi tốc độ cao trước; chỉ dùng đường hầm Internet khi 2 máy khác mạng.\n\n" +
                       "• Mã bảo mật theo chuẩn AnyViewer: đặt Mã bảo mật cố định trên Client → Host nhập đúng mã sẽ vào thẳng không cần hỏi.",
                Font = Theme.FontRegular(9.1f),
                ForeColor = Theme.TextSecondary,
                Dock = DockStyle.Fill,
                BackColor = Color.Transparent
            }, 0, 1);

            var selfBtnBar = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, BackColor = Color.Transparent };
            var btnOpenMon = new RoundButton { Text = "Mở Giám sát →", NormalColor = Theme.Accent, HoverColor = Theme.AccentHover, Size = new Size(140, 34), Margin = new Padding(0, 2, 8, 0) };
            btnOpenMon.Click += (s, e) => SwitchTab(3);
            var btnPushAll = RoundButton.CreateOutlineBlue("↑ Cập nhật tất cả Client", 184, 34);
            btnPushAll.Margin = new Padding(0, 2, 8, 0);
            btnPushAll.Click += (s, e) => PushUpdateToAllClients();
            selfBtnBar.Controls.AddRange(new Control[] { btnOpenMon, btnPushAll });
            selfTbl.Controls.Add(selfBtnBar, 0, 2);

            selfCard.Controls.Add(selfTbl);
            _selfInfoContainer.Controls.Add(selfCard);

            bodyHost.Controls.Add(_remoteActionsTable);
            bodyHost.Controls.Add(_selfInfoContainer);

            rightRoot.Controls.Add(headerTbl, 0, 0);
            rightRoot.Controls.Add(_lblDetailSub, 0, 1);
            rightRoot.Controls.Add(_lblDetailActiveWin, 0, 2);
            rightRoot.Controls.Add(groupBar, 0, 3);
            rightRoot.Controls.Add(_lblSilentBadge, 0, 4);
            rightRoot.Controls.Add(bodyHost, 0, 5);

            split.Panel2.Controls.Add(rightRoot);
            page.Controls.Add(split);
            return page;
        }

        // ============================================================
        // TAB 3: MONITOR WALL PAGE — LIVE STREAM ON-DEMAND (NO AUTO-CONNECT)
        // ============================================================
        private Panel BuildMonitorWallPage()
        {
            var page = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgRoot, Padding = new Padding(20, 16, 20, 12), Visible = false };

            var topTbl = new TableLayoutPanel { Dock = DockStyle.Top, Height = 96, ColumnCount = 2, RowCount = 2, BackColor = Color.Transparent };
            topTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            topTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 326f));
            topTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 54f));
            topTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 38f));

            var titleStack = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
            titleStack.Controls.Add(new Label { Text = "Giám sát màn hình trực tiếp (Live)", Font = Theme.FontBold(13.5f), ForeColor = Theme.TextPrimary, Dock = DockStyle.Top, Height = 30, TextAlign = ContentAlignment.MiddleLeft });
            _lblMonitorSummary = new Label { Text = "Xem trực tiếp sắc nét (chạy ngầm) • Tự ngắt khi rời Giám sát • Không tự kết nối lại.", Font = Theme.FontRegular(8.5f), ForeColor = Theme.TextSecondary, Dock = DockStyle.Fill, AutoEllipsis = true };
            titleStack.Controls.Add(_lblMonitorSummary);
            _lblMonitorSummary.BringToFront();

            var topActions = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                BackColor = Color.Transparent,
                Padding = new Padding(0, 8, 0, 0)
            };

            _btnMonDisconnectAll = RoundButton.CreateSecondary("■ Ngắt tất cả", 122, 34);
            _btnMonDisconnectAll.Font = Theme.FontSemiBold(8.5f);
            _btnMonDisconnectAll.Margin = new Padding(8, 0, 0, 0);
            _btnMonDisconnectAll.Enabled = false;
            _btnMonDisconnectAll.Click += (s, e) => DisconnectAllMonitorLiveSessions("Đã ngắt toàn bộ phiên giám sát");

            _btnMonConnectAll = new RoundButton
            {
                Text = "▶ Kết nối tất cả",
                Font = Theme.FontSemiBold(8.7f),
                NormalColor = Theme.Accent,
                HoverColor = Theme.AccentHover,
                Size = new Size(184, 34),
                Margin = new Padding(0)
            };
            _btnMonConnectAll.Click += (s, e) => ConnectAllVisibleMonitorTiles();

            topActions.Controls.Add(_btnMonDisconnectAll);
            topActions.Controls.Add(_btnMonConnectAll);

            var filterBar = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, BackColor = Color.Transparent };
            _btnMonFilterAll = new RoundButton { Text = "Tất cả máy", Font = Theme.FontSemiBold(8.5f), Size = new Size(102, 28), CornerRadius = 6, Margin = new Padding(0, 4, 6, 0) };
            _btnMonFilterMc = new RoundButton { Text = "Chỉ Máy MC", Font = Theme.FontSemiBold(8.5f), Size = new Size(102, 28), CornerRadius = 6, Margin = new Padding(0, 4, 6, 0) };
            _btnMonFilterTl = new RoundButton { Text = "Chỉ Trợ lí", Font = Theme.FontSemiBold(8.5f), Size = new Size(98, 28), CornerRadius = 6, Margin = new Padding(0, 4, 10, 0) };

            _btnMonLayoutSize = RoundButton.CreateSecondary("Thẻ: Gọn (tổng quan)", 152, 28);
            _btnMonLayoutSize.Font = Theme.FontSemiBold(8.3f);
            _btnMonLayoutSize.CornerRadius = 6;
            _btnMonLayoutSize.Margin = new Padding(0, 4, 0, 0);
            _btnMonLayoutSize.Click += (s, e) =>
            {
                _monitorLargeCards = !_monitorLargeCards;
                _btnMonLayoutSize.Text = _monitorLargeCards ? "Thẻ: Lớn (chi tiết)" : "Thẻ: Gọn (tổng quan)";
                RebuildMonitorWall(true);
            };

            _btnMonFilterAll.Click += (s, e) => { _monitorGroupFilter = "ALL"; RebuildMonitorWall(true); };
            _btnMonFilterMc.Click += (s, e) => { _monitorGroupFilter = "MC"; RebuildMonitorWall(true); };
            _btnMonFilterTl.Click += (s, e) => { _monitorGroupFilter = "TL"; RebuildMonitorWall(true); };
            filterBar.Controls.AddRange(new Control[] { _btnMonFilterAll, _btnMonFilterMc, _btnMonFilterTl, _btnMonLayoutSize });

            topTbl.Controls.Add(titleStack, 0, 0);
            topTbl.Controls.Add(topActions, 1, 0);
            topTbl.Controls.Add(filterBar, 0, 1);
            topTbl.SetColumnSpan(filterBar, 2);

            _monitorGridFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, AutoScroll = true, BackColor = Theme.BgRoot, Padding = new Padding(0, 6, 0, 8) };

            page.Controls.Add(_monitorGridFlow);
            page.Controls.Add(topTbl);
            return page;
        }

        private void StyleFilterPill(RoundButton btn, bool active)
        {
            btn.NormalColor = active ? Theme.Accent : Theme.BgElevated;
            btn.HoverColor = active ? Theme.AccentHover : Theme.BgSelected;
            btn.ForeColor = active ? Color.White : Theme.TextSecondary;
            btn.BorderColor = active ? Theme.Accent : Theme.Border;
            btn.Invalidate();
        }

        private MonitorLiveTileState GetOrCreateMonitorTileState(DeviceRowModel dev)
        {
            MonitorLiveTileState tile;
            if (!_monitorTiles.TryGetValue(dev.Key, out tile))
            {
                tile = new MonitorLiveTileState
                {
                    DeviceKey = dev.Key,
                    Device = dev,
                    SelectedMonitorIdx = -1, // -1 = tự chọn 'Tất cả màn hình' nếu >1 màn, hoặc M1 nếu 1 màn
                    StatusText = dev.IsAnyOnline ? "Chưa kết nối — bấm Kết nối để xem trực tiếp" : "Máy đang ngoại tuyến"
                };
                _monitorTiles[dev.Key] = tile;
            }
            else
            {
                tile.Device = dev;
                if (!tile.IsLive && !tile.IsConnecting && !tile.HasEverConnected)
                {
                    tile.StatusText = dev.IsAnyOnline ? "Chưa kết nối — bấm Kết nối để xem trực tiếp" : "Máy đang ngoại tuyến";
                }
            }
            return tile;
        }

        private void GetMonitorCardDimensions(bool isDual, out int cardW, out int canvasH)
        {
            int availW = (_monitorGridFlow != null && _monitorGridFlow.ClientSize.Width > 200)
                ? (_monitorGridFlow.ClientSize.Width - 36)
                : 900;

            if (_monitorLargeCards)
            {
                // Chế độ thẻ lớn (tùy chọn): vừa đủ xem chi tiết nhưng vẫn xếp được 2 thẻ/hàng trên màn rộng
                cardW = isDual ? Math.Min(availW, 620) : Math.Min(availW, 430);
                canvasH = 205;
            }
            else
            {
                // Chế độ mặc định — Thẻ gọn giám sát tổng: xếp 2–4 thẻ/hàng, không thừa dải đen trên/dưới!
                cardW = isDual ? Math.Min(availW, 440) : Math.Min(availW, 316);
                canvasH = 152;
            }
        }

        private void ResizeMonitorWallLayout()
        {
            if (_monitorGridFlow == null || IsDisposed || !_pageMonitor.Visible) return;
            int headerW = Math.Max(520, _monitorGridFlow.ClientSize.Width - 28);
            foreach (Control c in _monitorGridFlow.Controls)
            {
                if (c.Tag as string == "__MON_BANNER__") c.Width = headerW;
            }
        }

        private void UpdateMonitorHeaderButtons()
        {
            if (_lblMonitorSummary == null || IsDisposed) return;

            var allRemotes = _currentDeviceModels.Where(x => !x.IsSelf).ToList();
            var mcList = allRemotes.Where(x => x.Group == "MC").ToList();
            var tlList = allRemotes.Where(x => x.Group == "TL").ToList();

            int liveCount = 0;
            int connectingCount = 0;
            bool anyReconnectable = false;
            foreach (var kv in _monitorTiles)
            {
                if (kv.Value.IsLive) liveCount++;
                else if (kv.Value.IsConnecting) connectingCount++;
                else if (kv.Value.HasEverConnected) anyReconnectable = true;
            }

            _lblMonitorSummary.Text = string.Format(
                "Đang xem LIVE: {0} máy  •  Máy MC: {1}/{2} online  •  Trợ lí: {3}/{4} online  •  Tự ngắt khi rời Giám sát.",
                liveCount,
                mcList.Count(x => x.IsAnyOnline), mcList.Count,
                tlList.Count(x => x.IsAnyOnline), tlList.Count);

            if (_btnMonDisconnectAll != null)
            {
                _btnMonDisconnectAll.Enabled = (liveCount > 0 || connectingCount > 0);
                _btnMonDisconnectAll.Invalidate();
            }
            if (_btnMonConnectAll != null)
            {
                _btnMonConnectAll.Text = anyReconnectable ? "↻ Reconnect tất cả" : "▶ Kết nối tất cả";
                _btnMonConnectAll.Invalidate();
            }
        }

        private void RebuildMonitorWall(bool forceRebuild = false)
        {
            if (_monitorGridFlow == null || IsDisposed) return;

            StyleFilterPill(_btnMonFilterAll, _monitorGroupFilter == "ALL");
            StyleFilterPill(_btnMonFilterMc, _monitorGroupFilter == "MC");
            StyleFilterPill(_btnMonFilterTl, _monitorGroupFilter == "TL");
            if (_btnMonLayoutSize != null)
                _btnMonLayoutSize.Text = _monitorLargeCards ? "Thẻ: Lớn (chi tiết)" : "Thẻ: Gọn (tổng quan)";

            var allRemotes = _currentDeviceModels.Where(x => !x.IsSelf)
                .OrderByDescending(x => x.IsOnlineLan)
                .ThenByDescending(x => x.IsOnlineCloud)
                .ThenBy(x => x.DisplayName)
                .ToList();

            var mcList = allRemotes.Where(x => x.Group == "MC").ToList();
            var tlList = allRemotes.Where(x => x.Group == "TL").ToList();

            var visibleKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var sigSb = new System.Text.StringBuilder();
            sigSb.Append(_monitorGroupFilter).Append('|').Append(_monitorLargeCards ? 'L' : 'S');
            if (_monitorGroupFilter == "ALL" || _monitorGroupFilter == "MC")
            {
                sigSb.Append("|MC:");
                foreach (var d in mcList) { visibleKeys.Add(d.Key); sigSb.Append(d.Key).Append(':').Append(d.MonitorCount).Append(','); }
            }
            if (_monitorGroupFilter == "ALL" || _monitorGroupFilter == "TL")
            {
                sigSb.Append("|TL:");
                foreach (var d in tlList) { visibleKeys.Add(d.Key); sigSb.Append(d.Key).Append(':').Append(d.MonitorCount).Append(','); }
            }

            // Ngắt các phiên đang bị ẩn bởi bộ lọc hiện tại
            foreach (var kv in _monitorTiles)
            {
                if (!visibleKeys.Contains(kv.Key) && (kv.Value.IsLive || kv.Value.IsConnecting))
                    DisconnectMonitorTile(kv.Value, "Đã ngắt (ẩn khỏi bộ lọc)");
            }

            string structureSig = sigSb.ToString();
            if (!forceRebuild && string.Equals(structureSig, _lastMonitorWallStructureSig, StringComparison.Ordinal))
            {
                // Chỉ cập nhật tại chỗ trạng thái Online/Offline — KHÔNG phá hủy khung video đang chạy Live!
                foreach (var dev in allRemotes)
                {
                    MonitorLiveTileState tile;
                    if (_monitorTiles.TryGetValue(dev.Key, out tile))
                    {
                        tile.Device = dev;
                        UpdateMonitorTileUi(tile);
                    }
                }
                UpdateMonitorHeaderButtons();
                return;
            }
            _lastMonitorWallStructureSig = structureSig;

            // Gỡ tham chiếu UI cũ trước khi clear để luồng vẽ không chạm vào control đã dispose
            foreach (var kv in _monitorTiles)
            {
                kv.Value.DetachUi();
            }

            _monitorGridFlow.SuspendLayout();
            foreach (Control old in _monitorGridFlow.Controls) old.Dispose();
            _monitorGridFlow.Controls.Clear();

            int headerW = Math.Max(520, _monitorGridFlow.ClientSize.Width - 28);

            if (_monitorGroupFilter == "ALL" || _monitorGroupFilter == "MC")
            {
                _monitorGridFlow.Controls.Add(CreateMonitorSectionBanner("MÁY MC (" + mcList.Count(x => x.IsAnyOnline) + "/" + mcList.Count + " online)", Theme.Accent, headerW));
                if (mcList.Count == 0) _monitorGridFlow.Controls.Add(CreateEmptyMonitorNote("Chưa có máy MC nào.", headerW));
                else foreach (var dev in mcList) _monitorGridFlow.Controls.Add(CreateMonitorCard(dev));
            }

            if (_monitorGroupFilter == "ALL" || _monitorGroupFilter == "TL")
            {
                _monitorGridFlow.Controls.Add(CreateMonitorSectionBanner("MÁY TRỢ LÍ — GIÁM SÁT NGẦM (" + tlList.Count(x => x.IsAnyOnline) + "/" + tlList.Count + " online)", Theme.Success, headerW));
                if (tlList.Count == 0) _monitorGridFlow.Controls.Add(CreateEmptyMonitorNote("Chưa có máy Trợ lí nào. Vào mục 'Máy MC', chọn máy rồi bấm 'Máy Trợ lí'.", headerW));
                else foreach (var dev in tlList) _monitorGridFlow.Controls.Add(CreateMonitorCard(dev));
            }

            _monitorGridFlow.ResumeLayout();
            UpdateMonitorHeaderButtons();
        }

        private Control CreateMonitorSectionBanner(string title, Color accent, int width)
        {
            var p = new Panel { Size = new Size(width, 28), Margin = new Padding(0, 6, 0, 8), BackColor = Color.Transparent, Tag = "__MON_BANNER__" };
            var bar = new Panel { Location = new Point(0, 5), Size = new Size(4, 18), BackColor = accent };
            var lbl = new Label { Text = title, Font = Theme.FontBold(10f), ForeColor = accent, Location = new Point(12, 4), AutoSize = true };
            p.Controls.AddRange(new Control[] { bar, lbl });
            _monitorGridFlow.SetFlowBreak(p, true);
            return p;
        }

        private Control CreateEmptyMonitorNote(string text, int width)
        {
            var lbl = new Label { Text = text, Font = Theme.FontRegular(8.8f), ForeColor = Theme.TextMuted, Size = new Size(width, 32), Margin = new Padding(4, 0, 0, 10), Tag = "__MON_BANNER__" };
            _monitorGridFlow.SetFlowBreak(lbl, true);
            return lbl;
        }

        private Control CreateMonitorCard(DeviceRowModel dev)
        {
            var tile = GetOrCreateMonitorTileState(dev);
            bool isDual = dev.MonitorCount > 1;
            int cardW, canvasH;
            GetMonitorCardDimensions(isDual, out cardW, out canvasH);
            int innerW = cardW - 16;
            int cardH = canvasH + 92;

            var card = new CardPanel
            {
                Size = new Size(cardW, cardH),
                FillColor = Theme.BgSurface,
                BorderColor = tile.IsLive ? Theme.Success : (dev.IsAnyOnline ? (dev.Group == "TL" ? Theme.Success : Theme.Accent) : Theme.Border),
                Margin = new Padding(0, 0, 12, 12)
            };

            var canvas = new AntiFlickerPanel
            {
                Location = new Point(8, 8),
                Size = new Size(innerW, canvasH),
                BackColor = Color.FromArgb(14, 16, 22),
                Cursor = Cursors.Hand
            };
            canvas.Paint += (s, pe) => PaintMonitorTileCanvas(tile, pe.Graphics, canvas.ClientRectangle);
            canvas.DoubleClick += (s, e) =>
            {
                if (tile.Device != null) ConnectToDeviceSmart(tile.Device, tile.Device.Group == "TL");
            };

            int infoY = 8 + canvasH + 6;
            string tagPrefix = (dev.Group == "TL" ? "[Trợ lí] " : "[MC] ");

            var lblName = new Label
            {
                Text = tagPrefix + dev.DisplayName + (isDual ? " (" + dev.MonitorCount + " màn)" : ""),
                Font = Theme.FontBold(9f),
                ForeColor = Theme.TextPrimary,
                Location = new Point(10, infoY),
                Size = new Size(Math.Max(110, innerW - (isDual ? 136 : 4)), 20),
                AutoEllipsis = true,
                BackColor = Color.Transparent
            };

            var monSwitchBar = new FlowLayoutPanel
            {
                Location = new Point(cardW - 142, infoY - 1),
                Size = new Size(134, 22),
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                BackColor = Color.Transparent
            };

            var lblBadge = new Label
            {
                Text = "",
                Font = Theme.FontSemiBold(7.8f),
                ForeColor = Theme.TextMuted,
                Location = new Point(cardW - 88, infoY + 20),
                Size = new Size(80, 17),
                TextAlign = ContentAlignment.MiddleRight,
                BackColor = Color.Transparent
            };

            var lblStatus = new Label
            {
                Text = tile.StatusText ?? "",
                Font = Theme.FontRegular(7.9f),
                ForeColor = Theme.TextSecondary,
                Location = new Point(10, infoY + 20),
                Size = new Size(Math.Max(110, innerW - 86), 17),
                AutoEllipsis = true,
                BackColor = Color.Transparent
            };

            int btnY = infoY + 41;
            int btnGap = 6;
            int btnW = (innerW - btnGap * 2) / 3;

            var btnToggle = new RoundButton
            {
                Text = "▶ Kết nối",
                Font = Theme.FontSemiBold(8.1f),
                NormalColor = Theme.Accent,
                HoverColor = Theme.AccentHover,
                Location = new Point(8, btnY),
                Size = new Size(btnW, 28),
                CornerRadius = 6
            };
            btnToggle.Click += (s, e) =>
            {
                if (tile.IsLive || tile.IsConnecting)
                    DisconnectMonitorTile(tile, "Đã ngắt — bấm Reconnect");
                else
                    ConnectMonitorTile(tile);
            };

            var btnFullView = RoundButton.CreateSecondary(dev.Group == "TL" ? "Xem to" : "Điều khiển", btnW, 28);
            btnFullView.Font = Theme.FontSemiBold(8.1f);
            btnFullView.CornerRadius = 6;
            btnFullView.Location = new Point(8 + btnW + btnGap, btnY);
            btnFullView.Click += (s, e) =>
            {
                if (tile.Device != null) ConnectToDeviceSmart(tile.Device, tile.Device.Group == "TL");
            };

            var btnChat = RoundButton.CreateSecondary("Nhắn tin", btnW, 28);
            btnChat.Font = Theme.FontSemiBold(8.1f);
            btnChat.CornerRadius = 6;
            btnChat.Location = new Point(8 + (btnW + btnGap) * 2, btnY);
            btnChat.Click += (s, e) =>
            {
                if (tile.Device != null) OpenChatToDeviceSmart(tile.Device);
            };

            card.Controls.AddRange(new Control[] { canvas, lblName, monSwitchBar, lblStatus, lblBadge, btnToggle, btnFullView, btnChat });

            tile.Card = card;
            tile.Canvas = canvas;
            tile.LblName = lblName;
            tile.LblStatus = lblStatus;
            tile.LblBadge = lblBadge;
            tile.BtnToggleConnect = btnToggle;
            tile.MonSwitchBar = monSwitchBar;

            RebuildMonitorTileScreenButtons(tile);
            UpdateMonitorTileUi(tile);
            return card;
        }

        private void PaintMonitorTileCanvas(MonitorLiveTileState tile, Graphics g, Rectangle bounds)
        {
            g.Clear(Color.FromArgb(14, 16, 22));
            var sess = tile.Session;
            if (sess != null && sess.IsConnected)
            {
                Size sz = sess.GetCanvasSize();
                if (sz.Width > 0 && sz.Height > 0)
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;

                    double ratio = Math.Min((double)bounds.Width / sz.Width, (double)bounds.Height / sz.Height);
                    int dw = Math.Max(1, (int)Math.Round(sz.Width * ratio));
                    int dh = Math.Max(1, (int)Math.Round(sz.Height * ratio));
                    int dx = (bounds.Width - dw) / 2;
                    int dy = (bounds.Height - dh) / 2;
                    sess.RenderLatestFrame(g, new Rectangle(dx, dy, dw, dh));

                    // Góc trái trên: nhãn LIVE + FPS sắc gọn
                    string livePill = "● LIVE" + (tile.LastFps > 0 ? (" " + tile.LastFps + " FPS") : "") + (sess.IsWebSocket ? " • Cloud" : " • LAN");
                    Size pillSz = TextRenderer.MeasureText(livePill, Theme.FontSemiBold(7.8f));
                    var pillRect = new Rectangle(8, 8, pillSz.Width + 12, 22);
                    using (var p = Theme.CreateRoundRect(pillRect, 5))
                    using (var br = new SolidBrush(Color.FromArgb(190, 16, 24, 34)))
                    {
                        g.FillPath(br, p);
                    }
                    TextRenderer.DrawText(g, livePill, Theme.FontSemiBold(7.8f), pillRect, Color.FromArgb(52, 211, 153), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    return;
                }
            }

            // Chưa kết nối / Đang kết nối / Đã ngắt
            string centerMsg;
            Color msgColor;
            if (tile.IsConnecting)
            {
                centerMsg = "Đang kết nối trực tiếp tới " + (tile.Device != null ? tile.Device.DisplayName : "") + "...";
                msgColor = Theme.Accent;
            }
            else if (tile.HasEverConnected)
            {
                centerMsg = "Đã ngắt kết nối\nBấm '↻ Reconnect' bên dưới để kết nối lại";
                msgColor = Color.FromArgb(203, 213, 225);
            }
            else if (tile.Device != null && tile.Device.IsAnyOnline)
            {
                centerMsg = "Chưa kết nối\nBấm '▶ Kết nối' bên dưới để xem màn hình trực tiếp";
                msgColor = Color.FromArgb(148, 163, 184);
            }
            else
            {
                centerMsg = "Máy đang ngoại tuyến";
                msgColor = Color.FromArgb(100, 116, 139);
            }

            TextRenderer.DrawText(
                g,
                centerMsg,
                Theme.FontRegular(9f),
                Rectangle.Inflate(bounds, -16, -12),
                msgColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
        }

        private void RebuildMonitorTileScreenButtons(MonitorLiveTileState tile)
        {
            if (tile.MonSwitchBar == null || tile.MonSwitchBar.IsDisposed) return;
            tile.MonSwitchBar.SuspendLayout();
            foreach (Control c in tile.MonSwitchBar.Controls) c.Dispose();
            tile.MonSwitchBar.Controls.Clear();

            var sess = tile.Session;
            int monCount = 0;
            bool hasAllEntry = false;
            if (sess != null && sess.RemoteMonitors != null && sess.RemoteMonitors.Count > 1)
            {
                monCount = sess.RemoteMonitors.Count;
                hasAllEntry = sess.RemoteMonitors[monCount - 1].IndexOf("Tất cả", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            else if (tile.Device != null && tile.Device.MonitorCount > 1)
            {
                monCount = tile.Device.MonitorCount + 1;
                hasAllEntry = true;
            }

            if (monCount > 1)
            {
                int activeIdx = tile.SelectedMonitorIdx;
                if (activeIdx < 0 || activeIdx >= monCount)
                    activeIdx = hasAllEntry ? (monCount - 1) : 0;

                // FlowDirection = RightToLeft nên thêm theo thứ tự ngược để hiển thị từ trái sang phải: M1 | M2 | Tất cả
                for (int i = monCount - 1; i >= 0; i--)
                {
                    int idx = i;
                    bool isAllBtn = hasAllEntry && (i == monCount - 1);
                    string label = isAllBtn ? "Tất cả" : ("M" + (i + 1));
                    bool isActive = (idx == activeIdx);
                    var b = new RoundButton
                    {
                        Text = label,
                        Font = Theme.FontSemiBold(7.6f),
                        Size = new Size(isAllBtn ? 48 : 30, 22),
                        CornerRadius = 5,
                        Margin = new Padding(4, 0, 0, 0),
                        NormalColor = isActive ? Theme.Accent : Theme.BgElevated,
                        HoverColor = isActive ? Theme.AccentHover : Theme.BgSelected,
                        ForeColor = isActive ? Color.White : Theme.TextSecondary,
                        BorderColor = isActive ? Theme.Accent : Theme.Border
                    };
                    b.Click += (s, e) => SwitchMonitorTileScreen(tile, idx);
                    tile.MonSwitchBar.Controls.Add(b);
                }
            }

            tile.MonSwitchBar.ResumeLayout();
        }

        private void SwitchMonitorTileScreen(MonitorLiveTileState tile, int monitorIdx)
        {
            tile.SelectedMonitorIdx = monitorIdx;
            RebuildMonitorTileScreenButtons(tile);

            var sess = tile.Session;
            if (sess != null && sess.IsConnected)
            {
                ApplyMonitorLiveStreamSettings(sess, monitorIdx);
            }
        }

        private static void ApplyMonitorLiveStreamSettings(RemoteClientSession sess, int monitorIdx)
        {
            if (sess == null || !sess.IsConnected) return;
            bool isInternet = sess.IsWebSocket;
            // Sắc nét nguyên độ phân giải trên LAN (scale 100%, quality 80%, 12 fps) — rất nhẹ nhờ dirty-tile delta!
            byte quality = isInternet ? (byte)70 : (byte)80;
            byte scale = isInternet ? (byte)86 : (byte)100;
            byte fps = isInternet ? (byte)8 : (byte)12;
            sess.SendStreamSettings((byte)Math.Max(0, monitorIdx), quality, scale, fps, true);
        }

        private void UpdateMonitorTileUi(MonitorLiveTileState tile)
        {
            if (tile == null || tile.Card == null || tile.Card.IsDisposed) return;
            var dev = tile.Device;

            if (tile.LblName != null && !tile.LblName.IsDisposed && dev != null)
            {
                string tagPrefix = (dev.Group == "TL" ? "[Trợ lí] " : "[MC] ");
                tile.LblName.Text = tagPrefix + dev.DisplayName + (dev.MonitorCount > 1 ? (" (" + dev.MonitorCount + " màn)") : "");
            }

            if (tile.LblBadge != null && !tile.LblBadge.IsDisposed && dev != null)
            {
                if (tile.IsLive)
                {
                    tile.LblBadge.Text = "● Đang xem";
                    tile.LblBadge.ForeColor = Theme.Success;
                }
                else
                {
                    tile.LblBadge.Text = dev.IsOnlineLan ? "● LAN" : (dev.IsOnlineCloud ? "● Cloud" : "○ Offline");
                    tile.LblBadge.ForeColor = dev.IsOnlineLan ? Theme.Success : (dev.IsOnlineCloud ? Theme.Accent : Theme.TextMuted);
                }
            }

            if (tile.LblStatus != null && !tile.LblStatus.IsDisposed)
            {
                tile.LblStatus.Text = tile.StatusText ?? "";
                tile.LblStatus.ForeColor = tile.IsLive ? Theme.Success : (tile.IsConnecting ? Theme.Accent : Theme.TextSecondary);
            }

            if (tile.BtnToggleConnect != null && !tile.BtnToggleConnect.IsDisposed)
            {
                if (tile.IsLive)
                {
                    tile.BtnToggleConnect.Text = "■ Ngắt";
                    tile.BtnToggleConnect.NormalColor = Theme.Danger;
                    tile.BtnToggleConnect.HoverColor = Color.FromArgb(185, 28, 28);
                    tile.BtnToggleConnect.ForeColor = Color.White;
                    tile.BtnToggleConnect.BorderColor = Theme.Danger;
                    tile.BtnToggleConnect.Enabled = true;
                }
                else if (tile.IsConnecting)
                {
                    tile.BtnToggleConnect.Text = "Hủy kết nối";
                    tile.BtnToggleConnect.NormalColor = Theme.Warning;
                    tile.BtnToggleConnect.HoverColor = Color.FromArgb(180, 83, 9);
                    tile.BtnToggleConnect.ForeColor = Color.White;
                    tile.BtnToggleConnect.BorderColor = Theme.Warning;
                    tile.BtnToggleConnect.Enabled = true;
                }
                else
                {
                    tile.BtnToggleConnect.Text = tile.HasEverConnected ? "↻ Reconnect" : "▶ Kết nối";
                    tile.BtnToggleConnect.NormalColor = Theme.Accent;
                    tile.BtnToggleConnect.HoverColor = Theme.AccentHover;
                    tile.BtnToggleConnect.ForeColor = Color.White;
                    tile.BtnToggleConnect.BorderColor = Theme.Accent;
                    tile.BtnToggleConnect.Enabled = (dev != null && dev.IsAnyOnline);
                }
                tile.BtnToggleConnect.Invalidate();
            }

            tile.Card.BorderColor = tile.IsLive
                ? Theme.Success
                : (dev != null && dev.IsAnyOnline ? (dev.Group == "TL" ? Theme.Success : Theme.Accent) : Theme.Border);
            tile.Card.Invalidate();
            if (tile.Canvas != null && !tile.Canvas.IsDisposed) tile.Canvas.Invalidate();
        }

        private void ConnectAllVisibleMonitorTiles()
        {
            var targets = _currentDeviceModels.Where(x =>
                !x.IsSelf && x.IsAnyOnline &&
                (_monitorGroupFilter == "ALL" || x.Group == _monitorGroupFilter)).ToList();

            if (targets.Count == 0)
            {
                new Thread(() => _cloudSync.FetchAllDevicesNow()) { IsBackground = true }.Start();
                SetFooter("Chưa thấy máy con nào đang Online — đang đồng bộ lại...", Theme.Warning);
                return;
            }

            foreach (var dev in targets)
            {
                var tile = GetOrCreateMonitorTileState(dev);
                if (!tile.IsLive && !tile.IsConnecting)
                    ConnectMonitorTile(tile);
            }
            UpdateMonitorHeaderButtons();
        }

        private void ConnectMonitorTile(MonitorLiveTileState tile)
        {
            if (tile == null || tile.Device == null) return;
            var dev = tile.Device;

            var secrets = ResolveAuthSecretCandidatesForDevice(dev);
            if (secrets.Count == 0)
            {
                var ch = ConnectionRequestDialog.Show(this, dev.DisplayName);
                if (!ch.Confirmed) return;
                string entered = ch.RequestPartnerApproval ? RemoteClientSession.PartnerApprovalToken : ch.SecurityCode;
                if (string.IsNullOrEmpty(entered)) return;
                secrets.Add(entered);
                if (!ch.RequestPartnerApproval && ch.RememberCode)
                {
                    _config.UpsertSavedPeer(dev.MachineId, dev.MachineName, dev.Address, dev.Port, entered, null, dev.Alias, dev.DeviceCode, false, dev.Group, dev.MacAddress);
                }
            }

            // Đảm bảo đóng session cũ trước khi tạo mới
            var oldSess = tile.Session;
            tile.Session = null;
            if (oldSess != null) { try { oldSess.Dispose(); } catch { } }

            int myGen = Interlocked.Increment(ref tile.ConnectionGeneration);
            tile.IsConnecting = true;
            tile.HasEverConnected = true;
            tile.LastFps = 0;
            tile.StatusText = "Đang kết nối trực tiếp tới " + dev.DisplayName + "...";
            UpdateMonitorTileUi(tile);
            UpdateMonitorHeaderButtons();

            new Thread(() =>
            {
                RemoteClientSession session = null;
                try
                {
                    string targetAddr = TryResolveFastDirectAddress(dev);
                    if (string.IsNullOrEmpty(targetAddr) && _config.EnableCloudSync && !string.IsNullOrEmpty(dev.MachineId) && dev.IsOnlineCloud)
                    {
                        SafeUi(() =>
                        {
                            if (tile.ConnectionGeneration == myGen)
                            {
                                tile.StatusText = "Đang mở đường hầm Internet (ngầm)...";
                                UpdateMonitorTileUi(tile);
                            }
                        });
                        targetAddr = _cloudSync.RequestWakeTunnel(dev.MachineId, 35, true);
                    }
                    if (string.IsNullOrEmpty(targetAddr))
                        targetAddr = dev.Address;

                    // Kiểm tra nếu người dùng đã rời tab Giám sát hoặc bấm Ngắt trong lúc chờ
                    if (tile.ConnectionGeneration != myGen || _activeTab != 3 || !Visible || WindowState == FormWindowState.Minimized || IsDisposed)
                        return;

                    // Thử tuần tự chuỗi mật khẩu tương thích (hỗ trợ cả máy Client v2.7+ lẫn bản cũ v2.6.x)
                    Exception lastAuthEx = null;
                    foreach (var candSecret in secrets)
                    {
                        if (tile.ConnectionGeneration != myGen || _activeTab != 3 || !Visible || WindowState == FormWindowState.Minimized || IsDisposed)
                            return;

                        var attempt = new RemoteClientSession(_config);
                        try
                        {
                            // Luôn dùng silentMode = true trong Giám sát để không làm phiền màn hình máy con
                            attempt.ConnectRemote(targetAddr, dev.Port, candSecret, QualityPreset.Balanced, true);
                            session = attempt;
                            lastAuthEx = null;
                            break;
                        }
                        catch (RemoteAuthFailedException aex)
                        {
                            try { attempt.Dispose(); } catch { }
                            lastAuthEx = aex;
                        }
                        catch
                        {
                            try { attempt.Dispose(); } catch { }
                            throw;
                        }
                    }
                    if (session == null)
                        throw (lastAuthEx ?? new RemoteAuthFailedException("Sai mã bảo mật hoặc mã PIN tạm thời."));

                    if (tile.ConnectionGeneration != myGen || _activeTab != 3 || !Visible || WindowState == FormWindowState.Minimized || IsDisposed)
                    {
                        try { session.Dispose(); } catch { }
                        return;
                    }

                    int monCount = session.RemoteMonitors != null ? session.RemoteMonitors.Count : 1;
                    bool hasAll = monCount > 1 && session.RemoteMonitors[monCount - 1].IndexOf("Tất cả", StringComparison.OrdinalIgnoreCase) >= 0;
                    int chosenMon = tile.SelectedMonitorIdx;
                    if (chosenMon < 0 || chosenMon >= monCount)
                        chosenMon = hasAll ? (monCount - 1) : 0;
                    tile.SelectedMonitorIdx = chosenMon;

                    ApplyMonitorLiveStreamSettings(session, chosenMon);

                    session.FrameUpdated += () =>
                    {
                        if (tile.ConnectionGeneration != myGen) return;
                        long now = System.Diagnostics.Stopwatch.GetTimestamp();
                        double ms = (now - tile.LastPaintTicks) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                        if (ms < 65.0) return; // Giới hạn ~15 FPS vẽ UI cho siêu mượt & nhẹ CPU
                        tile.LastPaintTicks = now;
                        SafeUi(() =>
                        {
                            if (tile.ConnectionGeneration == myGen && tile.Canvas != null && !tile.Canvas.IsDisposed)
                                tile.Canvas.Invalidate();
                        });
                    };

                    session.StatsUpdated += st =>
                    {
                        if (tile.ConnectionGeneration != myGen || st == null) return;
                        tile.LastFps = st.Fps;
                        SafeUi(() =>
                        {
                            if (tile.ConnectionGeneration == myGen && tile.IsLive)
                            {
                                string mode = st.IsInternetTunnel ? "Cloud" : "LAN";
                                tile.StatusText = string.Format("Đang xem trực tiếp ({0}) • {1}x{2} • {3} KB/s", mode, st.ScreenWidth, st.ScreenHeight, st.KbPerSec);
                                if (tile.LblStatus != null && !tile.LblStatus.IsDisposed)
                                    tile.LblStatus.Text = tile.StatusText;
                            }
                        });
                    };

                    session.Disconnected += reason =>
                    {
                        // KHÔNG bao giờ tự động reconnect — chỉ báo ngắt & hiện nút Reconnect
                        SafeUi(() =>
                        {
                            if (tile.ConnectionGeneration != myGen) return;
                            tile.IsConnecting = false;
                            var sOld = tile.Session;
                            tile.Session = null;
                            if (sOld != null) { try { sOld.Dispose(); } catch { } }
                            tile.StatusText = "Đã ngắt kết nối — bấm Reconnect để kết nối lại";
                            UpdateMonitorTileUi(tile);
                            UpdateMonitorHeaderButtons();
                        });
                    };

                    SafeUi(() =>
                    {
                        if (tile.ConnectionGeneration != myGen || _activeTab != 3 || !Visible || WindowState == FormWindowState.Minimized || IsDisposed)
                        {
                            try { session.Dispose(); } catch { }
                            return;
                        }
                        tile.Session = session;
                        tile.IsConnecting = false;
                        tile.StatusText = session.IsWebSocket
                            ? "Đang xem trực tiếp (Cloud) • Sắc nét"
                            : "Đang xem trực tiếp (LAN) • Sắc nét";
                        RebuildMonitorTileScreenButtons(tile);
                        UpdateMonitorTileUi(tile);
                        UpdateMonitorHeaderButtons();
                    });
                }
                catch (Exception ex)
                {
                    if (session != null) { try { session.Dispose(); } catch { } }
                    SafeUi(() =>
                    {
                        if (tile.ConnectionGeneration != myGen) return;
                        tile.IsConnecting = false;
                        tile.Session = null;
                        tile.StatusText = "Lỗi kết nối: " + ex.Message + " — bấm Reconnect";
                        UpdateMonitorTileUi(tile);
                        UpdateMonitorHeaderButtons();
                    });
                }
            }) { IsBackground = true, Name = "MonitorLiveConnect" }.Start();
        }

        private void DisconnectMonitorTile(MonitorLiveTileState tile, string statusReason)
        {
            if (tile == null) return;
            Interlocked.Increment(ref tile.ConnectionGeneration);
            bool wasActive = tile.IsLive || tile.IsConnecting;
            tile.IsConnecting = false;
            tile.LastFps = 0;

            var sess = tile.Session;
            tile.Session = null;
            if (sess != null)
            {
                // Dispose trên luồng nền để UI không bao giờ bị khựng khi đóng socket
                new Thread(() => { try { sess.Dispose(); } catch { } }) { IsBackground = true }.Start();
            }

            if (wasActive || tile.HasEverConnected)
            {
                tile.StatusText = string.IsNullOrEmpty(statusReason)
                    ? "Đã ngắt kết nối — bấm Reconnect để kết nối lại"
                    : statusReason;
            }
            UpdateMonitorTileUi(tile);
            UpdateMonitorHeaderButtons();
        }

        private void DisconnectAllMonitorLiveSessions(string reason)
        {
            int closed = 0;
            foreach (var kv in _monitorTiles)
            {
                var tile = kv.Value;
                if (tile.IsLive || tile.IsConnecting)
                {
                    closed++;
                    DisconnectMonitorTile(tile, "Đã ngắt kết nối — bấm Reconnect để kết nối lại");
                }
            }
            if (closed > 0 && !IsDisposed)
            {
                SetFooter(reason + " (" + closed + " máy).", Theme.TextSecondary);
            }
        }

        // ============================================================
        // TAB 4: MESSAGES PAGE
        // ============================================================
        private Panel BuildMessagesPage()
        {
            var page = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgRoot, Padding = new Padding(24, 18, 24, 14), Visible = false };

            var topStack = new Panel { Dock = DockStyle.Top, Height = 152, BackColor = Color.Transparent };
            topStack.Controls.Add(new Label { Text = "Gửi lời nhắn nhanh (LAN & Internet)", Font = Theme.FontBold(14f), ForeColor = Theme.TextPrimary, Dock = DockStyle.Top, Height = 32 });

            var sendCard = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(14) };
            var sTbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = Color.Transparent };
            sTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 22f));
            sTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 42f));

            sTbl.Controls.Add(new Label { Text = "Tin nhắn hiện gọn góc màn hình máy nhận trong ~2 giây rồi tự mờ dần", Font = Theme.FontRegular(8.5f), ForeColor = Theme.TextSecondary, Dock = DockStyle.Fill, BackColor = Color.Transparent }, 0, 0);

            var barTbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, BackColor = Color.Transparent };
            barTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 240f));
            barTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            barTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108f));
            barTbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _ddMsgTarget = new PillDropdown { Dock = DockStyle.Fill, Margin = new Padding(0, 3, 8, 3) };
            _txtQuickBroadcast = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 6, 8, 6), Font = Theme.FontRegular(10f), BackColor = Theme.BgInput, ForeColor = Theme.TextPrimary, BorderStyle = BorderStyle.FixedSingle };
            SetupPlaceholder(_txtQuickBroadcast, "Nhập lời nhắn ngắn rồi nhấn Enter...");
            _txtQuickBroadcast.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SendQuickBroadcast(); } };

            var btnSend = new RoundButton { Text = "Gửi ngay", NormalColor = Theme.Accent, HoverColor = Theme.AccentHover, Dock = DockStyle.Fill, Margin = new Padding(0, 3, 0, 3) };
            btnSend.Click += (s, e) => SendQuickBroadcast();

            barTbl.Controls.Add(_ddMsgTarget, 0, 0);
            barTbl.Controls.Add(_txtQuickBroadcast, 1, 0);
            barTbl.Controls.Add(btnSend, 2, 0);
            sTbl.Controls.Add(barTbl, 0, 1);
            sendCard.Controls.Add(sTbl);
            topStack.Controls.Add(sendCard);
            sendCard.BringToFront();

            _inboxFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Theme.BgRoot, Padding = new Padding(0, 10, 0, 8) };
            _inboxFlow.SizeChanged += (s, e) =>
            {
                int w = Math.Max(420, _inboxFlow.ClientSize.Width - 24);
                foreach (Control c in _inboxFlow.Controls) c.Width = w;
            };

            page.Controls.Add(_inboxFlow);
            page.Controls.Add(topStack);
            return page;
        }

        // ============================================================
        // TAB 5: ANYVIEWER TWO-PANE SETTINGS PAGE (Image 6!)
        // ============================================================
        private Panel BuildSettingsPage()
        {
            var page = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgRoot, Visible = false };

            var subNav = new Panel { Dock = DockStyle.Left, Width = 166, BackColor = Theme.BgSubNav, Padding = new Padding(0, 18, 0, 14) };
            subNav.Paint += (s, pe) =>
            {
                using (var pen = new Pen(Theme.Border, 1f))
                    pe.Graphics.DrawLine(pen, subNav.Width - 1, 0, subNav.Width - 1, subNav.Height);
            };

            subNav.Controls.Add(new Label
            {
                Text = "Cài đặt",
                Font = Theme.FontBold(14.5f),
                ForeColor = Theme.TextPrimary,
                Location = new Point(20, 20),
                Size = new Size(130, 30),
                BackColor = Color.Transparent
            });

            var rightHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgRoot, Padding = new Padding(34, 26, 34, 20), AutoScroll = true };

            string[] names = new[] { "Bảo mật", "Mạng & Cloud", "Cập nhật", "Cơ bản" };
            var subBtns = new List<Label>();

            Action<int> selectSub = idx =>
            {
                _activeSettingSubTab = idx;
                for (int i = 0; i < subBtns.Count; i++)
                {
                    subBtns[i].BackColor = (i == idx) ? Theme.BgSelected : Color.Transparent;
                    subBtns[i].ForeColor = (i == idx) ? Theme.Accent : Theme.TextSecondary;
                }
                rightHost.Controls.Clear();
                if (idx == 0) rightHost.Controls.Add(BuildHostSecuritySettingsPane());
                else if (idx == 1) rightHost.Controls.Add(BuildHostNetworkSettingsPane());
                else if (idx == 2) rightHost.Controls.Add(BuildHostUpdateSettingsPane());
                else rightHost.Controls.Add(BuildHostBasicSettingsPane());
            };

            for (int i = 0; i < names.Length; i++)
            {
                int idx = i;
                var item = new Label
                {
                    Text = names[i],
                    UseMnemonic = false,
                    Font = Theme.FontSemiBold(9.8f),
                    ForeColor = Theme.TextSecondary,
                    Location = new Point(0, 68 + i * 40),
                    Size = new Size(165, 38),
                    Padding = new Padding(20, 0, 0, 0),
                    TextAlign = ContentAlignment.MiddleLeft,
                    Cursor = Cursors.Hand
                };
                item.Click += (s, e) => selectSub(idx);
                subBtns.Add(item);
                subNav.Controls.Add(item);
            }

            page.Controls.Add(rightHost);
            page.Controls.Add(subNav);

            selectSub(_activeSettingSubTab);
            return page;
        }

        private Control BuildHostSecuritySettingsPane()
        {
            var p = new Panel { Dock = DockStyle.Top, AutoSize = true, BackColor = Color.Transparent };
            int y = 0;

            p.Controls.Add(new Label { Text = "Mã bảo mật quản trị / Mã đặc biệt Host (Tự động kết nối máy con)", Font = Theme.FontBold(10.5f), ForeColor = Theme.TextPrimary, Location = new Point(0, y), Size = new Size(580, 24) });
            y += 26;
            p.Controls.Add(new Label
            {
                Text = "• Nhập Mã đặc biệt Host để vào thẳng BẤT KỲ máy Client nào không cần hỏi pass hay chấp thuận.\n• Hoặc nhập Mã bảo mật cố định của các máy Client (mặc định: 59pp263563). Để trống nếu muốn tự hỏi mỗi lần kết nối.",
                Font = Theme.FontRegular(8.8f),
                ForeColor = Theme.TextSecondary,
                Location = new Point(0, y),
                Size = new Size(580, 42)
            });
            y += 48;

            var txtMaster = new TextBox { Text = _config.HostMasterPass ?? "", Location = new Point(0, y), Size = new Size(340, 32), Font = Theme.FontMono(10.5f), BackColor = Theme.BgInput, ForeColor = Theme.TextPrimary, BorderStyle = BorderStyle.FixedSingle, UseSystemPasswordChar = true };
            var btnSave = RoundButton.CreateOutlineBlue("Lưu", 82, 32);
            btnSave.Location = new Point(348, y - 1);
            var btnClear = RoundButton.CreateSecondary("Xóa", 72, 32);
            btnClear.Location = new Point(438, y - 1);
            y += 40;

            var lblStatus = new Label
            {
                Text = IsSpecialSuperMasterPassActive()
                    ? "● Đang bật Mã đặc biệt Host — vào thẳng mọi máy Client không cần hỏi pass."
                    : (HasActiveMasterPass() ? "● Đang bật tự động điền Mã bảo mật cố định." : "○ Chưa đặt (khi kết nối sẽ hiện hộp thoại Yêu cầu kết nối giống AnyViewer)."),
                Font = Theme.FontRegular(8.6f),
                ForeColor = HasActiveMasterPass() ? Theme.Success : Theme.TextMuted,
                Location = new Point(0, y),
                Size = new Size(580, 22)
            };
            y += 38;

            btnSave.Click += (s, e) =>
            {
                ApplyMasterPass(txtMaster.Text.Trim());
                lblStatus.ForeColor = HasActiveMasterPass() ? Theme.Success : Theme.TextMuted;
                lblStatus.Text = IsSpecialSuperMasterPassActive()
                    ? "✓ Đã kích hoạt Mã đặc biệt Host — vào thẳng mọi máy Client không cần hỏi pass."
                    : (HasActiveMasterPass() ? "✓ Đã lưu Mã bảo mật quản trị." : "○ Đã xóa Mã bảo mật quản trị.");
            };
            btnClear.Click += (s, e) =>
            {
                txtMaster.Text = "";
                ApplyMasterPass("");
                lblStatus.ForeColor = Theme.TextMuted;
                lblStatus.Text = "○ Đã xóa — khi kết nối sẽ hiện hộp thoại Yêu cầu kết nối.";
            };

            y = AddSettingToggle(p, y, "Chặn điều khiển ngược vào máy Host Chủ (Chế độ 1 chiều)", !_config.AllowIncomingRemoteOnHost, v => { _config.AllowIncomingRemoteOnHost = !v; _config.Save(); });
            y = AddSettingToggle(p, y, "Cho phép nhận tin nhắn LAN không cần nhập mã bảo mật", _config.AllowLanMessagesWithoutPin, v => { _config.AllowLanMessagesWithoutPin = v; _config.Save(); });

            p.Controls.AddRange(new Control[] { txtMaster, btnSave, btnClear, lblStatus });
            return p;
        }

        private Control BuildHostNetworkSettingsPane()
        {
            var p = new Panel { Dock = DockStyle.Top, AutoSize = true, BackColor = Color.Transparent };
            int y = 0;

            y = AddSettingToggle(p, y, "Bật đồng bộ Cloud tự động (Nhà ↔ Công ty, không cần mở cổng router)", _config.EnableCloudSync, v => { _config.EnableCloudSync = v; _config.Save(); if (v) _cloudSync.Start(); });
            y += 6;

            p.Controls.Add(new Label { Text = "Mã nhóm Cloud", Font = Theme.FontSemiBold(9.5f), ForeColor = Theme.TextPrimary, Location = new Point(0, y), Size = new Size(460, 22) });
            y += 22;
            p.Controls.Add(new Label
            {
                Text = "Là mã phòng riêng & khóa mã hóa AES-256 trên Cloud. Chỉ các máy Host & Client nhập cùng mã này mới nhìn thấy và kết nối được với nhau qua Internet.",
                Font = Theme.FontRegular(8.5f),
                ForeColor = Theme.TextSecondary,
                Location = new Point(0, y),
                Size = new Size(560, 36)
            });
            y += 40;

            var txtRoom = new TextBox { Text = _config.CloudRoomKey ?? "PASSIONSTAR-8386", Location = new Point(0, y), Size = new Size(340, 32), Font = Theme.FontMono(10f), BackColor = Theme.BgInput, ForeColor = Theme.TextPrimary, BorderStyle = BorderStyle.FixedSingle };
            var btnSaveRoom = RoundButton.CreateOutlineBlue("Lưu", 82, 32);
            btnSaveRoom.Location = new Point(348, y - 1);
            btnSaveRoom.Click += (s, e) =>
            {
                string rk = txtRoom.Text.Trim();
                if (string.IsNullOrEmpty(rk)) return;
                _config.CloudRoomKey = rk;
                _config.Save();
                _cloudPeers.Clear();
                _cloudSync.TriggerImmediateHeartbeat();
                new Thread(() => _cloudSync.FetchAllDevicesNow()) { IsBackground = true }.Start();
                SetFooter("Đã cập nhật Mã nhóm Cloud: " + rk + " ✓", Theme.Success);
            };
            y += 50;

            p.Controls.Add(new Label { Text = "Đường hầm Internet thủ công cho máy Host này (tùy chọn)", Font = Theme.FontSemiBold(9.3f), ForeColor = Theme.TextPrimary, Location = new Point(0, y), Size = new Size(460, 22) });
            y += 24;

            _lblConnectTunnel = new Label
            {
                Text = _tunnelManager.IsRunning ? _tunnelManager.PublicUrl : "Đang tắt — Cloud Sync đã tự động đánh thức máy con khi cần",
                Font = Theme.FontRegular(8.6f),
                ForeColor = _tunnelManager.IsRunning ? Theme.Success : Theme.TextSecondary,
                Location = new Point(0, y),
                Size = new Size(540, 22),
                AutoEllipsis = true
            };
            y += 28;

            _btnToggleTunnel = new RoundButton
            {
                Text = _tunnelManager.IsRunning ? "Tắt Internet" : "Bật Internet",
                NormalColor = _tunnelManager.IsRunning ? Theme.Danger : Theme.Accent,
                HoverColor = _tunnelManager.IsRunning ? Color.FromArgb(185, 28, 28) : Theme.AccentHover,
                Location = new Point(0, y),
                Size = new Size(120, 32)
            };
            _btnToggleTunnel.Click += (s, e) => ToggleInternetTunnel();

            _btnCopyTunnel = RoundButton.CreateSecondary("Chép Link", 96, 32);
            _btnCopyTunnel.Location = new Point(128, y);
            _btnCopyTunnel.Enabled = _tunnelManager.IsRunning;
            _btnCopyTunnel.Click += (s, e) => { if (_tunnelManager.IsRunning) CopyText(_tunnelManager.PublicUrl, "Đã sao chép Link Internet ✓"); };

            p.Controls.AddRange(new Control[] { txtRoom, btnSaveRoom, _lblConnectTunnel, _btnToggleTunnel, _btnCopyTunnel });
            return p;
        }

        private Control BuildHostUpdateSettingsPane()
        {
            var p = new Panel { Dock = DockStyle.Top, AutoSize = true, BackColor = Color.Transparent };
            int y = 0;

            p.Controls.Add(new Label { Text = "Cập nhật tự động 1 chạm (Không cần copy qua USB)", Font = Theme.FontBold(10.8f), ForeColor = Theme.TextPrimary, Location = new Point(0, y), Size = new Size(540, 24) });
            y += 28;

            _lblUpdateStatus = new Label
            {
                Text = (_pendingRemoteUpdate != null && SelfUpdater.IsNewerVersion(_pendingRemoteUpdate.Version, AppRoleState.AppVersion))
                    ? ("Có bản Host mới v" + _pendingRemoteUpdate.Version + " (đang dùng v" + AppRoleState.AppVersion + ") — Bấm cập nhật để tự tải ngầm.")
                    : ("Phiên bản hiện tại: v" + AppRoleState.AppVersion + " • Host tự báo khi có bản mới và cập nhật ngầm; Client chỉ cập nhật âm thầm qua Host."),
                Font = Theme.FontRegular(8.8f),
                ForeColor = (_pendingRemoteUpdate != null) ? Theme.Accent : Theme.TextSecondary,
                Location = new Point(0, y),
                Size = new Size(580, 38)
            };
            y += 46;

            var btnUpdAll = new RoundButton { Text = "↑ Cập nhật TẤT CẢ máy con", NormalColor = Theme.Accent, HoverColor = Theme.AccentHover, Location = new Point(0, y), Size = new Size(214, 36) };
            btnUpdAll.Click += (s, e) => PushUpdateToAllClients();

            var btnUpdHost = RoundButton.CreateOutlineBlue("↻ Cập nhật máy Host này", 196, 36);
            btnUpdHost.Location = new Point(226, y);
            btnUpdHost.Click += (s, e) => SelfUpdateThisHost();

            p.Controls.AddRange(new Control[] { _lblUpdateStatus, btnUpdAll, btnUpdHost });
            return p;
        }

        private Control BuildHostBasicSettingsPane()
        {
            var p = new Panel { Dock = DockStyle.Top, AutoSize = true, BackColor = Color.Transparent };
            int y = 0;

            y = AddSettingToggle(p, y, "Khởi động cùng Windows", _config.AutoStartWithWindows, v => { _config.AutoStartWithWindows = v; _config.Save(); AppConfig.SetAutoStart(v, Application.ExecutablePath); });
            y += 4;

            // Device Name + Save (matching Image 6!)
            p.Controls.Add(new Label { Text = "Tên thiết bị (Device Name)", Font = Theme.FontRegular(9f), ForeColor = Theme.TextSecondary, Location = new Point(0, y), Size = new Size(400, 20) });
            y += 24;

            var txtName = new TextBox { Text = _config.MachineName, Location = new Point(0, y), Size = new Size(340, 32), Font = Theme.FontRegular(10f), BackColor = Theme.BgInput, ForeColor = Theme.TextPrimary, BorderStyle = BorderStyle.FixedSingle };
            var btnSaveName = RoundButton.CreateOutlineBlue("Lưu", 82, 32);
            btnSaveName.Location = new Point(348, y - 1);
            btnSaveName.Click += (s, e) =>
            {
                string nn = txtName.Text.Trim();
                if (string.IsNullOrEmpty(nn)) return;
                _config.MachineName = nn;
                _config.Save();
                _hostServer.BroadcastBeaconOnce();
                _cloudSync.TriggerImmediateHeartbeat();
                if (_trayIcon != null) _trayIcon.Text = "PassionRemote Host — " + nn;
                RefreshDevicesUi();
                SetFooter("Đã lưu tên thiết bị: " + nn + " ✓", Theme.Success);
            };
            y += 48;

            // Theme dropdown (matching Image 6!)
            p.Controls.Add(new Label { Text = "Giao diện (Theme)", Font = Theme.FontRegular(9f), ForeColor = Theme.TextSecondary, Location = new Point(0, y), Size = new Size(400, 20) });
            y += 24;

            var ddTheme = new PillDropdown { Location = new Point(0, y), Size = new Size(340, 34), ShowDot = false };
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

            // Chủ đề lễ hội (4 theme: Mặc định, Giáng sinh, Tết, Valentine 14/2)
            p.Controls.Add(new Label { Text = "Chủ đề lễ hội & hiệu ứng (Seasonal Theme)", Font = Theme.FontRegular(9f), ForeColor = Theme.TextSecondary, Location = new Point(0, y), Size = new Size(400, 20) });
            y += 24;

            var ddSeason = new PillDropdown { Location = new Point(0, y), Size = new Size(340, 34), ShowDot = true };
            int sIdx = string.Equals(_config.SeasonalTheme, "Christmas", StringComparison.OrdinalIgnoreCase) ? 1
                : (string.Equals(_config.SeasonalTheme, "Tet", StringComparison.OrdinalIgnoreCase) ? 2
                : (string.Equals(_config.SeasonalTheme, "Valentine", StringComparison.OrdinalIgnoreCase) ? 3 : 0));
            ddSeason.SetItems(new[]
            {
                new PillDropdownItem("Default", "Mặc định (Passion Star)", Color.FromArgb(47, 107, 255), "Default"),
                new PillDropdownItem("Christmas", "Giáng sinh — Tuyết rơi & Mũ Noel", Color.FromArgb(225, 29, 72), "Christmas"),
                new PillDropdownItem("Tet", "Tết Nguyên Đán — Hoa mai, Hoa đào & Đèn lồng", Color.FromArgb(245, 158, 11), "Tet"),
                new PillDropdownItem("Valentine", "Valentine 14/2 — Trái tim bay & Hồng Rose", Color.FromArgb(236, 72, 153), "Valentine")
            }, sIdx);
            ddSeason.SelectionChanged += item =>
            {
                _config.SeasonalTheme = Convert.ToString(item.Tag);
                _config.Save();
                RebuildThemeUi();
            };
            y += 50;

            y = AddSettingToggle(p, y, "Phát âm thanh khi có tin nhắn mới", _config.PlayNotificationSound, v => { _config.PlayNotificationSound = v; _config.Save(); });
            y = AddSettingToggle(p, y, "Ghim thông báo tin nhắn (tắt để tự mờ sau 2 giây)", _config.StickyToastByDefault, v => { _config.StickyToastByDefault = v; _config.Save(); });
            y = AddSettingToggle(p, y, "Thu nhỏ xuống khay hệ thống khi bấm nút X", _config.MinimizeToTrayOnClose, v => { _config.MinimizeToTrayOnClose = v; _config.Save(); });

            p.Controls.AddRange(new Control[] { txtName, btnSaveName, ddTheme, ddSeason });
            return p;
        }

        private int AddSettingToggle(Panel parent, int y, string label, bool initial, Action<bool> onChange)
        {
            var sw = new ToggleSwitch { Location = new Point(0, y), Checked = initial };
            sw.CheckedChanged += (s, e) => onChange(sw.Checked);
            var lbl = new Label { Text = label, Font = Theme.FontRegular(9.3f), ForeColor = Theme.TextPrimary, Location = new Point(52, y + 2), Size = new Size(480, 22), Cursor = Cursors.Hand };
            lbl.Click += (s, e) => sw.Checked = !sw.Checked;
            parent.Controls.Add(sw);
            parent.Controls.Add(lbl);
            return y + 36;
        }

        // ============================================================
        // FAST LAN-FIRST / TAILSCALE-FIRST ADDRESS RESOLUTION
        // ============================================================
        private string TryResolveFastDirectAddress(DeviceRowModel dev)
        {
            if (dev == null) return null;
            int port = dev.Port > 0 ? dev.Port : _config.Port;

            // 1. Direct LAN IP — always verify live protocol response (rejects hung/zombie port-45900 sockets!)
            if (!string.IsNullOrEmpty(dev.Address) && !dev.Address.StartsWith("cloud://", StringComparison.OrdinalIgnoreCase) && !NetworkHelpers.IsWebSocketAddress(dev.Address))
            {
                if (NetworkHelpers.QuickTcpProbe(dev.Address, port, 850))
                    return dev.Address;
            }

            // 2. Direct Tailscale P2P IP if both PCs have Tailscale
            if (!string.IsNullOrEmpty(dev.TailscaleIp))
            {
                if (NetworkHelpers.QuickTcpProbe(dev.TailscaleIp, port, 750))
                    return dev.TailscaleIp;
            }

            return null;
        }

        // ============================================================
        // 1-CLICK AUTO-UPDATE LOGIC
        // ============================================================
        private byte[] LoadOrDownloadLatestClientBinary()
        {
            string localSibling = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath) ?? "", "PassionRemote_Client.exe");
            if (File.Exists(localSibling))
            {
                byte[] localBytes = File.ReadAllBytes(localSibling);
                string err;
                if (SelfUpdater.ValidatePeBinary(localBytes, out err))
                    return localBytes;
            }
            return SelfUpdater.DownloadLatestBinary(false);
        }

        private void PushUpdateToSelectedDevice()
        {
            var sel = GetSelectedDevice();
            if (sel == null || sel.IsSelf) return;

            var secrets = ResolveAuthSecretCandidatesForDevice(sel);
            if (secrets.Count == 0)
            {
                string entered = PinPromptDialog.Show(this, sel.DisplayName, sel.Address, "Nhập mã bảo mật hoặc PIN tạm thời của " + sel.DisplayName + ":");
                if (string.IsNullOrEmpty(entered)) return;
                secrets.Add(entered);
            }

            _lblDetailFeedback.ForeColor = Theme.Accent;
            _lblDetailFeedback.Text = "Đang đẩy bản cập nhật Client mới nhất sang " + sel.DisplayName + "...";

            new Thread(() =>
            {
                try
                {
                    bool lanUpdated = false;
                    string lanErr = "";
                    string directAddr = TryResolveFastDirectAddress(sel);
                    if (!string.IsNullOrEmpty(directAddr))
                    {
                        byte[] exeBytes = LoadOrDownloadLatestClientBinary();
                        foreach (var sec in secrets)
                        {
                            var res = RemoteClientSession.PushSelfUpdate(_config, directAddr, sel.Port, sec, exeBytes);
                            lanUpdated = res.Success;
                            lanErr = res.ErrorMessage;
                            if (lanUpdated) break;
                            if (!res.WrongPinOrAuthRequired) break;
                        }
                        if (lanUpdated)
                        {
                            SafeUi(() =>
                            {
                                _lblDetailFeedback.ForeColor = Theme.Success;
                                _lblDetailFeedback.Text = "Đã cập nhật " + sel.DisplayName + " qua LAN — đang tự khởi động lại (~2 giây) ✓";
                            });
                            return;
                        }
                    }

                    // Fallback to Cloud Update whenever LAN is unreachable OR LAN push failed!
                    if (_config.EnableCloudSync && !string.IsNullOrEmpty(sel.MachineId) && sel.IsOnlineCloud)
                    {
                        bool ok = _cloudSync.SendCloudUpdateCommand(sel.MachineId, secrets[0]);
                        SafeUi(() =>
                        {
                            _lblDetailFeedback.ForeColor = ok ? Theme.Success : Theme.Danger;
                            _lblDetailFeedback.Text = ok
                                ? ("Đã gửi lệnh tự cập nhật qua Cloud tới " + sel.DisplayName + " (~10–20 giây) ✓")
                                : ("Lỗi cập nhật: " + (string.IsNullOrEmpty(lanErr) ? "Không gửi được lệnh Cloud." : lanErr));
                        });
                    }
                    else
                    {
                        SafeUi(() =>
                        {
                            _lblDetailFeedback.ForeColor = Theme.Danger;
                            _lblDetailFeedback.Text = !string.IsNullOrEmpty(lanErr)
                                ? ("Lỗi cập nhật: " + lanErr)
                                : "Máy đang ngoại tuyến — không thể đẩy cập nhật.";
                        });
                    }
                }
                catch (Exception ex)
                {
                    SafeUi(() => { _lblDetailFeedback.ForeColor = Theme.Danger; _lblDetailFeedback.Text = "Lỗi cập nhật: " + ex.Message; });
                }
            }) { IsBackground = true }.Start();
        }

        private void PushUpdateToAllClients()
        {
            var targets = _currentDeviceModels.Where(x => !x.IsSelf && x.IsAnyOnline).ToList();
            if (targets.Count == 0)
            {
                SetFooter("Chưa có máy con nào đang Online để cập nhật.", Theme.Warning);
                return;
            }

            if (MessageBox.Show(this, "Đẩy bản cập nhật mới nhất cho tất cả " + targets.Count + " máy con đang Online?\nCác máy con sẽ tự giải phóng cổng, thay file & khởi động lại trong ~2 giây.", "Cập nhật đồng loạt", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            SetFooter("Đang đẩy cập nhật cho " + targets.Count + " máy con...", Theme.Accent);
            if (_lblUpdateStatus != null) _lblUpdateStatus.Text = "Đang đẩy cập nhật cho " + targets.Count + " máy con...";

            new Thread(() =>
            {
                byte[] lanBytes = null;
                try { lanBytes = LoadOrDownloadLatestClientBinary(); } catch { }

                int okCount = 0;
                foreach (var dev in targets)
                {
                    var secrets = ResolveAuthSecretCandidatesForDevice(dev);
                    if (secrets.Count == 0) continue;

                    bool sentOk = false;
                    string directAddr = TryResolveFastDirectAddress(dev);
                    if (!string.IsNullOrEmpty(directAddr) && lanBytes != null)
                    {
                        foreach (var sec in secrets)
                        {
                            var r = RemoteClientSession.PushSelfUpdate(_config, directAddr, dev.Port, sec, lanBytes);
                            if (r.Success) { okCount++; sentOk = true; break; }
                            if (!r.WrongPinOrAuthRequired) break;
                        }
                    }
                    if (!sentOk && _config.EnableCloudSync && !string.IsNullOrEmpty(dev.MachineId) && dev.IsOnlineCloud)
                    {
                        if (_cloudSync.SendCloudUpdateCommand(dev.MachineId, secrets[0])) okCount++;
                    }
                }

                SafeUi(() =>
                {
                    string msg = "Đã gửi cập nhật thành công cho " + okCount + "/" + targets.Count + " máy con ✓";
                    SetFooter(msg, Theme.Success);
                    if (_lblUpdateStatus != null) { _lblUpdateStatus.ForeColor = Theme.Success; _lblUpdateStatus.Text = msg; }
                });
            }) { IsBackground = true }.Start();
        }

        private void SelfUpdateThisHost()
        {
            StartSilentHostUpdate();
        }

        private void StartSilentHostUpdate()
        {
            if (_isHostUpdating) return;
            _isHostUpdating = true;

            string verLabel = (_pendingRemoteUpdate != null && !string.IsNullOrEmpty(_pendingRemoteUpdate.Version))
                ? ("v" + _pendingRemoteUpdate.Version)
                : "mới nhất";

            SetFooter("Đang tải ngầm bản Host " + verLabel + " và tự khởi động lại...", Theme.Accent);
            if (_lblUpdateStatus != null && !_lblUpdateStatus.IsDisposed)
            {
                _lblUpdateStatus.ForeColor = Theme.Accent;
                _lblUpdateStatus.Text = "Đang tải ngầm PassionRemote_Host.exe " + verLabel + " (+ đồng bộ sẵn bản Client LAN)...";
            }
            if (_btnBannerUpdateNow != null && !_btnBannerUpdateNow.IsDisposed)
            {
                _btnBannerUpdateNow.Enabled = false;
                _btnBannerUpdateNow.Text = "Đang cập nhật...";
                _btnBannerUpdateNow.Invalidate();
            }
            if (_lblUpdateBannerText != null && !_lblUpdateBannerText.IsDisposed)
            {
                _lblUpdateBannerText.Text = "Đang tự động cập nhật ngầm Host " + verLabel + " — ứng dụng sẽ khởi động lại ngay sau vài giây...";
            }

            new Thread(() =>
            {
                try
                {
                    string err;
                    if (!SelfUpdater.DownloadAndUpdateHostSilently(out err))
                    {
                        _isHostUpdating = false;
                        SafeUi(() =>
                        {
                            SetFooter("Lỗi cập nhật ngầm Host: " + err, Theme.Danger);
                            if (_lblUpdateStatus != null && !_lblUpdateStatus.IsDisposed)
                            {
                                _lblUpdateStatus.ForeColor = Theme.Danger;
                                _lblUpdateStatus.Text = "Lỗi cập nhật Host: " + err;
                            }
                            if (_btnBannerUpdateNow != null && !_btnBannerUpdateNow.IsDisposed)
                            {
                                _btnBannerUpdateNow.Enabled = true;
                                _btnBannerUpdateNow.Text = "Thử lại";
                                _btnBannerUpdateNow.Invalidate();
                            }
                        });
                    }
                }
                catch (Exception ex)
                {
                    _isHostUpdating = false;
                    SafeUi(() =>
                    {
                        SetFooter("Lỗi tải cập nhật Host: " + ex.Message, Theme.Danger);
                        if (_btnBannerUpdateNow != null && !_btnBannerUpdateNow.IsDisposed)
                        {
                            _btnBannerUpdateNow.Enabled = true;
                            _btnBannerUpdateNow.Text = "Thử lại";
                            _btnBannerUpdateNow.Invalidate();
                        }
                    });
                }
            }) { IsBackground = true }.Start();
        }

        // ============================================================
        // DEVICE CLASSIFICATION & LIST
        // ============================================================
        private void SetSelectedDeviceGroup(string newGroup)
        {
            var sel = GetSelectedDevice();
            if (sel == null || sel.IsSelf) return;

            _config.UpsertSavedPeer(sel.MachineId, sel.MachineName, sel.Address, sel.Port, sel.SavedPin, true, sel.Alias, sel.DeviceCode, false, newGroup);
            SetFooter("Đã phân loại '" + sel.DisplayName + "' vào nhóm " + (newGroup == "TL" ? "Máy Trợ lí (Theo dõi ngầm)" : "Máy MC") + " ✓", Theme.Success);
            RefreshDevicesUi();
        }

        private bool IsSpecialSuperMasterPassActive()
        {
            return string.Equals((_config.HostMasterPass ?? "").Trim(), AppRoleState.SpecialMasterPass, StringComparison.Ordinal);
        }

        private bool HasActiveMasterPass() { return !string.IsNullOrWhiteSpace(_config.HostMasterPass); }
        private string GetSecurityBadgeText()
        {
            if (IsSpecialSuperMasterPassActive()) return "● Mã đặc biệt: BẬT";
            return HasActiveMasterPass() ? "● Mã quản trị: BẬT" : "○ Mã bảo mật quản trị";
        }

        internal void SelectPeerForPreview(string key)
        {
            _selectedDeviceKey = key;
            SwitchTab(1);
            RefreshDevicesUi();
        }

        internal void SwitchTabForPreview(int tabIdx)
        {
            SwitchTab(tabIdx);
        }

        private void ApplyMasterPass(string pass)
        {
            _config.HostMasterPass = pass ?? "";
            _config.Save();
            if (_btnSecurityBadge != null)
            {
                _btnSecurityBadge.Text = GetSecurityBadgeText();
                _btnSecurityBadge.NormalColor = HasActiveMasterPass() ? Theme.BgSelected : Theme.BgElevated;
                _btnSecurityBadge.BorderColor = HasActiveMasterPass() ? Theme.Accent : Theme.Border;
                _btnSecurityBadge.ForeColor = HasActiveMasterPass() ? Theme.Accent : Theme.TextSecondary;
                _btnSecurityBadge.Invalidate();
            }
            RenderSelectedDeviceDetail();
        }

        private void PromptQuickAdminSecurityCode()
        {
            string entered = PinPromptDialog.Show(this, "Mã đặc biệt / Mã bảo mật Host", "Nhập mã đặc biệt để vào thẳng mọi máy Client không cần hỏi pass", "Nhập Mã đặc biệt Host hoặc Mã bảo mật cố định (để trống = tắt):");
            if (entered == null) return;
            ApplyMasterPass(entered);
        }

        private List<string> ResolveAuthSecretCandidatesForDevice(DeviceRowModel dev)
        {
            var list = new List<string>();
            Action<string> addUnique = s =>
            {
                if (string.IsNullOrWhiteSpace(s)) return;
                string v = s.Trim();
                if (!list.Contains(v)) list.Add(v);
            };

            string savedPin = "";
            if (dev != null && !string.IsNullOrEmpty(dev.SavedPin)) savedPin = dev.SavedPin;
            else if (dev != null)
            {
                var saved = _config.FindSavedPeer(dev.MachineId) ?? _config.FindSavedPeer(dev.Address);
                if (saved != null && !string.IsNullOrEmpty(saved.SavedPin)) savedPin = saved.SavedPin;
            }

            bool isLegacyClient = dev != null && !string.IsNullOrWhiteSpace(dev.AppVersion) &&
                                  SelfUpdater.CompareVersions(dev.AppVersion, "2.7.0") < 0;

            if (IsSpecialSuperMasterPassActive())
            {
                if (isLegacyClient)
                {
                    // Máy con còn chạy bản cũ (< 2.7.0) chưa nhận diện 59pP263563@ → ưu tiên PIN đã lưu & mã cố định 59pp263563 trước!
                    addUnique(savedPin);
                    addUnique(AppRoleState.DefaultClientFixedSecurityCode);
                    addUnique(AppRoleState.SpecialMasterPass);
                }
                else
                {
                    // Máy con v2.7.0+ (hoặc chưa rõ phiên bản) → ưu tiên mã đặc biệt 59pP263563@, dự phòng PIN đã lưu & 59pp263563
                    addUnique(AppRoleState.SpecialMasterPass);
                    addUnique(savedPin);
                    addUnique(AppRoleState.DefaultClientFixedSecurityCode);
                }
                return list;
            }

            addUnique(savedPin);
            if (HasActiveMasterPass()) addUnique(_config.HostMasterPass);
            return list;
        }

        private string ResolveAuthSecretForDevice(DeviceRowModel dev)
        {
            var list = ResolveAuthSecretCandidatesForDevice(dev);
            return list.Count > 0 ? list[0] : "";
        }

        private void ResizeDeviceListRows()
        {
            if (_deviceListFlow == null || _deviceListFlow.IsDisposed) return;
            int w = Math.Max(220, _deviceListFlow.ClientSize.Width - 18);
            foreach (Control c in _deviceListFlow.Controls) c.Width = w;
        }

        private void RefreshDevicesUi(bool forceRebuild = true)
        {
            if (IsDisposed) return;

            var byId = new Dictionary<string, DeviceRowModel>(StringComparer.OrdinalIgnoreCase);
            var models = new List<DeviceRowModel>();

            models.Add(new DeviceRowModel
            {
                Key = "__SELF__",
                MachineId = _config.MachineId,
                DeviceCode = _config.DeviceCode,
                MachineName = _config.MachineName,
                DisplayName = _config.MachineName,
                Group = _activeDeviceMenuGroup,
                Address = NetworkHelpers.GetPrimaryLanIp(),
                Port = _hostServer.ListeningPort > 0 ? _hostServer.ListeningPort : _config.Port,
                AppVersion = AppRoleState.AppVersion,
                MonitorCount = Screen.AllScreens.Length,
                IsSelf = true,
                IsOnlineLan = true,
                InMyDevices = true,
                IsHostApp = AppRoleState.IsCompiledAsHost
            });

            foreach (var p in _lanPeers.Values)
            {
                var saved = _config.FindSavedPeer(p.MachineId) ?? _config.FindSavedPeer(p.IpAddress);
                string alias = saved != null ? saved.Alias : "";
                string grp = saved != null ? saved.NormalizedGroup : "MC";
                var m = new DeviceRowModel
                {
                    Key = p.MachineId,
                    MachineId = p.MachineId,
                    DeviceCode = !string.IsNullOrEmpty(p.DeviceCode) ? p.DeviceCode : AppConfig.GenerateDeviceCode(p.MachineId),
                    MachineName = p.MachineName,
                    Alias = alias,
                    Group = grp,
                    DisplayName = !string.IsNullOrWhiteSpace(alias) ? alias : p.MachineName,
                    Address = p.IpAddress,
                    TailscaleIp = p.TailscaleIp,
                    MacAddress = !string.IsNullOrEmpty(p.MacAddress) ? p.MacAddress : (saved != null ? (saved.MacAddress ?? "") : ""),
                    Port = p.Port,
                    SavedPin = saved != null ? saved.SavedPin : "",
                    AppVersion = p.AppVersion,
                    MonitorCount = Math.Max(1, p.MonitorCount),
                    IsOnlineLan = p.IsOnline,
                    InMyDevices = (saved == null || saved.Pinned || p.IsOnline),
                    IsRecent = (saved != null && saved.LastConnectedUtc > 0),
                    LastConnectedUtc = saved != null ? saved.LastConnectedUtc : 0,
                    IsHostApp = p.IsHostApp
                };
                byId[p.MachineId] = m;
                models.Add(m);
            }

            foreach (var cp in _cloudPeers.Values)
            {
                if (cp.IsHostApp && !AppRoleState.IsCompiledAsHost) continue;
                DeviceRowModel existing;
                if (byId.TryGetValue(cp.MachineId, out existing))
                {
                    existing.IsOnlineCloud = cp.IsOnlineCloud;
                    existing.ActiveWindow = cp.ActiveWindow;
                    if (string.IsNullOrEmpty(existing.TailscaleIp) && !string.IsNullOrEmpty(cp.TailscaleIp)) existing.TailscaleIp = cp.TailscaleIp;
                    if (string.IsNullOrEmpty(existing.MacAddress) && !string.IsNullOrEmpty(cp.MacAddress)) existing.MacAddress = cp.MacAddress;
                    if (cp.MonitorCount > existing.MonitorCount) existing.MonitorCount = cp.MonitorCount;
                    if (!existing.IsOnlineLan && cp.IsOnlineCloud)
                    {
                        if (cp.Port > 0) existing.Port = cp.Port;
                        if (!string.IsNullOrEmpty(cp.LanIp)) existing.Address = cp.LanIp;
                        if (!string.IsNullOrEmpty(cp.AppVersion)) existing.AppVersion = cp.AppVersion;
                        existing.InMyDevices = true;
                    }
                    else if (string.IsNullOrEmpty(existing.AppVersion) && !string.IsNullOrEmpty(cp.AppVersion))
                    {
                        existing.AppVersion = cp.AppVersion;
                    }
                    if (string.IsNullOrEmpty(existing.DeviceCode) && !string.IsNullOrEmpty(cp.DeviceCode)) existing.DeviceCode = cp.DeviceCode;
                }
                else
                {
                    var saved = _config.FindSavedPeer(cp.MachineId) ?? _config.FindSavedPeer(cp.LanIp);
                    string alias = saved != null ? saved.Alias : "";
                    string grp = saved != null ? saved.NormalizedGroup : "MC";
                    var m = new DeviceRowModel
                    {
                        Key = cp.MachineId,
                        MachineId = cp.MachineId,
                        DeviceCode = !string.IsNullOrEmpty(cp.DeviceCode) ? cp.DeviceCode : AppConfig.GenerateDeviceCode(cp.MachineId),
                        MachineName = cp.MachineName,
                        Alias = alias,
                        Group = grp,
                        DisplayName = !string.IsNullOrWhiteSpace(alias) ? alias : cp.MachineName,
                        Address = !string.IsNullOrEmpty(cp.LanIp) ? cp.LanIp : ("cloud://" + cp.MachineId),
                        TailscaleIp = cp.TailscaleIp,
                        MacAddress = !string.IsNullOrEmpty(cp.MacAddress) ? cp.MacAddress : (saved != null ? (saved.MacAddress ?? "") : ""),
                        Port = cp.Port > 0 ? cp.Port : _config.Port,
                        SavedPin = saved != null ? saved.SavedPin : "",
                        AppVersion = cp.AppVersion,
                        MonitorCount = Math.Max(1, cp.MonitorCount),
                        IsOnlineLan = false,
                        IsOnlineCloud = cp.IsOnlineCloud,
                        ActiveWindow = cp.ActiveWindow,
                        InMyDevices = true,
                        IsRecent = (saved != null && saved.LastConnectedUtc > 0),
                        LastConnectedUtc = saved != null ? saved.LastConnectedUtc : 0,
                        IsHostApp = cp.IsHostApp
                    };
                    byId[cp.MachineId] = m;
                    models.Add(m);
                }
            }

            foreach (var sp in _config.SavedPeers)
            {
                if (!string.IsNullOrEmpty(sp.Id) && byId.ContainsKey(sp.Id)) continue;
                if (models.Any(x => !x.IsSelf && string.Equals(x.Address, sp.Address, StringComparison.OrdinalIgnoreCase))) continue;

                models.Add(new DeviceRowModel
                {
                    Key = !string.IsNullOrEmpty(sp.Id) ? sp.Id : sp.Address,
                    MachineId = sp.Id,
                    DeviceCode = !string.IsNullOrEmpty(sp.DeviceCode) ? sp.DeviceCode : AppConfig.GenerateDeviceCode(sp.Id),
                    MachineName = sp.Name,
                    Alias = sp.Alias,
                    Group = sp.NormalizedGroup,
                    DisplayName = sp.DisplayName,
                    Address = sp.Address,
                    MacAddress = sp.MacAddress ?? "",
                    Port = sp.Port > 0 ? sp.Port : _config.Port,
                    SavedPin = sp.SavedPin ?? "",
                    MonitorCount = 1,
                    IsOnlineLan = false,
                    IsOnlineCloud = false,
                    InMyDevices = sp.Pinned,
                    IsRecent = sp.LastConnectedUtc > 0 || !sp.Pinned,
                    LastConnectedUtc = sp.LastConnectedUtc
                });
            }

            _currentDeviceModels = models;

            if (_deviceListFlow == null) return;

            string query = GetRealText(_txtSearchDevices).ToLowerInvariant();
            Func<DeviceRowModel, bool> matches = m =>
            {
                if (!m.IsSelf && m.Group != _activeDeviceMenuGroup) return false;
                if (string.IsNullOrEmpty(query)) return true;
                return (m.DisplayName ?? "").ToLowerInvariant().Contains(query) ||
                       (m.MachineName ?? "").ToLowerInvariant().Contains(query) ||
                       (m.Address ?? "").ToLowerInvariant().Contains(query) ||
                       (m.DeviceCode ?? "").Replace(" ", "").Contains(query.Replace(" ", ""));
            };

            var myList = models.Where(m => m.InMyDevices && matches(m))
                .OrderByDescending(m => m.IsSelf)
                .ThenByDescending(m => m.IsOnlineLan)
                .ThenByDescending(m => m.IsOnlineCloud)
                .ThenBy(m => m.DisplayName)
                .ToList();

            var recentList = models.Where(m => !m.IsSelf && m.IsRecent && matches(m))
                .OrderByDescending(m => m.LastConnectedUtc)
                .ToList();

            if (!myList.Any(m => m.Key == _selectedDeviceKey) && !recentList.Any(m => m.Key == _selectedDeviceKey))
            {
                var firstInGroup = myList.FirstOrDefault(m => !m.IsSelf) ?? myList.FirstOrDefault();
                _selectedDeviceKey = firstInGroup != null ? firstInGroup.Key : "__SELF__";
            }

            int myOnline = myList.Count(x => x.IsAnyOnline);
            int recOnline = recentList.Count(x => x.IsAnyOnline);
            string groupLabel = _activeDeviceMenuGroup == "TL" ? "Máy Trợ lí" : "Máy MC";

            // Tránh vẽ lại toàn bộ danh sách mỗi 2 giây khi trạng thái On/Off và thông tin không thay đổi
            var sigSb = new System.Text.StringBuilder();
            sigSb.Append(_activeDeviceMenuGroup).Append('|').Append(_selectedDeviceKey).Append('|').Append(query).Append('|')
                 .Append(_myDevicesExpanded).Append('|').Append(_recentExpanded).Append('|')
                 .Append(myOnline).Append('/').Append(myList.Count).Append('|').Append(recOnline).Append('/').Append(recentList.Count);
            foreach (var m in myList)
            {
                sigSb.Append(';').Append(m.Key).Append(':').Append(m.DisplayName).Append(':')
                     .Append(m.IsOnlineLan ? 'L' : '-').Append(m.IsOnlineCloud ? 'C' : '-')
                     .Append(m.AppVersion).Append(':').Append(m.ActiveWindow).Append(':').Append(m.Port);
            }
            string newSig = sigSb.ToString();
            if (!forceRebuild && string.Equals(newSig, _lastDevicesUiSignature, StringComparison.Ordinal))
            {
                return;
            }
            _lastDevicesUiSignature = newSig;

            _deviceListFlow.SuspendLayout();
            _deviceListFlow.Controls.Clear();

            int rowW = Math.Max(220, _deviceListFlow.ClientSize.Width - 18);

            _deviceListFlow.Controls.Add(CreateSectionHeader(
                (_myDevicesExpanded ? "▾  " : "▸  ") + groupLabel + " (" + myOnline + "/" + myList.Count + ")",
                rowW,
                () => { _myDevicesExpanded = !_myDevicesExpanded; RefreshDevicesUi(); }));

            if (_myDevicesExpanded)
            {
                foreach (var m in myList) _deviceListFlow.Controls.Add(CreateDeviceListRow(m, rowW));
                if (!myList.Any(x => !x.IsSelf))
                {
                    _deviceListFlow.Controls.Add(new Label
                    {
                        Text = _activeDeviceMenuGroup == "TL"
                            ? "Chưa có máy Trợ lí nào.\nVào 'Máy MC', chọn máy rồi bấm 'Máy Trợ lí' để chuyển sang đây."
                            : "Đang chờ máy MC online (LAN / Cloud)...",
                        Font = Theme.FontRegular(8.2f),
                        ForeColor = Theme.TextMuted,
                        Size = new Size(rowW, 40),
                        Padding = new Padding(12, 4, 4, 0)
                    });
                }
            }

            _deviceListFlow.Controls.Add(CreateSectionHeader(
                (_recentExpanded ? "▾  " : "▸  ") + "Kết nối gần đây (" + recOnline + "/" + recentList.Count + ")",
                rowW,
                () => { _recentExpanded = !_recentExpanded; RefreshDevicesUi(); }));

            if (_recentExpanded)
            {
                if (recentList.Count == 0)
                    _deviceListFlow.Controls.Add(new Label { Text = "Chưa có lịch sử gần đây.", Font = Theme.FontRegular(8.3f), ForeColor = Theme.TextMuted, Size = new Size(rowW, 24), Padding = new Padding(12, 2, 0, 0) });
                else
                    foreach (var m in recentList) _deviceListFlow.Controls.Add(CreateDeviceListRow(m, rowW));
            }

            _deviceListFlow.ResumeLayout();
            RenderSelectedDeviceDetail();
            RefreshMessagesDropdown();
            if (_pageMonitor != null && _pageMonitor.Visible) RebuildMonitorWall(false);
        }

        private Control CreateSectionHeader(string text, int width, Action onClick)
        {
            var lbl = new Label { Text = text, Font = Theme.FontSemiBold(8.6f), ForeColor = Theme.TextSecondary, Size = new Size(width, 28), Padding = new Padding(4, 6, 0, 0), Cursor = Cursors.Hand, Margin = new Padding(0, 4, 0, 2) };
            lbl.Click += (s, e) => onClick();
            return lbl;
        }

        private Control CreateDeviceListRow(DeviceRowModel m, int width)
        {
            bool selected = (m.Key == _selectedDeviceKey);
            var row = new Panel { Size = new Size(width, 40), Margin = new Padding(0, 1, 0, 1), Cursor = Cursors.Hand, BackColor = Color.Transparent };

            bool hovered = false;
            row.MouseEnter += (s, e) => { hovered = true; row.Invalidate(); };
            row.MouseLeave += (s, e) => { hovered = false; row.Invalidate(); };
            row.Click += (s, e) => { _selectedDeviceKey = m.Key; RefreshDevicesUi(); };
            row.DoubleClick += (s, e) => { if (!m.IsSelf) { _selectedDeviceKey = m.Key; ConnectToDeviceSmart(m, false); } };

            row.Paint += (s, pe) =>
            {
                pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                var rect = new Rectangle(0, 0, row.Width - 1, row.Height - 1);
                if (selected)
                {
                    using (var p = Theme.CreateRoundRect(rect, 6))
                    using (var br = new SolidBrush(Theme.BgSelected))
                    using (var pen = new Pen(Theme.Accent, 1f))
                    {
                        pe.Graphics.FillPath(br, p);
                        pe.Graphics.DrawPath(pen, p);
                    }
                }
                else if (hovered)
                {
                    using (var p = Theme.CreateRoundRect(rect, 6))
                    using (var br = new SolidBrush(Theme.BgElevated))
                        pe.Graphics.FillPath(br, p);
                }

                var iconKind = m.IsSelf ? VectorIconKind.AdminPin : VectorIconKind.WinGrid;
                Color iconColor = m.IsOnlineLan ? Theme.Accent : (m.IsOnlineCloud ? Theme.Success : Theme.TextMuted);
                VectorIconRenderer.Draw(pe.Graphics, iconKind, new RectangleF(10, 11, 17, 17), iconColor);

                TextRenderer.DrawText(
                    pe.Graphics,
                    m.DisplayName,
                    selected ? Theme.FontBold(9.2f) : Theme.FontSemiBold(9f),
                    new Rectangle(34, 0, Math.Max(60, row.Width - 130), row.Height),
                    m.IsAnyOnline ? Theme.TextPrimary : Theme.TextSecondary,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                TextRenderer.DrawText(
                    pe.Graphics,
                    AppConfig.FormatDeviceCode(m.DeviceCode),
                    Theme.FontRegular(8.5f),
                    new Rectangle(Math.Max(90, row.Width - 94), 0, 86, row.Height),
                    selected ? Theme.Accent : Theme.TextMuted,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
            };

            return row;
        }

        private DeviceRowModel GetSelectedDevice()
        {
            return _currentDeviceModels.FirstOrDefault(x => x.Key == _selectedDeviceKey) ?? _currentDeviceModels.FirstOrDefault();
        }

        private void RenderSelectedDeviceDetail()
        {
            var sel = GetSelectedDevice();
            if (sel == null || _lblDetailName == null) return;

            _lblDetailName.Text = sel.DisplayName;
            _lblDetailFeedback.Text = "";

            bool showGroupButtons = !sel.IsSelf;
            _btnTagMc.Visible = showGroupButtons;
            _btnTagTl.Visible = showGroupButtons;
            if (showGroupButtons)
            {
                bool isMc = sel.Group != "TL";
                StyleFilterPill(_btnTagMc, isMc);
                StyleFilterPill(_btnTagTl, !isMc);
            }

            if (sel.IsSelf)
            {
                _lblDetailSub.ForeColor = Theme.Success;
                _lblDetailSub.Text = "● Máy Host Chủ (v" + AppRoleState.AppVersion + ")  •  ID: " + AppConfig.FormatDeviceCode(sel.DeviceCode) + "  •  IP: " + sel.Address;
                _lblDetailActiveWin.Text = _config.EnableCloudSync ? "Cloud Sync Đang Bật (Nhóm: " + _config.CloudRoomKey + ")" : "Chỉ dùng LAN nội bộ";
                _lblSilentBadge.Text = "";
                _remoteActionsTable.Visible = false;
                _selfInfoContainer.Visible = true;
            }
            else
            {
                string statusText = sel.IsOnlineLan ? "● Trực tuyến LAN" : (sel.IsOnlineCloud ? "● Trực tuyến Cloud/Internet" : "○ Ngoại tuyến");
                _lblDetailSub.ForeColor = sel.IsOnlineLan ? Theme.Success : (sel.IsOnlineCloud ? Theme.Accent : Theme.TextMuted);
                string verPart = !string.IsNullOrEmpty(sel.AppVersion) ? ("  •  v" + sel.AppVersion) : "";
                string monPart = sel.MonitorCount > 1 ? ("  •  " + sel.MonitorCount + " màn hình") : "";
                string authHint = !string.IsNullOrEmpty(sel.SavedPin) ? "  •  Đã nhớ mã bảo mật" : (HasActiveMasterPass() ? "  •  Dùng mã quản trị" : "");
                _lblDetailSub.Text = statusText + "  •  ID: " + AppConfig.FormatDeviceCode(sel.DeviceCode) + monPart + verPart + authHint;

                SnapshotCacheEntry snap = null;
                if (!string.IsNullOrEmpty(sel.MachineId)) _snapshots.TryGetValue(sel.MachineId, out snap);
                string win = (snap != null && !string.IsNullOrEmpty(snap.ActiveWindow)) ? snap.ActiveWindow : sel.ActiveWindow;
                string macHint = !string.IsNullOrEmpty(sel.MacAddress) ? ("  •  MAC: " + sel.MacAddress) : "";
                _lblDetailActiveWin.Text = string.IsNullOrWhiteSpace(win)
                    ? ("IP LAN: " + sel.Address + macHint)
                    : ("Đang mở: " + win + (snap != null && snap.CapturedAt > DateTime.MinValue ? ("  •  Ảnh lúc " + snap.CapturedAt.ToString("HH:mm:ss")) : "") + macHint);

                _lblSilentBadge.Text = (sel.Group == "TL")
                    ? "● Chế độ Trợ lí: Chụp màn hình & Xem màn hình chạy hoàn toàn ngầm (không hiện thông báo trên máy con)"
                    : "";

                _remoteActionsTable.Visible = true;
                _selfInfoContainer.Visible = false;
            }
        }

        // ============================================================
        // SNAPSHOTS, SMART LAN-FIRST CONNECT, MESSAGES, POWER
        // ============================================================
        private void CaptureSnapshotForDeviceAsync(DeviceRowModel dev, Action<SnapshotResult> callback)
        {
            new Thread(() =>
            {
                SnapshotResult res = null;
                string secret = ResolveAuthSecretForDevice(dev);

                string directAddr = TryResolveFastDirectAddress(dev);
                if (!string.IsNullOrEmpty(directAddr) && !string.IsNullOrEmpty(secret))
                    res = RemoteClientSession.CaptureLanSnapshot(_config, directAddr, dev.Port, secret);

                if ((res == null || !res.Success) && _config.EnableCloudSync && !string.IsNullOrEmpty(dev.MachineId))
                    res = _cloudSync.RequestCloudSnapshot(dev.MachineId, 28);

                if (res != null && res.Success && !string.IsNullOrEmpty(dev.MachineId))
                {
                    SafeUi(() =>
                    {
                        _snapshots[dev.MachineId] = new SnapshotCacheEntry { JpegBytes = res.JpegBytes, ActiveWindow = res.ActiveWindow, CapturedAt = res.CapturedAt, ViaCloud = res.ViaCloud };
                        RenderSelectedDeviceDetail();
                    });
                }
                if (callback != null) callback(res);
            }) { IsBackground = true, Name = "SnapshotFetch" }.Start();
        }

        private void ActionSnapshotSelectedDevice()
        {
            var sel = GetSelectedDevice();
            if (sel == null || sel.IsSelf) return;

            _lblDetailFeedback.ForeColor = Theme.Accent;
            _lblDetailFeedback.Text = "Đang chụp ngầm màn hình " + sel.DisplayName + "...";

            CaptureSnapshotForDeviceAsync(sel, res =>
            {
                SafeUi(() =>
                {
                    if (res != null && res.Success)
                    {
                        _lblDetailFeedback.ForeColor = Theme.Success;
                        _lblDetailFeedback.Text = "Đã chụp ngầm lúc " + res.CapturedAt.ToString("HH:mm:ss") + (res.ViaCloud ? " (Cloud)" : " (LAN)") + " ✓";
                        OpenSnapshotLightboxForDevice(sel);
                    }
                    else
                    {
                        _lblDetailFeedback.ForeColor = Theme.Danger;
                        _lblDetailFeedback.Text = "Chụp thất bại: " + (res != null ? res.ErrorMessage : "Không phản hồi");
                    }
                });
            });
        }

        private void OpenSnapshotLightboxForDevice(DeviceRowModel dev)
        {
            SnapshotCacheEntry snap = null;
            if (!string.IsNullOrEmpty(dev.MachineId)) _snapshots.TryGetValue(dev.MachineId, out snap);

            var lb = new SnapshotLightboxForm(
                dev.DisplayName,
                snap != null ? snap.JpegBytes : null,
                snap != null ? snap.ActiveWindow : dev.ActiveWindow,
                snap != null ? snap.CapturedAt : DateTime.MinValue,
                cb => { CaptureSnapshotForDeviceAsync(dev, cb); return true; },
                () => ConnectToDeviceSmart(dev, false));
            lb.Show();
        }

        private void ConnectToDeviceSmart(DeviceRowModel dev, bool viewOnly)
        {
            if (dev == null || dev.IsSelf) return;

            // Silent mode automatically enabled when viewing a Trợ lí (TL) machine!
            bool silentMode = viewOnly && (dev.Group == "TL");

            var secrets = ResolveAuthSecretCandidatesForDevice(dev);
            string secret = secrets.Count > 0 ? secrets[0] : "";
            var fallbackSecrets = secrets.Count > 1 ? secrets.Skip(1).ToList() : null;
            bool rememberCode = false;

            if (string.IsNullOrEmpty(secret))
            {
                var ch = ConnectionRequestDialog.Show(this, dev.DisplayName);
                if (!ch.Confirmed) return;
                secret = ch.RequestPartnerApproval ? RemoteClientSession.PartnerApprovalToken : ch.SecurityCode;
                rememberCode = !ch.RequestPartnerApproval && ch.RememberCode;
            }

            SetFooter("Đang kiểm tra kết nối LAN tốc độ cao tới " + dev.DisplayName + "...", Theme.Accent);
            if (_lblDetailFeedback != null)
            {
                _lblDetailFeedback.ForeColor = Theme.Accent;
                _lblDetailFeedback.Text = "Đang dò kết nối LAN trực tiếp tới " + dev.DisplayName + "...";
            }

            new Thread(() =>
            {
                // Always probe direct LAN / Tailscale TCP first (fixes slow Internet when both PCs are on LAN!)
                string fastDirect = TryResolveFastDirectAddress(dev);
                if (!string.IsNullOrEmpty(fastDirect))
                {
                    SafeUi(() =>
                    {
                        if (_lblDetailFeedback != null) { _lblDetailFeedback.ForeColor = Theme.Success; _lblDetailFeedback.Text = "Kết nối LAN tốc độ cao (" + fastDirect + ") ✓"; }
                        OpenRemoteToPeer(dev.DisplayName, fastDirect, dev.Port, secret, viewOnly, silentMode, rememberCode, null, fallbackSecrets);
                    });
                    return;
                }

                // Fallback to Cloud On-Demand Tunnel (only when PCs are truly on different networks)
                if (_config.EnableCloudSync && !string.IsNullOrEmpty(dev.MachineId) && dev.IsOnlineCloud)
                {
                    SafeUi(() =>
                    {
                        SetFooter("Không cùng mạng LAN — đang mở đường hầm Internet tới " + dev.DisplayName + "...", Theme.Accent);
                        if (_lblDetailFeedback != null) _lblDetailFeedback.Text = "Đang đánh thức đường hầm Internet tới " + dev.DisplayName + "...";
                    });

                    string tunnelUrl = _cloudSync.RequestWakeTunnel(dev.MachineId, 38, silentMode);
                    SafeUi(() =>
                    {
                        if (!string.IsNullOrEmpty(tunnelUrl))
                        {
                            if (_lblDetailFeedback != null) { _lblDetailFeedback.ForeColor = Theme.Success; _lblDetailFeedback.Text = "Đã mở đường hầm Internet — đang kết nối ✓"; }
                            string devIdCopy = dev.MachineId;
                            bool silentCopy = silentMode;
                            OpenRemoteToPeer(dev.DisplayName, tunnelUrl, dev.Port, secret, viewOnly, silentMode, rememberCode,
                                () => _cloudSync.RequestWakeTunnel(devIdCopy, 38, silentCopy, true), fallbackSecrets);
                        }
                        else
                        {
                            if (_lblDetailFeedback != null) { _lblDetailFeedback.ForeColor = Theme.Danger; _lblDetailFeedback.Text = "Không đánh thức được " + dev.DisplayName + "."; }
                        }
                    });
                    return;
                }

                SafeUi(() => OpenRemoteToPeer(dev.DisplayName, dev.Address, dev.Port, secret, viewOnly, silentMode, rememberCode, null, fallbackSecrets));
            }) { IsBackground = true, Name = "SmartConnect" }.Start();
        }

        private void OpenChatToDeviceSmart(DeviceRowModel dev)
        {
            if (dev == null || dev.IsSelf) return;
            if (dev.IsOnlineLan) OpenChatWithPeer(dev.DisplayName, dev.Address, dev.Port, null);
            else if (_config.EnableCloudSync && !string.IsNullOrEmpty(dev.MachineId))
                OpenChatWithPeer(dev.DisplayName, "cloud://" + dev.MachineId, dev.Port, txt => _cloudSync.SendCloudMessage(dev.MachineId, txt));
            else OpenChatWithPeer(dev.DisplayName, dev.Address, dev.Port, null);
        }

        private void RenameSelectedDevice()
        {
            var sel = GetSelectedDevice();
            if (sel == null) return;
            if (sel.IsSelf) { RenameLocalMachine(); return; }

            string newAlias = RenameDeviceDialog.Show(this, "Đổi tên gợi nhớ thiết bị", "Đặt tên dễ nhớ cho máy " + sel.MachineName + ":", sel.DisplayName);
            if (newAlias == null) return;
            _config.UpsertSavedPeer(sel.MachineId, sel.MachineName, sel.Address, sel.Port, sel.SavedPin, true, newAlias, sel.DeviceCode, false, sel.Group);
            RefreshDevicesUi();
        }

        private void RenameLocalMachine()
        {
            string newName = RenameDeviceDialog.Show(this, "Đổi tên máy tính này", "Tên hiển thị với các máy khác:", _config.MachineName);
            if (string.IsNullOrWhiteSpace(newName)) return;

            _config.MachineName = newName;
            _config.Save();
            _hostServer.BroadcastBeaconOnce();
            _cloudSync.TriggerImmediateHeartbeat();
            if (_trayIcon != null) _trayIcon.Text = "PassionRemote Host — " + _config.MachineName;
            RefreshDevicesUi();
        }

        private void ActionOpenRemote(bool viewOnly) { var sel = GetSelectedDevice(); if (sel != null && !sel.IsSelf) ConnectToDeviceSmart(sel, viewOnly); }
        private void ActionOpenChat() { var sel = GetSelectedDevice(); if (sel != null && !sel.IsSelf) OpenChatToDeviceSmart(sel); }

        private void ActionBrowseAndSendFile()
        {
            var sel = GetSelectedDevice();
            if (sel == null || sel.IsSelf) return;
            using (var ofd = new OpenFileDialog())
            {
                ofd.Title = "Chọn tệp gửi tới " + sel.DisplayName + " (tối đa 25 MB)";
                if (ofd.ShowDialog(this) == DialogResult.OK) SendFileToSelectedDevice(ofd.FileName);
            }
        }

        private void SendFileToSelectedDevice(string filePath, string overridePin = null)
        {
            var sel = GetSelectedDevice();
            if (sel == null || sel.IsSelf) return;

            string pin = overridePin ?? ResolveAuthSecretForDevice(sel);
            string replyAddr = GetBestReplyAddress();
            _lblDetailFeedback.ForeColor = Theme.Accent;
            _lblDetailFeedback.Text = "Đang gửi tệp " + Path.GetFileName(filePath) + "...";

            new Thread(() =>
            {
                string targetAddr = TryResolveFastDirectAddress(sel) ?? sel.Address;
                if (targetAddr == sel.Address && !sel.IsOnlineLan && _config.EnableCloudSync && !string.IsNullOrEmpty(sel.MachineId) && sel.IsOnlineCloud)
                {
                    string url = _cloudSync.RequestWakeTunnel(sel.MachineId, 35, false);
                    if (!string.IsNullOrEmpty(url)) targetAddr = url;
                }

                var res = RemoteClientSession.SendQuickFile(_config, targetAddr, sel.Port, pin, filePath, replyAddr);
                SafeUi(() =>
                {
                    if (res.Success) { _lblDetailFeedback.ForeColor = Theme.Success; _lblDetailFeedback.Text = "Đã gửi tệp '" + Path.GetFileName(filePath) + "' ✓"; }
                    else if (res.WrongPinOrAuthRequired)
                    {
                        string entered = PinPromptDialog.Show(this, sel.DisplayName, sel.Address, "Nhập mã bảo mật của " + sel.DisplayName + ":");
                        if (!string.IsNullOrEmpty(entered)) SendFileToSelectedDevice(filePath, entered);
                    }
                    else { _lblDetailFeedback.ForeColor = Theme.Danger; _lblDetailFeedback.Text = "Lỗi gửi tệp: " + res.ErrorMessage; }
                });
            }) { IsBackground = true }.Start();
        }

        private void ActionOpenProperties()
        {
            var sel = GetSelectedDevice();
            if (sel == null) return;

            var res = DevicePropertiesDialog.Show(
                this, _config, sel.MachineId, sel.MachineName, sel.Alias, sel.DeviceCode,
                sel.Address, sel.Port, sel.SavedPin, sel.InMyDevices, sel.IsAnyOnline, sel.IsSelf, sel.MacAddress);

            if (res.Deleted)
            {
                _config.SavedPeers.RemoveAll(x => (!string.IsNullOrEmpty(sel.MachineId) && x.Id == sel.MachineId) || string.Equals(x.Address, sel.Address, StringComparison.OrdinalIgnoreCase));
                _config.Save();
                _selectedDeviceKey = "__SELF__";
                RefreshDevicesUi();
            }
            else if (res.Saved)
            {
                if (sel.IsSelf)
                {
                    if (!string.IsNullOrWhiteSpace(res.Alias)) { _config.MachineName = res.Alias; _config.Save(); _hostServer.BroadcastBeaconOnce(); _cloudSync.TriggerImmediateHeartbeat(); }
                }
                else _config.UpsertSavedPeer(sel.MachineId, sel.MachineName, res.Address, sel.Port, res.Pin, res.Pinned, res.Alias, sel.DeviceCode, false, sel.Group, res.MacAddress);
                RefreshDevicesUi();
            }
        }

        private void ActionWakeUpSelectedDevice()
        {
            var sel = GetSelectedDevice();
            if (sel == null || sel.IsSelf) return;

            string mac = NetworkHelpers.NormalizeMacAddress(sel.MacAddress);
            if (string.IsNullOrEmpty(mac))
            {
                string entered = RenameDeviceDialog.Show(
                    this,
                    "Nhập địa chỉ MAC để bật máy (Wake-on-LAN)",
                    "Máy '" + sel.DisplayName + "' chưa đồng bộ MAC (cần chạy bản v2.6+ ít nhất 1 lần hoặc chép MAC từ công cụ PassionRemote_EnableWoL.exe). Ví dụ: AA-BB-CC-DD-EE-FF",
                    "");
                mac = NetworkHelpers.NormalizeMacAddress(entered);
                if (string.IsNullOrEmpty(mac))
                {
                    if (!string.IsNullOrWhiteSpace(entered))
                    {
                        _lblDetailFeedback.ForeColor = Theme.Danger;
                        _lblDetailFeedback.Text = "Địa chỉ MAC không hợp lệ (phải gồm 12 ký tự hex, VD: AA-BB-CC-DD-EE-FF).";
                    }
                    return;
                }
                sel.MacAddress = mac;
                _config.UpsertSavedPeer(sel.MachineId, sel.MachineName, sel.Address, sel.Port, null, null, null, sel.DeviceCode, false, sel.Group, mac);
                RefreshDevicesUi();
            }

            _lblDetailFeedback.ForeColor = Theme.Accent;
            _lblDetailFeedback.Text = "Đang gửi tín hiệu Wake-on-LAN tới " + sel.DisplayName + " (" + mac + ")...";

            var snapshotModels = _currentDeviceModels.ToList();
            string targetId = sel.MachineId;
            string targetAddr = sel.Address;
            string targetDisplay = sel.DisplayName;

            new Thread(() =>
            {
                int lanSent = NetworkHelpers.SendWakeOnLanMagicPacket(mac, targetAddr);
                int cloudRelays = 0;

                if (_config.EnableCloudSync && _cloudSync != null)
                {
                    // Pick up to 3 online peers in the same Cloud Room (preferring same /24 subnet as targetAddr)
                    string targetPrefix = "";
                    if (!string.IsNullOrEmpty(targetAddr))
                    {
                        int lastDot = targetAddr.LastIndexOf('.');
                        if (lastDot > 0) targetPrefix = targetAddr.Substring(0, lastDot + 1);
                    }

                    var candidates = snapshotModels
                        .Where(x => !x.IsSelf && x.IsOnlineCloud && !string.IsNullOrEmpty(x.MachineId) && x.MachineId != targetId)
                        .OrderByDescending(x => !string.IsNullOrEmpty(targetPrefix) && (x.Address ?? "").StartsWith(targetPrefix))
                        .Take(3)
                        .ToList();

                    foreach (var relay in candidates)
                    {
                        if (_cloudSync.SendCloudWakeOnLanRelay(relay.MachineId, mac, targetAddr))
                            cloudRelays++;
                    }
                }

                SafeUi(() =>
                {
                    if (lanSent > 0 || cloudRelays > 0)
                    {
                        string via = cloudRelays > 0
                            ? ("LAN + " + cloudRelays + " máy trung gian Cloud")
                            : "mạng LAN trực tiếp";
                        _lblDetailFeedback.ForeColor = Theme.Success;
                        _lblDetailFeedback.Text = "Đã gửi lệnh bật máy (WoL) tới " + mac + " qua " + via + " ✓ Chờ 15-40 giây để máy khởi động.";
                        SetFooter("Đã gửi gói Wake-on-LAN tới " + targetDisplay + " (" + mac + ")", Theme.Success);
                    }
                    else
                    {
                        _lblDetailFeedback.ForeColor = Theme.Danger;
                        _lblDetailFeedback.Text = "Không thể gửi gói Wake-on-LAN (kiểm tra lại kết nối mạng).";
                    }
                });
            }) { IsBackground = true }.Start();
        }

        private void ExecuteRemotePowerAction(RemotePowerAction action, string actionLabel, string overridePin = null)
        {
            var sel = GetSelectedDevice();
            if (sel == null || sel.IsSelf) return;

            if (overridePin == null)
            {
                if (MessageBox.Show(this, "Thực hiện '" + actionLabel + "' trên máy " + sel.DisplayName + "?", "Xác nhận", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    return;
            }

            string secret = overridePin ?? ResolveAuthSecretForDevice(sel);
            if (string.IsNullOrEmpty(secret))
            {
                secret = PinPromptDialog.Show(this, sel.DisplayName, sel.Address, "Nhập mã bảo mật của " + sel.DisplayName + ":");
                if (string.IsNullOrEmpty(secret)) return;
            }

            _lblDetailFeedback.ForeColor = Theme.Accent;
            _lblDetailFeedback.Text = "Đang gửi lệnh " + actionLabel + "...";

            new Thread(() =>
            {
                string directAddr = TryResolveFastDirectAddress(sel);
                if (string.IsNullOrEmpty(directAddr) && _config.EnableCloudSync && !string.IsNullOrEmpty(sel.MachineId) && sel.IsOnlineCloud)
                {
                    bool sent = _cloudSync.SendCloudPowerCommand(sel.MachineId, secret, action);
                    SafeUi(() => { _lblDetailFeedback.ForeColor = sent ? Theme.Success : Theme.Danger; _lblDetailFeedback.Text = sent ? ("Đã gửi lệnh '" + actionLabel + "' qua Cloud ✓") : "Lỗi gửi lệnh Cloud."; });
                    return;
                }

                var res = RemoteClientSession.SendPowerCommand(_config, directAddr ?? sel.Address, sel.Port, secret, action);
                SafeUi(() =>
                {
                    if (res.Success) { _lblDetailFeedback.ForeColor = Theme.Success; _lblDetailFeedback.Text = "Đã thực thi '" + actionLabel + "' ✓"; }
                    else if (res.WrongPinOrAuthRequired)
                    {
                        string entered = PinPromptDialog.Show(this, sel.DisplayName, sel.Address, "Sai mã bảo mật. Nhập lại:");
                        if (!string.IsNullOrEmpty(entered)) ExecuteRemotePowerAction(action, actionLabel, entered);
                    }
                    else { _lblDetailFeedback.ForeColor = Theme.Danger; _lblDetailFeedback.Text = "Lỗi: " + res.ErrorMessage; }
                });
            }) { IsBackground = true }.Start();
        }

        private void OpenRemoteToPeer(string name, string address, int port, string pin, bool viewOnly, bool silentMode, bool rememberCode, Func<string> refreshAddressCallback = null, IEnumerable<string> fallbackPins = null)
        {
            if (string.IsNullOrEmpty(pin))
            {
                var ch = ConnectionRequestDialog.Show(this, name);
                if (!ch.Confirmed) return;
                pin = ch.RequestPartnerApproval ? RemoteClientSession.PartnerApprovalToken : ch.SecurityCode;
                rememberCode = !ch.RequestPartnerApproval && ch.RememberCode;
            }
            var viewer = new RemoteViewerForm(_config, name, address, port, pin, (pN, pA, pP) => OpenChatWithPeer(pN, pA, pP, null), viewOnly, silentMode, rememberCode, refreshAddressCallback, fallbackPins);
            viewer.Show();
        }

        private void OpenChatWithPeer(string name, string address, int port, Func<string, bool> cloudSendOverride)
        {
            if (string.IsNullOrWhiteSpace(address)) return;
            string key = address.Trim().ToLowerInvariant();
            if (_openChats.ContainsKey(key) && !_openChats[key].IsDisposed) { _openChats[key].Show(); _openChats[key].BringToFront(); _openChats[key].Activate(); return; }

            List<ChatRecord> history;
            if (!_chatHistories.TryGetValue(key, out history)) { history = new List<ChatRecord>(); _chatHistories[key] = history; }

            var chatForm = new MiniChatForm(
                _config, name, address, port, history, GetBestReplyAddress,
                (pName, pAddr, pPort) =>
                {
                    var m = _currentDeviceModels.FirstOrDefault(x => x.Address == pAddr || ("cloud://" + x.MachineId) == pAddr);
                    if (m != null) ConnectToDeviceSmart(m, false);
                    else OpenRemoteToPeer(pName, pAddr, pPort, HasActiveMasterPass() ? _config.HostMasterPass.Trim() : "", false, false, false);
                },
                sentRec => RecordChatHistory(key, sentRec),
                cloudSendOverride);

            chatForm.FormClosed += (s, e) => _openChats.Remove(key);
            _openChats[key] = chatForm;
            chatForm.Show();
        }

        private void RefreshMessagesDropdown()
        {
            if (_ddMsgTarget == null || IsDisposed) return;
            var items = new List<PillDropdownItem>();
            var onlineRemotes = _currentDeviceModels.Where(x => !x.IsSelf && x.IsAnyOnline).ToList();
            int mcOn = onlineRemotes.Count(x => x.Group == "MC");
            int tlOn = onlineRemotes.Count(x => x.Group == "TL");

            if (onlineRemotes.Count > 0) items.Add(new PillDropdownItem("__ALL_ONLINE__", "Tất cả máy Online (" + onlineRemotes.Count + ")", Theme.Success, null));
            if (mcOn > 0) items.Add(new PillDropdownItem("__ALL_MC__", "Tất cả Máy MC Online (" + mcOn + ")", Theme.Accent, null));
            if (tlOn > 0) items.Add(new PillDropdownItem("__ALL_TL__", "Tất cả Máy Trợ lí Online (" + tlOn + ")", Theme.Success, null));

            foreach (var m in _currentDeviceModels.Where(x => !x.IsSelf))
                items.Add(new PillDropdownItem(m.Key, (m.Group == "TL" ? "[Trợ lí] " : "[MC] ") + m.DisplayName, m.IsOnlineLan ? Theme.Success : (m.IsOnlineCloud ? Theme.Accent : Theme.TextMuted), m));

            if (items.Count == 0) items.Add(new PillDropdownItem("__NONE__", "Chưa có máy con...", Theme.TextMuted, null));

            string prev = _ddMsgTarget.SelectedItem != null ? _ddMsgTarget.SelectedItem.Key : "";
            int idx = 0;
            for (int i = 0; i < items.Count; i++) if (items[i].Key == prev) { idx = i; break; }
            _ddMsgTarget.SetItems(items, idx);
        }

        private void SendQuickBroadcast()
        {
            string text = GetRealText(_txtQuickBroadcast);
            if (string.IsNullOrWhiteSpace(text)) return;
            var sel = _ddMsgTarget.SelectedItem;
            if (sel == null || sel.Key == "__NONE__") return;
            _txtQuickBroadcast.Text = "";

            if (sel.Key == "__ALL_ONLINE__" || sel.Key == "__ALL_MC__" || sel.Key == "__ALL_TL__")
            {
                var targets = _currentDeviceModels.Where(x =>
                    !x.IsSelf && x.IsAnyOnline &&
                    (sel.Key == "__ALL_ONLINE__" || (sel.Key == "__ALL_MC__" && x.Group == "MC") || (sel.Key == "__ALL_TL__" && x.Group == "TL"))).ToList();
                foreach (var t in targets) SendMessageToDeviceSmart(t, text);
                SetFooter("Đã gửi tới " + targets.Count + " máy ✓", Theme.Success);
                return;
            }
            var model = sel.Tag as DeviceRowModel;
            if (model != null) SendMessageToDeviceSmart(model, text);
        }

        private void SendMessageToDeviceSmart(DeviceRowModel dev, string text)
        {
            new Thread(() =>
            {
                bool ok = false;
                string directAddr = TryResolveFastDirectAddress(dev);
                if (!string.IsNullOrEmpty(directAddr))
                {
                    var res = RemoteClientSession.SendQuickMessage(_config, directAddr, dev.Port, ResolveAuthSecretForDevice(dev), text, GetBestReplyAddress());
                    ok = res.Success;
                }
                if (!ok && _config.EnableCloudSync && !string.IsNullOrEmpty(dev.MachineId))
                    ok = _cloudSync.SendCloudMessage(dev.MachineId, text);

                SafeUi(() =>
                {
                    if (ok)
                    {
                        string chatKey = !string.IsNullOrEmpty(directAddr) ? directAddr : ("cloud://" + dev.MachineId);
                        var rec = new ChatRecord { Id = AppConfig.GenerateId(10), PeerKey = chatKey, SenderName = "Tới " + dev.DisplayName, SenderAddress = chatKey, SenderPort = dev.Port, Text = text, IsOutgoing = true, Timestamp = DateTime.Now };
                        RecordChatHistory(chatKey, rec);
                        AddInboxEntry(rec);
                        SetFooter("Đã gửi lời nhắn tới " + dev.DisplayName + " ✓", Theme.Success);
                    }
                    else SetFooter("Gửi thất bại tới " + dev.DisplayName, Theme.Danger);
                });
            }) { IsBackground = true }.Start();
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
                    string secret = IsSpecialSuperMasterPassActive()
                        ? AppRoleState.SpecialMasterPass
                        : ((saved != null && !string.IsNullOrEmpty(saved.SavedPin)) ? saved.SavedPin : (HasActiveMasterPass() ? _config.HostMasterPass.Trim() : ""));
                    var res = RemoteClientSession.SendQuickMessage(_config, address, port, secret, text, GetBestReplyAddress());
                    ok = res.Success;
                }
                if (ok)
                {
                    SafeUi(() =>
                    {
                        var rec = new ChatRecord { Id = AppConfig.GenerateId(10), PeerKey = address, SenderName = "Tới " + peerName, SenderAddress = address, SenderPort = port, Text = text, IsOutgoing = true, Timestamp = DateTime.Now };
                        RecordChatHistory(address, rec);
                        AddInboxEntry(rec);
                        string key = address.Trim().ToLowerInvariant();
                        if (_openChats.ContainsKey(key) && !_openChats[key].IsDisposed) _openChats[key].AppendMessageBubble(rec);
                    });
                }
            }) { IsBackground = true }.Start();
        }

        private void OnIncomingChat(IncomingChatEventArgs args)
        {
            SafeUi(() =>
            {
                var rec = args.Record;
                string key = (rec.SenderAddress ?? "").Trim().ToLowerInvariant();
                RecordChatHistory(key, rec);
                AddInboxEntry(rec);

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
                    (sName, sAddr, sPort) => OpenChatWithPeer(sName, sAddr, sPort,
                        sAddr.StartsWith("cloud://", StringComparison.OrdinalIgnoreCase)
                            ? (Func<string, bool>)(t => _cloudSync.SendCloudMessage(sAddr.Substring(8), t))
                            : null));
                toast.Show();
            });
        }

        private void RecordChatHistory(string peerAddrKey, ChatRecord rec)
        {
            string key = (peerAddrKey ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(key)) return;
            List<ChatRecord> list;
            if (!_chatHistories.TryGetValue(key, out list)) { list = new List<ChatRecord>(); _chatHistories[key] = list; }
            list.Add(rec);
            if (list.Count > 200) list.RemoveAt(0);
        }

        private void AddInboxEntry(ChatRecord rec)
        {
            if (_inboxFlow == null || IsDisposed) return;
            int w = Math.Max(420, _inboxFlow.ClientSize.Width - 24);
            var card = new CardPanel { Size = new Size(w, 54), FillColor = Theme.BgSurface, BorderColor = Theme.Border, Margin = new Padding(0, 0, 0, 6) };
            var tbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new Padding(12, 6, 10, 6), BackColor = Color.Transparent };
            tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 84f));
            tbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            var textStack = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
            textStack.Controls.Add(new Label { Text = rec.Text, Font = Theme.FontRegular(9.2f), ForeColor = Theme.TextPrimary, Dock = DockStyle.Bottom, Height = 20, AutoEllipsis = true, BackColor = Color.Transparent });
            textStack.Controls.Add(new Label { Text = (rec.IsOutgoing ? "↗ " : "↙ ") + rec.SenderName + "  •  " + rec.Timestamp.ToString("HH:mm"), Font = Theme.FontSemiBold(8.4f), ForeColor = rec.IsOutgoing ? Theme.Success : Theme.Accent, Dock = DockStyle.Top, Height = 18, BackColor = Color.Transparent });

            var btnOpen = RoundButton.CreateSecondary("Mở Chat", 76, 28);
            btnOpen.Dock = DockStyle.Fill;
            btnOpen.Margin = new Padding(6, 5, 0, 5);
            btnOpen.Click += (s, e) => OpenChatWithPeer(rec.SenderName.Replace("Tới ", ""), rec.SenderAddress, rec.SenderPort,
                rec.SenderAddress.StartsWith("cloud://", StringComparison.OrdinalIgnoreCase)
                    ? (Func<string, bool>)(t => _cloudSync.SendCloudMessage(rec.SenderAddress.Substring(8), t))
                    : null);

            tbl.Controls.Add(textStack, 0, 0);
            tbl.Controls.Add(btnOpen, 1, 0);
            card.Controls.Add(tbl);
            _inboxFlow.Controls.Add(card);
            _inboxFlow.Controls.SetChildIndex(card, 0);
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

        private void RelockBackToClient()
        {
            AppRoleState.IsRuntimeAdminUnlocked = false;
            _reallyExiting = true;
            Close();
            if (_onRelockToClient != null) _onRelockToClient();
        }

        private ContextMenuStrip BuildTrayMenu()
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("Mở PassionRemote Host", null, (s, e) => RestoreFromTray());
            menu.Items.Add("Mở Giám sát màn hình", null, (s, e) => { RestoreFromTray(); SwitchTab(3); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Thoát hẳn", null, (s, e) => { _reallyExiting = true; Close(); });
            return menu;
        }

        private void RestoreFromTray() { Show(); WindowState = FormWindowState.Normal; BringToFront(); Activate(); }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_ownsServices)
            {
                DisconnectAllMonitorLiveSessions("Thoát chế độ quản trị");
                AppRoleState.IsRuntimeAdminUnlocked = false;
                if (_refreshTimer != null) _refreshTimer.Dispose();
                _hostServer.ChatMessageReceived -= OnIncomingChat;
                _cloudSync.CloudChatReceived -= OnIncomingChat;
                if (_appIcon != null) _appIcon.Dispose();
                base.OnFormClosing(e);
                if (_onRelockToClient != null) _onRelockToClient();
                return;
            }

            if (!_reallyExiting && e.CloseReason == CloseReason.UserClosing && _config.MinimizeToTrayOnClose)
            {
                DisconnectAllMonitorLiveSessions("Đã ngắt kết nối khi ẩn xuống khay hệ thống");
                e.Cancel = true;
                Hide();
                return;
            }

            DisconnectAllMonitorLiveSessions("Đóng ứng dụng");
            if (_refreshTimer != null) _refreshTimer.Dispose();
            try { _hostServer.BroadcastOfflineBye(); } catch { }
            try { _cloudSync.PublishOfflineNow(); } catch { }
            _cloudSync.Dispose();
            _tunnelManager.Dispose();
            _hostServer.Dispose();
            if (_trayIcon != null) { _trayIcon.Visible = false; _trayIcon.Dispose(); }
            if (_appIcon != null) _appIcon.Dispose();
            base.OnFormClosing(e);
        }

        private static void SetupPlaceholder(TextBox tb, string placeholder)
        {
            tb.Tag = placeholder;
            tb.Text = placeholder;
            tb.ForeColor = Theme.TextMuted;
            tb.GotFocus += (s, e) => { if (tb.Text == placeholder) { tb.Text = ""; tb.ForeColor = Theme.TextPrimary; } };
            tb.LostFocus += (s, e) => { if (string.IsNullOrWhiteSpace(tb.Text)) { tb.Text = placeholder; tb.ForeColor = Theme.TextMuted; } };
        }

        private static string GetRealText(TextBox tb)
        {
            if (tb == null) return "";
            string ph = tb.Tag as string;
            string t = tb.Text.Trim();
            return (t == ph) ? "" : t;
        }

        private void CopyText(string text, string log) { try { Clipboard.SetText(text); SetFooter(log, Theme.Success); } catch { } }
        private void SetFooter(string msg, Color color) { SafeUi(() => { if (_lblFooterStatus != null) { _lblFooterStatus.ForeColor = color; _lblFooterStatus.Text = "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg; } }); }
        private void SafeUi(Action action) { if (IsDisposed) return; try { if (InvokeRequired) BeginInvoke(action); else action(); } catch { } }

        private class MonitorLiveTileState
        {
            public string DeviceKey;
            public DeviceRowModel Device;
            public RemoteClientSession Session;
            public volatile bool IsConnecting;
            public bool HasEverConnected;
            public int SelectedMonitorIdx = -1;
            public int ConnectionGeneration;
            public long LastPaintTicks;
            public int LastFps;
            public string StatusText;

            public CardPanel Card;
            public AntiFlickerPanel Canvas;
            public Label LblName;
            public Label LblStatus;
            public Label LblBadge;
            public RoundButton BtnToggleConnect;
            public FlowLayoutPanel MonSwitchBar;

            public bool IsLive { get { return Session != null && Session.IsConnected; } }

            public void DetachUi()
            {
                Card = null;
                Canvas = null;
                LblName = null;
                LblStatus = null;
                LblBadge = null;
                BtnToggleConnect = null;
                MonSwitchBar = null;
            }
        }

        private class SnapshotCacheEntry
        {
            public byte[] JpegBytes { get; set; }
            public string ActiveWindow { get; set; }
            public DateTime CapturedAt { get; set; }
            public bool ViaCloud { get; set; }
        }

        private class DeviceRowModel
        {
            public string Key { get; set; }
            public string MachineId { get; set; }
            public string DeviceCode { get; set; }
            public string MachineName { get; set; }
            public string Alias { get; set; }
            public string Group { get; set; } // "MC" or "TL"
            public string DisplayName { get; set; }
            public string Address { get; set; }
            public string TailscaleIp { get; set; }
            public string MacAddress { get; set; }
            public int Port { get; set; }
            public string SavedPin { get; set; }
            public string ActiveWindow { get; set; }
            public string AppVersion { get; set; }
            public int MonitorCount { get; set; }
            public bool IsSelf { get; set; }
            public bool IsOnlineLan { get; set; }
            public bool IsOnlineCloud { get; set; }
            public bool IsAnyOnline { get { return IsOnlineLan || IsOnlineCloud; } }
            public bool InMyDevices { get; set; }
            public bool IsRecent { get; set; }
            public long LastConnectedUtc { get; set; }
            public bool IsHostApp { get; set; }
        }
    }
}
