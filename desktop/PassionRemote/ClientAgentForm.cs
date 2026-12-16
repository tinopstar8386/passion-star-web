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
    /// Soft Mint Green calming theme, 100% responsive & resizable TableLayoutPanel layout.
    /// Hidden Admin Unlock: Ctrl+Shift+Alt+A or 5-click version label + hidden code.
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
        private string _discoveredHostLanIp = "";
        private int _discoveredHostPort = 45900;

        private bool _pinVisible = true;
        private bool _reallyExiting;
        private int _secretTapCount;
        private long _lastSecretTapTicks;
        private MainDashboardForm _elevatedAdminForm;

        public ClientAgentForm(AppConfig config, bool startMinimized)
        {
            Theme.ApplyClientSoftGreen();

            _config = config;
            _appIcon = Theme.CreateAppIcon();
            _hostServer = new RemoteHostServer(_config);
            _tunnelManager = new CloudflareTunnelManager();
            _cloudSync = new CloudSyncManager(_config, _hostServer, _tunnelManager, false);

            Text = "PassionRemote Client — " + _config.MachineName;
            Size = new Size(510, 610);
            MinimumSize = new Size(440, 540);
            FormBorderStyle = FormBorderStyle.Sizable;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.BgRoot;
            ForeColor = Theme.TextPrimary;
            KeyPreview = true;
            DoubleBuffered = true;
            Icon = _appIcon;
            NativeMethods.ApplyDarkTitleBar(Handle, true, false);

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
                            ? "● Sẵn sàng (LAN + Cloud Chờ — Chỉ kết nối khi Máy Chủ gọi)"
                            : "● Trực tuyến LAN — Sẵn sàng nhận kết nối từ Máy Chủ";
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
                SafeUi(() =>
                {
                    if (_lblTunnelStatus != null && !_tunnelManager.IsRunning)
                        _lblTunnelStatus.Text = msg;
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
                    _btnToggleTunnel.NormalColor = Theme.Danger;
                    _btnToggleTunnel.HoverColor = Color.FromArgb(185, 28, 28);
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
                        ? "Chế độ chờ thông minh — Tự bật khi Máy Chủ gọi"
                        : "Đang tắt (chỉ dùng trong LAN / Wi-Fi)";
                    _lblTunnelStatus.ForeColor = Theme.TextSecondary;
                    _btnToggleTunnel.Text = "Bật Internet";
                    _btnToggleTunnel.NormalColor = Theme.Accent;
                    _btnToggleTunnel.HoverColor = Theme.AccentHover;
                    _btnToggleTunnel.Enabled = true;
                    _btnCopyTunnel.Enabled = false;
                    _btnToggleTunnel.Invalidate();
                });
            };

            try { _hostServer.Start(); }
            catch (Exception ex)
            {
                MessageBox.Show("Không thể mở cổng " + _config.Port + ": " + ex.Message, "PassionRemote Client", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            if (_config.EnableCloudSync) _cloudSync.Start();

            if (startMinimized) Shown += (s, e) => Hide();
        }

        private void BuildLayout()
        {
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 6,
                Padding = new Padding(18, 14, 18, 10),
                BackColor = Theme.BgRoot
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52f));  // Header
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 206f)); // Card 1: Identity & PIN
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 112f)); // Card 2: Cloud & Internet
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));  // Card 3: Messages from Host
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38f));  // Bottom Toggles
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 24f));  // Secret Version Footer

            // 1. HEADER (Title + 1-click Update button on right!)
            var headerTbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Color.Transparent };
            headerTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            headerTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96f));
            headerTbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            var headerPanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
            headerPanel.Controls.Add(new Label
            {
                Text = "PASSION REMOTE   •   MÁY KẾT NỐI",
                Font = Theme.FontDisplay(13f),
                ForeColor = Theme.AccentHover,
                Dock = DockStyle.Top,
                Height = 26
            });
            _lblConnState = new Label
            {
                Text = _config.EnableCloudSync
                    ? "● Sẵn sàng (LAN + Cloud Chờ — Chỉ kết nối khi Máy Chủ gọi)"
                    : "● Trực tuyến LAN — Sẵn sàng nhận kết nối từ Máy Chủ",
                Font = Theme.FontSemiBold(8.4f),
                ForeColor = Theme.Success,
                Dock = DockStyle.Fill,
                AutoEllipsis = true
            };
            headerPanel.Controls.Add(_lblConnState);
            _lblConnState.BringToFront();

            var btnSelfUpd = RoundButton.CreateSecondary("↻ Cập nhật", 90, 28);
            btnSelfUpd.Font = Theme.FontSemiBold(8.2f);
            btnSelfUpd.Dock = DockStyle.Top;
            btnSelfUpd.Height = 28;
            btnSelfUpd.Margin = new Padding(6, 2, 0, 0);
            btnSelfUpd.Click += (s, e) => SelfUpdateThisClient(btnSelfUpd);

            headerTbl.Controls.Add(headerPanel, 0, 0);
            headerTbl.Controls.Add(btnSelfUpd, 1, 0);
            root.Controls.Add(headerTbl, 0, 0);

            // 2. CARD 1: IDENTITY + RENAME + PIN
            var idCard = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(16, 12, 16, 12), Margin = new Padding(0, 4, 0, 10) };
            var idTbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, BackColor = Color.Transparent };
            idTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 50f)); // Name + Rename
            idTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 36f)); // Device Code
            idTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 32f)); // LAN IP
            idTbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100f)); // PIN Row

            var nameRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Color.Transparent };
            nameRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            nameRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88f));
            nameRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            var nameStack = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
            nameStack.Controls.Add(new Label { Text = "TÊN GỢI NHỚ CỦA MÁY NÀY", Font = Theme.FontSemiBold(7.6f), ForeColor = Theme.TextMuted, Dock = DockStyle.Top, Height = 15, BackColor = Color.Transparent });
            _lblMachineName = new Label { Text = _config.MachineName, Font = Theme.FontDisplay(13.5f), ForeColor = Theme.TextPrimary, Dock = DockStyle.Fill, AutoEllipsis = true, BackColor = Color.Transparent };
            nameStack.Controls.Add(_lblMachineName);
            _lblMachineName.BringToFront();

            var btnRename = RoundButton.CreateSecondary("Đổi tên", 80, 30);
            btnRename.Font = Theme.FontSemiBold(8.4f);
            btnRename.Dock = DockStyle.Fill;
            btnRename.Margin = new Padding(6, 8, 0, 8);
            btnRename.Click += (s, e) => RenameThisComputer();
            nameRow.Controls.Add(nameStack, 0, 0);
            nameRow.Controls.Add(btnRename, 1, 0);
            idTbl.Controls.Add(nameRow, 0, 0);

            var idRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, BackColor = Color.Transparent };
            idRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 106f));
            idRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            idRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88f));
            idRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            idRow.Controls.Add(new Label { Text = "Mã thiết bị:", Font = Theme.FontRegular(8.8f), ForeColor = Theme.TextSecondary, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, BackColor = Color.Transparent }, 0, 0);
            _lblDeviceCode = new Label { Text = AppConfig.FormatDeviceCode(_config.DeviceCode), Font = Theme.FontMono(11.5f), ForeColor = Theme.AccentHover, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, BackColor = Color.Transparent };
            var btnCopyInfo = RoundButton.CreateSecondary("Sao chép", 80, 28);
            btnCopyInfo.Font = Theme.FontSemiBold(8.2f);
            btnCopyInfo.Dock = DockStyle.Fill;
            btnCopyInfo.Margin = new Padding(6, 3, 0, 3);
            btnCopyInfo.Click += (s, e) => CopySafe(NetworkHelpers.GetPrimaryLanIp() + " | ID: " + AppConfig.FormatDeviceCode(_config.DeviceCode) + " | PIN: " + _config.Pin);
            idRow.Controls.Add(_lblDeviceCode, 1, 0);
            idRow.Controls.Add(btnCopyInfo, 2, 0);
            idTbl.Controls.Add(idRow, 0, 1);

            var ipRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Color.Transparent };
            ipRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 106f));
            ipRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            ipRow.Controls.Add(new Label { Text = "Địa chỉ IP LAN:", Font = Theme.FontRegular(8.8f), ForeColor = Theme.TextSecondary, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, BackColor = Color.Transparent }, 0, 0);
            _lblLanIp = new Label { Text = NetworkHelpers.GetPrimaryLanIp(), Font = Theme.FontMono(10.5f), ForeColor = Theme.TextPrimary, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, BackColor = Color.Transparent };
            ipRow.Controls.Add(_lblLanIp, 1, 0);
            idTbl.Controls.Add(ipRow, 0, 2);

            var pinRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, BackColor = Color.Transparent };
            pinRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 106f));
            pinRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            pinRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 58f));
            pinRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 86f));
            pinRow.Controls.Add(new Label { Text = "Mã PIN riêng:", Font = Theme.FontRegular(8.8f), ForeColor = Theme.TextSecondary, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, BackColor = Color.Transparent }, 0, 0);
            _lblPinValue = new Label { Text = FormatPin(_config.Pin), Font = Theme.FontMono(13.5f), ForeColor = Theme.Warning, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, BackColor = Color.Transparent };

            var btnHidePin = RoundButton.CreateSecondary("Ẩn", 52, 28);
            btnHidePin.Font = Theme.FontSemiBold(8.2f);
            btnHidePin.Dock = DockStyle.Fill;
            btnHidePin.Margin = new Padding(4, 8, 4, 8);
            btnHidePin.Click += (s, e) => { _pinVisible = !_pinVisible; _lblPinValue.Text = _pinVisible ? FormatPin(_config.Pin) : "••• •••"; btnHidePin.Text = _pinVisible ? "Ẩn" : "Hiện"; };

            var btnNewPin = RoundButton.CreateSecondary("Đổi PIN", 80, 28);
            btnNewPin.Font = Theme.FontSemiBold(8.2f);
            btnNewPin.Dock = DockStyle.Fill;
            btnNewPin.Margin = new Padding(4, 8, 0, 8);
            btnNewPin.Click += (s, e) => { _config.Pin = AppConfig.GeneratePin(6); _config.Save(); if (_pinVisible) _lblPinValue.Text = FormatPin(_config.Pin); };

            pinRow.Controls.Add(_lblPinValue, 1, 0);
            pinRow.Controls.Add(btnHidePin, 2, 0);
            pinRow.Controls.Add(btnNewPin, 3, 0);
            idTbl.Controls.Add(pinRow, 0, 3);
            idCard.Controls.Add(idTbl);
            root.Controls.Add(idCard, 0, 1);

            // 3. CARD 2: CLOUD & INTERNET
            var netCard = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(16, 10, 16, 10), Margin = new Padding(0, 0, 0, 10) };
            var netTbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = Color.Transparent };
            netTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 18f));
            netTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 22f));
            netTbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            netTbl.Controls.Add(new Label { Text = "KẾT NỐI TỪ XA QUA INTERNET (TỰ ĐỘNG THEO YÊU CẦU)", Font = Theme.FontDisplay(8.2f), ForeColor = Theme.AccentHover, Dock = DockStyle.Fill, BackColor = Color.Transparent }, 0, 0);
            _lblTunnelStatus = new Label
            {
                Text = _config.EnableCloudSync ? "Chế độ chờ thông minh — Tự bật khi Máy Chủ gọi" : "Đang tắt Cloud Sync (chỉ LAN)",
                Font = Theme.FontRegular(8.4f),
                ForeColor = Theme.TextSecondary,
                Dock = DockStyle.Fill,
                AutoEllipsis = true,
                BackColor = Color.Transparent
            };
            netTbl.Controls.Add(_lblTunnelStatus, 0, 1);

            var netBtns = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, BackColor = Color.Transparent };
            _btnToggleTunnel = new RoundButton { Text = "Bật Internet", Font = Theme.FontSemiBold(8.4f), NormalColor = Theme.Accent, HoverColor = Theme.AccentHover, Size = new Size(106, 28), Margin = new Padding(0, 4, 8, 0) };
            _btnToggleTunnel.Click += (s, e) => ToggleInternetTunnel();

            _btnCopyTunnel = RoundButton.CreateSecondary("Chép Link", 90, 28);
            _btnCopyTunnel.Font = Theme.FontSemiBold(8.3f);
            _btnCopyTunnel.Margin = new Padding(0, 4, 14, 0);
            _btnCopyTunnel.Enabled = false;
            _btnCopyTunnel.Click += (s, e) => { if (_tunnelManager.IsRunning) CopySafe(_tunnelManager.PublicUrl + " | PIN: " + _config.Pin); };

            var swCloud = new ToggleSwitch { Checked = _config.EnableCloudSync, Margin = new Padding(0, 6, 4, 0) };
            swCloud.CheckedChanged += (s, e) => { _config.EnableCloudSync = swCloud.Checked; _config.Save(); if (swCloud.Checked) _cloudSync.Start(); };
            var lblCloud = new Label { Text = "Cloud Tự Động", Font = Theme.FontSemiBold(8.4f), ForeColor = Theme.TextPrimary, AutoSize = true, Margin = new Padding(0, 9, 0, 0), BackColor = Color.Transparent };

            netBtns.Controls.AddRange(new Control[] { _btnToggleTunnel, _btnCopyTunnel, swCloud, lblCloud });
            netTbl.Controls.Add(netBtns, 0, 2);
            netCard.Controls.Add(netTbl);
            root.Controls.Add(netCard, 0, 2);

            // 4. CARD 3: MESSAGES FROM HOST
            var msgCard = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(16, 10, 16, 10), Margin = new Padding(0, 0, 0, 8) };
            var msgTbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, BackColor = Color.Transparent };
            msgTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            msgTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88f));
            msgTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 20f));
            msgTbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            msgTbl.Controls.Add(new Label { Text = "LỜI NHẮN TỪ MÁY CHỦ", Font = Theme.FontDisplay(8.2f), ForeColor = Theme.AccentHover, Dock = DockStyle.Fill, BackColor = Color.Transparent }, 0, 0);
            _lblLastMsg = new Label { Text = "Chưa có lời nhắn nào. Tin mới sẽ hiện gọn góc màn hình rồi tự mờ sau 2 giây.", Font = Theme.FontRegular(8.8f), ForeColor = Theme.TextSecondary, Dock = DockStyle.Fill, BackColor = Color.Transparent };
            _btnReplyLast = new RoundButton { Text = "Mở Chat", Font = Theme.FontSemiBold(8.4f), NormalColor = Theme.Accent, HoverColor = Theme.AccentHover, Dock = DockStyle.Top, Height = 30, Margin = new Padding(8, 4, 0, 0), Enabled = false };
            _btnReplyLast.Click += (s, e) => { if (!string.IsNullOrEmpty(_lastSenderAddress)) OpenChatWithPeer(_lastSenderName, _lastSenderAddress, _lastSenderPort); };

            msgTbl.Controls.Add(_lblLastMsg, 0, 1);
            msgTbl.Controls.Add(_btnReplyLast, 1, 1);
            msgCard.Controls.Add(msgTbl);
            root.Controls.Add(msgCard, 0, 3);

            // 5. BOTTOM TOGGLES (Responsive Flow)
            var toggleFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, BackColor = Color.Transparent };
            AddMiniToggle(toggleFlow, "Cùng Windows", _config.AutoStartWithWindows, v => { _config.AutoStartWithWindows = v; _config.Save(); AppConfig.SetAutoStart(v, Application.ExecutablePath); });
            AddMiniToggle(toggleFlow, "Âm báo", _config.PlayNotificationSound, v => { _config.PlayNotificationSound = v; _config.Save(); });
            AddMiniToggle(toggleFlow, "Chạy ngầm khay", _config.MinimizeToTrayOnClose, v => { _config.MinimizeToTrayOnClose = v; _config.Save(); });
            root.Controls.Add(toggleFlow, 0, 4);

            // 6. DISCREET VERSION FOOTER (5-click secret trigger!)
            var lblVersion = new Label
            {
                Text = "PassionRemote Client v" + AppRoleState.AppVersion + " • " + Screen.AllScreens.Length + " màn hình",
                Font = Theme.FontRegular(8f),
                ForeColor = Theme.TextMuted,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter
            };
            lblVersion.Click += (s, e) => OnSecretVersionTapped();
            root.Controls.Add(lblVersion, 0, 5);

            Controls.Add(root);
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

                    // Priority 1: Pull directly from Host PC in the same Wi-Fi/LAN (0.2s, zero Internet/GitHub needed!)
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

                    // Priority 2: Automatic fallback to public repo URL if Host is not currently reachable on LAN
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
                            btn.Text = "↻ Cập nhật";
                            MessageBox.Show(this, "Không thể cập nhật từ " + sourceUsed + ": " + err, "PassionRemote Client", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        });
                    }
                }
                catch (Exception ex)
                {
                    SafeUi(() =>
                    {
                        btn.Enabled = true;
                        btn.Text = "↻ Cập nhật";
                        MessageBox.Show(this, "Không tìm thấy bản cập nhật mới từ máy Host trong LAN:\n" + ex.Message + "\n\nĐảm bảo máy Host đang mở PassionRemote_Host.exe (nằm cùng thư mục với PassionRemote_Client.exe mới).", "PassionRemote Client", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    });
                }
            }) { IsBackground = true }.Start();
        }

        private void AddMiniToggle(FlowLayoutPanel parent, string label, bool initial, Action<bool> onChange)
        {
            var sw = new ToggleSwitch { Checked = initial, Margin = new Padding(0, 5, 4, 0) };
            sw.CheckedChanged += (s, e) => onChange(sw.Checked);
            var lbl = new Label { Text = label, Font = Theme.FontSemiBold(8.4f), ForeColor = Theme.TextSecondary, AutoSize = true, Margin = new Padding(0, 8, 14, 0), Cursor = Cursors.Hand };
            lbl.Click += (s, e) => sw.Checked = !sw.Checked;
            parent.Controls.Add(sw);
            parent.Controls.Add(lbl);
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
                            Theme.ApplyClientSoftGreen();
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
            string newName = RenameDeviceDialog.Show(this, "Đổi tên gợi nhớ cho máy tính này", "Tên mới sẽ hiển thị ngay trên máy Host Chủ:", _config.MachineName);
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

                Theme.ApplyClientSoftGreen();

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
            if (_tunnelManager.IsRunning) _tunnelManager.StopTunnel();
            else { _btnToggleTunnel.Enabled = false; _btnToggleTunnel.Text = "Đang bật..."; _tunnelManager.StartTunnelAsync(_config.Port); }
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
            menu.Items.Add("Sao chép IP LAN & PIN", null, (s, e) => CopySafe(NetworkHelpers.GetPrimaryLanIp() + " | PIN: " + _config.Pin));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Thoát hẳn", null, (s, e) => { _reallyExiting = true; Close(); });
            return menu;
        }

        private void RestoreFromTray()
        {
            if (_elevatedAdminForm != null && !_elevatedAdminForm.IsDisposed) { _elevatedAdminForm.Show(); _elevatedAdminForm.BringToFront(); return; }
            Show(); WindowState = FormWindowState.Normal; BringToFront(); Activate();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_reallyExiting && e.CloseReason == CloseReason.UserClosing && _config.MinimizeToTrayOnClose)
            {
                e.Cancel = true;
                Hide();
                _trayIcon.ShowBalloonTip(1800, "PassionRemote Client đang chạy ngầm", "Sẵn sàng nhận ảnh chụp / kết nối / lời nhắn từ Máy Chủ.", ToolTipIcon.Info);
                return;
            }

            if (_elevatedAdminForm != null && !_elevatedAdminForm.IsDisposed) { try { _elevatedAdminForm.Close(); } catch { } }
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

        private static void CopySafe(string text) { try { Clipboard.SetText(text); } catch { } }
        private void SafeUi(Action action) { if (IsDisposed) return; try { if (InvokeRequired) BeginInvoke(action); else action(); } catch { } }
    }
}
