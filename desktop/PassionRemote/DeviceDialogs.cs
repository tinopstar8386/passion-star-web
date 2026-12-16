using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace PassionRemote
{
    internal static class RenameDeviceDialog
    {
        public static string Show(IWin32Window owner, string title, string subtitle, string currentName)
        {
            using (var dlg = new Form())
            {
                dlg.Text = title;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.ClientSize = new Size(400, 185);
                dlg.BackColor = Theme.BgRoot;
                dlg.ForeColor = Theme.TextPrimary;
                NativeMethods.ApplyDarkTitleBar(dlg.Handle, true);

                var lblTitle = new Label
                {
                    Text = title,
                    Font = Theme.FontBold(11f),
                    ForeColor = Theme.TextPrimary,
                    Location = new Point(20, 16),
                    Size = new Size(360, 24)
                };

                var lblSub = new Label
                {
                    Text = subtitle,
                    Font = Theme.FontRegular(8.8f),
                    ForeColor = Theme.TextSecondary,
                    Location = new Point(20, 42),
                    Size = new Size(360, 22)
                };

                var txtName = new TextBox
                {
                    Text = currentName ?? "",
                    Location = new Point(20, 74),
                    Size = new Size(360, 30),
                    Font = Theme.FontRegular(10.5f),
                    BackColor = Theme.BgElevated,
                    ForeColor = Theme.TextPrimary,
                    BorderStyle = BorderStyle.FixedSingle
                };

                var btnCancel = new RoundButton
                {
                    Text = "Hủy",
                    NormalColor = Theme.BgElevated,
                    HoverColor = Theme.Border,
                    BorderColor = Theme.Border,
                    Location = new Point(176, 126),
                    Size = new Size(94, 36)
                };
                btnCancel.Click += (s, e) => { dlg.DialogResult = DialogResult.Cancel; dlg.Close(); };

                var btnSave = new RoundButton
                {
                    Text = "Lưu tên",
                    NormalColor = Theme.Accent,
                    HoverColor = Theme.AccentHover,
                    Location = new Point(280, 126),
                    Size = new Size(100, 36)
                };
                btnSave.Click += (s, e) => { dlg.DialogResult = DialogResult.OK; dlg.Close(); };

                txtName.KeyDown += (s, e) =>
                {
                    if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; dlg.DialogResult = DialogResult.OK; dlg.Close(); }
                    else if (e.KeyCode == Keys.Escape) { dlg.DialogResult = DialogResult.Cancel; dlg.Close(); }
                };

                dlg.Controls.AddRange(new Control[] { lblTitle, lblSub, txtName, btnCancel, btnSave });
                dlg.Shown += (s, e) => { txtName.Focus(); txtName.SelectAll(); };

                return dlg.ShowDialog(owner) == DialogResult.OK ? txtName.Text.Trim() : null;
            }
        }
    }

    internal static class HiddenAdminUnlockDialog
    {
        public static bool ShowAndVerify(IWin32Window owner, AppConfig config)
        {
            using (var dlg = new Form())
            {
                dlg.Text = "Xác thực quản trị";
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.ClientSize = new Size(360, 185);
                dlg.BackColor = Theme.BgRoot;
                dlg.ForeColor = Theme.TextPrimary;
                NativeMethods.ApplyDarkTitleBar(dlg.Handle, true);

                var lblTitle = new Label
                {
                    Text = "Mở khóa chế độ Host Chủ",
                    Font = Theme.FontBold(11f),
                    ForeColor = Theme.AccentHover,
                    Location = new Point(20, 16),
                    Size = new Size(320, 24)
                };

                var lblHint = new Label
                {
                    Text = "Nhập mã bí mật để tạm thời điều khiển máy khác từ máy này:",
                    Font = Theme.FontRegular(8.6f),
                    ForeColor = Theme.TextSecondary,
                    Location = new Point(20, 42),
                    Size = new Size(320, 24)
                };

                var txtCode = new TextBox
                {
                    Location = new Point(20, 74),
                    Size = new Size(320, 30),
                    Font = Theme.FontMono(12f),
                    BackColor = Theme.BgElevated,
                    ForeColor = Theme.TextPrimary,
                    BorderStyle = BorderStyle.FixedSingle,
                    UseSystemPasswordChar = true,
                    TextAlign = HorizontalAlignment.Center
                };

                var lblErr = new Label
                {
                    Text = "",
                    Font = Theme.FontRegular(8.3f),
                    ForeColor = Theme.Danger,
                    Location = new Point(20, 108),
                    Size = new Size(320, 18)
                };

                bool unlocked = false;
                Action tryUnlock = () =>
                {
                    if (AppRoleState.VerifyHiddenAdminCode(txtCode.Text, config))
                    {
                        unlocked = true;
                        dlg.DialogResult = DialogResult.OK;
                        dlg.Close();
                    }
                    else
                    {
                        lblErr.Text = "Mã bí mật không chính xác.";
                        txtCode.SelectAll();
                        txtCode.Focus();
                    }
                };

                var btnCancel = new RoundButton
                {
                    Text = "Đóng",
                    NormalColor = Theme.BgElevated,
                    HoverColor = Theme.Border,
                    BorderColor = Theme.Border,
                    Location = new Point(140, 134),
                    Size = new Size(92, 34)
                };
                btnCancel.Click += (s, e) => dlg.Close();

                var btnOk = new RoundButton
                {
                    Text = "Mở khóa",
                    NormalColor = Theme.Indigo,
                    HoverColor = Theme.IndigoHover,
                    Location = new Point(240, 134),
                    Size = new Size(100, 34)
                };
                btnOk.Click += (s, e) => tryUnlock();

                txtCode.KeyDown += (s, e) =>
                {
                    if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; tryUnlock(); }
                    else if (e.KeyCode == Keys.Escape) dlg.Close();
                };

                dlg.Controls.AddRange(new Control[] { lblTitle, lblHint, txtCode, lblErr, btnCancel, btnOk });
                dlg.Shown += (s, e) => txtCode.Focus();
                dlg.ShowDialog(owner);
                return unlocked;
            }
        }
    }

    internal class DevicePropertiesResult
    {
        public bool Saved { get; set; }
        public bool Deleted { get; set; }
        public string Alias { get; set; }
        public string Address { get; set; }
        public string Pin { get; set; }
        public bool Pinned { get; set; }
    }

    internal static class DevicePropertiesDialog
    {
        public static DevicePropertiesResult Show(
            IWin32Window owner,
            AppConfig config,
            string deviceId,
            string machineName,
            string currentAlias,
            string deviceCode,
            string address,
            int port,
            string savedPin,
            bool pinned,
            bool isOnline,
            bool isLocalSelf)
        {
            var result = new DevicePropertiesResult();
            using (var dlg = new Form())
            {
                dlg.Text = "Thuộc tính thiết bị — " + (string.IsNullOrWhiteSpace(currentAlias) ? machineName : currentAlias);
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.ClientSize = new Size(460, 448);
                dlg.BackColor = Theme.BgRoot;
                dlg.ForeColor = Theme.TextPrimary;
                NativeMethods.ApplyDarkTitleBar(dlg.Handle, true);

                var lblHead = new Label
                {
                    Text = string.IsNullOrWhiteSpace(currentAlias) ? machineName : currentAlias,
                    Font = Theme.FontBold(13f),
                    ForeColor = Theme.TextPrimary,
                    Location = new Point(22, 16),
                    Size = new Size(416, 26)
                };
                var lblStatus = new Label
                {
                    Text = (isOnline ? "● Đang trực tuyến" : "○ Đang ngoại tuyến") +
                           "   •   ID: " + AppConfig.FormatDeviceCode(deviceCode) +
                           (isLocalSelf ? "   •   Máy này" : ""),
                    Font = Theme.FontSemiBold(8.8f),
                    ForeColor = isOnline ? Theme.Success : Theme.TextMuted,
                    Location = new Point(22, 44),
                    Size = new Size(416, 20)
                };

                // Editable fields card
                var card = new CardPanel
                {
                    Location = new Point(20, 74),
                    Size = new Size(420, 200)
                };

                var lblAlias = new Label { Text = "Tên gợi nhớ (hiển thị trong danh sách):", Font = Theme.FontRegular(8.6f), ForeColor = Theme.TextSecondary, Location = new Point(16, 14), AutoSize = true, BackColor = Color.Transparent };
                var txtAlias = new TextBox { Text = currentAlias ?? "", Location = new Point(16, 34), Size = new Size(388, 28), Font = Theme.FontRegular(10f), BackColor = Theme.BgInput, ForeColor = Theme.TextPrimary, BorderStyle = BorderStyle.FixedSingle };

                var lblAddr = new Label { Text = "Địa chỉ IP LAN hoặc Link Internet:", Font = Theme.FontRegular(8.6f), ForeColor = Theme.TextSecondary, Location = new Point(16, 70), AutoSize = true, BackColor = Color.Transparent };
                var txtAddr = new TextBox { Text = address ?? "", Location = new Point(16, 90), Size = new Size(220, 28), Font = Theme.FontMono(9.8f), BackColor = Theme.BgInput, ForeColor = Theme.TextPrimary, BorderStyle = BorderStyle.FixedSingle, ReadOnly = isLocalSelf };

                var lblPin = new Label { Text = "Mã PIN đã lưu:", Font = Theme.FontRegular(8.6f), ForeColor = Theme.TextSecondary, Location = new Point(248, 70), AutoSize = true, BackColor = Color.Transparent };
                var txtPin = new TextBox { Text = savedPin ?? "", Location = new Point(248, 90), Size = new Size(156, 28), Font = Theme.FontMono(10f), BackColor = Theme.BgInput, ForeColor = Theme.Warning, BorderStyle = BorderStyle.FixedSingle, ReadOnly = isLocalSelf };

                var lblReal = new Label
                {
                    Text = "Tên máy gốc (Hostname): " + machineName,
                    Font = Theme.FontRegular(8.5f),
                    ForeColor = Theme.TextMuted,
                    Location = new Point(16, 128),
                    Size = new Size(388, 20),
                    BackColor = Color.Transparent
                };

                var swPin = new ToggleSwitch { Location = new Point(16, 158), Checked = pinned, Enabled = !isLocalSelf };
                var lblSwPin = new Label
                {
                    Text = "Ghim trong mục 'Thiết bị của tôi'",
                    Font = Theme.FontRegular(8.8f),
                    ForeColor = Theme.TextPrimary,
                    Location = new Point(66, 161),
                    AutoSize = true,
                    BackColor = Color.Transparent
                };

                card.Controls.AddRange(new Control[] { lblAlias, txtAlias, lblAddr, txtAddr, lblPin, txtPin, lblReal, swPin, lblSwPin });

                // Live hardware/OS details card
                var infoCard = new CardPanel
                {
                    Location = new Point(20, 286),
                    Size = new Size(420, 92)
                };
                var lblInfoTitle = new Label
                {
                    Text = "THÔNG TIN HỆ THỐNG MÁY ĐÍCH",
                    Font = Theme.FontBold(8f),
                    ForeColor = Theme.AccentHover,
                    Location = new Point(16, 10),
                    AutoSize = true,
                    BackColor = Color.Transparent
                };
                var lblLiveInfo = new Label
                {
                    Text = isLocalSelf
                        ? ("Hệ điều hành: " + Environment.OSVersion.VersionString + "\nMàn hình: " + Screen.AllScreens.Length + " • IP LAN: " + NetworkHelpers.GetPrimaryLanIp())
                        : (isOnline && !string.IsNullOrEmpty(savedPin)
                            ? "Đang tải thông tin trực tiếp từ thiết bị..."
                            : "Kết nối (có PIN đã lưu) khi thiết bị Online để xem thông tin hệ thống chi tiết."),
                    Font = Theme.FontRegular(8.6f),
                    ForeColor = Theme.TextSecondary,
                    Location = new Point(16, 32),
                    Size = new Size(388, 52),
                    BackColor = Color.Transparent
                };
                infoCard.Controls.AddRange(new Control[] { lblInfoTitle, lblLiveInfo });

                // Bottom buttons
                var btnDelete = new RoundButton
                {
                    Text = "Xóa thiết bị",
                    NormalColor = Theme.BgElevated,
                    HoverColor = Theme.Danger,
                    BorderColor = Theme.Border,
                    Location = new Point(20, 394),
                    Size = new Size(106, 36),
                    Visible = !isLocalSelf
                };
                btnDelete.Click += (s, e) =>
                {
                    if (MessageBox.Show(dlg, "Xóa thiết bị này khỏi danh sách đã lưu?", "Xác nhận", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    {
                        result.Deleted = true;
                        dlg.Close();
                    }
                };

                var btnCancel = new RoundButton
                {
                    Text = "Đóng",
                    NormalColor = Theme.BgElevated,
                    HoverColor = Theme.Border,
                    BorderColor = Theme.Border,
                    Location = new Point(242, 394),
                    Size = new Size(88, 36)
                };
                btnCancel.Click += (s, e) => dlg.Close();

                var btnSave = new RoundButton
                {
                    Text = "Lưu thay đổi",
                    NormalColor = Theme.Accent,
                    HoverColor = Theme.AccentHover,
                    Location = new Point(338, 394),
                    Size = new Size(102, 36)
                };
                btnSave.Click += (s, e) =>
                {
                    result.Saved = true;
                    result.Alias = txtAlias.Text.Trim();
                    result.Address = txtAddr.Text.Trim();
                    result.Pin = txtPin.Text.Trim();
                    result.Pinned = swPin.Checked;
                    dlg.Close();
                };

                dlg.Controls.AddRange(new Control[] { lblHead, lblStatus, card, infoCard, btnDelete, btnCancel, btnSave });

                // Fetch live remote info asynchronously if online and PIN saved
                if (!isLocalSelf && isOnline && !string.IsNullOrEmpty(savedPin))
                {
                    dlg.Shown += (s, e) =>
                    {
                        new Thread(() =>
                        {
                            var q = RemoteClientSession.QueryRemoteDeviceInfo(config, address, port, savedPin);
                            try
                            {
                                if (!dlg.IsDisposed)
                                {
                                    dlg.BeginInvoke(new Action(() =>
                                    {
                                        if (q.Success && q.DeviceDetails != null)
                                        {
                                            var d = q.DeviceDetails;
                                            lblLiveInfo.ForeColor = Theme.TextPrimary;
                                            lblLiveInfo.Text = string.Format(
                                                "Hệ điều hành: {0}\nMàn hình: {1} ({2})  •  Hoạt động: {3} phút",
                                                d.OsVersion, d.MonitorCount, d.PrimaryResolution, d.UptimeMinutes);
                                        }
                                        else
                                        {
                                            lblLiveInfo.Text = "Không lấy được thông số trực tiếp: " + q.ErrorMessage;
                                        }
                                    }));
                                }
                            }
                            catch { }
                        }) { IsBackground = true }.Start();
                    };
                }

                dlg.ShowDialog(owner);
                return result;
            }
        }
    }

    internal class SnapshotLightboxForm : Form
    {
        private readonly PictureBox _pic;
        private readonly Label _lblInfo;
        private readonly RoundButton _btnRefresh;
        private readonly Func<Action<SnapshotResult>, bool> _refreshTrigger;

        public SnapshotLightboxForm(
            string deviceName,
            byte[] initialJpeg,
            string activeWindow,
            DateTime capturedAt,
            Func<Action<SnapshotResult>, bool> refreshTrigger,
            Action connectControlAction)
        {
            _refreshTrigger = refreshTrigger;

            Text = "Ảnh chụp màn hình — " + deviceName;
            Size = new Size(1060, 680);
            MinimumSize = new Size(680, 440);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(9, 13, 24);
            ForeColor = Theme.TextPrimary;
            Icon = Theme.CreateAppIcon();
            NativeMethods.ApplyDarkTitleBar(Handle, true);

            var topBar = new Panel
            {
                Dock = DockStyle.Top,
                Height = 52,
                BackColor = Theme.BgSurface,
                Padding = new Padding(14, 8, 14, 8)
            };

            _lblInfo = new Label
            {
                Font = Theme.FontSemiBold(9.2f),
                ForeColor = Theme.TextPrimary,
                Location = new Point(14, 15),
                Size = new Size(640, 22),
                AutoEllipsis = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            _btnRefresh = new RoundButton
            {
                Text = "🔄 Chụp lại (Refresh)",
                Font = Theme.FontBold(8.8f),
                NormalColor = Theme.Accent,
                HoverColor = Theme.AccentHover,
                Location = new Point(680, 9),
                Size = new Size(156, 34),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            _btnRefresh.Click += (s, e) => TriggerRefresh();

            var btnConnect = new RoundButton
            {
                Text = "Kết nối điều khiển",
                Font = Theme.FontBold(8.8f),
                NormalColor = Theme.Success,
                HoverColor = Color.FromArgb(52, 211, 153),
                Location = new Point(844, 9),
                Size = new Size(156, 34),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Visible = (connectControlAction != null)
            };
            btnConnect.Click += (s, e) =>
            {
                if (connectControlAction != null) connectControlAction();
                Close();
            };

            topBar.Controls.AddRange(new Control[] { _lblInfo, _btnRefresh, btnConnect });

            _pic = new PictureBox
            {
                Dock = DockStyle.Fill,
                SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = Color.FromArgb(9, 13, 24)
            };

            Controls.Add(_pic);
            Controls.Add(topBar);

            UpdateImage(initialJpeg, activeWindow, capturedAt);

            FormClosed += (s, e) =>
            {
                if (_pic.Image != null)
                {
                    var old = _pic.Image;
                    _pic.Image = null;
                    old.Dispose();
                }
            };
        }

        private void UpdateImage(byte[] jpeg, string activeWin, DateTime at)
        {
            if (IsDisposed) return;
            _lblInfo.Text = string.Format("Chụp lúc {0}   •   Đang mở: {1}",
                at == DateTime.MinValue ? "--:--:--" : at.ToString("HH:mm:ss dd/MM"),
                string.IsNullOrWhiteSpace(activeWin) ? "(Không rõ cửa sổ)" : activeWin);

            if (jpeg != null && jpeg.Length > 0)
            {
                try
                {
                    using (var ms = new System.IO.MemoryStream(jpeg))
                    using (var tmp = Image.FromStream(ms))
                    {
                        var clone = new Bitmap(tmp);
                        var old = _pic.Image;
                        _pic.Image = clone;
                        if (old != null) old.Dispose();
                    }
                }
                catch { }
            }
        }

        private void TriggerRefresh()
        {
            if (_refreshTrigger == null) return;
            _btnRefresh.Enabled = false;
            _btnRefresh.Text = "Đang chụp...";
            _refreshTrigger(res =>
            {
                if (IsDisposed) return;
                BeginInvoke(new Action(() =>
                {
                    if (IsDisposed) return;
                    _btnRefresh.Enabled = true;
                    _btnRefresh.Text = "🔄 Chụp lại (Refresh)";
                    if (res != null && res.Success)
                        UpdateImage(res.JpegBytes, res.ActiveWindow, res.CapturedAt);
                    else
                        _lblInfo.Text = "Chụp thất bại: " + (res != null ? res.ErrorMessage : "Lỗi kết nối");
                }));
            });
        }
    }
}
