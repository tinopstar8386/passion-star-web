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
    /// Full Admin Host Controller UI (PassionRemote_Host.exe, or unlocked via hidden code inside Client).
    /// Supports Direct LAN + On-Demand Cloud Internet Wake + Refresh-Only Screenshot Monitor Wall!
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

        // Devices Page (Reference Image Layout)
        private TextBox _txtSearchDevices;
        private FlowLayoutPanel _deviceListFlow;
        private Panel _deviceDetailPanel;
        private bool _myDevicesExpanded = true;
        private bool _recentExpanded = true;
        private string _selectedDeviceKey = "__SELF__";
        private List<DeviceRowModel> _currentDeviceModels = new List<DeviceRowModel>();

        // Detail panel controls
        private Label _lblDetailName;
        private RoundButton _btnDetailRename;
        private Label _lblDetailSub;
        private Label _lblDetailActiveWin;
        private Panel _remoteActionsContainer;
        private Panel _selfInfoContainer;
        private ActionTileButton _tileControl;
        private ActionTileButton _tileView;
        private ActionTileButton _tileSnap;
        private ActionTileButton _tileFile;
        private ActionTileButton _tileMsg;
        private ActionTileButton _tileProps;
        private RoundButton _btnLockDevice;
        private PillDropdown _ddPowerMenu;
        private DashedDropZonePanel _dropZone;
        private Label _lblDetailFeedback;

        // Monitor Wall Page
        private FlowLayoutPanel _monitorGridFlow;
        private Label _lblMonitorSummary;
        private RoundButton _btnRefreshAllSnaps;

        // Connect Page controls
        private TextBox _txtConnAddr;
        private TextBox _txtConnPin;
        private Label _lblConnectLanIp;
        private Label _lblConnectPin;
        private Label _lblConnectTunnel;
        private RoundButton _btnToggleTunnel;
        private RoundButton _btnCopyTunnel;
        private bool _pinVisible = true;

        // Messages Page controls
        private PillDropdown _ddMsgTarget;
        private TextBox _txtQuickBroadcast;
        private FlowLayoutPanel _inboxFlow;

        // Settings Page controls
        private Label _lblSettingMyName;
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
            _config = config;
            _onRelockToClient = onRelockToClient;
            _ownsServices = (sharedServer == null);
            _hostServer = sharedServer ?? new RemoteHostServer(_config);
            _tunnelManager = sharedTunnel ?? new CloudflareTunnelManager();
            _cloudSync = sharedCloud ?? new CloudSyncManager(_config, _hostServer, _tunnelManager, true);
            _appIcon = Theme.CreateAppIcon();

            Text = AppRoleState.IsCompiledAsHost
                ? "PassionRemote Host — Quản lý, Giám sát & Điều khiển Thiết bị"
                : "PassionRemote [Chế độ Quản trị Tạm thời]";
            Size = new Size(1060, 700);
            MinimumSize = new Size(940, 640);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.BgRoot;
            ForeColor = Theme.TextPrimary;
            Icon = _appIcon;
            NativeMethods.ApplyDarkTitleBar(Handle, true);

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
                try
                {
                    _hostServer.Start();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        "Không thể mở cổng " + _config.Port + ": " + ex.Message,
                        "PassionRemote Host",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
                if (_config.EnableCloudSync)
                {
                    _cloudSync.Start();
                }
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

            SwitchTab(1); // Open straight to Devices tab (matching reference image!)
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
                    SetFooter("Đã mở đường hầm Internet: " + url, Theme.Success);
                });
            };
            _tunnelManager.TunnelStopped += reason =>
            {
                SafeUi(() =>
                {
                    if (_lblConnectTunnel != null) { _lblConnectTunnel.Text = "Đang tắt — Chỉ cần bật khi muốn máy khác gọi vào máy Host này"; _lblConnectTunnel.ForeColor = Theme.TextSecondary; }
                    if (_btnToggleTunnel != null)
                    {
                        _btnToggleTunnel.Text = "Bật Internet";
                        _btnToggleTunnel.NormalColor = Theme.Indigo;
                        _btnToggleTunnel.HoverColor = Theme.IndigoHover;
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
                Padding = new Padding(12, 4, 12, 4)
            };
            _lblFooterStatus = new Label
            {
                Text = "Host Chủ sẵn sàng (LAN + Cloud Tự Động) • Bấm Giám sát để chụp màn hình các máy con theo yêu cầu.",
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
                Text = "Passion",
                Font = Theme.FontBold(10.5f),
                ForeColor = Theme.AccentHover,
                Location = new Point(0, 14),
                Size = new Size(82, 20),
                TextAlign = ContentAlignment.MiddleCenter,
                BackColor = Color.Transparent
            };
            var lblVer = new Label
            {
                Text = AppRoleState.IsCompiledAsHost ? "HOST v2.1" : "ADMIN*",
                Font = Theme.FontSemiBold(7.5f),
                ForeColor = AppRoleState.IsCompiledAsHost ? Theme.Success : Theme.Warning,
                Location = new Point(0, 34),
                Size = new Size(82, 16),
                TextAlign = ContentAlignment.MiddleCenter,
                BackColor = Color.Transparent
            };

            var avatar = new Panel { Location = new Point(22, 56), Size = new Size(38, 38), BackColor = Color.Transparent };
            avatar.Paint += (s, pe) =>
            {
                pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var br = new LinearGradientBrush(new Rectangle(0, 0, 38, 38), Theme.Accent, Theme.Indigo, 45f))
                    pe.Graphics.FillEllipse(br, 1, 1, 35, 35);
                TextRenderer.DrawText(pe.Graphics, "AD", Theme.FontBold(10f), new Rectangle(0, 0, 37, 37), Color.White,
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
                    Location = new Point(12, 580),
                    Size = new Size(58, 30),
                    Anchor = AnchorStyles.Bottom | AnchorStyles.Left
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
        // TAB 1: DEVICES PAGE (Reference Screenshot Layout!)
        // ============================================================
        private Panel BuildDevicesPage()
        {
            var page = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgRoot };

            var leftCol = new Panel
            {
                Dock = DockStyle.Left,
                Width = 348,
                BackColor = Theme.BgRoot,
                Padding = new Padding(12, 12, 10, 10)
            };
            leftCol.Paint += (s, pe) =>
            {
                using (var pen = new Pen(Theme.Border, 1f))
                    pe.Graphics.DrawLine(pen, leftCol.Width - 1, 0, leftCol.Width - 1, leftCol.Height);
            };

            var searchPanel = new Panel { Dock = DockStyle.Top, Height = 44, BackColor = Color.Transparent };
            _txtSearchDevices = new TextBox
            {
                Location = new Point(2, 6),
                Size = new Size(246, 28),
                Font = Theme.FontRegular(9.5f),
                BackColor = Theme.BgElevated,
                ForeColor = Theme.TextPrimary,
                BorderStyle = BorderStyle.FixedSingle
            };
            SetupPlaceholder(_txtSearchDevices, "Tìm kiếm thiết bị, ID, IP...");
            _txtSearchDevices.TextChanged += (s, e) => RefreshDevicesUi();

            var btnScan = new RoundButton
            {
                Text = "Làm mới",
                Font = Theme.FontSemiBold(8.2f),
                NormalColor = Theme.BgElevated,
                HoverColor = Theme.Border,
                BorderColor = Theme.Border,
                Location = new Point(254, 4),
                Size = new Size(72, 28)
            };
            btnScan.Click += (s, e) =>
            {
                _hostServer.SendDiscoveryProbe();
                new Thread(() => _cloudSync.FetchAllDevicesNow()) { IsBackground = true }.Start();
                RefreshDevicesUi();
                SetFooter("Đang đồng bộ danh sách máy (LAN + Cloud Internet)...", Theme.AccentHover);
            };
            searchPanel.Controls.AddRange(new Control[] { _txtSearchDevices, btnScan });

            _deviceListFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                BackColor = Theme.BgRoot,
                Padding = new Padding(0, 4, 4, 8)
            };

            leftCol.Controls.Add(_deviceListFlow);
            leftCol.Controls.Add(searchPanel);

            // Right Detail Panel
            _deviceDetailPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.BgRoot,
                Padding = new Padding(26, 18, 26, 18)
            };

            var nameRow = new Panel
            {
                Location = new Point(26, 16),
                Size = new Size(540, 38),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                BackColor = Color.Transparent
            };

            _lblDetailName = new Label
            {
                Text = _config.MachineName,
                Font = Theme.FontBold(16.5f),
                ForeColor = Theme.TextPrimary,
                AutoSize = false,
                Location = new Point(54, 2),
                Size = new Size(390, 34),
                TextAlign = ContentAlignment.MiddleCenter
            };

            _btnDetailRename = new RoundButton
            {
                Text = "Đổi tên",
                Font = Theme.FontSemiBold(8.2f),
                NormalColor = Theme.BgElevated,
                HoverColor = Theme.Border,
                BorderColor = Theme.Border,
                Location = new Point(452, 6),
                Size = new Size(74, 26),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            _btnDetailRename.Click += (s, e) => RenameSelectedDevice();
            nameRow.Controls.AddRange(new Control[] { _lblDetailName, _btnDetailRename });

            _lblDetailSub = new Label
            {
                Text = "",
                Font = Theme.FontRegular(8.8f),
                ForeColor = Theme.TextSecondary,
                Location = new Point(26, 56),
                Size = new Size(540, 20),
                TextAlign = ContentAlignment.MiddleCenter,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            _lblDetailActiveWin = new Label
            {
                Text = "",
                Font = Theme.FontRegular(8.4f),
                ForeColor = Theme.TextMuted,
                Location = new Point(26, 76),
                Size = new Size(540, 20),
                TextAlign = ContentAlignment.MiddleCenter,
                AutoEllipsis = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            _remoteActionsContainer = new Panel
            {
                Location = new Point(26, 104),
                Size = new Size(540, 480),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                BackColor = Color.Transparent
            };

            // 3x2 Icon Action Grid (matching reference image + Snapshot Refresh!)
            var gridPanel = new TableLayoutPanel
            {
                Location = new Point(10, 4),
                Size = new Size(520, 224),
                ColumnCount = 3,
                RowCount = 2,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                BackColor = Color.Transparent
            };
            for (int c = 0; c < 3; c++) gridPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
            for (int r = 0; r < 2; r++) gridPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

            _tileControl = new ActionTileButton { Text = "Điều khiển 1 chạm", SubCaption = "Tự mở khi cần", IconKind = VectorIconKind.OneClickControl, IconColor = Theme.AccentHover, Dock = DockStyle.Fill, Margin = new Padding(8) };
            _tileView = new ActionTileButton { Text = "Xem màn hình", SubCaption = "Chỉ quan sát", IconKind = VectorIconKind.ViewScreen, IconColor = Theme.AccentHover, Dock = DockStyle.Fill, Margin = new Padding(8) };
            _tileSnap = new ActionTileButton { Text = "Chụp màn hình", SubCaption = "Refresh ảnh ngay", IconKind = VectorIconKind.SnapshotCamera, IconColor = Theme.Success, Dock = DockStyle.Fill, Margin = new Padding(8) };
            _tileFile = new ActionTileButton { Text = "Gửi tệp", SubCaption = "File transfer", IconKind = VectorIconKind.FileTransfer, IconColor = Theme.AccentHover, Dock = DockStyle.Fill, Margin = new Padding(8) };
            _tileMsg = new ActionTileButton { Text = "Nhắn tin nhanh", SubCaption = "LAN & Internet", IconKind = VectorIconKind.QuickMessage, IconColor = Theme.IndigoHover, Dock = DockStyle.Fill, Margin = new Padding(8) };
            _tileProps = new ActionTileButton { Text = "Thuộc tính", SubCaption = "Đổi tên / PIN", IconKind = VectorIconKind.Properties, IconColor = Theme.AccentHover, Dock = DockStyle.Fill, Margin = new Padding(8) };

            _tileControl.Click += (s, e) => ActionOpenRemote(false);
            _tileView.Click += (s, e) => ActionOpenRemote(true);
            _tileSnap.Click += (s, e) => ActionSnapshotSelectedDevice();
            _tileFile.Click += (s, e) => ActionBrowseAndSendFile();
            _tileMsg.Click += (s, e) => ActionOpenChat();
            _tileProps.Click += (s, e) => ActionOpenProperties();

            gridPanel.Controls.Add(_tileControl, 0, 0);
            gridPanel.Controls.Add(_tileView, 1, 0);
            gridPanel.Controls.Add(_tileSnap, 2, 0);
            gridPanel.Controls.Add(_tileFile, 0, 1);
            gridPanel.Controls.Add(_tileMsg, 1, 1);
            gridPanel.Controls.Add(_tileProps, 2, 1);

            // Lock + Power Row
            var powerRow = new TableLayoutPanel
            {
                Location = new Point(14, 282),
                Size = new Size(512, 42),
                ColumnCount = 2,
                RowCount = 1,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                BackColor = Color.Transparent
            };
            powerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            powerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

            _btnLockDevice = new RoundButton
            {
                Text = "🔒  Khóa màn hình (Lock)",
                Font = Theme.FontSemiBold(9.2f),
                NormalColor = Theme.BgSurface,
                HoverColor = Theme.BgElevated,
                BorderColor = Theme.Border,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 8, 0)
            };
            _btnLockDevice.Click += (s, e) => ExecuteRemotePowerAction(RemotePowerAction.Lock, "Khóa màn hình");

            _ddPowerMenu = new PillDropdown
            {
                PrefixLabel = "⏻  Nguồn (Power)",
                ShowSelectionInText = false,
                Dock = DockStyle.Fill,
                Margin = new Padding(8, 0, 0, 0)
            };
            _ddPowerMenu.SetItems(new[]
            {
                new PillDropdownItem("restart", "Khởi động lại (Restart)", Theme.Warning, RemotePowerAction.Restart),
                new PillDropdownItem("shutdown", "Tắt máy (Shutdown)", Theme.Danger, RemotePowerAction.Shutdown),
                new PillDropdownItem("logoff", "Đăng xuất (Log off)", Theme.Accent, RemotePowerAction.LogOff)
            });
            _ddPowerMenu.SelectionChanged += item =>
            {
                var act = (RemotePowerAction)item.Tag;
                ExecuteRemotePowerAction(act, item.Label);
            };

            powerRow.Controls.Add(_btnLockDevice, 0, 0);
            powerRow.Controls.Add(_ddPowerMenu, 1, 0);

            _dropZone = new DashedDropZonePanel
            {
                Location = new Point(14, 336),
                Size = new Size(512, 92),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };
            _dropZone.BrowseClicked += () => ActionBrowseAndSendFile();
            _dropZone.FilesDropped += files =>
            {
                if (files != null && files.Length > 0) SendFileToSelectedDevice(files[0]);
            };

            _lblDetailFeedback = new Label
            {
                Text = "",
                Font = Theme.FontRegular(8.5f),
                ForeColor = Theme.Success,
                Location = new Point(14, 438),
                Size = new Size(512, 26),
                TextAlign = ContentAlignment.MiddleCenter,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };

            _remoteActionsContainer.Controls.AddRange(new Control[] { gridPanel, powerRow, _dropZone, _lblDetailFeedback });

            // Self Info Container
            _selfInfoContainer = new Panel
            {
                Location = new Point(26, 108),
                Size = new Size(540, 400),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                BackColor = Color.Transparent,
                Visible = false
            };

            var selfCard = new CardPanel { Location = new Point(20, 12), Size = new Size(500, 250), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            var lblSelfTitle = new Label { Text = "MÁY HOST CHỦ — KẾT NỐI LAN + INTERNET TỰ ĐỘNG (CLOUD)", Font = Theme.FontBold(8.6f), ForeColor = Theme.AccentHover, Location = new Point(20, 18), AutoSize = true, BackColor = Color.Transparent };
            var lblSelfDesc = new Label
            {
                Text = "• Các máy công ty chạy PassionRemote_Client.exe sẽ tự xuất hiện tại đây dù bạn đang ở công ty (LAN) hay ở nhà (Internet).\n\n" +
                       "• Máy con KHÔNG cần giữ kết nối liên tục — chỉ khi bạn bấm 'Chụp màn hình (Refresh)' hoặc bấm 'Điều khiển 1 chạm' thì máy con mới tự phản hồi!\n\n" +
                       "• Mở tab 'Giám sát' bên trái để xem lưới ảnh chụp màn hình tất cả máy con chỉ với 1 nút Refresh.",
                Font = Theme.FontRegular(9.2f),
                ForeColor = Theme.TextSecondary,
                Location = new Point(20, 48),
                Size = new Size(460, 136),
                BackColor = Color.Transparent
            };
            var btnOpenMonitor = new RoundButton { Text = "Mở Giám sát (Refresh ảnh) →", NormalColor = Theme.Success, HoverColor = Color.FromArgb(52, 211, 153), Location = new Point(20, 196), Size = new Size(216, 34) };
            btnOpenMonitor.Click += (s, e) => SwitchTab(2);
            var btnSelfCopyId = new RoundButton { Text = "Sao chép ID & IP", NormalColor = Theme.BgElevated, HoverColor = Theme.Border, BorderColor = Theme.Border, Location = new Point(246, 196), Size = new Size(146, 34) };
            btnSelfCopyId.Click += (s, e) => CopyText(NetworkHelpers.GetPrimaryLanIp() + " | ID: " + AppConfig.FormatDeviceCode(_config.DeviceCode), "Đã sao chép IP & ID ✓");

            selfCard.Controls.AddRange(new Control[] { lblSelfTitle, lblSelfDesc, btnOpenMonitor, btnSelfCopyId });
            _selfInfoContainer.Controls.Add(selfCard);

            _deviceDetailPanel.Controls.AddRange(new Control[] { nameRow, _lblDetailSub, _lblDetailActiveWin, _remoteActionsContainer, _selfInfoContainer });

            page.Controls.Add(_deviceDetailPanel);
            page.Controls.Add(leftCol);
            return page;
        }

        // ============================================================
        // TAB 2: MONITOR WALL PAGE (On-Demand Screenshot Grid!)
        // ============================================================
        private Panel BuildMonitorWallPage()
        {
            var page = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgRoot, Padding = new Padding(22, 16, 22, 14), Visible = false };

            var topBar = new Panel { Dock = DockStyle.Top, Height = 64, BackColor = Color.Transparent };
            var lblTitle = new Label
            {
                Text = "Giám sát máy con (Chụp theo yêu cầu — Không stream liên tục)",
                Font = Theme.FontBold(13.5f),
                ForeColor = Theme.TextPrimary,
                Location = new Point(0, 4),
                AutoSize = true
            };
            _lblMonitorSummary = new Label
            {
                Text = "Bấm 'Chụp tất cả' để mỗi máy con chụp 1 ảnh màn hình hiện tại gửi về Host. Chỉ kết nối thật khi bạn bấm nút Kết nối.",
                Font = Theme.FontRegular(8.6f),
                ForeColor = Theme.TextSecondary,
                Location = new Point(0, 32),
                Size = new Size(640, 20)
            };

            _btnRefreshAllSnaps = new RoundButton
            {
                Text = "🔄  Chụp tất cả (Refresh All)",
                Font = Theme.FontBold(9f),
                NormalColor = Theme.Success,
                HoverColor = Color.FromArgb(52, 211, 153),
                Location = new Point(700, 12),
                Size = new Size(216, 38),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            _btnRefreshAllSnaps.Click += (s, e) => RefreshAllSnapshots();

            topBar.Controls.AddRange(new Control[] { lblTitle, _lblMonitorSummary, _btnRefreshAllSnaps });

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
            page.Controls.Add(topBar);
            return page;
        }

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
                "Đang có {0}/{1} máy con trực tuyến (LAN hoặc Cloud Internet) • Bấm vào ảnh để phóng to hoặc bấm 'Kết nối' để điều khiển.",
                onlineCount, remotes.Count);

            _monitorGridFlow.SuspendLayout();
            foreach (Control old in _monitorGridFlow.Controls) old.Dispose();
            _monitorGridFlow.Controls.Clear();

            if (remotes.Count == 0)
            {
                var emptyCard = new CardPanel { Size = new Size(620, 100), Margin = new Padding(4) };
                emptyCard.Controls.Add(new Label
                {
                    Text = "Chưa phát hiện máy con nào (LAN hoặc Cloud).\nHãy chạy PassionRemote_Client.exe trên các máy công ty — chúng sẽ tự xuất hiện tại đây!",
                    Font = Theme.FontRegular(9.5f),
                    ForeColor = Theme.TextSecondary,
                    Location = new Point(20, 26),
                    Size = new Size(580, 50),
                    BackColor = Color.Transparent
                });
                _monitorGridFlow.Controls.Add(emptyCard);
            }
            else
            {
                foreach (var dev in remotes)
                {
                    _monitorGridFlow.Controls.Add(CreateMonitorCard(dev));
                }
            }

            _monitorGridFlow.ResumeLayout();
        }

        private Control CreateMonitorCard(DeviceRowModel dev)
        {
            var card = new CardPanel
            {
                Size = new Size(292, 264),
                FillColor = Theme.BgSurface,
                BorderColor = dev.IsAnyOnline ? Color.FromArgb(40, 88, 120) : Theme.Border,
                Margin = new Padding(0, 0, 14, 14)
            };

            // 16:9 Screenshot Preview Box
            var pic = new PictureBox
            {
                Location = new Point(10, 10),
                Size = new Size(272, 153),
                BackColor = Color.FromArgb(11, 17, 30),
                SizeMode = PictureBoxSizeMode.Zoom,
                Cursor = Cursors.Hand
            };

            SnapshotCacheEntry snap = null;
            if (!string.IsNullOrEmpty(dev.MachineId))
                _snapshots.TryGetValue(dev.MachineId, out snap);

            if (snap != null && snap.JpegBytes != null && snap.JpegBytes.Length > 0)
            {
                try
                {
                    using (var ms = new MemoryStream(snap.JpegBytes))
                    using (var tmp = Image.FromStream(ms))
                    {
                        pic.Image = new Bitmap(tmp);
                    }
                }
                catch { }
            }
            else
            {
                pic.Paint += (s, pe) =>
                {
                    TextRenderer.DrawText(
                        pe.Graphics,
                        dev.IsAnyOnline ? "Chưa chụp ảnh\nBấm '🔄 Refresh' để chụp ngay" : "Máy đang ngoại tuyến",
                        Theme.FontRegular(8.6f),
                        pic.ClientRectangle,
                        Theme.TextMuted,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                };
            }

            pic.Click += (s, e) => OpenSnapshotLightboxForDevice(dev);

            // Title & status badge
            string badge = dev.IsOnlineLan ? "● LAN" : (dev.IsOnlineCloud ? "● Internet" : "○ Offline");
            Color badgeColor = dev.IsOnlineLan ? Theme.Success : (dev.IsOnlineCloud ? Theme.AccentHover : Theme.TextMuted);

            var lblName = new Label
            {
                Text = dev.DisplayName,
                Font = Theme.FontBold(9.8f),
                ForeColor = Theme.TextPrimary,
                Location = new Point(12, 169),
                Size = new Size(192, 20),
                AutoEllipsis = true,
                BackColor = Color.Transparent
            };
            var lblBadge = new Label
            {
                Text = badge,
                Font = Theme.FontSemiBold(8f),
                ForeColor = badgeColor,
                Location = new Point(206, 171),
                Size = new Size(76, 18),
                TextAlign = ContentAlignment.MiddleRight,
                BackColor = Color.Transparent
            };

            string winTitle = (snap != null && !string.IsNullOrEmpty(snap.ActiveWindow)) ? snap.ActiveWindow : dev.ActiveWindow;
            string timeText = (snap != null && snap.CapturedAt > DateTime.MinValue)
                ? ("Ảnh lúc " + snap.CapturedAt.ToString("HH:mm:ss"))
                : (dev.IsAnyOnline ? "Chưa chụp ảnh" : "Ngoại tuyến");

            var lblWin = new Label
            {
                Text = string.IsNullOrWhiteSpace(winTitle) ? timeText : (timeText + " • " + winTitle),
                Font = Theme.FontRegular(8f),
                ForeColor = Theme.TextSecondary,
                Location = new Point(12, 192),
                Size = new Size(268, 18),
                AutoEllipsis = true,
                BackColor = Color.Transparent
            };

            var btnRefresh = new RoundButton
            {
                Text = "🔄 Refresh",
                Font = Theme.FontSemiBold(8.2f),
                NormalColor = Theme.BgElevated,
                HoverColor = Theme.Border,
                BorderColor = Theme.Border,
                Location = new Point(12, 220),
                Size = new Size(90, 30)
            };
            btnRefresh.Click += (s, e) =>
            {
                btnRefresh.Enabled = false;
                btnRefresh.Text = "Đang chụp...";
                CaptureSnapshotForDeviceAsync(dev, res =>
                {
                    SafeUi(() =>
                    {
                        if (!btnRefresh.IsDisposed) { btnRefresh.Enabled = true; btnRefresh.Text = "🔄 Refresh"; }
                        if (_pageMonitor.Visible) RebuildMonitorWall();
                    });
                });
            };

            var btnConnect = new RoundButton
            {
                Text = "Kết nối",
                Font = Theme.FontBold(8.3f),
                NormalColor = Theme.Accent,
                HoverColor = Theme.AccentHover,
                Location = new Point(108, 220),
                Size = new Size(92, 30)
            };
            btnConnect.Click += (s, e) => ConnectToDeviceSmart(dev, false);

            var btnChat = new RoundButton
            {
                Text = "Nhắn tin",
                Font = Theme.FontSemiBold(8.2f),
                NormalColor = Theme.Indigo,
                HoverColor = Theme.IndigoHover,
                Location = new Point(206, 220),
                Size = new Size(74, 30)
            };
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
                SetFooter("Không có máy con nào đang trực tuyến — đang đồng bộ lại Cloud...", Theme.Warning);
                return;
            }

            _btnRefreshAllSnaps.Enabled = false;
            _btnRefreshAllSnaps.Text = "Đang chụp " + targets.Count + " máy...";
            SetFooter("Đang gửi lệnh chụp màn hình tới " + targets.Count + " máy con...", Theme.AccentHover);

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
                            _btnRefreshAllSnaps.Text = "🔄  Chụp tất cả (Refresh All)";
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

                // Fast-path 1: Direct LAN TCP (<150ms!) if on same LAN and we have saved PIN
                if (dev.IsOnlineLan && !string.IsNullOrEmpty(dev.SavedPin))
                {
                    res = RemoteClientSession.CaptureLanSnapshot(_config, dev.Address, dev.Port, dev.SavedPin);
                }

                // Path 2: Cloud On-Demand Snapshot (works from Home ↔ Office with zero tunnel and no PIN needed since room-encrypted!)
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
            _lblDetailFeedback.Text = sel.IsOnlineLan
                ? "Đang chụp nhanh màn hình qua LAN..."
                : "Đang gửi yêu cầu chụp màn hình qua Cloud Internet (chờ 3–18 giây)...";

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
                        _lblDetailFeedback.Text = "Chụp thất bại: " + (res != null ? res.ErrorMessage : "Không có phản hồi");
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
        // SMART ON-DEMAND CONNECT (LAN DIRECT OR CLOUD WAKE-TUNNEL!)
        // ============================================================
        private void ConnectToDeviceSmart(DeviceRowModel dev, bool viewOnly)
        {
            if (dev == null || dev.IsSelf) return;

            string pin = dev.SavedPin;
            if (string.IsNullOrEmpty(pin))
            {
                var saved = _config.FindSavedPeer(dev.MachineId) ?? _config.FindSavedPeer(dev.Address);
                if (saved != null) pin = saved.SavedPin;
            }
            if (string.IsNullOrEmpty(pin))
            {
                pin = PinPromptDialog.Show(this, dev.DisplayName, dev.Address, "Nhập mã PIN 6 số của " + dev.DisplayName + ":");
                if (string.IsNullOrEmpty(pin)) return;
            }

            // 1. Direct LAN fast path (<50ms)
            if (dev.IsOnlineLan)
            {
                OpenRemoteToPeer(dev.DisplayName, dev.Address, dev.Port, pin, viewOnly);
                return;
            }

            // 2. Cloud Internet On-Demand Wake-Tunnel!
            if (_config.EnableCloudSync && !string.IsNullOrEmpty(dev.MachineId) && dev.IsOnlineCloud)
            {
                SetFooter("Đang đánh thức " + dev.DisplayName + " mở đường hầm Internet (chờ 5–15 giây)...", Theme.AccentHover);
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
                            if (_lblDetailFeedback != null)
                            {
                                _lblDetailFeedback.ForeColor = Theme.Success;
                                _lblDetailFeedback.Text = "Đã mở đường hầm Internet — đang kết nối màn hình ✓";
                            }
                            SetFooter("Đã kết nối Internet tới " + dev.DisplayName + " ✓", Theme.Success);
                            OpenRemoteToPeer(dev.DisplayName, tunnelUrl, dev.Port, pin, viewOnly);
                        }
                        else
                        {
                            if (_lblDetailFeedback != null)
                            {
                                _lblDetailFeedback.ForeColor = Theme.Danger;
                                _lblDetailFeedback.Text = "Không đánh thức được đường hầm Internet từ " + dev.DisplayName + ".";
                            }
                            SetFooter("Đánh thức máy con thất bại — kiểm tra máy công ty còn mở hay không.", Theme.Danger);
                        }
                    });
                }) { IsBackground = true, Name = "WakeTunnel" }.Start();
                return;
            }

            // 3. Fallback direct attempt to saved address (e.g. Tailscale IP or manual URL)
            OpenRemoteToPeer(dev.DisplayName, dev.Address, dev.Port, pin, viewOnly);
        }

        private void OpenChatToDeviceSmart(DeviceRowModel dev)
        {
            if (dev == null || dev.IsSelf) return;
            if (dev.IsOnlineLan)
            {
                OpenChatWithPeer(dev.DisplayName, dev.Address, dev.Port, null);
            }
            else if (_config.EnableCloudSync && !string.IsNullOrEmpty(dev.MachineId))
            {
                OpenChatWithPeer(dev.DisplayName, "cloud://" + dev.MachineId, dev.Port, txt => _cloudSync.SendCloudMessage(dev.MachineId, txt));
            }
            else
            {
                OpenChatWithPeer(dev.DisplayName, dev.Address, dev.Port, null);
            }
        }

        // ============================================================
        // TAB 0: CONNECT PAGE
        // ============================================================
        private Panel BuildConnectPage()
        {
            var page = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgRoot, Padding = new Padding(28, 22, 28, 22), Visible = false };

            var lblTitle = new Label { Text = "Kết nối nhanh tới máy con (LAN / Internet)", Font = Theme.FontBold(14f), ForeColor = Theme.TextPrimary, Location = new Point(28, 20), AutoSize = true };

            var manualCard = new CardPanel { Location = new Point(28, 60), Size = new Size(880, 148), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            var lblCap = new Label { Text = "NHẬP IP LAN, MÃ THIẾT BỊ 9 SỐ HOẶC LINK INTERNET", Font = Theme.FontBold(8.3f), ForeColor = Theme.AccentHover, Location = new Point(20, 16), AutoSize = true, BackColor = Color.Transparent };

            _txtConnAddr = new TextBox { Location = new Point(20, 44), Size = new Size(550, 30), Font = Theme.FontRegular(10.5f), BackColor = Theme.BgInput, ForeColor = Theme.TextPrimary, BorderStyle = BorderStyle.FixedSingle, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            SetupPlaceholder(_txtConnAddr, "VD: 192.168.1.25  hoặc  https://xxx.trycloudflare.com  hoặc  707 232 644");

            _txtConnPin = new TextBox { Location = new Point(584, 44), Size = new Size(150, 30), Font = Theme.FontMono(11f), BackColor = Theme.BgInput, ForeColor = Theme.Warning, BorderStyle = BorderStyle.FixedSingle, TextAlign = HorizontalAlignment.Center, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            SetupPlaceholder(_txtConnPin, "Mã PIN");

            var btnConnCtrl = new RoundButton { Text = "Điều khiển", NormalColor = Theme.Accent, HoverColor = Theme.AccentHover, Location = new Point(20, 92), Size = new Size(140, 36) };
            btnConnCtrl.Click += (s, e) => ConnectManual(false, false);

            var btnConnView = new RoundButton { Text = "Chỉ xem màn hình", NormalColor = Theme.BgElevated, HoverColor = Theme.Border, BorderColor = Theme.Border, Location = new Point(170, 92), Size = new Size(150, 36) };
            btnConnView.Click += (s, e) => ConnectManual(false, true);

            var btnConnMsg = new RoundButton { Text = "Mở Chat / Gửi tin", NormalColor = Theme.Indigo, HoverColor = Theme.IndigoHover, Location = new Point(330, 92), Size = new Size(150, 36) };
            btnConnMsg.Click += (s, e) => ConnectManual(true, false);

            manualCard.Controls.AddRange(new Control[] { lblCap, _txtConnAddr, _txtConnPin, btnConnCtrl, btnConnView, btnConnMsg });

            var myCard = new CardPanel { Location = new Point(28, 228), Size = new Size(880, 198), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            var lblMyCap = new Label { Text = "THÔNG TIN MÁY HOST CHỦ NÀY", Font = Theme.FontBold(8.3f), ForeColor = Theme.TextSecondary, Location = new Point(20, 16), AutoSize = true, BackColor = Color.Transparent };

            string lanIp = NetworkHelpers.GetPrimaryLanIp();
            string tsIp = NetworkHelpers.GetTailscaleIp();
            _lblConnectLanIp = new Label
            {
                Text = "ID: " + AppConfig.FormatDeviceCode(_config.DeviceCode) + "    •    IP LAN: " + lanIp + (string.IsNullOrEmpty(tsIp) ? "" : ("    •    Tailscale: " + tsIp)),
                Font = Theme.FontMono(10.8f),
                ForeColor = Theme.TextPrimary,
                Location = new Point(20, 44),
                Size = new Size(680, 26),
                BackColor = Color.Transparent
            };

            _lblConnectPin = new Label { Text = "Mã PIN máy này: " + FormatPin(_config.Pin), Font = Theme.FontMono(11.5f), ForeColor = Theme.Warning, Location = new Point(20, 76), Size = new Size(250, 26), BackColor = Color.Transparent };
            var btnHidePin = new RoundButton { Text = "Ẩn/Hiện", NormalColor = Theme.BgElevated, HoverColor = Theme.Border, BorderColor = Theme.Border, Location = new Point(280, 74), Size = new Size(80, 28) };
            btnHidePin.Click += (s, e) => { _pinVisible = !_pinVisible; _lblConnectPin.Text = "Mã PIN máy này: " + (_pinVisible ? FormatPin(_config.Pin) : "••• •••"); };
            var btnNewPin = new RoundButton { Text = "Đổi PIN", NormalColor = Theme.BgElevated, HoverColor = Theme.Border, BorderColor = Theme.Border, Location = new Point(368, 74), Size = new Size(80, 28) };
            btnNewPin.Click += (s, e) => { _config.Pin = AppConfig.GeneratePin(6); _config.Save(); if (_pinVisible) _lblConnectPin.Text = "Mã PIN máy này: " + FormatPin(_config.Pin); };

            var div = new Panel { Location = new Point(20, 114), Size = new Size(840, 1), BackColor = Theme.Border, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };

            var lblNetTitle = new Label { Text = "Đường hầm Internet dự phòng (tùy chọn — Cloud Sync đã hoạt động tự động):", Font = Theme.FontSemiBold(8.8f), ForeColor = Theme.TextPrimary, Location = new Point(20, 126), AutoSize = true, BackColor = Color.Transparent };
            _lblConnectTunnel = new Label { Text = "Đang tắt — Chỉ cần bật khi muốn máy khác gọi trực tiếp vào máy Host này", Font = Theme.FontRegular(8.8f), ForeColor = Theme.TextSecondary, Location = new Point(20, 152), Size = new Size(560, 22), BackColor = Color.Transparent };

            _btnCopyTunnel = new RoundButton { Text = "Chép Link", NormalColor = Theme.BgElevated, HoverColor = Theme.Border, BorderColor = Theme.Border, Location = new Point(636, 140), Size = new Size(102, 34), Enabled = false, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            _btnCopyTunnel.Click += (s, e) => { if (_tunnelManager.IsRunning) CopyText(_tunnelManager.PublicUrl, "Đã sao chép Link Internet ✓"); };

            _btnToggleTunnel = new RoundButton { Text = "Bật Internet", NormalColor = Theme.Indigo, HoverColor = Theme.IndigoHover, Location = new Point(746, 140), Size = new Size(114, 34), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            _btnToggleTunnel.Click += (s, e) => ToggleInternetTunnel();

            myCard.Controls.AddRange(new Control[] { lblMyCap, _lblConnectLanIp, _lblConnectPin, btnHidePin, btnNewPin, div, lblNetTitle, _lblConnectTunnel, _btnCopyTunnel, _btnToggleTunnel });
            page.Controls.AddRange(new Control[] { lblTitle, manualCard, myCard });
            return page;
        }

        // ============================================================
        // TAB 3: MESSAGES PAGE
        // ============================================================
        private Panel BuildMessagesPage()
        {
            var page = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgRoot, Padding = new Padding(28, 22, 28, 22), Visible = false };

            var lblTitle = new Label { Text = "Gửi lời nhắn nhanh tới các máy con (LAN & Internet)", Font = Theme.FontBold(14f), ForeColor = Theme.TextPrimary, Location = new Point(28, 20), AutoSize = true };

            var sendCard = new CardPanel { Location = new Point(28, 58), Size = new Size(880, 118), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            var lblCap = new Label { Text = "GỬI THÔNG BÁO NỔI NGAY GÓC MÀN HÌNH MÁY NHẬN (KHÔNG CẦN MỞ REMOTE)", Font = Theme.FontBold(8.3f), ForeColor = Theme.AccentHover, Location = new Point(18, 14), AutoSize = true, BackColor = Color.Transparent };

            _ddMsgTarget = new PillDropdown { Location = new Point(18, 42), Size = new Size(270, 34) };
            _txtQuickBroadcast = new TextBox
            {
                Location = new Point(298, 44),
                Size = new Size(452, 30),
                Font = Theme.FontRegular(10f),
                BackColor = Theme.BgInput,
                ForeColor = Theme.TextPrimary,
                BorderStyle = BorderStyle.FixedSingle,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            SetupPlaceholder(_txtQuickBroadcast, "Nhập lời nhắn nhỏ rồi nhấn Enter...");
            _txtQuickBroadcast.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SendQuickBroadcast(); } };

            var btnSend = new RoundButton { Text = "Gửi ngay", NormalColor = Theme.Success, HoverColor = Color.FromArgb(52, 211, 153), Location = new Point(760, 42), Size = new Size(102, 34), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            btnSend.Click += (s, e) => SendQuickBroadcast();

            var lblHint = new Label { Text = "Hỗ trợ gửi cả trong LAN lẫn từ Nhà tới Công ty qua Cloud mã hóa AES-256.", Font = Theme.FontRegular(8.4f), ForeColor = Theme.TextMuted, Location = new Point(18, 86), AutoSize = true, BackColor = Color.Transparent };
            sendCard.Controls.AddRange(new Control[] { lblCap, _ddMsgTarget, _txtQuickBroadcast, btnSend, lblHint });

            var lblHist = new Label { Text = "LỊCH SỬ LỜI NHẮN GẦN ĐÂY", Font = Theme.FontBold(8.5f), ForeColor = Theme.TextSecondary, Location = new Point(28, 192), AutoSize = true };
            _inboxFlow = new FlowLayoutPanel
            {
                Location = new Point(28, 218),
                Size = new Size(880, 380),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                BackColor = Theme.BgRoot
            };

            page.Controls.AddRange(new Control[] { lblTitle, sendCard, lblHist, _inboxFlow });
            return page;
        }

        // ============================================================
        // TAB 4: SETTINGS PAGE
        // ============================================================
        private Panel BuildSettingsPage()
        {
            var page = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgRoot, Padding = new Padding(28, 22, 28, 22), Visible = false };

            var lblTitle = new Label { Text = "Cài đặt hệ thống, Cloud & Bảo mật", Font = Theme.FontBold(14f), ForeColor = Theme.TextPrimary, Location = new Point(28, 20), AutoSize = true };

            var card = new CardPanel { Location = new Point(28, 60), Size = new Size(880, 500), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };

            _lblSettingMyName = new Label { Text = "Tên hiển thị của máy này: " + _config.MachineName, Font = Theme.FontSemiBold(10f), ForeColor = Theme.TextPrimary, Location = new Point(22, 20), AutoSize = true, BackColor = Color.Transparent };
            var btnRenameSelf = new RoundButton { Text = "Đổi tên máy này", NormalColor = Theme.Accent, HoverColor = Theme.AccentHover, Location = new Point(700, 14), Size = new Size(156, 32), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            btnRenameSelf.Click += (s, e) => RenameLocalMachine();

            // Cloud Room Key row
            var lblRoom = new Label { Text = "Mã nhóm Cloud (các máy chung mã này sẽ tự thấy nhau qua Internet):", Font = Theme.FontSemiBold(9.2f), ForeColor = Theme.AccentHover, Location = new Point(22, 62), AutoSize = true, BackColor = Color.Transparent };
            _txtRoomKey = new TextBox { Text = _config.CloudRoomKey, Location = new Point(22, 84), Size = new Size(280, 28), Font = Theme.FontMono(10f), BackColor = Theme.BgInput, ForeColor = Theme.TextPrimary, BorderStyle = BorderStyle.FixedSingle };
            var btnSaveRoom = new RoundButton { Text = "Lưu mã nhóm", NormalColor = Theme.Indigo, HoverColor = Theme.IndigoHover, Location = new Point(312, 82), Size = new Size(116, 30) };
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

            int y = 132;
            y = AddSettingRow(card, y, "Bật đồng bộ Cloud tự động (Kết nối Nhà ↔ Công ty không cần Tailscale)", "Tự tìm máy công ty qua Internet, chụp ảnh theo yêu cầu và tự mở kết nối khi bấm", _config.EnableCloudSync, v => { _config.EnableCloudSync = v; _config.Save(); if (v) _cloudSync.Start(); });
            y = AddSettingRow(card, y, "Cho phép nhận tin nhắn LAN không cần nhập PIN", "Các máy con trong cùng mạng Wi-Fi/LAN có thể trả lời lời nhắn ngay", _config.AllowLanMessagesWithoutPin, v => { _config.AllowLanMessagesWithoutPin = v; _config.Save(); });
            y = AddSettingRow(card, y, "Chặn điều khiển ngược vào máy Host Chủ (Chế độ 1 chiều)", "Bật để không máy con nào có thể xem hay điều khiển máy Host Chủ này", !_config.AllowIncomingRemoteOnHost, v => { _config.AllowIncomingRemoteOnHost = !v; _config.Save(); });
            y = AddSettingRow(card, y, "Phát âm thanh khi có tin nhắn mới", "Phát tiếng chuông ting nhẹ khi nhận tin nhắn hoặc tệp mới", _config.PlayNotificationSound, v => { _config.PlayNotificationSound = v; _config.Save(); });
            y = AddSettingRow(card, y, "Ghim thông báo nổi cho đến khi bấm đóng", "Thông báo tin nhắn giữ trên màn hình như ghi chú dán (Sticky Note)", _config.StickyToastByDefault, v => { _config.StickyToastByDefault = v; _config.Save(); });
            y = AddSettingRow(card, y, "Khởi động cùng Windows", "Tự động mở PassionRemote chạy ngầm ở khay hệ thống khi bật máy", _config.AutoStartWithWindows, v => { _config.AutoStartWithWindows = v; _config.Save(); AppConfig.SetAutoStart(v, Application.ExecutablePath); });
            y = AddSettingRow(card, y, "Thu nhỏ xuống khay hệ thống khi bấm nút X", "Giữ app chạy ngầm để luôn nhận được tin nhắn & kết nối", _config.MinimizeToTrayOnClose, v => { _config.MinimizeToTrayOnClose = v; _config.Save(); });

            var lblCodeInfo = new Label
            {
                Text = "Mã ẩn mở Host trên máy con (PassionRemote_Client.exe): Nhấn Ctrl + Shift + Alt + A hoặc bấm 5 lần vào dòng v2.1 rồi nhập mã: " + AppRoleState.DefaultAdminCodeHint,
                Font = Theme.FontRegular(8.5f),
                ForeColor = Theme.TextSecondary,
                Location = new Point(22, 468),
                Size = new Size(836, 24),
                BackColor = Color.Transparent
            };

            card.Controls.AddRange(new Control[] { _lblSettingMyName, btnRenameSelf, lblRoom, _txtRoomKey, btnSaveRoom, lblCodeInfo });
            page.Controls.AddRange(new Control[] { lblTitle, card });
            return page;
        }

        private int AddSettingRow(Panel parent, int y, string title, string sub, bool initial, Action<bool> onChange)
        {
            var lblT = new Label { Text = title, Font = Theme.FontSemiBold(9.3f), ForeColor = Theme.TextPrimary, Location = new Point(22, y), AutoSize = true, BackColor = Color.Transparent };
            var lblS = new Label { Text = sub, Font = Theme.FontRegular(8.1f), ForeColor = Theme.TextMuted, Location = new Point(22, y + 19), AutoSize = true, BackColor = Color.Transparent };
            var sw = new ToggleSwitch { Location = new Point(812, y + 6), Checked = initial, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            sw.CheckedChanged += (s, e) => onChange(sw.Checked);
            parent.Controls.AddRange(new Control[] { lblT, lblS, sw });
            return y + 46;
        }

        // ============================================================
        // UNIFIED DEVICE LIST (LAN + CLOUD + SAVED)
        // ============================================================
        private void RefreshDevicesUi()
        {
            if (IsDisposed) return;

            var byId = new Dictionary<string, DeviceRowModel>(StringComparer.OrdinalIgnoreCase);
            var models = new List<DeviceRowModel>();

            // 1. Self ("ADMIN-PC")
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

            // 2. Discovered LAN peers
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

            // 3. Merge Cloud Internet peers!
            foreach (var cp in _cloudPeers.Values)
            {
                if (cp.IsHostApp && !AppRoleState.IsCompiledAsHost) continue; // Client unlocked can still see, Host ignores other non-target hosts unless needed
                DeviceRowModel existing;
                if (byId.TryGetValue(cp.MachineId, out existing))
                {
                    existing.IsOnlineCloud = cp.IsOnlineCloud;
                    existing.ActiveWindow = cp.ActiveWindow;
                    if (string.IsNullOrEmpty(existing.DeviceCode) && !string.IsNullOrEmpty(cp.DeviceCode))
                        existing.DeviceCode = cp.DeviceCode;
                    if (!existing.IsOnlineLan && cp.IsOnlineCloud)
                        existing.InMyDevices = true;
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

            // 4. Saved offline peers not in LAN or Cloud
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

            int rowW = Math.Max(298, _deviceListFlow.ClientSize.Width - 18);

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
                        Size = new Size(rowW, 28),
                        Padding = new Padding(14, 4, 0, 0)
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
                Font = Theme.FontSemiBold(8.8f),
                ForeColor = Theme.TextSecondary,
                Size = new Size(width, 30),
                Padding = new Padding(4, 6, 0, 0),
                Cursor = Cursors.Hand,
                Margin = new Padding(0, 6, 0, 2)
            };
            lbl.Click += (s, e) => onClick();
            return lbl;
        }

        private Control CreateDeviceListRow(DeviceRowModel m, int width)
        {
            bool selected = (m.Key == _selectedDeviceKey);
            var row = new Panel
            {
                Size = new Size(width, 42),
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
                    using (var br = new SolidBrush(Color.FromArgb(30, 58, 95)))
                        pe.Graphics.FillPath(br, p);
                }
                else if (hovered)
                {
                    using (var p = Theme.CreateRoundRect(rect, 8))
                    using (var br = new SolidBrush(Theme.BgElevated))
                        pe.Graphics.FillPath(br, p);
                }

                var iconKind = m.IsSelf ? VectorIconKind.AdminPin : VectorIconKind.WinGrid;
                Color iconColor = m.IsOnlineLan ? Theme.AccentHover : (m.IsOnlineCloud ? Color.FromArgb(52, 211, 153) : Theme.TextMuted);
                VectorIconRenderer.Draw(pe.Graphics, iconKind, new RectangleF(10, 12, 18, 18), iconColor);

                TextRenderer.DrawText(
                    pe.Graphics,
                    m.DisplayName,
                    selected ? Theme.FontBold(9.3f) : Theme.FontSemiBold(9.2f),
                    new Rectangle(34, 0, row.Width - 134, row.Height),
                    m.IsAnyOnline ? Theme.TextPrimary : Theme.TextSecondary,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

                TextRenderer.DrawText(
                    pe.Graphics,
                    AppConfig.FormatDeviceCode(m.DeviceCode),
                    Theme.FontRegular(8.8f),
                    new Rectangle(row.Width - 98, 0, 90, row.Height),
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
                _lblDetailSub.Text = "● Máy Host Chủ này  •  ID: " + AppConfig.FormatDeviceCode(sel.DeviceCode) + "  •  IP: " + sel.Address;
                _lblDetailActiveWin.Text = _config.EnableCloudSync ? "Cloud Đồng Bộ Đang Bật (Mã nhóm: " + _config.CloudRoomKey + ")" : "Chỉ dùng LAN nội bộ";
                _remoteActionsContainer.Visible = false;
                _selfInfoContainer.Visible = true;
            }
            else
            {
                string statusText = sel.IsOnlineLan
                    ? "● Trực tuyến LAN"
                    : (sel.IsOnlineCloud ? "● Trực tuyến Internet (Cloud Chờ — chỉ kết nối khi bấm)" : "○ Ngoại tuyến");
                _lblDetailSub.ForeColor = sel.IsOnlineLan ? Theme.Success : (sel.IsOnlineCloud ? Theme.AccentHover : Theme.TextMuted);
                _lblDetailSub.Text = statusText + "   •   ID: " + AppConfig.FormatDeviceCode(sel.DeviceCode) +
                                     (!string.IsNullOrEmpty(sel.SavedPin) ? "   •   Đã nhớ PIN ✓" : "");

                SnapshotCacheEntry snap = null;
                if (!string.IsNullOrEmpty(sel.MachineId)) _snapshots.TryGetValue(sel.MachineId, out snap);
                string win = (snap != null && !string.IsNullOrEmpty(snap.ActiveWindow)) ? snap.ActiveWindow : sel.ActiveWindow;
                _lblDetailActiveWin.Text = string.IsNullOrWhiteSpace(win)
                    ? ("Địa chỉ: " + sel.Address)
                    : ("Đang mở: " + win + (snap != null && snap.CapturedAt > DateTime.MinValue ? ("  •  Ảnh lúc " + snap.CapturedAt.ToString("HH:mm:ss")) : ""));

                _remoteActionsContainer.Visible = true;
                _selfInfoContainer.Visible = false;
            }
        }

        // ============================================================
        // ACTIONS
        // ============================================================
        private void RenameSelectedDevice()
        {
            var sel = GetSelectedDevice();
            if (sel == null) return;
            if (sel.IsSelf) { RenameLocalMachine(); return; }

            string newAlias = RenameDeviceDialog.Show(this, "Đổi tên gợi nhớ thiết bị", "Đặt tên dễ nhớ cho máy " + sel.MachineName + ":", sel.DisplayName);
            if (newAlias == null) return;
            _config.UpsertSavedPeer(sel.MachineId, sel.MachineName, sel.Address, sel.Port, sel.SavedPin, true, newAlias, sel.DeviceCode);
            RefreshDevicesUi();
            SetFooter("Đã đổi tên gợi nhớ thành '" + (string.IsNullOrEmpty(newAlias) ? sel.MachineName : newAlias) + "' ✓", Theme.Success);
        }

        private void RenameLocalMachine()
        {
            string newName = RenameDeviceDialog.Show(this, "Đổi tên máy tính này", "Tên gợi nhớ hiển thị với các máy khác:", _config.MachineName);
            if (string.IsNullOrWhiteSpace(newName)) return;

            _config.MachineName = newName;
            _config.Save();
            _hostServer.BroadcastBeaconOnce();
            _cloudSync.TriggerImmediateHeartbeat();
            if (_lblSettingMyName != null) _lblSettingMyName.Text = "Tên hiển thị của máy này: " + _config.MachineName;
            if (_trayIcon != null) _trayIcon.Text = "PassionRemote Host — " + _config.MachineName;
            RefreshDevicesUi();
            SetFooter("Đã đổi tên máy này thành '" + newName + "' ✓", Theme.Success);
        }

        private void ActionOpenRemote(bool viewOnly)
        {
            var sel = GetSelectedDevice();
            if (sel == null || sel.IsSelf) return;
            ConnectToDeviceSmart(sel, viewOnly);
        }

        private void ActionOpenChat()
        {
            var sel = GetSelectedDevice();
            if (sel == null || sel.IsSelf) return;
            OpenChatToDeviceSmart(sel);
        }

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

            string pin = overridePin ?? sel.SavedPin;
            string replyAddr = GetBestReplyAddress();
            _lblDetailFeedback.ForeColor = Theme.AccentHover;
            _lblDetailFeedback.Text = "Đang gửi tệp " + Path.GetFileName(filePath) + " tới " + sel.DisplayName + "...";

            new Thread(() =>
            {
                string targetAddr = sel.Address;
                if (!sel.IsOnlineLan && _config.EnableCloudSync && !string.IsNullOrEmpty(sel.MachineId) && sel.IsOnlineCloud)
                {
                    SafeUi(() => _lblDetailFeedback.Text = "Đang mở kết nối Internet để gửi tệp tới " + sel.DisplayName + "...");
                    string url = _cloudSync.RequestWakeTunnel(sel.MachineId, 35);
                    if (!string.IsNullOrEmpty(url)) targetAddr = url;
                }

                var res = RemoteClientSession.SendQuickFile(_config, targetAddr, sel.Port, pin, filePath, replyAddr);
                SafeUi(() =>
                {
                    if (res.Success)
                    {
                        if (!string.IsNullOrEmpty(pin))
                            _config.UpsertSavedPeer(res.RemoteHostId ?? sel.MachineId, res.RemoteHostName ?? sel.MachineName, sel.Address, sel.Port, pin, null, null, res.RemoteDeviceCode ?? sel.DeviceCode, true);
                        _lblDetailFeedback.ForeColor = Theme.Success;
                        _lblDetailFeedback.Text = "Đã gửi tệp '" + Path.GetFileName(filePath) + "' thành công ✓";
                    }
                    else if (res.WrongPinOrAuthRequired)
                    {
                        string entered = PinPromptDialog.Show(this, sel.DisplayName, sel.Address, "Nhập mã PIN của " + sel.DisplayName + " để gửi tệp:");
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
                    if (!string.IsNullOrWhiteSpace(res.Alias))
                    {
                        _config.MachineName = res.Alias;
                        _config.Save();
                        _hostServer.BroadcastBeaconOnce();
                        _cloudSync.TriggerImmediateHeartbeat();
                    }
                }
                else
                {
                    _config.UpsertSavedPeer(sel.MachineId, sel.MachineName, res.Address, sel.Port, res.Pin, res.Pinned, res.Alias, sel.DeviceCode);
                }
                RefreshDevicesUi();
            }
        }

        private void ExecuteRemotePowerAction(RemotePowerAction action, string actionLabel, string overridePin = null)
        {
            var sel = GetSelectedDevice();
            if (sel == null || sel.IsSelf) return;

            if (overridePin == null)
            {
                var confirm = MessageBox.Show(this, "Bạn có chắc muốn thực hiện '" + actionLabel + "' trên máy " + sel.DisplayName + "?", "Xác nhận lệnh từ xa", MessageBoxButtons.YesNo, action == RemotePowerAction.Shutdown ? MessageBoxIcon.Warning : MessageBoxIcon.Question);
                if (confirm != DialogResult.Yes) return;
            }

            string pin = overridePin ?? sel.SavedPin;
            if (string.IsNullOrEmpty(pin))
            {
                pin = PinPromptDialog.Show(this, sel.DisplayName, sel.Address, "Nhập mã PIN của " + sel.DisplayName + ":");
                if (string.IsNullOrEmpty(pin)) return;
            }

            _lblDetailFeedback.ForeColor = Theme.AccentHover;
            _lblDetailFeedback.Text = "Đang gửi lệnh " + actionLabel + " tới " + sel.DisplayName + "...";

            new Thread(() =>
            {
                if (!sel.IsOnlineLan && _config.EnableCloudSync && !string.IsNullOrEmpty(sel.MachineId) && sel.IsOnlineCloud)
                {
                    bool sentCloud = _cloudSync.SendCloudPowerCommand(sel.MachineId, pin, action);
                    SafeUi(() =>
                    {
                        _lblDetailFeedback.ForeColor = sentCloud ? Theme.Success : Theme.Danger;
                        _lblDetailFeedback.Text = sentCloud ? ("Đã gửi lệnh '" + actionLabel + "' qua Cloud Internet ✓") : "Lỗi gửi lệnh Cloud.";
                    });
                    return;
                }

                var res = RemoteClientSession.SendPowerCommand(_config, sel.Address, sel.Port, pin, action);
                SafeUi(() =>
                {
                    if (res.Success)
                    {
                        _config.UpsertSavedPeer(res.RemoteHostId ?? sel.MachineId, sel.MachineName, sel.Address, sel.Port, pin, null, null, res.RemoteDeviceCode ?? sel.DeviceCode, true);
                        _lblDetailFeedback.ForeColor = Theme.Success;
                        _lblDetailFeedback.Text = "Đã thực thi '" + actionLabel + "' trên " + sel.DisplayName + " ✓";
                    }
                    else if (res.WrongPinOrAuthRequired)
                    {
                        string entered = PinPromptDialog.Show(this, sel.DisplayName, sel.Address, "Sai mã PIN. Nhập lại PIN:");
                        if (!string.IsNullOrEmpty(entered)) ExecuteRemotePowerAction(action, actionLabel, entered);
                    }
                    else
                    {
                        _lblDetailFeedback.ForeColor = Theme.Danger;
                        _lblDetailFeedback.Text = "Không thể thực thi: " + res.ErrorMessage;
                    }
                });
            }) { IsBackground = true }.Start();
        }

        private void ConnectManual(bool openChat, bool viewOnly)
        {
            string raw = GetRealText(_txtConnAddr);
            string pin = GetRealText(_txtConnPin);
            if (string.IsNullOrWhiteSpace(raw)) { SetFooter("Vui lòng nhập địa chỉ IP, mã ID 9 số hoặc Link Internet.", Theme.Warning); return; }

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

            if (openChat) OpenChatWithPeer(raw, raw, _config.Port, null);
            else OpenRemoteToPeer(raw, raw, _config.Port, pin, viewOnly);
        }

        private void OpenRemoteToPeer(string name, string address, int port, string pin, bool viewOnly)
        {
            if (string.IsNullOrEmpty(pin))
            {
                pin = PinPromptDialog.Show(this, name, address, "Nhập mã PIN 6 số của " + name + ":");
                if (string.IsNullOrEmpty(pin)) return;
            }
            var viewer = new RemoteViewerForm(_config, name, address, port, pin, (pN, pA, pP) => OpenChatWithPeer(pN, pA, pP, null), viewOnly);
            viewer.Show();
        }

        private void OpenChatWithPeer(string name, string address, int port, Func<string, bool> cloudSendOverride)
        {
            if (string.IsNullOrWhiteSpace(address)) return;
            string key = address.Trim().ToLowerInvariant();
            if (_openChats.ContainsKey(key) && !_openChats[key].IsDisposed)
            {
                _openChats[key].Show();
                _openChats[key].BringToFront();
                _openChats[key].Activate();
                return;
            }

            List<ChatRecord> history;
            if (!_chatHistories.TryGetValue(key, out history)) { history = new List<ChatRecord>(); _chatHistories[key] = history; }

            var chatForm = new MiniChatForm(
                _config, name, address, port, history, GetBestReplyAddress,
                (pName, pAddr, pPort) =>
                {
                    var m = _currentDeviceModels.FirstOrDefault(x => x.Address == pAddr || ("cloud://" + x.MachineId) == pAddr);
                    if (m != null) ConnectToDeviceSmart(m, false);
                    else OpenRemoteToPeer(pName, pAddr, pPort, "", false);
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
                items.Add(new PillDropdownItem("__ALL_ONLINE__", "Tất cả máy con đang Online (" + onlineRemotes.Count + ")", Theme.Success, null));

            foreach (var m in _currentDeviceModels.Where(x => !x.IsSelf))
                items.Add(new PillDropdownItem(m.Key, m.DisplayName + (m.IsOnlineLan ? " [LAN]" : (m.IsOnlineCloud ? " [Internet]" : " [Offline]")), m.IsOnlineLan ? Theme.Success : (m.IsOnlineCloud ? Theme.AccentHover : Theme.TextMuted), m));

            if (items.Count == 0)
                items.Add(new PillDropdownItem("__NONE__", "Chưa tìm thấy máy con nào...", Theme.TextMuted, null));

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
            if (sel == null || sel.Key == "__NONE__") { SetFooter("Chưa có máy con nào để gửi tin nhắn.", Theme.Warning); return; }

            _txtQuickBroadcast.Text = "";

            if (sel.Key == "__ALL_ONLINE__")
            {
                var targets = _currentDeviceModels.Where(x => !x.IsSelf && x.IsAnyOnline).ToList();
                foreach (var t in targets) SendMessageToDeviceSmart(t, text);
                SetFooter("Đã phát lời nhắn tới " + targets.Count + " máy con đang Online ✓", Theme.Success);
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
                    var res = RemoteClientSession.SendQuickMessage(_config, dev.Address, dev.Port, dev.SavedPin, text, GetBestReplyAddress());
                    ok = res.Success;
                }
                if (!ok && _config.EnableCloudSync && !string.IsNullOrEmpty(dev.MachineId))
                {
                    ok = _cloudSync.SendCloudMessage(dev.MachineId, text);
                }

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
                    else SetFooter("Không gửi được lời nhắn tới " + dev.DisplayName, Theme.Danger);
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
                    var res = RemoteClientSession.SendQuickMessage(_config, address, port, saved != null ? saved.SavedPin : "", text, GetBestReplyAddress());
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

                SetFooter("Tin nhắn mới từ " + rec.SenderName + ": " + rec.Text, Theme.AccentHover);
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
            int w = Math.Max(780, _inboxFlow.ClientSize.Width - 24);
            var card = new CardPanel { Size = new Size(w, 56), FillColor = Theme.BgSurface, BorderColor = Theme.Border, Margin = new Padding(0, 0, 0, 6), Cursor = Cursors.Hand };
            var lblTop = new Label { Text = (rec.IsOutgoing ? "↗ " : "↙ ") + rec.SenderName + "   •   " + rec.Timestamp.ToString("HH:mm:ss"), Font = Theme.FontSemiBold(8.8f), ForeColor = rec.IsOutgoing ? Theme.Success : Theme.AccentHover, Location = new Point(14, 8), AutoSize = true, BackColor = Color.Transparent };
            var lblBody = new Label { Text = rec.Text, Font = Theme.FontRegular(9.3f), ForeColor = Theme.TextPrimary, Location = new Point(14, 28), Size = new Size(w - 120, 20), AutoEllipsis = true, BackColor = Color.Transparent };
            var btnOpen = new RoundButton { Text = "Mở Chat", NormalColor = Theme.BgElevated, HoverColor = Theme.Border, BorderColor = Theme.Border, Location = new Point(w - 94, 13), Size = new Size(80, 28) };
            btnOpen.Click += (s, e) => OpenChatWithPeer(rec.SenderName.Replace("Tới ", ""), rec.SenderAddress, rec.SenderPort,
                rec.SenderAddress.StartsWith("cloud://", StringComparison.OrdinalIgnoreCase)
                    ? (Func<string, bool>)(t => _cloudSync.SendCloudMessage(rec.SenderAddress.Substring(8), t))
                    : null);
            card.Controls.AddRange(new Control[] { lblTop, lblBody, btnOpen });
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

        private void RestoreFromTray()
        {
            Show();
            WindowState = FormWindowState.Normal;
            BringToFront();
            Activate();
        }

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
                if (_trayIcon != null) _trayIcon.ShowBalloonTip(2000, "PassionRemote Host đang chạy ngầm", "Bấm đúp biểu tượng ở khay hệ thống để mở lại.", ToolTipIcon.Info);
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
