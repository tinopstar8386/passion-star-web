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
    /// Features Left Navigation Rail + 2-column Devices Manager (My Devices / Recent + Action Grid + Lock/Power + DropZone).
    /// </summary>
    internal class MainDashboardForm : Form
    {
        private readonly AppConfig _config;
        private readonly RemoteHostServer _hostServer;
        private readonly CloudflareTunnelManager _tunnelManager;
        private readonly bool _ownsServices;
        private readonly Action _onRelockToClient;

        private readonly NotifyIcon _trayIcon;
        private readonly Icon _appIcon;

        private readonly Dictionary<string, DiscoveredPeer> _lanPeers = new Dictionary<string, DiscoveredPeer>();
        private readonly Dictionary<string, List<ChatRecord>> _chatHistories = new Dictionary<string, List<ChatRecord>>();
        private readonly Dictionary<string, MiniChatForm> _openChats = new Dictionary<string, MiniChatForm>();

        private SidebarNavButton _navConnect;
        private SidebarNavButton _navDevices;
        private SidebarNavButton _navMessages;
        private SidebarNavButton _navSettings;

        private Panel _pageConnect;
        private Panel _pageDevices;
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
        private Panel _remoteActionsContainer;
        private Panel _selfInfoContainer;
        private ActionTileButton _tileControl;
        private ActionTileButton _tileView;
        private ActionTileButton _tileFile;
        private ActionTileButton _tileMsg;
        private ActionTileButton _tileClip;
        private ActionTileButton _tileProps;
        private RoundButton _btnLockDevice;
        private PillDropdown _ddPowerMenu;
        private DashedDropZonePanel _dropZone;
        private Label _lblDetailFeedback;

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
        private Label _lblFooterStatus;

        private bool _reallyExiting;
        private System.Windows.Forms.Timer _refreshTimer;

        public MainDashboardForm(
            AppConfig config,
            bool startMinimized,
            RemoteHostServer sharedServer = null,
            CloudflareTunnelManager sharedTunnel = null,
            Action onRelockToClient = null)
        {
            _config = config;
            _onRelockToClient = onRelockToClient;
            _ownsServices = (sharedServer == null);
            _hostServer = sharedServer ?? new RemoteHostServer(_config);
            _tunnelManager = sharedTunnel ?? new CloudflareTunnelManager();
            _appIcon = Theme.CreateAppIcon();

            Text = AppRoleState.IsCompiledAsHost
                ? "PassionRemote Host — Quản lý & Điều khiển Thiết bị"
                : "PassionRemote [Chế độ Quản trị Tạm thời]";
            Size = new Size(1020, 680);
            MinimumSize = new Size(920, 620);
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

            HookServerAndTunnelEvents();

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
            }
            else
            {
                _hostServer.SendDiscoveryProbe();
            }

            _refreshTimer = new System.Windows.Forms.Timer { Interval = 4500 };
            _refreshTimer.Tick += (s, e) => RefreshDevicesUi();
            _refreshTimer.Start();

            SwitchTab(1); // Open straight to Devices tab (matching reference image!)
            RefreshDevicesUi();

            if (startMinimized && _ownsServices)
            {
                Shown += (s, e) => Hide();
            }
        }

        private void HookServerAndTunnelEvents()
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

                    // Keep saved peer IP/name up-to-date automatically by MachineId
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
                    if (_lblConnectTunnel != null)
                    {
                        _lblConnectTunnel.Text = url;
                        _lblConnectTunnel.ForeColor = Theme.Success;
                    }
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
                    if (_lblConnectTunnel != null)
                    {
                        _lblConnectTunnel.Text = "Đang tắt — Bấm 'Bật Internet' khi cần nhận kết nối khác mạng";
                        _lblConnectTunnel.ForeColor = Theme.TextSecondary;
                    }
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
            // Bottom status strip
            var statusBar = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 28,
                BackColor = Theme.BgSurface,
                Padding = new Padding(12, 4, 12, 4)
            };
            _lblFooterStatus = new Label
            {
                Text = "Host Chủ sẵn sàng • Chọn thiết bị bên trái để điều khiển 1 chạm, xem màn hình hoặc gửi lời nhắn.",
                Font = Theme.FontRegular(8.3f),
                ForeColor = Theme.TextSecondary,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft
            };
            statusBar.Controls.Add(_lblFooterStatus);

            // Left Sidebar Rail (like AnyViewer)
            var sidebar = new Panel
            {
                Dock = DockStyle.Left,
                Width = 82,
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
                Size = new Size(80, 20),
                TextAlign = ContentAlignment.MiddleCenter,
                BackColor = Color.Transparent
            };
            var lblVer = new Label
            {
                Text = AppRoleState.IsCompiledAsHost ? "HOST v2.0" : "ADMIN*",
                Font = Theme.FontSemiBold(7.5f),
                ForeColor = AppRoleState.IsCompiledAsHost ? Theme.Success : Theme.Warning,
                Location = new Point(0, 34),
                Size = new Size(80, 16),
                TextAlign = ContentAlignment.MiddleCenter,
                BackColor = Color.Transparent
            };

            // Admin badge circle
            var avatar = new Panel
            {
                Location = new Point(21, 58),
                Size = new Size(38, 38),
                BackColor = Color.Transparent
            };
            avatar.Paint += (s, pe) =>
            {
                pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var br = new LinearGradientBrush(new Rectangle(0, 0, 38, 38), Theme.Accent, Theme.Indigo, 45f))
                    pe.Graphics.FillEllipse(br, 1, 1, 35, 35);
                TextRenderer.DrawText(pe.Graphics, "AD", Theme.FontBold(10f), new Rectangle(0, 0, 37, 37), Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            };

            _navConnect = new SidebarNavButton { Text = "Kết nối", IconKind = VectorIconKind.NavConnect, Location = new Point(5, 114) };
            _navDevices = new SidebarNavButton { Text = "Thiết bị", IconKind = VectorIconKind.NavDevices, Location = new Point(5, 182) };
            _navMessages = new SidebarNavButton { Text = "Tin nhắn", IconKind = VectorIconKind.NavMessages, Location = new Point(5, 250) };
            _navSettings = new SidebarNavButton { Text = "Cài đặt", IconKind = VectorIconKind.NavSettings, Location = new Point(5, 318) };

            _navConnect.Click += (s, e) => SwitchTab(0);
            _navDevices.Click += (s, e) => SwitchTab(1);
            _navMessages.Click += (s, e) => SwitchTab(2);
            _navSettings.Click += (s, e) => SwitchTab(3);

            sidebar.Controls.AddRange(new Control[] { lblBrand, lblVer, avatar, _navConnect, _navDevices, _navMessages, _navSettings });

            if (!AppRoleState.IsCompiledAsHost && _onRelockToClient != null)
            {
                var btnLockBack = new RoundButton
                {
                    Text = "Khóa",
                    Font = Theme.FontSemiBold(8f),
                    NormalColor = Color.FromArgb(185, 28, 28),
                    HoverColor = Theme.Danger,
                    Location = new Point(11, 560),
                    Size = new Size(58, 30),
                    Anchor = AnchorStyles.Bottom | AnchorStyles.Left
                };
                btnLockBack.Click += (s, e) => RelockBackToClient();
                sidebar.Controls.Add(btnLockBack);
            }

            // Content Area
            var contentHost = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.BgRoot
            };

            _pageConnect = BuildConnectPage();
            _pageDevices = BuildDevicesPage();
            _pageMessages = BuildMessagesPage();
            _pageSettings = BuildSettingsPage();

            contentHost.Controls.AddRange(new Control[] { _pageDevices, _pageConnect, _pageMessages, _pageSettings });

            Controls.Add(contentHost);
            Controls.Add(sidebar);
            Controls.Add(statusBar);
        }

        private void SwitchTab(int idx)
        {
            _navConnect.Active = (idx == 0);
            _navDevices.Active = (idx == 1);
            _navMessages.Active = (idx == 2);
            _navSettings.Active = (idx == 3);

            _pageConnect.Visible = (idx == 0);
            _pageDevices.Visible = (idx == 1);
            _pageMessages.Visible = (idx == 2);
            _pageSettings.Visible = (idx == 3);

            if (idx == 1) RefreshDevicesUi();
            else if (idx == 2) RefreshMessagesDropdown();
        }

        // ============================================================
        // TAB 1: DEVICES PAGE (Matches Reference Screenshot Layout!)
        // ============================================================
        private Panel BuildDevicesPage()
        {
            var page = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgRoot };

            // Left Column: Search + Device List (My Devices & Recently Connected)
            var leftCol = new Panel
            {
                Dock = DockStyle.Left,
                Width = 340,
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
                Text = "Quét LAN",
                Font = Theme.FontSemiBold(8.2f),
                NormalColor = Theme.BgElevated,
                HoverColor = Theme.Border,
                BorderColor = Theme.Border,
                Location = new Point(254, 4),
                Size = new Size(64, 28)
            };
            btnScan.Click += (s, e) =>
            {
                _hostServer.SendDiscoveryProbe();
                RefreshDevicesUi();
                SetFooter("Đang quét tất cả máy con trong mạng LAN...", Theme.AccentHover);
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

            // Right Column: Selected Device Detail & Action Grid
            _deviceDetailPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.BgRoot,
                Padding = new Padding(26, 20, 26, 18)
            };

            // Centered Device Name Header
            var nameRow = new Panel
            {
                Location = new Point(26, 18),
                Size = new Size(520, 40),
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
                Size = new Size(370, 34),
                TextAlign = ContentAlignment.MiddleCenter
            };

            _btnDetailRename = new RoundButton
            {
                Text = "Đổi tên",
                Font = Theme.FontSemiBold(8.2f),
                NormalColor = Theme.BgElevated,
                HoverColor = Theme.Border,
                BorderColor = Theme.Border,
                Location = new Point(432, 6),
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
                Location = new Point(26, 58),
                Size = new Size(520, 22),
                TextAlign = ContentAlignment.MiddleCenter,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            // Container for Remote Device Actions (Matches Reference Image!)
            _remoteActionsContainer = new Panel
            {
                Location = new Point(26, 94),
                Size = new Size(520, 470),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                BackColor = Color.Transparent
            };

            // 3x2 Icon Action Grid
            var gridPanel = new TableLayoutPanel
            {
                Location = new Point(10, 6),
                Size = new Size(500, 224),
                ColumnCount = 3,
                RowCount = 2,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                BackColor = Color.Transparent
            };
            for (int c = 0; c < 3; c++) gridPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
            for (int r = 0; r < 2; r++) gridPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

            _tileControl = new ActionTileButton { Text = "Điều khiển 1 chạm", SubCaption = "One-click control", IconKind = VectorIconKind.OneClickControl, IconColor = Theme.AccentHover, Dock = DockStyle.Fill, Margin = new Padding(8) };
            _tileView = new ActionTileButton { Text = "Xem màn hình", SubCaption = "Chỉ quan sát", IconKind = VectorIconKind.ViewScreen, IconColor = Theme.AccentHover, Dock = DockStyle.Fill, Margin = new Padding(8) };
            _tileFile = new ActionTileButton { Text = "Gửi tệp", SubCaption = "File transfer", IconKind = VectorIconKind.FileTransfer, IconColor = Theme.AccentHover, Dock = DockStyle.Fill, Margin = new Padding(8) };
            _tileMsg = new ActionTileButton { Text = "Nhắn tin nhanh", SubCaption = "Popup & Chat", IconKind = VectorIconKind.QuickMessage, IconColor = Theme.IndigoHover, Dock = DockStyle.Fill, Margin = new Padding(8) };
            _tileClip = new ActionTileButton { Text = "Gửi Clipboard", SubCaption = "Đồng bộ nhanh", IconKind = VectorIconKind.ClipboardSync, IconColor = Theme.AccentHover, Dock = DockStyle.Fill, Margin = new Padding(8) };
            _tileProps = new ActionTileButton { Text = "Thuộc tính", SubCaption = "Đổi tên / PIN", IconKind = VectorIconKind.Properties, IconColor = Theme.AccentHover, Dock = DockStyle.Fill, Margin = new Padding(8) };

            _tileControl.Click += (s, e) => ActionOpenRemote(false);
            _tileView.Click += (s, e) => ActionOpenRemote(true);
            _tileFile.Click += (s, e) => ActionBrowseAndSendFile();
            _tileMsg.Click += (s, e) => ActionOpenChat();
            _tileClip.Click += (s, e) => ActionSyncClipboard();
            _tileProps.Click += (s, e) => ActionOpenProperties();

            gridPanel.Controls.Add(_tileControl, 0, 0);
            gridPanel.Controls.Add(_tileView, 1, 0);
            gridPanel.Controls.Add(_tileFile, 2, 0);
            gridPanel.Controls.Add(_tileMsg, 0, 1);
            gridPanel.Controls.Add(_tileClip, 1, 1);
            gridPanel.Controls.Add(_tileProps, 2, 1);

            // Lock + Power Row (Matches Reference Image!)
            var powerRow = new TableLayoutPanel
            {
                Location = new Point(14, 276),
                Size = new Size(492, 42),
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

            // Dashed Drag-and-Drop File Zone (Matches Reference Image!)
            _dropZone = new DashedDropZonePanel
            {
                Location = new Point(14, 330),
                Size = new Size(492, 92),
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
                Location = new Point(14, 430),
                Size = new Size(492, 24),
                TextAlign = ContentAlignment.MiddleCenter,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };

            _remoteActionsContainer.Controls.AddRange(new Control[] { gridPanel, powerRow, _dropZone, _lblDetailFeedback });

            // Self Info Container (shown when clicking own ADMIN-PC item)
            _selfInfoContainer = new Panel
            {
                Location = new Point(26, 98),
                Size = new Size(520, 400),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                BackColor = Color.Transparent,
                Visible = false
            };

            var selfCard = new CardPanel { Location = new Point(20, 12), Size = new Size(480, 236), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            var lblSelfTitle = new Label
            {
                Text = "ĐÂY LÀ MÁY HOST CHỦ (QUẢN LÝ 1 CHIỀU)",
                Font = Theme.FontBold(8.8f),
                ForeColor = Theme.AccentHover,
                Location = new Point(20, 18),
                AutoSize = true,
                BackColor = Color.Transparent
            };
            var lblSelfDesc = new Label
            {
                Text = "• Bạn đang chạy phiên bản Host Chủ — có toàn quyền điều khiển, xem màn hình, gửi lời nhắn, khóa & tắt/mở các máy con (Client).\n\n" +
                       "• Mặc định các máy con KHÔNG thể điều khiển ngược máy này.\n\n" +
                       "• Chọn bất kỳ máy con nào ở cột bên trái để bắt đầu điều khiển 1 chạm, hoặc bấm nút 'Đổi tên' ở trên để đặt tên gợi nhớ cho máy.",
                Font = Theme.FontRegular(9.3f),
                ForeColor = Theme.TextSecondary,
                Location = new Point(20, 48),
                Size = new Size(440, 130),
                BackColor = Color.Transparent
            };
            var btnSelfCopyId = new RoundButton
            {
                Text = "Sao chép ID & IP LAN",
                NormalColor = Theme.BgElevated,
                HoverColor = Theme.Border,
                BorderColor = Theme.Border,
                Location = new Point(20, 184),
                Size = new Size(180, 34)
            };
            btnSelfCopyId.Click += (s, e) =>
            {
                CopyText(NetworkHelpers.GetPrimaryLanIp() + " | ID: " + AppConfig.FormatDeviceCode(_config.DeviceCode),
                    "Đã sao chép IP LAN & ID máy chủ ✓");
            };
            var btnGoConnect = new RoundButton
            {
                Text = "Mở kết nối / Internet →",
                NormalColor = Theme.Indigo,
                HoverColor = Theme.IndigoHover,
                Location = new Point(212, 184),
                Size = new Size(190, 34)
            };
            btnGoConnect.Click += (s, e) => SwitchTab(0);
            selfCard.Controls.AddRange(new Control[] { lblSelfTitle, lblSelfDesc, btnSelfCopyId, btnGoConnect });
            _selfInfoContainer.Controls.Add(selfCard);

            _deviceDetailPanel.Controls.AddRange(new Control[] { nameRow, _lblDetailSub, _remoteActionsContainer, _selfInfoContainer });

            page.Controls.Add(_deviceDetailPanel);
            page.Controls.Add(leftCol);
            return page;
        }

        // ============================================================
        // TAB 0: CONNECT PAGE (Manual IP / Internet Link + Own Tunnel)
        // ============================================================
        private Panel BuildConnectPage()
        {
            var page = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgRoot, Padding = new Padding(28, 22, 28, 22), Visible = false };

            var lblTitle = new Label
            {
                Text = "Kết nối nhanh tới máy con (LAN / Internet)",
                Font = Theme.FontBold(14f),
                ForeColor = Theme.TextPrimary,
                Location = new Point(28, 20),
                AutoSize = true
            };

            var manualCard = new CardPanel { Location = new Point(28, 60), Size = new Size(840, 148), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            var lblCap = new Label { Text = "NHẬP IP LAN, MÃ THIẾT BỊ HOẶC LINK INTERNET (CLOUDFLARE)", Font = Theme.FontBold(8.3f), ForeColor = Theme.AccentHover, Location = new Point(20, 16), AutoSize = true, BackColor = Color.Transparent };

            _txtConnAddr = new TextBox { Location = new Point(20, 44), Size = new Size(510, 30), Font = Theme.FontRegular(10.5f), BackColor = Theme.BgInput, ForeColor = Theme.TextPrimary, BorderStyle = BorderStyle.FixedSingle, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            SetupPlaceholder(_txtConnAddr, "VD: 192.168.1.25  hoặc  https://xxx.trycloudflare.com  hoặc  707 232 644");

            _txtConnPin = new TextBox { Location = new Point(544, 44), Size = new Size(150, 30), Font = Theme.FontMono(11f), BackColor = Theme.BgInput, ForeColor = Theme.Warning, BorderStyle = BorderStyle.FixedSingle, TextAlign = HorizontalAlignment.Center, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            SetupPlaceholder(_txtConnPin, "Mã PIN");

            var btnConnCtrl = new RoundButton { Text = "Điều khiển", NormalColor = Theme.Accent, HoverColor = Theme.AccentHover, Location = new Point(20, 92), Size = new Size(140, 36) };
            btnConnCtrl.Click += (s, e) => ConnectManual(false, false);

            var btnConnView = new RoundButton { Text = "Chỉ xem màn hình", NormalColor = Theme.BgElevated, HoverColor = Theme.Border, BorderColor = Theme.Border, Location = new Point(170, 92), Size = new Size(150, 36) };
            btnConnView.Click += (s, e) => ConnectManual(false, true);

            var btnConnMsg = new RoundButton { Text = "Mở Chat / Gửi tin", NormalColor = Theme.Indigo, HoverColor = Theme.IndigoHover, Location = new Point(330, 92), Size = new Size(150, 36) };
            btnConnMsg.Click += (s, e) => ConnectManual(true, false);

            manualCard.Controls.AddRange(new Control[] { lblCap, _txtConnAddr, _txtConnPin, btnConnCtrl, btnConnView, btnConnMsg });

            // This PC Info & Internet Tunnel card
            var myCard = new CardPanel { Location = new Point(28, 228), Size = new Size(840, 198), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            var lblMyCap = new Label { Text = "THÔNG TIN MÁY HOST CHỦ NÀY", Font = Theme.FontBold(8.3f), ForeColor = Theme.TextSecondary, Location = new Point(20, 16), AutoSize = true, BackColor = Color.Transparent };

            string lanIp = NetworkHelpers.GetPrimaryLanIp();
            string tsIp = NetworkHelpers.GetTailscaleIp();
            _lblConnectLanIp = new Label
            {
                Text = "ID: " + AppConfig.FormatDeviceCode(_config.DeviceCode) + "    •    IP LAN: " + lanIp + (string.IsNullOrEmpty(tsIp) ? "" : ("    •    Tailscale: " + tsIp)),
                Font = Theme.FontMono(10.8f),
                ForeColor = Theme.TextPrimary,
                Location = new Point(20, 44),
                Size = new Size(650, 26),
                BackColor = Color.Transparent
            };

            _lblConnectPin = new Label
            {
                Text = "Mã PIN máy này: " + FormatPin(_config.Pin),
                Font = Theme.FontMono(11.5f),
                ForeColor = Theme.Warning,
                Location = new Point(20, 76),
                Size = new Size(250, 26),
                BackColor = Color.Transparent
            };
            var btnHidePin = new RoundButton { Text = "Ẩn/Hiện", NormalColor = Theme.BgElevated, HoverColor = Theme.Border, BorderColor = Theme.Border, Location = new Point(280, 74), Size = new Size(80, 28) };
            btnHidePin.Click += (s, e) =>
            {
                _pinVisible = !_pinVisible;
                _lblConnectPin.Text = "Mã PIN máy này: " + (_pinVisible ? FormatPin(_config.Pin) : "••• •••");
            };
            var btnNewPin = new RoundButton { Text = "Đổi PIN", NormalColor = Theme.BgElevated, HoverColor = Theme.Border, BorderColor = Theme.Border, Location = new Point(368, 74), Size = new Size(80, 28) };
            btnNewPin.Click += (s, e) =>
            {
                _config.Pin = AppConfig.GeneratePin(6);
                _config.Save();
                if (_pinVisible) _lblConnectPin.Text = "Mã PIN máy này: " + FormatPin(_config.Pin);
                SetFooter("Đã tạo mã PIN mới ✓", Theme.Success);
            };

            var div = new Panel { Location = new Point(20, 114), Size = new Size(800, 1), BackColor = Theme.Border, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };

            var lblNetTitle = new Label { Text = "Đường hầm Internet Cloudflare (bật để máy ngoài mạng gửi tin nhắn trả lời 2 chiều):", Font = Theme.FontSemiBold(8.8f), ForeColor = Theme.TextPrimary, Location = new Point(20, 126), AutoSize = true, BackColor = Color.Transparent };
            _lblConnectTunnel = new Label { Text = "Đang tắt — Bấm 'Bật Internet' khi cần nhận kết nối khác mạng", Font = Theme.FontRegular(8.8f), ForeColor = Theme.TextSecondary, Location = new Point(20, 152), Size = new Size(520, 22), BackColor = Color.Transparent };

            _btnCopyTunnel = new RoundButton { Text = "Chép Link", NormalColor = Theme.BgElevated, HoverColor = Theme.Border, BorderColor = Theme.Border, Location = new Point(596, 140), Size = new Size(102, 34), Enabled = false, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            _btnCopyTunnel.Click += (s, e) =>
            {
                if (_tunnelManager.IsRunning) CopyText(_tunnelManager.PublicUrl, "Đã sao chép Link Internet ✓");
            };

            _btnToggleTunnel = new RoundButton { Text = "Bật Internet", NormalColor = Theme.Indigo, HoverColor = Theme.IndigoHover, Location = new Point(706, 140), Size = new Size(114, 34), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            _btnToggleTunnel.Click += (s, e) => ToggleInternetTunnel();

            myCard.Controls.AddRange(new Control[] { lblMyCap, _lblConnectLanIp, _lblConnectPin, btnHidePin, btnNewPin, div, lblNetTitle, _lblConnectTunnel, _btnCopyTunnel, _btnToggleTunnel });

            page.Controls.AddRange(new Control[] { lblTitle, manualCard, myCard });
            return page;
        }

        // ============================================================
        // TAB 2: MESSAGES PAGE (Broadcast & Quick Message Center)
        // ============================================================
        private Panel BuildMessagesPage()
        {
            var page = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgRoot, Padding = new Padding(28, 22, 28, 22), Visible = false };

            var lblTitle = new Label { Text = "Gửi lời nhắn nhanh tới các máy con", Font = Theme.FontBold(14f), ForeColor = Theme.TextPrimary, Location = new Point(28, 20), AutoSize = true };

            var sendCard = new CardPanel { Location = new Point(28, 58), Size = new Size(840, 118), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            var lblCap = new Label { Text = "GỬI THÔNG BÁO NỔI NGAY GÓC MÀN HÌNH MÁY NHẬN", Font = Theme.FontBold(8.3f), ForeColor = Theme.AccentHover, Location = new Point(18, 14), AutoSize = true, BackColor = Color.Transparent };

            _ddMsgTarget = new PillDropdown { Location = new Point(18, 42), Size = new Size(250, 34) };
            _txtQuickBroadcast = new TextBox
            {
                Location = new Point(278, 44),
                Size = new Size(432, 30),
                Font = Theme.FontRegular(10f),
                BackColor = Theme.BgInput,
                ForeColor = Theme.TextPrimary,
                BorderStyle = BorderStyle.FixedSingle,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            SetupPlaceholder(_txtQuickBroadcast, "Nhập lời nhắn nhỏ (VD: Nghỉ trưa thôi mọi người ơi!) rồi Enter...");
            _txtQuickBroadcast.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SendQuickBroadcast(); }
            };

            var btnSend = new RoundButton { Text = "Gửi ngay", NormalColor = Theme.Success, HoverColor = Color.FromArgb(52, 211, 153), Location = new Point(720, 42), Size = new Size(102, 34), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            btnSend.Click += (s, e) => SendQuickBroadcast();

            var lblHint = new Label { Text = "Lời nhắn sẽ bật thông báo nổi kèm tiếng ting và ô trả lời nhanh trên màn hình máy nhận.", Font = Theme.FontRegular(8.4f), ForeColor = Theme.TextMuted, Location = new Point(18, 86), AutoSize = true, BackColor = Color.Transparent };
            sendCard.Controls.AddRange(new Control[] { lblCap, _ddMsgTarget, _txtQuickBroadcast, btnSend, lblHint });

            var lblHist = new Label { Text = "LỊCH SỬ LỜI NHẮN GẦN ĐÂY", Font = Theme.FontBold(8.5f), ForeColor = Theme.TextSecondary, Location = new Point(28, 192), AutoSize = true };
            _inboxFlow = new FlowLayoutPanel
            {
                Location = new Point(28, 218),
                Size = new Size(840, 360),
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
        // TAB 3: SETTINGS PAGE
        // ============================================================
        private Panel BuildSettingsPage()
        {
            var page = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgRoot, Padding = new Padding(28, 22, 28, 22), Visible = false };

            var lblTitle = new Label { Text = "Cài đặt hệ thống & Bảo mật", Font = Theme.FontBold(14f), ForeColor = Theme.TextPrimary, Location = new Point(28, 20), AutoSize = true };

            var card = new CardPanel { Location = new Point(28, 60), Size = new Size(840, 420), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };

            _lblSettingMyName = new Label { Text = "Tên hiển thị của máy này: " + _config.MachineName, Font = Theme.FontSemiBold(10f), ForeColor = Theme.TextPrimary, Location = new Point(22, 22), AutoSize = true, BackColor = Color.Transparent };
            var btnRenameSelf = new RoundButton { Text = "Đổi tên máy này", NormalColor = Theme.Accent, HoverColor = Theme.AccentHover, Location = new Point(660, 16), Size = new Size(156, 32), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            btnRenameSelf.Click += (s, e) => RenameLocalMachine();

            int y = 74;
            y = AddSettingRow(card, y, "Cho phép nhận tin nhắn LAN không cần nhập PIN", "Các máy con trong cùng mạng Wi-Fi/LAN có thể trả lời lời nhắn ngay", _config.AllowLanMessagesWithoutPin, v => { _config.AllowLanMessagesWithoutPin = v; _config.Save(); });
            y = AddSettingRow(card, y, "Chặn điều khiển ngược vào máy Host Chủ (Chế độ 1 chiều)", "Bật để không máy con nào có thể xem hay điều khiển máy Host Chủ này", !_config.AllowIncomingRemoteOnHost, v => { _config.AllowIncomingRemoteOnHost = !v; _config.Save(); });
            y = AddSettingRow(card, y, "Phát âm thanh khi có tin nhắn mới", "Phát tiếng chuông ting nhẹ khi nhận tin nhắn hoặc tệp mới", _config.PlayNotificationSound, v => { _config.PlayNotificationSound = v; _config.Save(); });
            y = AddSettingRow(card, y, "Ghim thông báo nổi cho đến khi bấm đóng", "Thông báo tin nhắn giữ trên màn hình như ghi chú dán (Sticky Note)", _config.StickyToastByDefault, v => { _config.StickyToastByDefault = v; _config.Save(); });
            y = AddSettingRow(card, y, "Khởi động cùng Windows", "Tự động mở PassionRemote chạy ngầm ở khay hệ thống khi bật máy", _config.AutoStartWithWindows, v => { _config.AutoStartWithWindows = v; _config.Save(); AppConfig.SetAutoStart(v, Application.ExecutablePath); });
            y = AddSettingRow(card, y, "Thu nhỏ xuống khay hệ thống khi bấm nút X", "Giữ app chạy ngầm để luôn nhận được tin nhắn & kết nối", _config.MinimizeToTrayOnClose, v => { _config.MinimizeToTrayOnClose = v; _config.Save(); });

            var lblCodeInfo = new Label
            {
                Text = "Mẹo quản trị trên máy con (PassionRemote_Client.exe): Nhấn Ctrl + Shift + Alt + A hoặc bấm 5 lần vào chữ phiên bản v2.0 rồi nhập mã ẩn (" + AppRoleState.DefaultAdminCodeHint + ") để mở tạm giao diện Host Chủ.",
                Font = Theme.FontRegular(8.6f),
                ForeColor = Theme.AccentHover,
                Location = new Point(22, 368),
                Size = new Size(796, 38),
                BackColor = Color.Transparent
            };

            card.Controls.AddRange(new Control[] { _lblSettingMyName, btnRenameSelf, lblCodeInfo });
            page.Controls.AddRange(new Control[] { lblTitle, card });
            return page;
        }

        private int AddSettingRow(Panel parent, int y, string title, string sub, bool initial, Action<bool> onChange)
        {
            var lblT = new Label { Text = title, Font = Theme.FontSemiBold(9.5f), ForeColor = Theme.TextPrimary, Location = new Point(22, y), AutoSize = true, BackColor = Color.Transparent };
            var lblS = new Label { Text = sub, Font = Theme.FontRegular(8.2f), ForeColor = Theme.TextMuted, Location = new Point(22, y + 20), AutoSize = true, BackColor = Color.Transparent };
            var sw = new ToggleSwitch { Location = new Point(772, y + 6), Checked = initial, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            sw.CheckedChanged += (s, e) => onChange(sw.Checked);
            parent.Controls.AddRange(new Control[] { lblT, lblS, sw });
            return y + 48;
        }

        // ============================================================
        // DEVICE LIST DATA MODEL & RENDERING (EXACT REFERENCE STYLE!)
        // ============================================================
        private void RefreshDevicesUi()
        {
            if (IsDisposed) return;

            var models = new List<DeviceRowModel>();
            var addedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. Always add local machine at top ("ADMIN-PC" equivalent)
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
                IsOnline = true,
                InMyDevices = true,
                IsHostApp = AppRoleState.IsCompiledAsHost
            });

            // 2. Discovered LAN peers
            foreach (var p in _lanPeers.Values.OrderBy(x => x.MachineName))
            {
                var saved = _config.FindSavedPeer(p.MachineId) ?? _config.FindSavedPeer(p.IpAddress);
                string alias = saved != null ? saved.Alias : "";
                string display = !string.IsNullOrWhiteSpace(alias) ? alias : p.MachineName;

                models.Add(new DeviceRowModel
                {
                    Key = p.MachineId,
                    MachineId = p.MachineId,
                    DeviceCode = !string.IsNullOrEmpty(p.DeviceCode) ? p.DeviceCode : AppConfig.GenerateDeviceCode(p.MachineId),
                    MachineName = p.MachineName,
                    Alias = alias,
                    DisplayName = display,
                    Address = p.IpAddress,
                    Port = p.Port,
                    SavedPin = saved != null ? saved.SavedPin : "",
                    IsOnline = p.IsOnline,
                    InMyDevices = (saved == null || saved.Pinned || p.IsOnline),
                    IsRecent = (saved != null && saved.LastConnectedUtc > 0),
                    LastConnectedUtc = saved != null ? saved.LastConnectedUtc : 0,
                    IsHostApp = p.IsHostApp
                });
                addedIds.Add(p.MachineId);
                addedIds.Add(p.IpAddress);
            }

            // 3. Saved peers not currently online in LAN
            foreach (var sp in _config.SavedPeers.OrderBy(x => x.DisplayName))
            {
                if ((!string.IsNullOrEmpty(sp.Id) && addedIds.Contains(sp.Id)) ||
                    (!string.IsNullOrEmpty(sp.Address) && addedIds.Contains(sp.Address)))
                    continue;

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
                    IsOnline = false,
                    InMyDevices = sp.Pinned,
                    IsRecent = sp.LastConnectedUtc > 0 || !sp.Pinned,
                    LastConnectedUtc = sp.LastConnectedUtc,
                    IsHostApp = false
                });
            }

            _currentDeviceModels = models;

            // Default selection: first remote online device if available, else self
            if (!models.Any(m => m.Key == _selectedDeviceKey))
            {
                var firstRemote = models.FirstOrDefault(m => !m.IsSelf && m.IsOnline) ?? models.FirstOrDefault(m => !m.IsSelf) ?? models.First();
                _selectedDeviceKey = firstRemote.Key;
            }
            else if (_selectedDeviceKey == "__SELF__" && models.Any(m => !m.IsSelf && m.IsOnline) && !_pageConnect.Visible)
            {
                // Keep user selection if they explicitly clicked self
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
                .ThenByDescending(m => m.IsOnline)
                .ThenBy(m => m.DisplayName)
                .ToList();

            var recentList = models.Where(m => !m.IsSelf && m.IsRecent && matches(m))
                .OrderByDescending(m => m.LastConnectedUtc)
                .ToList();

            int myOnline = myList.Count(x => x.IsOnline);
            int recOnline = recentList.Count(x => x.IsOnline);

            _deviceListFlow.SuspendLayout();
            _deviceListFlow.Controls.Clear();

            int rowW = Math.Max(290, _deviceListFlow.ClientSize.Width - 18);

            // Group 1: My devices (online/total)
            _deviceListFlow.Controls.Add(CreateSectionHeader(
                (_myDevicesExpanded ? "▾  " : "▸  ") + "Thiết bị của tôi (" + myOnline + "/" + myList.Count + ")",
                rowW,
                () => { _myDevicesExpanded = !_myDevicesExpanded; RefreshDevicesUi(); }));

            if (_myDevicesExpanded)
            {
                foreach (var m in myList)
                    _deviceListFlow.Controls.Add(CreateDeviceListRow(m, rowW));
            }

            // Group 2: Recently connected (online/total)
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
            row.Click += (s, e) =>
            {
                _selectedDeviceKey = m.Key;
                RefreshDevicesUi();
            };
            row.DoubleClick += (s, e) =>
            {
                if (!m.IsSelf)
                {
                    _selectedDeviceKey = m.Key;
                    ActionOpenRemote(false);
                }
            };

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

                // Icon (AdminPin for self, Blue WinGrid for online, Gray WinGrid for offline)
                var iconKind = m.IsSelf ? VectorIconKind.AdminPin : VectorIconKind.WinGrid;
                Color iconColor = m.IsOnline ? Theme.AccentHover : Theme.TextMuted;
                VectorIconRenderer.Draw(pe.Graphics, iconKind, new RectangleF(10, 12, 18, 18), iconColor);

                // Device Name (left)
                TextRenderer.DrawText(
                    pe.Graphics,
                    m.DisplayName,
                    selected ? Theme.FontBold(9.3f) : Theme.FontSemiBold(9.2f),
                    new Rectangle(34, 0, row.Width - 134, row.Height),
                    m.IsOnline ? Theme.TextPrimary : Theme.TextSecondary,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

                // 9-digit Device Code (right, just like AnyViewer!)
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
                _remoteActionsContainer.Visible = false;
                _selfInfoContainer.Visible = true;
            }
            else
            {
                _lblDetailSub.ForeColor = sel.IsOnline ? Theme.Success : Theme.TextMuted;
                _lblDetailSub.Text = (sel.IsOnline ? "● Đang trực tuyến" : "○ Đang ngoại tuyến") +
                                     "   •   " + sel.Address +
                                     "   •   ID: " + AppConfig.FormatDeviceCode(sel.DeviceCode) +
                                     (!string.IsNullOrEmpty(sel.SavedPin) ? "   •   Đã nhớ PIN ✓" : "");
                _remoteActionsContainer.Visible = true;
                _selfInfoContainer.Visible = false;
            }
        }

        // ============================================================
        // DEVICE ACTIONS (Control, View-Only, File, Chat, Clip, Lock, Power, Rename, Props)
        // ============================================================
        private void RenameSelectedDevice()
        {
            var sel = GetSelectedDevice();
            if (sel == null) return;

            if (sel.IsSelf)
            {
                RenameLocalMachine();
                return;
            }

            string newAlias = RenameDeviceDialog.Show(
                this,
                "Đổi tên gợi nhớ thiết bị",
                "Đặt tên dễ nhớ cho máy " + sel.MachineName + " (" + sel.Address + "):",
                sel.DisplayName);

            if (newAlias == null) return; // Cancelled
            _config.UpsertSavedPeer(sel.MachineId, sel.MachineName, sel.Address, sel.Port, sel.SavedPin, true, newAlias, sel.DeviceCode);
            RefreshDevicesUi();
            SetFooter("Đã đổi tên gợi nhớ thành '" + (string.IsNullOrEmpty(newAlias) ? sel.MachineName : newAlias) + "' ✓", Theme.Success);
        }

        private void RenameLocalMachine()
        {
            string newName = RenameDeviceDialog.Show(
                this,
                "Đổi tên máy tính này",
                "Tên gợi nhớ hiển thị với các máy khác trong mạng:",
                _config.MachineName);
            if (string.IsNullOrWhiteSpace(newName)) return;

            _config.MachineName = newName;
            _config.Save();
            _hostServer.BroadcastBeaconOnce();
            if (_lblSettingMyName != null) _lblSettingMyName.Text = "Tên hiển thị của máy này: " + _config.MachineName;
            if (_trayIcon != null) _trayIcon.Text = "PassionRemote Host — " + _config.MachineName;
            RefreshDevicesUi();
            SetFooter("Đã đổi tên máy này thành '" + newName + "' ✓", Theme.Success);
        }

        private void ActionOpenRemote(bool viewOnly)
        {
            var sel = GetSelectedDevice();
            if (sel == null || sel.IsSelf) return;
            OpenRemoteToPeer(sel.DisplayName, sel.Address, sel.Port, sel.SavedPin, viewOnly);
        }

        private void ActionOpenChat()
        {
            var sel = GetSelectedDevice();
            if (sel == null || sel.IsSelf) return;
            OpenChatWithPeer(sel.DisplayName, sel.Address, sel.Port);
        }

        private void ActionBrowseAndSendFile()
        {
            var sel = GetSelectedDevice();
            if (sel == null || sel.IsSelf) return;
            using (var ofd = new OpenFileDialog())
            {
                ofd.Title = "Chọn tệp gửi tới " + sel.DisplayName + " (tối đa 25 MB)";
                if (ofd.ShowDialog(this) == DialogResult.OK)
                {
                    SendFileToSelectedDevice(ofd.FileName);
                }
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
                var res = RemoteClientSession.SendQuickFile(_config, sel.Address, sel.Port, pin, filePath, replyAddr);
                SafeUi(() =>
                {
                    if (res.Success)
                    {
                        if (!string.IsNullOrEmpty(pin))
                            _config.UpsertSavedPeer(res.RemoteHostId ?? sel.MachineId, res.RemoteHostName ?? sel.MachineName, sel.Address, sel.Port, pin, null, null, res.RemoteDeviceCode ?? sel.DeviceCode, true);
                        _lblDetailFeedback.ForeColor = Theme.Success;
                        _lblDetailFeedback.Text = "Đã gửi tệp '" + Path.GetFileName(filePath) + "' thành công ✓";
                        SetFooter("Đã gửi tệp tới " + sel.DisplayName + " ✓", Theme.Success);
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

        private void ActionSyncClipboard(string overridePin = null)
        {
            var sel = GetSelectedDevice();
            if (sel == null || sel.IsSelf) return;

            string clip = InputInjector.GetClipboardTextSta();
            if (string.IsNullOrEmpty(clip))
            {
                _lblDetailFeedback.ForeColor = Theme.Warning;
                _lblDetailFeedback.Text = "Clipboard hiện đang trống (hãy copy văn bản trước).";
                return;
            }

            string pin = overridePin ?? sel.SavedPin;
            if (string.IsNullOrEmpty(pin))
            {
                pin = PinPromptDialog.Show(this, sel.DisplayName, sel.Address, "Nhập mã PIN của " + sel.DisplayName + " để gửi Clipboard:");
                if (string.IsNullOrEmpty(pin)) return;
            }

            _lblDetailFeedback.ForeColor = Theme.AccentHover;
            _lblDetailFeedback.Text = "Đang đồng bộ Clipboard sang " + sel.DisplayName + "...";

            new Thread(() =>
            {
                var res = RemoteClientSession.SendQuickClipboard(_config, sel.Address, sel.Port, pin, clip);
                SafeUi(() =>
                {
                    if (res.Success)
                    {
                        _config.UpsertSavedPeer(res.RemoteHostId ?? sel.MachineId, sel.MachineName, sel.Address, sel.Port, pin, null, null, res.RemoteDeviceCode ?? sel.DeviceCode, true);
                        _lblDetailFeedback.ForeColor = Theme.Success;
                        _lblDetailFeedback.Text = "Đã gửi Clipboard sang " + sel.DisplayName + " ✓ (Ctrl+V ngay bên máy kia)";
                    }
                    else if (res.WrongPinOrAuthRequired)
                    {
                        string entered = PinPromptDialog.Show(this, sel.DisplayName, sel.Address, "Sai mã PIN. Nhập lại PIN của " + sel.DisplayName + ":");
                        if (!string.IsNullOrEmpty(entered)) ActionSyncClipboard(entered);
                    }
                    else
                    {
                        _lblDetailFeedback.ForeColor = Theme.Danger;
                        _lblDetailFeedback.Text = "Lỗi gửi Clipboard: " + res.ErrorMessage;
                    }
                });
            }) { IsBackground = true }.Start();
        }

        private void ActionOpenProperties()
        {
            var sel = GetSelectedDevice();
            if (sel == null) return;

            var res = DevicePropertiesDialog.Show(
                this,
                _config,
                sel.MachineId,
                sel.MachineName,
                sel.Alias,
                sel.DeviceCode,
                sel.Address,
                sel.Port,
                sel.SavedPin,
                sel.InMyDevices,
                sel.IsOnline,
                sel.IsSelf);

            if (res.Deleted)
            {
                _config.SavedPeers.RemoveAll(x =>
                    (!string.IsNullOrEmpty(sel.MachineId) && x.Id == sel.MachineId) ||
                    string.Equals(x.Address, sel.Address, StringComparison.OrdinalIgnoreCase));
                _config.Save();
                _selectedDeviceKey = "__SELF__";
                RefreshDevicesUi();
                SetFooter("Đã xóa thiết bị khỏi danh sách đã lưu.", Theme.TextSecondary);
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
                    }
                }
                else
                {
                    _config.UpsertSavedPeer(sel.MachineId, sel.MachineName, res.Address, sel.Port, res.Pin, res.Pinned, res.Alias, sel.DeviceCode);
                }
                RefreshDevicesUi();
                SetFooter("Đã lưu thông tin thiết bị ✓", Theme.Success);
            }
        }

        private void ExecuteRemotePowerAction(RemotePowerAction action, string actionLabel, string overridePin = null)
        {
            var sel = GetSelectedDevice();
            if (sel == null || sel.IsSelf) return;

            if (overridePin == null)
            {
                var confirm = MessageBox.Show(
                    this,
                    "Bạn có chắc muốn thực hiện '" + actionLabel + "' trên máy " + sel.DisplayName + " (" + sel.Address + ")?",
                    "Xác nhận lệnh từ xa",
                    MessageBoxButtons.YesNo,
                    action == RemotePowerAction.Shutdown ? MessageBoxIcon.Warning : MessageBoxIcon.Question);
                if (confirm != DialogResult.Yes) return;
            }

            string pin = overridePin ?? sel.SavedPin;
            if (string.IsNullOrEmpty(pin))
            {
                pin = PinPromptDialog.Show(this, sel.DisplayName, sel.Address, "Nhập mã PIN của " + sel.DisplayName + " để thực hiện " + actionLabel + ":");
                if (string.IsNullOrEmpty(pin)) return;
            }

            _lblDetailFeedback.ForeColor = Theme.AccentHover;
            _lblDetailFeedback.Text = "Đang gửi lệnh " + actionLabel + " tới " + sel.DisplayName + "...";

            new Thread(() =>
            {
                var res = RemoteClientSession.SendPowerCommand(_config, sel.Address, sel.Port, pin, action);
                SafeUi(() =>
                {
                    if (res.Success)
                    {
                        _config.UpsertSavedPeer(res.RemoteHostId ?? sel.MachineId, sel.MachineName, sel.Address, sel.Port, pin, null, null, res.RemoteDeviceCode ?? sel.DeviceCode, true);
                        _lblDetailFeedback.ForeColor = Theme.Success;
                        _lblDetailFeedback.Text = "Đã thực thi '" + actionLabel + "' trên " + sel.DisplayName + " ✓";
                        SetFooter("Đã gửi lệnh " + actionLabel + " tới " + sel.DisplayName + " ✓", Theme.Success);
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

        // ============================================================
        // MANUAL CONNECT, REMOTE VIEWER, CHAT & BROADCAST
        // ============================================================
        private void ConnectManual(bool openChat, bool viewOnly)
        {
            string raw = GetRealText(_txtConnAddr);
            string pin = GetRealText(_txtConnPin);
            if (string.IsNullOrWhiteSpace(raw))
            {
                SetFooter("Vui lòng nhập địa chỉ IP, mã thiết bị 9 số hoặc Link Internet.", Theme.Warning);
                return;
            }

            // Resolve 9-digit Device Code against discovered/saved devices!
            string cleanDigits = raw.Replace(" ", "");
            string targetAddr = raw;
            string targetName = raw;
            int targetPort = _config.Port;

            var matchModel = _currentDeviceModels.FirstOrDefault(m =>
                !m.IsSelf &&
                ((m.DeviceCode ?? "").Replace(" ", "") == cleanDigits ||
                 string.Equals(m.Address, raw, StringComparison.OrdinalIgnoreCase)));
            if (matchModel != null)
            {
                targetAddr = matchModel.Address;
                targetName = matchModel.DisplayName;
                targetPort = matchModel.Port;
                if (string.IsNullOrEmpty(pin)) pin = matchModel.SavedPin;
            }

            if (openChat)
            {
                if (!string.IsNullOrEmpty(pin))
                    _config.UpsertSavedPeer("", targetName, targetAddr, targetPort, pin);
                OpenChatWithPeer(targetName, targetAddr, targetPort);
            }
            else
            {
                OpenRemoteToPeer(targetName, targetAddr, targetPort, pin, viewOnly);
            }
        }

        private void OpenRemoteToPeer(string name, string address, int port, string pin, bool viewOnly)
        {
            if (string.IsNullOrEmpty(pin))
            {
                var saved = _config.FindSavedPeer(address);
                if (saved != null && !string.IsNullOrEmpty(saved.SavedPin))
                    pin = saved.SavedPin;
            }
            if (string.IsNullOrEmpty(pin))
            {
                pin = PinPromptDialog.Show(this, name, address, "Nhập mã PIN 6 số của " + name + ":");
                if (string.IsNullOrEmpty(pin)) return;
            }

            var viewer = new RemoteViewerForm(_config, name, address, port, pin, OpenChatWithPeer, viewOnly);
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
                (pName, pAddr, pPort) => OpenRemoteToPeer(pName, pAddr, pPort, "", false),
                sentRec => RecordChatHistory(key, sentRec));

            chatForm.FormClosed += (s, e) => _openChats.Remove(key);
            _openChats[key] = chatForm;
            chatForm.Show();
        }

        private void RefreshMessagesDropdown()
        {
            if (_ddMsgTarget == null || IsDisposed) return;
            var items = new List<PillDropdownItem>();
            var onlineRemotes = _currentDeviceModels.Where(x => !x.IsSelf && x.IsOnline).ToList();
            if (onlineRemotes.Count > 0)
                items.Add(new PillDropdownItem("__ALL_LAN__", "Tất cả máy con đang Online (" + onlineRemotes.Count + ")", Theme.Success, null));

            foreach (var m in _currentDeviceModels.Where(x => !x.IsSelf))
                items.Add(new PillDropdownItem(m.Address, m.DisplayName + " (" + m.Address + ")", m.IsOnline ? Theme.Success : Theme.TextMuted, m));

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
            if (sel == null || sel.Key == "__NONE__")
            {
                SetFooter("Chưa có máy con nào để gửi tin nhắn.", Theme.Warning);
                return;
            }

            _txtQuickBroadcast.Text = "";
            string replyAddr = GetBestReplyAddress();

            if (sel.Key == "__ALL_LAN__")
            {
                var targets = _currentDeviceModels.Where(x => !x.IsSelf && x.IsOnline).ToList();
                foreach (var t in targets)
                {
                    var copy = t;
                    new Thread(() =>
                    {
                        var r = RemoteClientSession.SendQuickMessage(_config, copy.Address, copy.Port, copy.SavedPin, text, replyAddr);
                        if (r.Success)
                        {
                            SafeUi(() => AddInboxEntry(new ChatRecord
                            {
                                Id = AppConfig.GenerateId(10),
                                PeerKey = copy.Address,
                                SenderName = "Tới " + copy.DisplayName,
                                SenderAddress = copy.Address,
                                SenderPort = copy.Port,
                                Text = text,
                                IsOutgoing = true,
                                Timestamp = DateTime.Now
                            }));
                        }
                    }) { IsBackground = true }.Start();
                }
                SetFooter("Đã gửi lời nhắn tới " + targets.Count + " máy con đang Online ✓", Theme.Success);
                return;
            }

            var model = sel.Tag as DeviceRowModel;
            if (model != null) SendQuickReplyBackground(model.DisplayName, model.Address, model.Port, text);
        }

        private void SendQuickReplyBackground(string peerName, string address, int port, string text)
        {
            SetFooter("Đang gửi lời nhắn tới " + peerName + "...", Theme.AccentHover);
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
                            SenderName = "Tới " + peerName,
                            SenderAddress = address,
                            SenderPort = port,
                            Text = text,
                            IsOutgoing = true,
                            Timestamp = DateTime.Now
                        };
                        RecordChatHistory(address, rec);
                        AddInboxEntry(rec);
                        string key = address.Trim().ToLowerInvariant();
                        if (_openChats.ContainsKey(key) && !_openChats[key].IsDisposed)
                            _openChats[key].AppendMessageBubble(rec);
                        SetFooter("Đã gửi lời nhắn tới " + peerName + " ✓", Theme.Success);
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
                        SetFooter("Gửi thất bại: " + res.ErrorMessage, Theme.Danger);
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
                    (sName, sAddr, sPort) => OpenChatWithPeer(sName, sAddr, sPort));
                toast.Show();

                SetFooter("Tin nhắn mới từ " + rec.SenderName + ": " + rec.Text, Theme.AccentHover);
            });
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

        private void AddInboxEntry(ChatRecord rec)
        {
            if (_inboxFlow == null || IsDisposed) return;
            int w = Math.Max(740, _inboxFlow.ClientSize.Width - 24);
            var card = new CardPanel { Size = new Size(w, 56), FillColor = Theme.BgSurface, BorderColor = Theme.Border, Margin = new Padding(0, 0, 0, 6), Cursor = Cursors.Hand };
            var lblTop = new Label
            {
                Text = (rec.IsOutgoing ? "↗ " : "↙ ") + rec.SenderName + "   •   " + rec.Timestamp.ToString("HH:mm:ss"),
                Font = Theme.FontSemiBold(8.8f),
                ForeColor = rec.IsOutgoing ? Theme.Success : Theme.AccentHover,
                Location = new Point(14, 8),
                AutoSize = true,
                BackColor = Color.Transparent
            };
            var lblBody = new Label
            {
                Text = rec.Text,
                Font = Theme.FontRegular(9.3f),
                ForeColor = Theme.TextPrimary,
                Location = new Point(14, 28),
                Size = new Size(w - 120, 20),
                AutoEllipsis = true,
                BackColor = Color.Transparent
            };
            var btnOpen = new RoundButton { Text = "Mở Chat", NormalColor = Theme.BgElevated, HoverColor = Theme.Border, BorderColor = Theme.Border, Location = new Point(w - 94, 13), Size = new Size(80, 28) };
            btnOpen.Click += (s, e) => OpenChatWithPeer(rec.SenderName.Replace("Tới ", ""), rec.SenderAddress, rec.SenderPort);
            card.Controls.AddRange(new Control[] { lblTop, lblBody, btnOpen });
            _inboxFlow.Controls.Add(card);
            _inboxFlow.Controls.SetChildIndex(card, 0);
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
            menu.Items.Add("Sao chép IP LAN & PIN", null, (s, e) => CopyText(NetworkHelpers.GetPrimaryLanIp() + " | PIN: " + _config.Pin, "Đã chép IP LAN & PIN"));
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
                // Unlocked temporary admin window inside Client -> relock back to Client on close!
                AppRoleState.IsRuntimeAdminUnlocked = false;
                if (_refreshTimer != null) _refreshTimer.Dispose();
                _hostServer.ChatMessageReceived -= OnIncomingChat;
                _appIcon.Dispose();
                base.OnFormClosing(e);
                if (_onRelockToClient != null) _onRelockToClient();
                return;
            }

            if (!_reallyExiting && e.CloseReason == CloseReason.UserClosing && _config.MinimizeToTrayOnClose)
            {
                e.Cancel = true;
                Hide();
                if (_trayIcon != null)
                {
                    _trayIcon.ShowBalloonTip(2000, "PassionRemote Host đang chạy ngầm", "Bấm đúp biểu tượng ở khay hệ thống để mở lại.", ToolTipIcon.Info);
                }
                return;
            }

            if (_refreshTimer != null) _refreshTimer.Dispose();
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

        private void CopyText(string text, string log)
        {
            try { Clipboard.SetText(text); SetFooter(log, Theme.Success); } catch { }
        }

        private void SetFooter(string msg, Color color)
        {
            SafeUi(() =>
            {
                if (_lblFooterStatus != null)
                {
                    _lblFooterStatus.ForeColor = color;
                    _lblFooterStatus.Text = "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg;
                }
            });
        }

        private void SafeUi(Action action)
        {
            if (IsDisposed) return;
            try { if (InvokeRequired) BeginInvoke(action); else action(); } catch { }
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
            public bool IsSelf { get; set; }
            public bool IsOnline { get; set; }
            public bool InMyDevices { get; set; }
            public bool IsRecent { get; set; }
            public long LastConnectedUtc { get; set; }
            public bool IsHostApp { get; set; }
        }
    }
}
