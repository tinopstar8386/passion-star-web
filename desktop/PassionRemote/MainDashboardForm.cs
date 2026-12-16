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
    /// Host Controller UI — Deep Obsidian Violet theme, strong Bahnschrift display typography,
    /// 100% responsive Dock/TableLayoutPanel/SplitContainer layout (zero clipping at any window size or DPI).
    /// Supports Master Pass (zero-PIN connect to any PC), Direct LAN, Cloud Auto-Sync & Refresh Monitor Wall.
    /// </summary>
    internal class MainDashboardForm : Form
    {
        private readonly AppConfig _config;
        private readonly RemoteHostServer _hostServer;
        private readonly CloudflareTunnelManager _tunnelManager;
        private readonly CloudSyncManager _cloudSync;
        private readonly bool _ownsServices;
        private readonly Action _onRelockToClient;

        private readonly NotifyIcon _trayIcon;
        private readonly Icon _appIcon;

        private readonly Dictionary<string, DiscoveredPeer> _lanPeers = new Dictionary<string, DiscoveredPeer>();
        private readonly Dictionary<string, CloudDeviceRecord> _cloudPeers = new Dictionary<string, CloudDeviceRecord>();
        private readonly Dictionary<string, SnapshotCacheEntry> _snapshots = new Dictionary<string, SnapshotCacheEntry>();
        private readonly Dictionary<string, List<ChatRecord>> _chatHistories = new Dictionary<string, List<ChatRecord>>();
        private readonly Dictionary<string, MiniChatForm> _openChats = new Dictionary<string, MiniChatForm>();

        private SidebarNavButton _navConnect;
        private SidebarNavButton _navDevices;
        private SidebarNavButton _navMonitor;
        private SidebarNavButton _navMessages;
        private SidebarNavButton _navSettings;

        private Panel _pageConnect;
        private Panel _pageDevices;
        private Panel _pageMonitor;
        private Panel _pageMessages;
        private Panel _pageSettings;

        // Devices Page (SplitContainer + TableLayoutPanel = 100% responsive!)
        private TextBox _txtSearchDevices;
        private FlowLayoutPanel _deviceListFlow;
        private bool _myDevicesExpanded = true;
        private bool _recentExpanded = true;
        private string _selectedDeviceKey = "__SELF__";
        private List<DeviceRowModel> _currentDeviceModels = new List<DeviceRowModel>();

        private Label _lblDetailName;
        private RoundButton _btnDetailRename;
        private RoundButton _btnMasterBadge;
        private Label _lblDetailSub;
        private Label _lblDetailActiveWin;
        private TableLayoutPanel _remoteActionsTable;
        private Panel _selfInfoContainer;
        private DashedDropZonePanel _dropZone;
        private Label _lblDetailFeedback;

        // Monitor Wall Page
        private FlowLayoutPanel _monitorGridFlow;
        private Label _lblMonitorSummary;
        private RoundButton _btnRefreshAllSnaps;

        // Connect Page
        private TextBox _txtConnAddr;
        private TextBox _txtConnPin;
        private Label _lblConnectLanIp;
        private Label _lblConnectPin;
        private Label _lblConnectTunnel;
        private RoundButton _btnToggleTunnel;
        private RoundButton _btnCopyTunnel;
        private bool _pinVisible = true;

        // Messages Page
        private PillDropdown _ddMsgTarget;
        private TextBox _txtQuickBroadcast;
        private FlowLayoutPanel _inboxFlow;

        // Settings Page
        private Label _lblSettingMyName;
        private TextBox _txtMasterPassSetting;
        private Label _lblMasterPassStatus;
        private TextBox _txtRoomKey;
        private Label _lblFooterStatus;

        private bool _reallyExiting;
        private System.Windows.Forms.Timer _refreshTimer;

        public MainDashboardForm(
            AppConfig config,
            bool startMinimized,
            RemoteHostServer sharedServer = null,
            CloudflareTunnelManager sharedTunnel = null,
            CloudSyncManager sharedCloud = null,
            Action onRelockToClient = null)
        {
            Theme.ApplyHostDarkViolet();

            _config = config;
            _onRelockToClient = onRelockToClient;
            _ownsServices = (sharedServer == null);
            _hostServer = sharedServer ?? new RemoteHostServer(_config);
            _tunnelManager = sharedTunnel ?? new CloudflareTunnelManager();
            _cloudSync = sharedCloud ?? new CloudSyncManager(_config, _hostServer, _tunnelManager, true);
            _appIcon = Theme.CreateAppIcon();

            Text = AppRoleState.IsCompiledAsHost
                ? "PASSION REMOTE HOST — Quản lý & Điều khiển Thiết bị"
                : "PASSION REMOTE [CHẾ ĐỘ QUẢN TRỊ TẠM THỜI]";
            Size = new Size(1060, 690);
            MinimumSize = new Size(820, 560);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.BgRoot;
            ForeColor = Theme.TextPrimary;
            Icon = _appIcon;
            DoubleBuffered = true;
            NativeMethods.ApplyDarkTitleBar(Handle, true, true);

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
            }

            HookServerAndCloudEvents();

            if (_ownsServices)
            {
                try { _hostServer.Start(); }
                catch (Exception ex)
                {
                    MessageBox.Show("Không thể mở cổng " + _config.Port + ": " + ex.Message, "PassionRemote Host", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                if (_config.EnableCloudSync) _cloudSync.Start();
            }
            else
            {
                _hostServer.SendDiscoveryProbe();
                new Thread(() => _cloudSync.FetchAllDevicesNow()) { IsBackground = true }.Start();
            }

            _refreshTimer = new System.Windows.Forms.Timer { Interval = 5000 };
            _refreshTimer.Tick += (s, e) => RefreshDevicesUi();
            _refreshTimer.Start();

            VisibleChanged += (s, e) => { _cloudSync.IsHostWindowVisible = Visible; };

            SwitchTab(1);
            RefreshDevicesUi();

            if (startMinimized && _ownsServices)
            {
                Shown += (s, e) => Hide();
            }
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
                                 _lanPeers[peer.MachineId].IpAddress != peer.IpAddress;
                    _lanPeers[peer.MachineId] = peer;

                    var saved = _config.FindSavedPeer(peer.MachineId);
                    if (saved != null && (saved.Address != peer.IpAddress || saved.Name != peer.MachineName || saved.DeviceCode != peer.DeviceCode))
                    {
                        saved.Address = peer.IpAddress;
                        saved.Name = peer.MachineName;
                        if (!string.IsNullOrEmpty(peer.DeviceCode)) saved.DeviceCode = peer.DeviceCode;
                        saved.LastSeenUtc = DateTime.UtcNow.Ticks;
                        _config.Save();
                    }
                    if (isNew) RefreshDevicesUi();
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
                        _btnToggleTunnel.NormalColor = Color.FromArgb(185, 28, 28);
                        _btnToggleTunnel.HoverColor = Theme.Danger;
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
                Height = 28,
                BackColor = Theme.BgSurface,
                Padding = new Padding(14, 4, 14, 4)
            };
            statusBar.Paint += (s, pe) =>
            {
                using (var pen = new Pen(Theme.Border, 1f))
                    pe.Graphics.DrawLine(pen, 0, 0, statusBar.Width, 0);
            };
            _lblFooterStatus = new Label
            {
                Text = "Host Chủ sẵn sàng (LAN + Cloud Tự Động) • Có thể kéo giãn kích thước cửa sổ tùy ý.",
                Font = Theme.FontRegular(8.3f),
                ForeColor = Theme.TextSecondary,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft
            };
            statusBar.Controls.Add(_lblFooterStatus);

            // Left Sidebar Rail
            var sidebar = new Panel
            {
                Dock = DockStyle.Left,
                Width = 84,
                BackColor = Theme.BgSurface
            };
            sidebar.Paint += (s, pe) =>
            {
                using (var pen = new Pen(Theme.Border, 1f))
                    pe.Graphics.DrawLine(pen, sidebar.Width - 1, 0, sidebar.Width - 1, sidebar.Height);
            };

            var lblBrand = new Label
            {
                Text = "PASSION",
                Font = Theme.FontDisplay(10.5f),
                ForeColor = Theme.AccentHover,
                Location = new Point(0, 14),
                Size = new Size(82, 20),
                TextAlign = ContentAlignment.MiddleCenter,
                BackColor = Color.Transparent
            };
            var lblVer = new Label
            {
                Text = AppRoleState.IsCompiledAsHost ? "HOST PRO" : "ADMIN*",
                Font = Theme.FontDisplay(7.6f),
                ForeColor = AppRoleState.IsCompiledAsHost ? Theme.Accent : Theme.Warning,
                Location = new Point(0, 34),
                Size = new Size(82, 16),
                TextAlign = ContentAlignment.MiddleCenter,
                BackColor = Color.Transparent
            };

            var avatar = new Panel { Location = new Point(22, 56), Size = new Size(38, 38), BackColor = Color.Transparent };
            avatar.Paint += (s, pe) =>
            {
                pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var br = new LinearGradientBrush(new Rectangle(0, 0, 38, 38), Color.FromArgb(168, 85, 247), Color.FromArgb(91, 33, 182), 45f))
                    pe.Graphics.FillEllipse(br, 1, 1, 35, 35);
                TextRenderer.DrawText(pe.Graphics, "PS", Theme.FontDisplay(11f), new Rectangle(0, 0, 37, 37), Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            };

            _navConnect = new SidebarNavButton { Text = "Kết nối", IconKind = VectorIconKind.NavConnect, Location = new Point(6, 108) };
            _navDevices = new SidebarNavButton { Text = "Thiết bị", IconKind = VectorIconKind.NavDevices, Location = new Point(6, 174) };
            _navMonitor = new SidebarNavButton { Text = "Giám sát", IconKind = VectorIconKind.NavMonitor, Location = new Point(6, 240) };
            _navMessages = new SidebarNavButton { Text = "Tin nhắn", IconKind = VectorIconKind.NavMessages, Location = new Point(6, 306) };
            _navSettings = new SidebarNavButton { Text = "Cài đặt", IconKind = VectorIconKind.NavSettings, Location = new Point(6, 372) };

            _navConnect.Click += (s, e) => SwitchTab(0);
            _navDevices.Click += (s, e) => SwitchTab(1);
            _navMonitor.Click += (s, e) => SwitchTab(2);
            _navMessages.Click += (s, e) => SwitchTab(3);
            _navSettings.Click += (s, e) => SwitchTab(4);

            sidebar.Controls.AddRange(new Control[] { lblBrand, lblVer, avatar, _navConnect, _navDevices, _navMonitor, _navMessages, _navSettings });

            if (!AppRoleState.IsCompiledAsHost && _onRelockToClient != null)
            {
                var btnLockBack = new RoundButton
                {
                    Text = "Khóa",
                    Font = Theme.FontSemiBold(8f),
                    NormalColor = Color.FromArgb(185, 28, 28),
                    HoverColor = Theme.Danger,
                    Dock = DockStyle.Bottom,
                    Height = 34
                };
                btnLockBack.Click += (s, e) => RelockBackToClient();
                sidebar.Controls.Add(btnLockBack);
            }

            var contentHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgRoot };

            _pageConnect = BuildConnectPage();
            _pageDevices = BuildDevicesPage();
            _pageMonitor = BuildMonitorWallPage();
            _pageMessages = BuildMessagesPage();
            _pageSettings = BuildSettingsPage();

            contentHost.Controls.AddRange(new Control[] { _pageDevices, _pageMonitor, _pageConnect, _pageMessages, _pageSettings });

            Controls.Add(contentHost);
            Controls.Add(sidebar);
            Controls.Add(statusBar);
        }

        private void SwitchTab(int idx)
        {
            _navConnect.Active = (idx == 0);
            _navDevices.Active = (idx == 1);
            _navMonitor.Active = (idx == 2);
            _navMessages.Active = (idx == 3);
            _navSettings.Active = (idx == 4);

            _pageConnect.Visible = (idx == 0);
            _pageDevices.Visible = (idx == 1);
            _pageMonitor.Visible = (idx == 2);
            _pageMessages.Visible = (idx == 3);
            _pageSettings.Visible = (idx == 4);

            if (idx == 1) RefreshDevicesUi();
            else if (idx == 2) RebuildMonitorWall();
            else if (idx == 3) RefreshMessagesDropdown();
        }

        // ============================================================
        // TAB 1: DEVICES PAGE (100% RESPONSIVE SplitContainer + TableLayoutPanel!)
        // ============================================================
        private Panel BuildDevicesPage()
        {
            var page = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgRoot };

            var split = new SplitContainer
            {
                Size = new Size(960, 600),
                Dock = DockStyle.Fill,
                BackColor = Theme.Border,
                SplitterWidth = 2,
                FixedPanel = FixedPanel.Panel1,
                Panel1MinSize = 250,
                Panel2MinSize = 400,
                SplitterDistance = 320
            };
            split.Panel1.BackColor = Theme.BgRoot;
            split.Panel2.BackColor = Theme.BgRoot;
            split.Panel1.Padding = new Padding(12, 12, 10, 10);
            split.Panel2.Padding = new Padding(20, 14, 20, 14);
            Shown += (s, e) =>
            {
                try { split.SplitterDistance = Math.Max(290, Math.Min(355, (int)(ClientSize.Width * 0.33))); } catch { }
            };

            // ---- LEFT COLUMN: Search + Device List ----
            var searchBar = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 38,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = Color.Transparent,
                Margin = new Padding(0, 0, 0, 8)
            };
            searchBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            searchBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 82f));
            searchBar.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _txtSearchDevices = new TextBox
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 4, 6, 4),
                Font = Theme.FontRegular(9.5f),
                BackColor = Theme.BgInput,
                ForeColor = Theme.TextPrimary,
                BorderStyle = BorderStyle.FixedSingle
            };
            SetupPlaceholder(_txtSearchDevices, "Tìm thiết bị, ID, IP...");
            _txtSearchDevices.TextChanged += (s, e) => RefreshDevicesUi();

            var btnScan = RoundButton.CreateSecondary("Làm mới", 76, 28);
            btnScan.Font = Theme.FontSemiBold(8.4f);
            btnScan.Dock = DockStyle.Fill;
            btnScan.Margin = new Padding(2, 3, 0, 5);
            btnScan.Click += (s, e) =>
            {
                _hostServer.SendDiscoveryProbe();
                new Thread(() => _cloudSync.FetchAllDevicesNow()) { IsBackground = true }.Start();
                RefreshDevicesUi();
                SetFooter("Đang đồng bộ danh sách máy (LAN + Cloud Internet)...", Theme.AccentHover);
            };
            searchBar.Controls.Add(_txtSearchDevices, 0, 0);
            searchBar.Controls.Add(btnScan, 1, 0);

            _deviceListFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                BackColor = Theme.BgRoot,
                Padding = new Padding(0, 6, 4, 8)
            };
            _deviceListFlow.SizeChanged += (s, e) => ResizeDeviceListRows();

            split.Panel1.Controls.Add(_deviceListFlow);
            split.Panel1.Controls.Add(searchBar);

            // ---- RIGHT COLUMN: Fully Responsive TableLayoutPanel ----
            var rightRoot = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                BackColor = Theme.BgRoot
            };
            rightRoot.RowStyles.Add(new RowStyle(SizeType.Absolute, 44f)); // Top header (Name + Rename + Master Pass badge)
            rightRoot.RowStyles.Add(new RowStyle(SizeType.Absolute, 22f)); // Status line
            rightRoot.RowStyles.Add(new RowStyle(SizeType.Absolute, 22f)); // Active Window line
            rightRoot.RowStyles.Add(new RowStyle(SizeType.Percent, 100f)); // Action Body or Self Info

            // Header Row: [Master Pass Badge] [Centered Device Name] [Rename Button]
            var headerTbl = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 1,
                BackColor = Color.Transparent
            };
            headerTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 146f));
            headerTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            headerTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 86f));
            headerTbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _btnMasterBadge = new RoundButton
            {
                Text = GetMasterBadgeText(),
                Font = Theme.FontSemiBold(8.2f),
                NormalColor = HasActiveMasterPass() ? Color.FromArgb(46, 26, 86) : Theme.BgElevated,
                HoverColor = Theme.BgSelected,
                BorderColor = HasActiveMasterPass() ? Theme.AccentHover : Theme.Border,
                ForeColor = HasActiveMasterPass() ? Theme.AccentHover : Theme.TextSecondary,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 6, 6, 6)
            };
            _btnMasterBadge.Click += (s, e) => PromptQuickMasterPass();

            _lblDetailName = new Label
            {
                Text = _config.MachineName,
                Font = Theme.FontDisplay(18f),
                ForeColor = Theme.TextPrimary,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                AutoEllipsis = true
            };

            _btnDetailRename = RoundButton.CreateSecondary("Đổi tên", 80, 28);
            _btnDetailRename.Font = Theme.FontSemiBold(8.4f);
            _btnDetailRename.Dock = DockStyle.Fill;
            _btnDetailRename.Margin = new Padding(6, 6, 0, 6);
            _btnDetailRename.Click += (s, e) => RenameSelectedDevice();

            headerTbl.Controls.Add(_btnMasterBadge, 0, 0);
            headerTbl.Controls.Add(_lblDetailName, 1, 0);
            headerTbl.Controls.Add(_btnDetailRename, 2, 0);

            _lblDetailSub = new Label
            {
                Text = "",
                Font = Theme.FontSemiBold(8.8f),
                ForeColor = Theme.TextSecondary,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                AutoEllipsis = true
            };

            _lblDetailActiveWin = new Label
            {
                Text = "",
                Font = Theme.FontRegular(8.4f),
                ForeColor = Theme.TextMuted,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                AutoEllipsis = true
            };

            // Body Host (holds either _remoteActionsTable OR _selfInfoContainer)
            var bodyHost = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Padding = new Padding(0, 8, 0, 0) };

            _remoteActionsTable = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                BackColor = Color.Transparent
            };
            _remoteActionsTable.RowStyles.Add(new RowStyle(SizeType.Percent, 62f));  // 3x2 Action Tiles Grid
            _remoteActionsTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 48f)); // Lock + Power Row
            _remoteActionsTable.RowStyles.Add(new RowStyle(SizeType.Percent, 38f));  // Dashed Drag-Drop File Box
            _remoteActionsTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 24f)); // Feedback text

            // 3x2 Icon Action Grid
            var gridPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 2,
                BackColor = Color.Transparent,
                Margin = new Padding(0, 0, 0, 8)
            };
            for (int c = 0; c < 3; c++) gridPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
            for (int r = 0; r < 2; r++) gridPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

            var tileControl = new ActionTileButton { Text = "Điều khiển 1 chạm", SubCaption = "One-click control", IconKind = VectorIconKind.OneClickControl, IconColor = Theme.AccentHover, Dock = DockStyle.Fill, Margin = new Padding(6) };
            var tileView = new ActionTileButton { Text = "Xem màn hình", SubCaption = "Chỉ quan sát", IconKind = VectorIconKind.ViewScreen, IconColor = Theme.AccentHover, Dock = DockStyle.Fill, Margin = new Padding(6) };
            var tileSnap = new ActionTileButton { Text = "Chụp màn hình", SubCaption = "Refresh ảnh ngay", IconKind = VectorIconKind.SnapshotCamera, IconColor = Theme.Success, Dock = DockStyle.Fill, Margin = new Padding(6) };
            var tileFile = new ActionTileButton { Text = "Gửi tệp", SubCaption = "File transfer", IconKind = VectorIconKind.FileTransfer, IconColor = Theme.AccentHover, Dock = DockStyle.Fill, Margin = new Padding(6) };
            var tileMsg = new ActionTileButton { Text = "Nhắn tin nhanh", SubCaption = "LAN & Internet", IconKind = VectorIconKind.QuickMessage, IconColor = Color.FromArgb(192, 132, 252), Dock = DockStyle.Fill, Margin = new Padding(6) };
            var tileProps = new ActionTileButton { Text = "Thuộc tính", SubCaption = "Đổi tên / PIN", IconKind = VectorIconKind.Properties, IconColor = Theme.AccentHover, Dock = DockStyle.Fill, Margin = new Padding(6) };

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

            // Lock + Power Row
            var powerRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = Color.Transparent,
                Margin = new Padding(4, 2, 4, 6)
            };
            powerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            powerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            powerRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            var btnLock = RoundButton.CreateSecondary("Khóa màn hình (Lock)");
            btnLock.Dock = DockStyle.Fill;
            btnLock.Margin = new Padding(0, 0, 6, 0);
            btnLock.Click += (s, e) => ExecuteRemotePowerAction(RemotePowerAction.Lock, "Khóa màn hình");

            var ddPower = new PillDropdown
            {
                PrefixLabel = "Nguồn (Power)",
                ShowSelectionInText = false,
                Dock = DockStyle.Fill,
                Margin = new Padding(6, 0, 0, 0)
            };
            ddPower.SetItems(new[]
            {
                new PillDropdownItem("restart", "Khởi động lại (Restart)", Theme.Warning, RemotePowerAction.Restart),
                new PillDropdownItem("shutdown", "Tắt máy (Shutdown)", Theme.Danger, RemotePowerAction.Shutdown),
                new PillDropdownItem("logoff", "Đăng xuất (Log off)", Theme.AccentHover, RemotePowerAction.LogOff)
            });
            ddPower.SelectionChanged += item => ExecuteRemotePowerAction((RemotePowerAction)item.Tag, item.Label);

            powerRow.Controls.Add(btnLock, 0, 0);
            powerRow.Controls.Add(ddPower, 1, 0);

            // Drag & Drop Zone
            _dropZone = new DashedDropZonePanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(4, 4, 4, 4)
            };
            _dropZone.BrowseClicked += () => ActionBrowseAndSendFile();
            _dropZone.FilesDropped += files => { if (files != null && files.Length > 0) SendFileToSelectedDevice(files[0]); };

            _lblDetailFeedback = new Label
            {
                Text = "",
                Font = Theme.FontRegular(8.4f),
                ForeColor = Theme.Success,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter
            };

            _remoteActionsTable.Controls.Add(gridPanel, 0, 0);
            _remoteActionsTable.Controls.Add(powerRow, 0, 1);
            _remoteActionsTable.Controls.Add(_dropZone, 0, 2);
            _remoteActionsTable.Controls.Add(_lblDetailFeedback, 0, 3);

            // Self Info Panel (responsive)
            _selfInfoContainer = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Padding = new Padding(12, 16, 12, 12), Visible = false };
            var selfCard = new CardPanel { Dock = DockStyle.Top, Height = 260, Padding = new Padding(22) };
            var selfTbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = Color.Transparent };
            selfTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 28f));
            selfTbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            selfTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 42f));

            selfTbl.Controls.Add(new Label
            {
                Text = "MÁY HOST CHỦ — TÍM ĐEN PRO (LAN + CLOUD TỰ ĐỘNG)",
                Font = Theme.FontDisplay(10.5f),
                ForeColor = Theme.AccentHover,
                Dock = DockStyle.Fill,
                BackColor = Color.Transparent
            }, 0, 0);
            selfTbl.Controls.Add(new Label
            {
                Text = "• Các máy công ty chạy PassionRemote_Client.exe sẽ tự xuất hiện bên trái (cả LAN lẫn Internet).\n\n" +
                       "• Bấm '🔑 Pass Chủ' ở góc trên (hoặc vào Cài đặt) để nhập Pass Đặc Biệt — kết nối bất kỳ máy con nào không cần nhập PIN từng máy!\n\n" +
                       "• Mở tab 'Giám sát' bên trái để chụp màn hình toàn bộ máy con chỉ với 1 nút Refresh.",
                Font = Theme.FontRegular(9.2f),
                ForeColor = Theme.TextSecondary,
                Dock = DockStyle.Fill,
                BackColor = Color.Transparent
            }, 0, 1);

            var selfBtnBar = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, BackColor = Color.Transparent };
            var btnOpenMon = new RoundButton { Text = "Mở Giám sát →", NormalColor = Theme.Accent, HoverColor = Theme.AccentHover, Size = new Size(160, 34), Margin = new Padding(0, 2, 10, 0) };
            btnOpenMon.Click += (s, e) => SwitchTab(2);
            var btnSetMaster = RoundButton.CreateSecondary("★ Nhập Pass Đặc Biệt", 174, 34);
            btnSetMaster.Margin = new Padding(0, 2, 0, 0);
            btnSetMaster.Click += (s, e) => PromptQuickMasterPass();
            selfBtnBar.Controls.AddRange(new Control[] { btnOpenMon, btnSetMaster });
            selfTbl.Controls.Add(selfBtnBar, 0, 2);

            selfCard.Controls.Add(selfTbl);
            _selfInfoContainer.Controls.Add(selfCard);

            bodyHost.Controls.Add(_remoteActionsTable);
            bodyHost.Controls.Add(_selfInfoContainer);

            rightRoot.Controls.Add(headerTbl, 0, 0);
            rightRoot.Controls.Add(_lblDetailSub, 0, 1);
            rightRoot.Controls.Add(_lblDetailActiveWin, 0, 2);
            rightRoot.Controls.Add(bodyHost, 0, 3);

            split.Panel2.Controls.Add(rightRoot);
            page.Controls.Add(split);
            return page;
        }

        // ============================================================
        // TAB 2: MONITOR WALL PAGE (Responsive Grid!)
        // ============================================================
        private Panel BuildMonitorWallPage()
        {
            var page = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgRoot, Padding = new Padding(20, 16, 20, 14), Visible = false };

            var topTbl = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 62,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = Color.Transparent
            };
            topTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            topTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 224f));

            var titleStack = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
            titleStack.Controls.Add(new Label
            {
                Text = "GIÁM SÁT MÀN HÌNH MÁY CON",
                Font = Theme.FontDisplay(14f),
                ForeColor = Theme.TextPrimary,
                Dock = DockStyle.Top,
                Height = 28
            });
            _lblMonitorSummary = new Label
            {
                Text = "Chỉ chụp ảnh khi bấm Refresh — không tốn băng thông ngầm.",
                Font = Theme.FontRegular(8.6f),
                ForeColor = Theme.TextSecondary,
                Dock = DockStyle.Fill,
                AutoEllipsis = true
            };
            titleStack.Controls.Add(_lblMonitorSummary);
            _lblMonitorSummary.BringToFront();

            _btnRefreshAllSnaps = new RoundButton
            {
                Text = "↻  Chụp tất cả (Refresh)",
                Font = Theme.FontBold(9f),
                NormalColor = Theme.Accent,
                HoverColor = Theme.AccentHover,
                Dock = DockStyle.Fill,
                Margin = new Padding(10, 10, 0, 12)
            };
            _btnRefreshAllSnaps.Click += (s, e) => RefreshAllSnapshots();

            topTbl.Controls.Add(titleStack, 0, 0);
            topTbl.Controls.Add(_btnRefreshAllSnaps, 1, 0);

            _monitorGridFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                AutoScroll = true,
                BackColor = Theme.BgRoot,
                Padding = new Padding(0, 8, 0, 8)
            };

            page.Controls.Add(_monitorGridFlow);
            page.Controls.Add(topTbl);
            return page;
        }

        // ============================================================
        // TAB 0: CONNECT PAGE (100% Responsive!)
        // ============================================================
        private Panel BuildConnectPage()
        {
            var page = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgRoot, Padding = new Padding(24, 18, 24, 18), AutoScroll = true, Visible = false };

            var root = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 3, BackColor = Color.Transparent };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

            root.Controls.Add(new Label
            {
                Text = "KẾT NỐI NHANH TỚI MÁY CON",
                Font = Theme.FontDisplay(14.5f),
                ForeColor = Theme.TextPrimary,
                Height = 34,
                Dock = DockStyle.Fill
            }, 0, 0);

            // Card 1: Manual Connect
            var manualCard = new CardPanel { Dock = DockStyle.Fill, Height = 152, Padding = new Padding(18), Margin = new Padding(0, 6, 0, 14) };
            var mTbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = Color.Transparent };
            mTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 24f));
            mTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 42f));
            mTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 44f));

            mTbl.Controls.Add(new Label { Text = "NHẬP IP LAN, MÃ ID 9 SỐ HOẶC LINK INTERNET", Font = Theme.FontDisplay(8.8f), ForeColor = Theme.AccentHover, Dock = DockStyle.Fill, BackColor = Color.Transparent }, 0, 0);

            var inpRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Color.Transparent };
            inpRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            inpRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160f));
            _txtConnAddr = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 5, 10, 5), Font = Theme.FontRegular(10f), BackColor = Theme.BgInput, ForeColor = Theme.TextPrimary, BorderStyle = BorderStyle.FixedSingle };
            SetupPlaceholder(_txtConnAddr, "VD: 192.168.1.25  hoặc  https://xxx.trycloudflare.com  hoặc  707 232 644");
            _txtConnPin = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 5, 0, 5), Font = Theme.FontMono(10.5f), BackColor = Theme.BgInput, ForeColor = Theme.Warning, BorderStyle = BorderStyle.FixedSingle, TextAlign = HorizontalAlignment.Center };
            SetupPlaceholder(_txtConnPin, "Mã PIN (nếu cần)");
            inpRow.Controls.Add(_txtConnAddr, 0, 0);
            inpRow.Controls.Add(_txtConnPin, 1, 0);
            mTbl.Controls.Add(inpRow, 0, 1);

            var btnRow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, BackColor = Color.Transparent };
            var b1 = new RoundButton { Text = "Điều khiển", NormalColor = Theme.Accent, HoverColor = Theme.AccentHover, Size = new Size(134, 34), Margin = new Padding(0, 4, 8, 0) };
            b1.Click += (s, e) => ConnectManual(false, false);
            var b2 = RoundButton.CreateSecondary("Chỉ xem màn hình", 148, 34);
            b2.Margin = new Padding(0, 4, 8, 0);
            b2.Click += (s, e) => ConnectManual(false, true);
            var b3 = RoundButton.CreateSecondary("Mở Chat / Nhắn tin", 148, 34);
            b3.Margin = new Padding(0, 4, 0, 0);
            b3.Click += (s, e) => ConnectManual(true, false);
            btnRow.Controls.AddRange(new Control[] { b1, b2, b3 });
            mTbl.Controls.Add(btnRow, 0, 2);
            manualCard.Controls.Add(mTbl);
            root.Controls.Add(manualCard, 0, 1);

            // Card 2: This PC Info + Tunnel
            var myCard = new CardPanel { Dock = DockStyle.Fill, Height = 198, Padding = new Padding(18) };
            var myTbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, BackColor = Color.Transparent };
            myTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 24f));
            myTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 32f));
            myTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 40f));
            myTbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            myTbl.Controls.Add(new Label { Text = "THÔNG TIN MÁY HOST CHỦ NÀY", Font = Theme.FontDisplay(8.8f), ForeColor = Theme.TextSecondary, Dock = DockStyle.Fill, BackColor = Color.Transparent }, 0, 0);

            string lanIp = NetworkHelpers.GetPrimaryLanIp();
            string tsIp = NetworkHelpers.GetTailscaleIp();
            _lblConnectLanIp = new Label
            {
                Text = "ID: " + AppConfig.FormatDeviceCode(_config.DeviceCode) + "    •    IP LAN: " + lanIp + (string.IsNullOrEmpty(tsIp) ? "" : ("    •    Tailscale: " + tsIp)),
                Font = Theme.FontMono(10.5f),
                ForeColor = Theme.TextPrimary,
                Dock = DockStyle.Fill,
                BackColor = Color.Transparent
            };
            myTbl.Controls.Add(_lblConnectLanIp, 0, 1);

            var pinFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, BackColor = Color.Transparent };
            _lblConnectPin = new Label { Text = "Mã PIN: " + FormatPin(_config.Pin), Font = Theme.FontMono(11f), ForeColor = Theme.Warning, AutoSize = true, Margin = new Padding(0, 6, 12, 0), BackColor = Color.Transparent };
            var btnHide = RoundButton.CreateSecondary("Ẩn/Hiện", 76, 28);
            btnHide.Margin = new Padding(0, 2, 8, 0);
            btnHide.Click += (s, e) => { _pinVisible = !_pinVisible; _lblConnectPin.Text = "Mã PIN: " + (_pinVisible ? FormatPin(_config.Pin) : "••• •••"); };
            var btnNew = RoundButton.CreateSecondary("Đổi PIN", 76, 28);
            btnNew.Margin = new Padding(0, 2, 0, 0);
            btnNew.Click += (s, e) => { _config.Pin = AppConfig.GeneratePin(6); _config.Save(); if (_pinVisible) _lblConnectPin.Text = "Mã PIN: " + FormatPin(_config.Pin); };
            pinFlow.Controls.AddRange(new Control[] { _lblConnectPin, btnHide, btnNew });
            myTbl.Controls.Add(pinFlow, 0, 2);

            var tunRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, BackColor = Color.Transparent };
            tunRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            tunRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 106f));
            tunRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 118f));

            _lblConnectTunnel = new Label { Text = "Đường hầm dự phòng: Đang tắt (Cloud Sync đã tự động)", Font = Theme.FontRegular(8.8f), ForeColor = Theme.TextSecondary, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, BackColor = Color.Transparent };
            _btnCopyTunnel = RoundButton.CreateSecondary("Chép Link", 96, 32);
            _btnCopyTunnel.Dock = DockStyle.Fill;
            _btnCopyTunnel.Margin = new Padding(4, 10, 4, 10);
            _btnCopyTunnel.Enabled = false;
            _btnCopyTunnel.Click += (s, e) => { if (_tunnelManager.IsRunning) CopyText(_tunnelManager.PublicUrl, "Đã sao chép Link Internet ✓"); };

            _btnToggleTunnel = new RoundButton { Text = "Bật Internet", NormalColor = Theme.Accent, HoverColor = Theme.AccentHover, Dock = DockStyle.Fill, Margin = new Padding(4, 10, 0, 10) };
            _btnToggleTunnel.Click += (s, e) => ToggleInternetTunnel();

            tunRow.Controls.Add(_lblConnectTunnel, 0, 0);
            tunRow.Controls.Add(_btnCopyTunnel, 1, 0);
            tunRow.Controls.Add(_btnToggleTunnel, 2, 0);
            myTbl.Controls.Add(tunRow, 0, 3);
            myCard.Controls.Add(myTbl);
            root.Controls.Add(myCard, 0, 2);

            page.Controls.Add(root);
            return page;
        }

        // ============================================================
        // TAB 3: MESSAGES PAGE (100% Responsive!)
        // ============================================================
        private Panel BuildMessagesPage()
        {
            var page = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgRoot, Padding = new Padding(24, 18, 24, 14), Visible = false };

            var topStack = new Panel { Dock = DockStyle.Top, Height = 152, BackColor = Color.Transparent };
            topStack.Controls.Add(new Label
            {
                Text = "GỬI LỜI NHẮN NHANH (LAN & INTERNET)",
                Font = Theme.FontDisplay(14f),
                ForeColor = Theme.TextPrimary,
                Dock = DockStyle.Top,
                Height = 32
            });

            var sendCard = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(14) };
            var sTbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = Color.Transparent };
            sTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 22f));
            sTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 42f));

            sTbl.Controls.Add(new Label { Text = "Tin nhắn hiện gọn góc màn hình máy MC trong 2 giây rồi tự mờ dần", Font = Theme.FontRegular(8.5f), ForeColor = Theme.AccentHover, Dock = DockStyle.Fill, BackColor = Color.Transparent }, 0, 0);

            var barTbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, BackColor = Color.Transparent };
            barTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 230f));
            barTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            barTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108f));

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

            _inboxFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                BackColor = Theme.BgRoot,
                Padding = new Padding(0, 10, 0, 8)
            };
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
        // TAB 4: SETTINGS PAGE (Includes Master Pass Đặc Biệt + Responsive!)
        // ============================================================
        private Panel BuildSettingsPage()
        {
            var page = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgRoot, Padding = new Padding(24, 18, 24, 18), AutoScroll = true, Visible = false };

            var root = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 4, BackColor = Color.Transparent };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

            root.Controls.Add(new Label { Text = "CÀI ĐẶT HỆ THỐNG, PASS ĐẶC BIỆT & CLOUD", Font = Theme.FontDisplay(14f), ForeColor = Theme.TextPrimary, Height = 34, Dock = DockStyle.Fill }, 0, 0);

            // CARD 1: MASTER PASS ĐẶC BIỆT (ZERO-PIN CONNECT TO ANY MACHINE!)
            var masterCard = new CardPanel { Dock = DockStyle.Fill, Height = 128, Padding = new Padding(18), Margin = new Padding(0, 4, 0, 12), BorderColor = Theme.Accent };
            var mpTbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = Color.Transparent };
            mpTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 22f));
            mpTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 22f));
            mpTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 42f));

            mpTbl.Controls.Add(new Label
            {
                Text = "★  PASS ĐẶC BIỆT (MASTER PASS — KẾT NỐI BẤT KỲ MÁY CON NÀO KHÔNG CẦN HỎI PIN)",
                Font = Theme.FontDisplay(9.2f),
                ForeColor = Theme.AccentHover,
                Dock = DockStyle.Fill,
                BackColor = Color.Transparent
            }, 0, 0);

            _lblMasterPassStatus = new Label
            {
                Text = HasActiveMasterPass()
                    ? "● Đã kích hoạt Pass Đặc Biệt — Bấm vào bất kỳ máy con nào là điều khiển ngay không cần thu thập PIN!"
                    : "Chưa nhập Pass Đặc Biệt (mặc định: " + AppRoleState.DefaultMasterPass + "). Nhập bên dưới để mở kết nối không cần PIN.",
                Font = Theme.FontRegular(8.5f),
                ForeColor = HasActiveMasterPass() ? Theme.Success : Theme.TextSecondary,
                Dock = DockStyle.Fill,
                BackColor = Color.Transparent
            };
            mpTbl.Controls.Add(_lblMasterPassStatus, 0, 1);

            var mpRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, BackColor = Color.Transparent };
            mpRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            mpRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130f));
            mpRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100f));

            _txtMasterPassSetting = new TextBox
            {
                Text = _config.HostMasterPass ?? "",
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 6, 8, 6),
                Font = Theme.FontMono(10.5f),
                BackColor = Theme.BgInput,
                ForeColor = Theme.Warning,
                BorderStyle = BorderStyle.FixedSingle,
                UseSystemPasswordChar = true
            };
            var btnSaveMaster = new RoundButton { Text = "Lưu Pass Chủ", NormalColor = Theme.Accent, HoverColor = Theme.AccentHover, Dock = DockStyle.Fill, Margin = new Padding(0, 4, 6, 4) };
            btnSaveMaster.Click += (s, e) => ApplyMasterPass(_txtMasterPassSetting.Text.Trim());

            var btnClearMaster = RoundButton.CreateSecondary("Xóa Pass", 92, 32);
            btnClearMaster.Dock = DockStyle.Fill;
            btnClearMaster.Margin = new Padding(0, 4, 0, 4);
            btnClearMaster.Click += (s, e) => { _txtMasterPassSetting.Text = ""; ApplyMasterPass(""); };

            mpRow.Controls.Add(_txtMasterPassSetting, 0, 0);
            mpRow.Controls.Add(btnSaveMaster, 1, 0);
            mpRow.Controls.Add(btnClearMaster, 2, 0);
            mpTbl.Controls.Add(mpRow, 0, 2);
            masterCard.Controls.Add(mpTbl);
            root.Controls.Add(masterCard, 0, 1);

            // CARD 2: Machine Name + Cloud Room Key
            var idCard = new CardPanel { Dock = DockStyle.Fill, Height = 108, Padding = new Padding(18), Margin = new Padding(0, 0, 0, 12) };
            var idTbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, BackColor = Color.Transparent };
            idTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            idTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160f));
            idTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 36f));
            idTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 36f));

            _lblSettingMyName = new Label { Text = "Tên hiển thị của máy Host này: " + _config.MachineName, Font = Theme.FontSemiBold(9.5f), ForeColor = Theme.TextPrimary, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, BackColor = Color.Transparent };
            var btnRen = RoundButton.CreateSecondary("Đổi tên máy", 148, 30);
            btnRen.Dock = DockStyle.Fill;
            btnRen.Margin = new Padding(6, 2, 0, 4);
            btnRen.Click += (s, e) => RenameLocalMachine();

            var roomFlow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Color.Transparent };
            roomFlow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 124f));
            roomFlow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            roomFlow.Controls.Add(new Label { Text = "Mã nhóm Cloud:", Font = Theme.FontSemiBold(9.2f), ForeColor = Theme.TextSecondary, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, BackColor = Color.Transparent }, 0, 0);
            _txtRoomKey = new TextBox { Text = _config.CloudRoomKey, Dock = DockStyle.Fill, Margin = new Padding(0, 5, 6, 5), Font = Theme.FontMono(9.8f), BackColor = Theme.BgInput, ForeColor = Theme.TextPrimary, BorderStyle = BorderStyle.FixedSingle };
            roomFlow.Controls.Add(_txtRoomKey, 1, 0);

            var btnSaveRoom = RoundButton.CreateSecondary("Lưu mã Cloud", 148, 30);
            btnSaveRoom.Dock = DockStyle.Fill;
            btnSaveRoom.Margin = new Padding(6, 3, 0, 3);
            btnSaveRoom.Click += (s, e) =>
            {
                string rk = _txtRoomKey.Text.Trim();
                if (string.IsNullOrEmpty(rk)) return;
                _config.CloudRoomKey = rk;
                _config.Save();
                _cloudPeers.Clear();
                _cloudSync.TriggerImmediateHeartbeat();
                new Thread(() => _cloudSync.FetchAllDevicesNow()) { IsBackground = true }.Start();
                SetFooter("Đã cập nhật mã nhóm Cloud ✓", Theme.Success);
            };

            idTbl.Controls.Add(_lblSettingMyName, 0, 0);
            idTbl.Controls.Add(btnRen, 1, 0);
            idTbl.Controls.Add(roomFlow, 0, 1);
            idTbl.Controls.Add(btnSaveRoom, 1, 1);
            idCard.Controls.Add(idTbl);
            root.Controls.Add(idCard, 0, 2);

            // CARD 3: Toggles
            var optCard = new CardPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(18) };
            var optTbl = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 7, BackColor = Color.Transparent };
            optTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            optTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 58f));

            int rIdx = 0;
            AddResponsiveToggleRow(optTbl, rIdx++, "Bật đồng bộ Cloud tự động (Nhà ↔ Công ty không cần Tailscale)", _config.EnableCloudSync, v => { _config.EnableCloudSync = v; _config.Save(); if (v) _cloudSync.Start(); });
            AddResponsiveToggleRow(optTbl, rIdx++, "Cho phép nhận tin nhắn LAN không cần nhập PIN", _config.AllowLanMessagesWithoutPin, v => { _config.AllowLanMessagesWithoutPin = v; _config.Save(); });
            AddResponsiveToggleRow(optTbl, rIdx++, "Chặn điều khiển ngược vào máy Host Chủ (Chế độ 1 chiều)", !_config.AllowIncomingRemoteOnHost, v => { _config.AllowIncomingRemoteOnHost = !v; _config.Save(); });
            AddResponsiveToggleRow(optTbl, rIdx++, "Phát âm thanh khi có tin nhắn mới", _config.PlayNotificationSound, v => { _config.PlayNotificationSound = v; _config.Save(); });
            AddResponsiveToggleRow(optTbl, rIdx++, "Ghim thông báo tin nhắn (tắt để tự mờ sau 2 giây)", _config.StickyToastByDefault, v => { _config.StickyToastByDefault = v; _config.Save(); });
            AddResponsiveToggleRow(optTbl, rIdx++, "Khởi động cùng Windows", _config.AutoStartWithWindows, v => { _config.AutoStartWithWindows = v; _config.Save(); AppConfig.SetAutoStart(v, Application.ExecutablePath); });
            AddResponsiveToggleRow(optTbl, rIdx++, "Thu nhỏ xuống khay hệ thống khi bấm nút X", _config.MinimizeToTrayOnClose, v => { _config.MinimizeToTrayOnClose = v; _config.Save(); });

            optCard.Controls.Add(optTbl);
            root.Controls.Add(optCard, 0, 3);

            page.Controls.Add(root);
            return page;
        }

        private void AddResponsiveToggleRow(TableLayoutPanel tbl, int row, string label, bool initial, Action<bool> onChange)
        {
            tbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 36f));
            var lbl = new Label { Text = label, Font = Theme.FontSemiBold(9f), ForeColor = Theme.TextPrimary, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, BackColor = Color.Transparent };
            var sw = new ToggleSwitch { Checked = initial, Margin = new Padding(6, 6, 0, 4) };
            sw.CheckedChanged += (s, e) => onChange(sw.Checked);
            lbl.Click += (s, e) => sw.Checked = !sw.Checked;
            tbl.Controls.Add(lbl, 0, row);
            tbl.Controls.Add(sw, 1, row);
        }

        private bool HasActiveMasterPass()
        {
            return !string.IsNullOrWhiteSpace(_config.HostMasterPass);
        }

        private string GetMasterBadgeText()
        {
            return HasActiveMasterPass() ? "★ Pass Chủ: BẬT" : "★ Nhập Pass Chủ";
        }

        internal void SelectPeerForPreview(string key)
        {
            _selectedDeviceKey = key;
            RefreshDevicesUi();
        }

        private void ApplyMasterPass(string pass)
        {
            _config.HostMasterPass = pass ?? "";
            _config.Save();
            if (_btnMasterBadge != null)
            {
                _btnMasterBadge.Text = GetMasterBadgeText();
                _btnMasterBadge.NormalColor = HasActiveMasterPass() ? Color.FromArgb(46, 26, 86) : Theme.BgElevated;
                _btnMasterBadge.BorderColor = HasActiveMasterPass() ? Theme.AccentHover : Theme.Border;
                _btnMasterBadge.ForeColor = HasActiveMasterPass() ? Theme.AccentHover : Theme.TextSecondary;
                _btnMasterBadge.Invalidate();
            }
            if (_lblMasterPassStatus != null)
            {
                _lblMasterPassStatus.ForeColor = HasActiveMasterPass() ? Theme.Success : Theme.TextSecondary;
                _lblMasterPassStatus.Text = HasActiveMasterPass()
                    ? "● Đã kích hoạt Pass Đặc Biệt — Kết nối bất kỳ máy con nào không cần hỏi PIN!"
                    : "Chưa nhập Pass Đặc Biệt (mặc định: " + AppRoleState.DefaultMasterPass + ").";
            }
            if (_txtMasterPassSetting != null) _txtMasterPassSetting.Text = _config.HostMasterPass;
            SetFooter(HasActiveMasterPass() ? "Đã kích hoạt Pass Đặc Biệt — Kết nối 1 chạm không cần PIN ✓" : "Đã xóa Pass Đặc Biệt.", Theme.Success);
        }

        private void PromptQuickMasterPass()
        {
            string entered = PinPromptDialog.Show(
                this,
                "Pass Đặc Biệt (Master Pass)",
                "Toàn bộ máy con",
                "Nhập Pass Đặc Biệt (mặc định: " + AppRoleState.DefaultMasterPass + ") để kết nối mọi máy không cần PIN:");
            if (entered == null) return;
            ApplyMasterPass(entered);
        }

        private string ResolveAuthSecretForDevice(DeviceRowModel dev)
        {
            // Priority 1: Master Pass if Host has entered it (zero prompts, connects to ANY Client!)
            if (HasActiveMasterPass()) return _config.HostMasterPass.Trim();
            // Priority 2: Saved per-device PIN
            if (dev != null && !string.IsNullOrEmpty(dev.SavedPin)) return dev.SavedPin;
            if (dev != null)
            {
                var saved = _config.FindSavedPeer(dev.MachineId) ?? _config.FindSavedPeer(dev.Address);
                if (saved != null && !string.IsNullOrEmpty(saved.SavedPin)) return saved.SavedPin;
            }
            return "";
        }

        // ============================================================
        // UNIFIED DEVICE LIST (LAN + CLOUD + SAVED)
        // ============================================================
        private void ResizeDeviceListRows()
        {
            if (_deviceListFlow == null || _deviceListFlow.IsDisposed) return;
            int w = Math.Max(220, _deviceListFlow.ClientSize.Width - 18);
            foreach (Control c in _deviceListFlow.Controls) c.Width = w;
        }

        private void RefreshDevicesUi()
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
                Address = NetworkHelpers.GetPrimaryLanIp(),
                Port = _config.Port,
                IsSelf = true,
                IsOnlineLan = true,
                InMyDevices = true,
                IsHostApp = AppRoleState.IsCompiledAsHost
            });

            foreach (var p in _lanPeers.Values)
            {
                var saved = _config.FindSavedPeer(p.MachineId) ?? _config.FindSavedPeer(p.IpAddress);
                string alias = saved != null ? saved.Alias : "";
                var m = new DeviceRowModel
                {
                    Key = p.MachineId,
                    MachineId = p.MachineId,
                    DeviceCode = !string.IsNullOrEmpty(p.DeviceCode) ? p.DeviceCode : AppConfig.GenerateDeviceCode(p.MachineId),
                    MachineName = p.MachineName,
                    Alias = alias,
                    DisplayName = !string.IsNullOrWhiteSpace(alias) ? alias : p.MachineName,
                    Address = p.IpAddress,
                    Port = p.Port,
                    SavedPin = saved != null ? saved.SavedPin : "",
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
                    if (string.IsNullOrEmpty(existing.DeviceCode) && !string.IsNullOrEmpty(cp.DeviceCode))
                        existing.DeviceCode = cp.DeviceCode;
                    if (!existing.IsOnlineLan && cp.IsOnlineCloud) existing.InMyDevices = true;
                }
                else
                {
                    var saved = _config.FindSavedPeer(cp.MachineId) ?? _config.FindSavedPeer(cp.LanIp);
                    string alias = saved != null ? saved.Alias : "";
                    var m = new DeviceRowModel
                    {
                        Key = cp.MachineId,
                        MachineId = cp.MachineId,
                        DeviceCode = !string.IsNullOrEmpty(cp.DeviceCode) ? cp.DeviceCode : AppConfig.GenerateDeviceCode(cp.MachineId),
                        MachineName = cp.MachineName,
                        Alias = alias,
                        DisplayName = !string.IsNullOrWhiteSpace(alias) ? alias : cp.MachineName,
                        Address = !string.IsNullOrEmpty(cp.LanIp) ? cp.LanIp : ("cloud://" + cp.MachineId),
                        Port = cp.Port > 0 ? cp.Port : _config.Port,
                        SavedPin = saved != null ? saved.SavedPin : "",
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
                    DisplayName = sp.DisplayName,
                    Address = sp.Address,
                    Port = sp.Port > 0 ? sp.Port : _config.Port,
                    SavedPin = sp.SavedPin ?? "",
                    IsOnlineLan = false,
                    IsOnlineCloud = false,
                    InMyDevices = sp.Pinned,
                    IsRecent = sp.LastConnectedUtc > 0 || !sp.Pinned,
                    LastConnectedUtc = sp.LastConnectedUtc
                });
            }

            _currentDeviceModels = models;

            if (!models.Any(m => m.Key == _selectedDeviceKey))
            {
                var firstRemote = models.FirstOrDefault(m => !m.IsSelf && m.IsAnyOnline) ?? models.FirstOrDefault(m => !m.IsSelf) ?? models.First();
                _selectedDeviceKey = firstRemote.Key;
            }

            string query = GetRealText(_txtSearchDevices).ToLowerInvariant();
            Func<DeviceRowModel, bool> matches = m =>
            {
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

            int myOnline = myList.Count(x => x.IsAnyOnline);
            int recOnline = recentList.Count(x => x.IsAnyOnline);

            _deviceListFlow.SuspendLayout();
            _deviceListFlow.Controls.Clear();

            int rowW = Math.Max(220, _deviceListFlow.ClientSize.Width - 18);

            _deviceListFlow.Controls.Add(CreateSectionHeader(
                (_myDevicesExpanded ? "▾  " : "▸  ") + "Thiết bị của tôi (" + myOnline + "/" + myList.Count + ")",
                rowW,
                () => { _myDevicesExpanded = !_myDevicesExpanded; RefreshDevicesUi(); }));

            if (_myDevicesExpanded)
            {
                foreach (var m in myList)
                    _deviceListFlow.Controls.Add(CreateDeviceListRow(m, rowW));
            }

            _deviceListFlow.Controls.Add(CreateSectionHeader(
                (_recentExpanded ? "▾  " : "▸  ") + "Kết nối gần đây (" + recOnline + "/" + recentList.Count + ")",
                rowW,
                () => { _recentExpanded = !_recentExpanded; RefreshDevicesUi(); }));

            if (_recentExpanded)
            {
                if (recentList.Count == 0)
                {
                    _deviceListFlow.Controls.Add(new Label
                    {
                        Text = "Chưa có lịch sử kết nối gần đây.",
                        Font = Theme.FontRegular(8.4f),
                        ForeColor = Theme.TextMuted,
                        Size = new Size(rowW, 26),
                        Padding = new Padding(12, 4, 0, 0)
                    });
                }
                else
                {
                    foreach (var m in recentList)
                        _deviceListFlow.Controls.Add(CreateDeviceListRow(m, rowW));
                }
            }

            _deviceListFlow.ResumeLayout();
            RenderSelectedDeviceDetail();
            RefreshMessagesDropdown();
        }

        private Control CreateSectionHeader(string text, int width, Action onClick)
        {
            var lbl = new Label
            {
                Text = text,
                Font = Theme.FontSemiBold(8.6f),
                ForeColor = Theme.TextSecondary,
                Size = new Size(width, 28),
                Padding = new Padding(4, 6, 0, 0),
                Cursor = Cursors.Hand,
                Margin = new Padding(0, 4, 0, 2)
            };
            lbl.Click += (s, e) => onClick();
            return lbl;
        }

        private Control CreateDeviceListRow(DeviceRowModel m, int width)
        {
            bool selected = (m.Key == _selectedDeviceKey);
            var row = new Panel
            {
                Size = new Size(width, 40),
                Margin = new Padding(0, 1, 0, 1),
                Cursor = Cursors.Hand,
                BackColor = Color.Transparent
            };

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
                    using (var p = Theme.CreateRoundRect(rect, 8))
                    using (var br = new SolidBrush(Theme.BgSelected))
                    using (var pen = new Pen(Theme.Accent, 1f))
                    {
                        pe.Graphics.FillPath(br, p);
                        pe.Graphics.DrawPath(pen, p);
                    }
                }
                else if (hovered)
                {
                    using (var p = Theme.CreateRoundRect(rect, 8))
                    using (var br = new SolidBrush(Theme.BgElevated))
                        pe.Graphics.FillPath(br, p);
                }

                var iconKind = m.IsSelf ? VectorIconKind.AdminPin : VectorIconKind.WinGrid;
                Color iconColor = m.IsOnlineLan ? Theme.AccentHover : (m.IsOnlineCloud ? Theme.Success : Theme.TextMuted);
                VectorIconRenderer.Draw(pe.Graphics, iconKind, new RectangleF(10, 11, 17, 17), iconColor);

                TextRenderer.DrawText(
                    pe.Graphics,
                    m.DisplayName,
                    selected ? Theme.FontBold(9.3f) : Theme.FontSemiBold(9.1f),
                    new Rectangle(34, 0, Math.Max(60, row.Width - 130), row.Height),
                    m.IsAnyOnline ? Theme.TextPrimary : Theme.TextSecondary,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

                TextRenderer.DrawText(
                    pe.Graphics,
                    AppConfig.FormatDeviceCode(m.DeviceCode),
                    Theme.FontRegular(8.6f),
                    new Rectangle(Math.Max(90, row.Width - 94), 0, 86, row.Height),
                    selected ? Theme.AccentHover : Theme.TextMuted,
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
            if (sel == null) return;

            _lblDetailName.Text = sel.DisplayName;
            _lblDetailFeedback.Text = "";

            if (sel.IsSelf)
            {
                _lblDetailSub.ForeColor = Theme.Success;
                _lblDetailSub.Text = "● Máy Host Chủ  •  ID: " + AppConfig.FormatDeviceCode(sel.DeviceCode) + "  •  IP: " + sel.Address;
                _lblDetailActiveWin.Text = _config.EnableCloudSync ? "Cloud Sync Đang Bật (Nhóm: " + _config.CloudRoomKey + ")" : "Chỉ dùng LAN nội bộ";
                _remoteActionsTable.Visible = false;
                _selfInfoContainer.Visible = true;
            }
            else
            {
                string statusText = sel.IsOnlineLan
                    ? "● Trực tuyến LAN"
                    : (sel.IsOnlineCloud ? "● Trực tuyến Internet (Chờ gọi)" : "○ Ngoại tuyến");
                _lblDetailSub.ForeColor = sel.IsOnlineLan ? Theme.Success : (sel.IsOnlineCloud ? Theme.AccentHover : Theme.TextMuted);
                string authHint = HasActiveMasterPass()
                    ? "  •  ★ Pass Chủ Sẵn Sàng"
                    : (!string.IsNullOrEmpty(sel.SavedPin) ? "  •  Đã nhớ PIN ✓" : "");
                _lblDetailSub.Text = statusText + "  •  ID: " + AppConfig.FormatDeviceCode(sel.DeviceCode) + authHint;

                SnapshotCacheEntry snap = null;
                if (!string.IsNullOrEmpty(sel.MachineId)) _snapshots.TryGetValue(sel.MachineId, out snap);
                string win = (snap != null && !string.IsNullOrEmpty(snap.ActiveWindow)) ? snap.ActiveWindow : sel.ActiveWindow;
                _lblDetailActiveWin.Text = string.IsNullOrWhiteSpace(win)
                    ? ("Địa chỉ: " + sel.Address)
                    : ("Đang mở: " + win + (snap != null && snap.CapturedAt > DateTime.MinValue ? ("  •  Ảnh lúc " + snap.CapturedAt.ToString("HH:mm:ss")) : ""));

                _remoteActionsTable.Visible = true;
                _selfInfoContainer.Visible = false;
            }
        }

        // ============================================================
        // MONITOR WALL & SNAPSHOTS
        // ============================================================
        private void RebuildMonitorWall()
        {
            if (_monitorGridFlow == null || IsDisposed) return;

            var remotes = _currentDeviceModels.Where(x => !x.IsSelf)
                .OrderByDescending(x => x.IsOnlineLan)
                .ThenByDescending(x => x.IsOnlineCloud)
                .ThenBy(x => x.DisplayName)
                .ToList();

            int onlineCount = remotes.Count(x => x.IsAnyOnline);
            _lblMonitorSummary.Text = string.Format(
                "Đang có {0}/{1} máy con trực tuyến • Bấm vào ảnh để phóng to hoặc bấm 'Kết nối' để điều khiển.",
                onlineCount, remotes.Count);

            _monitorGridFlow.SuspendLayout();
            foreach (Control old in _monitorGridFlow.Controls) old.Dispose();
            _monitorGridFlow.Controls.Clear();

            if (remotes.Count == 0)
            {
                var emptyCard = new CardPanel { Size = new Size(560, 96), Margin = new Padding(4), Padding = new Padding(18) };
                emptyCard.Controls.Add(new Label
                {
                    Text = "Chưa phát hiện máy con nào (LAN hoặc Cloud).\nChạy PassionRemote_Client.exe trên các máy công ty — chúng sẽ tự xuất hiện tại đây!",
                    Font = Theme.FontRegular(9.3f),
                    ForeColor = Theme.TextSecondary,
                    Dock = DockStyle.Fill,
                    BackColor = Color.Transparent
                });
                _monitorGridFlow.Controls.Add(emptyCard);
            }
            else
            {
                foreach (var dev in remotes) _monitorGridFlow.Controls.Add(CreateMonitorCard(dev));
            }

            _monitorGridFlow.ResumeLayout();
        }

        private Control CreateMonitorCard(DeviceRowModel dev)
        {
            var card = new CardPanel
            {
                Size = new Size(286, 260),
                FillColor = Theme.BgSurface,
                BorderColor = dev.IsAnyOnline ? Theme.Accent : Theme.Border,
                Margin = new Padding(0, 0, 12, 12)
            };

            var pic = new PictureBox
            {
                Location = new Point(10, 10),
                Size = new Size(266, 150),
                BackColor = Color.FromArgb(8, 5, 16),
                SizeMode = PictureBoxSizeMode.Zoom,
                Cursor = Cursors.Hand
            };

            SnapshotCacheEntry snap = null;
            if (!string.IsNullOrEmpty(dev.MachineId)) _snapshots.TryGetValue(dev.MachineId, out snap);

            if (snap != null && snap.JpegBytes != null && snap.JpegBytes.Length > 0)
            {
                try
                {
                    using (var ms = new MemoryStream(snap.JpegBytes))
                    using (var tmp = Image.FromStream(ms))
                        pic.Image = new Bitmap(tmp);
                }
                catch { }
            }
            else
            {
                pic.Paint += (s, pe) =>
                {
                    TextRenderer.DrawText(pe.Graphics, dev.IsAnyOnline ? "Bấm '🔄 Refresh' để chụp ảnh" : "Máy đang ngoại tuyến",
                        Theme.FontRegular(8.5f), pic.ClientRectangle, Theme.TextMuted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                };
            }
            pic.Click += (s, e) => OpenSnapshotLightboxForDevice(dev);

            string badge = dev.IsOnlineLan ? "● LAN" : (dev.IsOnlineCloud ? "● Internet" : "○ Offline");
            Color badgeColor = dev.IsOnlineLan ? Theme.Success : (dev.IsOnlineCloud ? Theme.AccentHover : Theme.TextMuted);

            var lblName = new Label { Text = dev.DisplayName, Font = Theme.FontDisplay(10.5f), ForeColor = Theme.TextPrimary, Location = new Point(12, 166), Size = new Size(188, 20), AutoEllipsis = true, BackColor = Color.Transparent };
            var lblBadge = new Label { Text = badge, Font = Theme.FontSemiBold(8f), ForeColor = badgeColor, Location = new Point(202, 168), Size = new Size(74, 18), TextAlign = ContentAlignment.MiddleRight, BackColor = Color.Transparent };

            string winTitle = (snap != null && !string.IsNullOrEmpty(snap.ActiveWindow)) ? snap.ActiveWindow : dev.ActiveWindow;
            string timeText = (snap != null && snap.CapturedAt > DateTime.MinValue) ? ("Ảnh " + snap.CapturedAt.ToString("HH:mm:ss")) : (dev.IsAnyOnline ? "Chưa chụp" : "Ngoại tuyến");
            var lblWin = new Label { Text = string.IsNullOrWhiteSpace(winTitle) ? timeText : (timeText + " • " + winTitle), Font = Theme.FontRegular(8f), ForeColor = Theme.TextSecondary, Location = new Point(12, 189), Size = new Size(262, 18), AutoEllipsis = true, BackColor = Color.Transparent };

            var btnRefresh = RoundButton.CreateSecondary("↻ Refresh", 88, 30);
            btnRefresh.Font = Theme.FontSemiBold(8.2f);
            btnRefresh.Location = new Point(12, 217);
            btnRefresh.Click += (s, e) =>
            {
                btnRefresh.Enabled = false;
                btnRefresh.Text = "Đang chụp...";
                CaptureSnapshotForDeviceAsync(dev, res =>
                {
                    SafeUi(() =>
                    {
                        if (!btnRefresh.IsDisposed) { btnRefresh.Enabled = true; btnRefresh.Text = "↻ Refresh"; }
                        if (_pageMonitor.Visible) RebuildMonitorWall();
                    });
                });
            };

            var btnConnect = new RoundButton { Text = "Kết nối", Font = Theme.FontBold(8.3f), NormalColor = Theme.Accent, HoverColor = Theme.AccentHover, Location = new Point(106, 217), Size = new Size(90, 30) };
            btnConnect.Click += (s, e) => ConnectToDeviceSmart(dev, false);

            var btnChat = RoundButton.CreateSecondary("Nhắn tin", 72, 30);
            btnChat.Font = Theme.FontSemiBold(8.2f);
            btnChat.Location = new Point(202, 217);
            btnChat.Click += (s, e) => OpenChatToDeviceSmart(dev);

            card.Controls.AddRange(new Control[] { pic, lblName, lblBadge, lblWin, btnRefresh, btnConnect, btnChat });
            return card;
        }

        private void RefreshAllSnapshots()
        {
            var targets = _currentDeviceModels.Where(x => !x.IsSelf && x.IsAnyOnline).ToList();
            if (targets.Count == 0)
            {
                new Thread(() => _cloudSync.FetchAllDevicesNow()) { IsBackground = true }.Start();
                SetFooter("Chưa thấy máy con nào trực tuyến — đang đồng bộ lại Cloud...", Theme.Warning);
                return;
            }

            _btnRefreshAllSnaps.Enabled = false;
            _btnRefreshAllSnaps.Text = "Đang chụp " + targets.Count + " máy...";
            int remaining = targets.Count;
            foreach (var dev in targets)
            {
                var copy = dev;
                CaptureSnapshotForDeviceAsync(copy, res =>
                {
                    int left = Interlocked.Decrement(ref remaining);
                    SafeUi(() =>
                    {
                        if (_pageMonitor.Visible) RebuildMonitorWall();
                        if (left <= 0)
                        {
                            _btnRefreshAllSnaps.Enabled = true;
                            _btnRefreshAllSnaps.Text = "↻  Chụp tất cả (Refresh)";
                            SetFooter("Đã cập nhật ảnh chụp màn hình mới nhất ✓", Theme.Success);
                        }
                    });
                });
            }
        }

        private void CaptureSnapshotForDeviceAsync(DeviceRowModel dev, Action<SnapshotResult> callback)
        {
            new Thread(() =>
            {
                SnapshotResult res = null;
                string secret = ResolveAuthSecretForDevice(dev);

                if (dev.IsOnlineLan && !string.IsNullOrEmpty(secret))
                {
                    res = RemoteClientSession.CaptureLanSnapshot(_config, dev.Address, dev.Port, secret);
                }

                if ((res == null || !res.Success) && _config.EnableCloudSync && !string.IsNullOrEmpty(dev.MachineId))
                {
                    res = _cloudSync.RequestCloudSnapshot(dev.MachineId, 28);
                }

                if (res != null && res.Success && !string.IsNullOrEmpty(dev.MachineId))
                {
                    SafeUi(() =>
                    {
                        _snapshots[dev.MachineId] = new SnapshotCacheEntry
                        {
                            JpegBytes = res.JpegBytes,
                            ActiveWindow = res.ActiveWindow,
                            CapturedAt = res.CapturedAt,
                            ViaCloud = res.ViaCloud
                        };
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

            _lblDetailFeedback.ForeColor = Theme.AccentHover;
            _lblDetailFeedback.Text = sel.IsOnlineLan ? "Đang chụp nhanh qua LAN..." : "Đang chụp qua Cloud Internet (3–18 giây)...";

            CaptureSnapshotForDeviceAsync(sel, res =>
            {
                SafeUi(() =>
                {
                    if (res != null && res.Success)
                    {
                        _lblDetailFeedback.ForeColor = Theme.Success;
                        _lblDetailFeedback.Text = "Đã chụp màn hình lúc " + res.CapturedAt.ToString("HH:mm:ss") + " ✓";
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

        // ============================================================
        // SMART ON-DEMAND CONNECT (USES MASTER PASS AUTOMATICALLY!)
        // ============================================================
        private void ConnectToDeviceSmart(DeviceRowModel dev, bool viewOnly)
        {
            if (dev == null || dev.IsSelf) return;

            string secret = ResolveAuthSecretForDevice(dev);
            if (string.IsNullOrEmpty(secret))
            {
                secret = PinPromptDialog.Show(this, dev.DisplayName, dev.Address, "Nhập mã PIN máy con (hoặc cài Pass Đặc Biệt trong Cài đặt để bỏ qua bước này):");
                if (string.IsNullOrEmpty(secret)) return;
            }

            if (dev.IsOnlineLan)
            {
                OpenRemoteToPeer(dev.DisplayName, dev.Address, dev.Port, secret, viewOnly);
                return;
            }

            if (_config.EnableCloudSync && !string.IsNullOrEmpty(dev.MachineId) && dev.IsOnlineCloud)
            {
                SetFooter("Đang đánh thức " + dev.DisplayName + " mở đường hầm Internet...", Theme.AccentHover);
                if (_lblDetailFeedback != null)
                {
                    _lblDetailFeedback.ForeColor = Theme.AccentHover;
                    _lblDetailFeedback.Text = "⏳ Đang đánh thức " + dev.DisplayName + " mở kết nối Internet...";
                }

                new Thread(() =>
                {
                    string tunnelUrl = _cloudSync.RequestWakeTunnel(dev.MachineId, 38);
                    SafeUi(() =>
                    {
                        if (!string.IsNullOrEmpty(tunnelUrl))
                        {
                            if (_lblDetailFeedback != null) { _lblDetailFeedback.ForeColor = Theme.Success; _lblDetailFeedback.Text = "Đã mở đường hầm Internet — đang kết nối ✓"; }
                            OpenRemoteToPeer(dev.DisplayName, tunnelUrl, dev.Port, secret, viewOnly);
                        }
                        else
                        {
                            if (_lblDetailFeedback != null) { _lblDetailFeedback.ForeColor = Theme.Danger; _lblDetailFeedback.Text = "Không đánh thức được " + dev.DisplayName + "."; }
                        }
                    });
                }) { IsBackground = true, Name = "WakeTunnel" }.Start();
                return;
            }

            OpenRemoteToPeer(dev.DisplayName, dev.Address, dev.Port, secret, viewOnly);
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
            _config.UpsertSavedPeer(sel.MachineId, sel.MachineName, sel.Address, sel.Port, sel.SavedPin, true, newAlias, sel.DeviceCode);
            RefreshDevicesUi();
        }

        private void RenameLocalMachine()
        {
            string newName = RenameDeviceDialog.Show(this, "Đổi tên máy tính này", "Tên gợi nhớ hiển thị với các máy khác:", _config.MachineName);
            if (string.IsNullOrWhiteSpace(newName)) return;

            _config.MachineName = newName;
            _config.Save();
            _hostServer.BroadcastBeaconOnce();
            _cloudSync.TriggerImmediateHeartbeat();
            if (_lblSettingMyName != null) _lblSettingMyName.Text = "Tên hiển thị của máy Host này: " + _config.MachineName;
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
            _lblDetailFeedback.ForeColor = Theme.AccentHover;
            _lblDetailFeedback.Text = "Đang gửi tệp " + Path.GetFileName(filePath) + "...";

            new Thread(() =>
            {
                string targetAddr = sel.Address;
                if (!sel.IsOnlineLan && _config.EnableCloudSync && !string.IsNullOrEmpty(sel.MachineId) && sel.IsOnlineCloud)
                {
                    string url = _cloudSync.RequestWakeTunnel(sel.MachineId, 35);
                    if (!string.IsNullOrEmpty(url)) targetAddr = url;
                }

                var res = RemoteClientSession.SendQuickFile(_config, targetAddr, sel.Port, pin, filePath, replyAddr);
                SafeUi(() =>
                {
                    if (res.Success)
                    {
                        _lblDetailFeedback.ForeColor = Theme.Success;
                        _lblDetailFeedback.Text = "Đã gửi tệp '" + Path.GetFileName(filePath) + "' ✓";
                    }
                    else if (res.WrongPinOrAuthRequired)
                    {
                        string entered = PinPromptDialog.Show(this, sel.DisplayName, sel.Address, "Nhập PIN của " + sel.DisplayName + ":");
                        if (!string.IsNullOrEmpty(entered)) SendFileToSelectedDevice(filePath, entered);
                    }
                    else
                    {
                        _lblDetailFeedback.ForeColor = Theme.Danger;
                        _lblDetailFeedback.Text = "Lỗi gửi tệp: " + res.ErrorMessage;
                    }
                });
            }) { IsBackground = true }.Start();
        }

        private void ActionOpenProperties()
        {
            var sel = GetSelectedDevice();
            if (sel == null) return;

            var res = DevicePropertiesDialog.Show(
                this, _config, sel.MachineId, sel.MachineName, sel.Alias, sel.DeviceCode,
                sel.Address, sel.Port, sel.SavedPin, sel.InMyDevices, sel.IsAnyOnline, sel.IsSelf);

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
                else _config.UpsertSavedPeer(sel.MachineId, sel.MachineName, res.Address, sel.Port, res.Pin, res.Pinned, res.Alias, sel.DeviceCode);
                RefreshDevicesUi();
            }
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
                secret = PinPromptDialog.Show(this, sel.DisplayName, sel.Address, "Nhập PIN của " + sel.DisplayName + ":");
                if (string.IsNullOrEmpty(secret)) return;
            }

            _lblDetailFeedback.ForeColor = Theme.AccentHover;
            _lblDetailFeedback.Text = "Đang gửi lệnh " + actionLabel + "...";

            new Thread(() =>
            {
                if (!sel.IsOnlineLan && _config.EnableCloudSync && !string.IsNullOrEmpty(sel.MachineId) && sel.IsOnlineCloud)
                {
                    bool sent = _cloudSync.SendCloudPowerCommand(sel.MachineId, secret, action);
                    SafeUi(() => { _lblDetailFeedback.ForeColor = sent ? Theme.Success : Theme.Danger; _lblDetailFeedback.Text = sent ? ("Đã gửi lệnh '" + actionLabel + "' qua Cloud ✓") : "Lỗi gửi lệnh Cloud."; });
                    return;
                }

                var res = RemoteClientSession.SendPowerCommand(_config, sel.Address, sel.Port, secret, action);
                SafeUi(() =>
                {
                    if (res.Success) { _lblDetailFeedback.ForeColor = Theme.Success; _lblDetailFeedback.Text = "Đã thực thi '" + actionLabel + "' ✓"; }
                    else if (res.WrongPinOrAuthRequired)
                    {
                        string entered = PinPromptDialog.Show(this, sel.DisplayName, sel.Address, "Sai mật khẩu. Nhập lại PIN:");
                        if (!string.IsNullOrEmpty(entered)) ExecuteRemotePowerAction(action, actionLabel, entered);
                    }
                    else { _lblDetailFeedback.ForeColor = Theme.Danger; _lblDetailFeedback.Text = "Lỗi: " + res.ErrorMessage; }
                });
            }) { IsBackground = true }.Start();
        }

        private void ConnectManual(bool openChat, bool viewOnly)
        {
            string raw = GetRealText(_txtConnAddr);
            string pin = GetRealText(_txtConnPin);
            if (string.IsNullOrWhiteSpace(raw)) { SetFooter("Vui lòng nhập IP, ID 9 số hoặc Link Internet.", Theme.Warning); return; }

            string cleanDigits = raw.Replace(" ", "");
            var matchModel = _currentDeviceModels.FirstOrDefault(m => !m.IsSelf && ((m.DeviceCode ?? "").Replace(" ", "") == cleanDigits || string.Equals(m.Address, raw, StringComparison.OrdinalIgnoreCase)));
            if (matchModel != null)
            {
                if (!string.IsNullOrEmpty(pin))
                    _config.UpsertSavedPeer(matchModel.MachineId, matchModel.MachineName, matchModel.Address, matchModel.Port, pin, null, null, matchModel.DeviceCode);
                if (openChat) OpenChatToDeviceSmart(matchModel);
                else ConnectToDeviceSmart(matchModel, viewOnly);
                return;
            }

            if (string.IsNullOrEmpty(pin) && HasActiveMasterPass()) pin = _config.HostMasterPass.Trim();
            if (openChat) OpenChatWithPeer(raw, raw, _config.Port, null);
            else OpenRemoteToPeer(raw, raw, _config.Port, pin, viewOnly);
        }

        private void OpenRemoteToPeer(string name, string address, int port, string pin, bool viewOnly)
        {
            if (string.IsNullOrEmpty(pin))
            {
                pin = PinPromptDialog.Show(this, name, address, "Nhập mã PIN của " + name + ":");
                if (string.IsNullOrEmpty(pin)) return;
            }
            var viewer = new RemoteViewerForm(_config, name, address, port, pin, (pN, pA, pP) => OpenChatWithPeer(pN, pA, pP, null), viewOnly);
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
                    else OpenRemoteToPeer(pName, pAddr, pPort, HasActiveMasterPass() ? _config.HostMasterPass.Trim() : "", false);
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
            if (onlineRemotes.Count > 0)
                items.Add(new PillDropdownItem("__ALL_ONLINE__", "Tất cả máy đang Online (" + onlineRemotes.Count + ")", Theme.Success, null));
            foreach (var m in _currentDeviceModels.Where(x => !x.IsSelf))
                items.Add(new PillDropdownItem(m.Key, m.DisplayName + (m.IsOnlineLan ? " [LAN]" : (m.IsOnlineCloud ? " [Net]" : " [Off]")), m.IsOnlineLan ? Theme.Success : (m.IsOnlineCloud ? Theme.AccentHover : Theme.TextMuted), m));
            if (items.Count == 0)
                items.Add(new PillDropdownItem("__NONE__", "Chưa có máy con...", Theme.TextMuted, null));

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

            if (sel.Key == "__ALL_ONLINE__")
            {
                var targets = _currentDeviceModels.Where(x => !x.IsSelf && x.IsAnyOnline).ToList();
                foreach (var t in targets) SendMessageToDeviceSmart(t, text);
                SetFooter("Đã gửi tới " + targets.Count + " máy con ✓", Theme.Success);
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
                if (dev.IsOnlineLan)
                {
                    var res = RemoteClientSession.SendQuickMessage(_config, dev.Address, dev.Port, ResolveAuthSecretForDevice(dev), text, GetBestReplyAddress());
                    ok = res.Success;
                }
                if (!ok && _config.EnableCloudSync && !string.IsNullOrEmpty(dev.MachineId))
                    ok = _cloudSync.SendCloudMessage(dev.MachineId, text);

                SafeUi(() =>
                {
                    if (ok)
                    {
                        string chatKey = dev.IsOnlineLan ? dev.Address : ("cloud://" + dev.MachineId);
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
                    string secret = HasActiveMasterPass() ? _config.HostMasterPass.Trim() : (saved != null ? saved.SavedPin : "");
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

            var textStack = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
            textStack.Controls.Add(new Label { Text = rec.Text, Font = Theme.FontRegular(9.2f), ForeColor = Theme.TextPrimary, Dock = DockStyle.Bottom, Height = 20, AutoEllipsis = true, BackColor = Color.Transparent });
            textStack.Controls.Add(new Label { Text = (rec.IsOutgoing ? "↗ " : "↙ ") + rec.SenderName + "  •  " + rec.Timestamp.ToString("HH:mm"), Font = Theme.FontSemiBold(8.4f), ForeColor = rec.IsOutgoing ? Theme.Success : Theme.AccentHover, Dock = DockStyle.Top, Height = 18, BackColor = Color.Transparent });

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
            if (_tunnelManager.IsRunning) _tunnelManager.StopTunnel();
            else { _btnToggleTunnel.Enabled = false; _btnToggleTunnel.Text = "Đang bật..."; _tunnelManager.StartTunnelAsync(_config.Port); }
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
            menu.Items.Add("Mở Giám sát màn hình", null, (s, e) => { RestoreFromTray(); SwitchTab(2); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Thoát hẳn", null, (s, e) => { _reallyExiting = true; Close(); });
            return menu;
        }

        private void RestoreFromTray() { Show(); WindowState = FormWindowState.Normal; BringToFront(); Activate(); }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_ownsServices)
            {
                AppRoleState.IsRuntimeAdminUnlocked = false;
                if (_refreshTimer != null) _refreshTimer.Dispose();
                _hostServer.ChatMessageReceived -= OnIncomingChat;
                _cloudSync.CloudChatReceived -= OnIncomingChat;
                _appIcon.Dispose();
                base.OnFormClosing(e);
                if (_onRelockToClient != null) _onRelockToClient();
                return;
            }

            if (!_reallyExiting && e.CloseReason == CloseReason.UserClosing && _config.MinimizeToTrayOnClose)
            {
                e.Cancel = true;
                Hide();
                if (_trayIcon != null) _trayIcon.ShowBalloonTip(1800, "PassionRemote Host đang chạy ngầm", "Bấm đúp biểu tượng ở khay hệ thống để mở lại.", ToolTipIcon.Info);
                return;
            }

            if (_refreshTimer != null) _refreshTimer.Dispose();
            _cloudSync.Dispose();
            _tunnelManager.Dispose();
            _hostServer.Dispose();
            if (_trayIcon != null) { _trayIcon.Visible = false; _trayIcon.Dispose(); }
            _appIcon.Dispose();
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

        private static string FormatPin(string pin)
        {
            if (string.IsNullOrEmpty(pin) || pin.Length != 6) return pin ?? "";
            return pin.Substring(0, 3) + " " + pin.Substring(3, 3);
        }

        private void CopyText(string text, string log) { try { Clipboard.SetText(text); SetFooter(log, Theme.Success); } catch { } }
        private void SetFooter(string msg, Color color) { SafeUi(() => { if (_lblFooterStatus != null) { _lblFooterStatus.ForeColor = color; _lblFooterStatus.Text = "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg; } }); }
        private void SafeUi(Action action) { if (IsDisposed) return; try { if (InvokeRequired) BeginInvoke(action); else action(); } catch { } }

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
            public string DisplayName { get; set; }
            public string Address { get; set; }
            public int Port { get; set; }
            public string SavedPin { get; set; }
            public string ActiveWindow { get; set; }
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
