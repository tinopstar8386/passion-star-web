using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;

namespace PassionLedShow;

public sealed class MainForm : Form
{
    private const string AutoStartRegKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AutoStartValueName = "PassionLedShow";

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SetThreadExecutionState(uint esFlags);
    private const uint ES_CONTINUOUS = 0x80000000;
    private const uint ES_SYSTEM_REQUIRED = 0x00000001;
    private const uint ES_DISPLAY_REQUIRED = 0x00000002;

    private readonly LanServer _server;
    private readonly ConfigStore _store;
    private readonly WebSocketHub _hub;
    private readonly CloudSyncService _cloudSync;
    private readonly ImageCacheService _imageCache;
    private readonly AppSettings _settings;
    private readonly string _dataDir;

    private readonly WebView2 _webView;
    private readonly Panel _topDock;
    private readonly Panel _hoverTrigger;
    private readonly Label _lblLanUrl;
    private readonly Label _lblSyncState;
    private readonly ComboBox _cboPerf;
    private readonly ComboBox _cboMonitor;
    private readonly NotifyIcon _trayIcon;
    private readonly System.Windows.Forms.Timer _hideDockTimer;
    private readonly System.Windows.Forms.Timer _keepAwakeTimer;

    private bool _isFullscreen;
    private bool _isInitializingUi = true;
    private bool _isClosingCleanly;
    private int _gpuFailCount;
    private DateTime _lastGpuFailUtc = DateTime.MinValue;

    public MainForm(
        LanServer server,
        ConfigStore store,
        WebSocketHub hub,
        CloudSyncService cloudSync,
        ImageCacheService imageCache,
        AppSettings settings,
        string dataDir)
    {
        _server = server;
        _store = store;
        _hub = hub;
        _cloudSync = cloudSync;
        _imageCache = imageCache;
        _settings = settings;
        _dataDir = dataDir;

        Text = "Passion Star — LED Show Lite";
        BackColor = Color.Black;
        KeyPreview = true;
        StartPosition = FormStartPosition.Manual;
        Size = new Size(1280, 760);

        _webView = new WebView2
        {
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = Color.Black
        };

        // Dải cảm ứng 5px ở đỉnh màn hình: bình thường ẩn 100%, đưa chuột lên đỉnh sẽ hiện thanh điều khiển gọn
        _hoverTrigger = new Panel
        {
            Dock = DockStyle.Top,
            Height = 5,
            BackColor = Color.Transparent
        };
        _hoverTrigger.MouseEnter += (_, _) => ShowTopDock();

        _topDock = new Panel
        {
            Dock = DockStyle.Top,
            Height = 50,
            BackColor = Color.FromArgb(11, 17, 32),
            Visible = false,
            Padding = new Padding(10, 8, 10, 8)
        };

        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoScroll = false
        };

        _lblLanUrl = new Label
        {
            Text = $"📱 Điều khiển Wi-Fi: {_server.LanControlUrl}",
            ForeColor = Color.FromArgb(110, 231, 183),
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            AutoSize = true,
            Margin = new Padding(0, 7, 8, 0),
            Cursor = Cursors.Hand
        };
        _lblLanUrl.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(_server.LanControlUrl);
                ShowTrayBalloon("Đã sao chép địa chỉ Wi-Fi", $"Mở {_server.LanControlUrl} trên điện thoại để điều khiển 0ms!");
            }
            catch { }
        };

        var btnQr = MakeBarButton("QR Điện thoại", Color.FromArgb(245, 185, 66), Color.FromArgb(28, 16, 0));
        btnQr.Click += (_, _) =>
        {
            using var dlg = new QrDialog(_server.LanControlUrl);
            dlg.ShowDialog(this);
        };

        var btnControl = MakeBarButton("⚙ Điều khiển", Color.FromArgb(30, 41, 59), Color.White);
        btnControl.Click += (_, _) => OpenControlInBrowser();

        _cboPerf = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 148,
            BackColor = Color.FromArgb(22, 31, 52),
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            Margin = new Padding(6, 4, 4, 0)
        };
        _cboPerf.Items.AddRange(new object[]
        {
            "⚡ Nhẹ mượt (Lite)",
            "🚀 Siêu nhẹ (Ultra)",
            "✨ Đầy đủ (Full)"
        });
        _cboPerf.SelectedIndex = _settings.PerfMode switch
        {
            "ultra" => 1,
            "full" => 2,
            _ => 0
        };
        _cboPerf.SelectedIndexChanged += async (_, _) =>
        {
            if (_isInitializingUi) return;
            _settings.PerfMode = _cboPerf.SelectedIndex switch
            {
                1 => "ultra",
                2 => "full",
                _ => "lite"
            };
            _settings.Save(_dataDir);
            await _hub.BroadcastCommandAsync("perfMode", _settings.PerfMode);
            LoadPlayerUrl();
        };

        _cboMonitor = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 132,
            BackColor = Color.FromArgb(22, 31, 52),
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 9f),
            Margin = new Padding(4, 4, 4, 0)
        };
        PopulateMonitors();
        _cboMonitor.SelectedIndexChanged += (_, _) =>
        {
            if (_isInitializingUi) return;
            _settings.MonitorIndex = Math.Max(0, _cboMonitor.SelectedIndex);
            _settings.Save(_dataDir);
            ApplyMonitorAndWindowMode(_isFullscreen);
        };

        var btnSync = MakeBarButton("☁ Đồng bộ ngay", Color.FromArgb(16, 185, 129), Color.FromArgb(2, 44, 34));
        btnSync.Click += async (_, _) =>
        {
            btnSync.Enabled = false;
            btnSync.Text = "Đang đồng bộ...";
            await _cloudSync.PullNowAsync();
            btnSync.Text = "☁ Đồng bộ ngay";
            btnSync.Enabled = true;
        };

        var btnFs = MakeBarButton("⛶ F11 Toàn màn", Color.FromArgb(30, 41, 59), Color.White);
        btnFs.Click += (_, _) => ToggleFullscreen();

        var btnReload = MakeBarButton("↻ Tải lại", Color.FromArgb(30, 41, 59), Color.White);
        btnReload.Click += (_, _) => LoadPlayerUrl();

        var btnExit = MakeBarButton("✕ Thoát", Color.FromArgb(185, 28, 28), Color.White);
        btnExit.Click += (_, _) => ExitApplication();

        _lblSyncState = new Label
        {
            Text = "⚡ LAN 0ms",
            ForeColor = Color.FromArgb(253, 224, 71),
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            AutoSize = true,
            Margin = new Padding(8, 8, 0, 0)
        };

        flow.Controls.AddRange(new Control[]
        {
            _lblLanUrl, btnQr, btnControl, _cboPerf, _cboMonitor, btnSync, btnFs, btnReload, btnExit, _lblSyncState
        });
        _topDock.Controls.Add(flow);

        Controls.Add(_webView);
        Controls.Add(_topDock);
        Controls.Add(_hoverTrigger);

        // Thanh công cụ tự ẩn sau 4.5 giây nếu chuột rời khỏi thanh
        _hideDockTimer = new System.Windows.Forms.Timer { Interval = 4500 };
        _hideDockTimer.Tick += (_, _) =>
        {
            if (!_topDock.Visible) return;
            var cursor = PointToClient(Cursor.Position);
            if (cursor.Y > _topDock.Height + 12)
            {
                _topDock.Visible = false;
                _hideDockTimer.Stop();
            }
        };

        // Ngăn máy All-in-One ngủ màn hình khi đang chiếu LED 24/7
        _keepAwakeTimer = new System.Windows.Forms.Timer { Interval = 45000 };
        _keepAwakeTimer.Tick += (_, _) => KeepDisplayAwake();
        _keepAwakeTimer.Start();
        KeepDisplayAwake();

        _trayIcon = BuildTrayIcon();

        _cloudSync.StatusChanged += (_, text) => SafeUi(() =>
        {
            _lblSyncState.Text = $"{text} ({_hub.ConnectedCount} máy)";
        });
        _hub.ClientCountChanged += count => SafeUi(() =>
        {
            _lblSyncState.Text = $"{_store.CloudStatusText} ({count} máy)";
        });

        KeyDown += OnMainKeyDown;
        Load += async (_, _) => await OnFormLoadedAsync();
        FormClosing += OnMainClosing;

        _isInitializingUi = false;
    }

    private async Task OnFormLoadedAsync()
    {
        ApplyMonitorAndWindowMode(_settings.StartFullscreen);
        await InitWebViewAsync();
        ShowTrayBalloon(
            "Passion Star LED Show đang chạy (Siêu Nhẹ)",
            $"Điều khiển 0ms trên điện thoại cùng Wi-Fi tại: {_server.LanControlUrl}\nĐưa chuột lên mép trên màn hình hoặc bấm F2 để mở thanh công cụ."
        );
    }

    private async Task InitWebViewAsync()
    {
        try
        {
            var userDataFolder = Path.Combine(_dataDir, "webview2-profile");
            Directory.CreateDirectory(userDataFolder);

            // Cờ Chromium tối ưu tối đa VRAM, RAM & chống chớp MPO / crash GPU trên máy All-in-One nối bộ phát LED
            var flags = new List<string>
            {
                "--disable-background-networking",
                "--disable-extensions",
                "--disable-sync",
                "--disable-default-apps",
                "--disable-component-update",
                "--disable-domain-reliability",
                "--disable-features=Translate,OptimizationHints,MediaRouter,CalculateNativeWinOcclusion,DirectCompositionUseNV12DecodeSwapChain",
                "--disable-direct-composition-video-overlays",
                "--disable-renderer-backgrounding",
                "--disable-background-timer-throttling",
                "--disable-smooth-scrolling",
                "--disable-gpu-shader-disk-cache",
                "--js-flags=--max-old-space-size=256",
                "--autoplay-policy=no-user-gesture-required",
                "--no-first-run"
            };

            if (!_settings.HardwareAcceleration)
            {
                flags.Add("--disable-gpu");
                flags.Add("--disable-gpu-compositing");
                flags.Add("--disable-direct-composition");
            }

            var envOpts = new CoreWebView2EnvironmentOptions(string.Join(" ", flags));
            var env = await CoreWebView2Environment.CreateAsync(null, userDataFolder, envOpts);
            await _webView.EnsureCoreWebView2Async(env);

            var core = _webView.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.IsPinchZoomEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.IsMuted = true;

            // Watchdog tự hồi phục thông minh: KHÔNG reload khi GpuProcessExited (tránh vòng lặp chớp đen liên tục mỗi 1.8s trên máy bảng LED!)
            core.ProcessFailed += (_, args) => SafeUi(async () =>
            {
                if (args.ProcessFailedKind == CoreWebView2ProcessFailedKind.GpuProcessExited)
                {
                    var now = DateTime.UtcNow;
                    if ((now - _lastGpuFailUtc).TotalSeconds > 45) _gpuFailCount = 0;
                    _lastGpuFailUtc = now;
                    _gpuFailCount++;

                    // Nếu GPU crash lặp lại trên máy bảng LED -> tự tắt HardwareAcceleration cho lần mở sau để hết chớp vĩnh viễn
                    if (_gpuFailCount >= 2 && _settings.HardwareAcceleration)
                    {
                        _settings.HardwareAcceleration = false;
                        _settings.Save(_dataDir);
                        ShowTrayBalloon(
                            "Đã tự bật chế độ Chống chớp LED",
                            "Phát hiện GPU bị xung đột với màn hình LED. Hãy tắt và mở lại PassionLedShow để hết chớp 100%!");
                    }
                    return;
                }

                if (args.ProcessFailedKind is CoreWebView2ProcessFailedKind.RenderProcessExited
                    or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive
                    or CoreWebView2ProcessFailedKind.BrowserProcessExited)
                {
                    await Task.Delay(1800);
                    if (!IsDisposed) LoadPlayerUrl();
                }
            });

            LoadPlayerUrl();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "Không thể khởi tạo Microsoft Edge WebView2 Runtime.\n\n" +
                "Vui lòng cài WebView2 Runtime (miễn phí từ Microsoft) rồi mở lại.\n\nChi tiết: " + ex.Message,
                "PassionLedShow — Lỗi WebView2",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error
            );
        }
    }

    private void LoadPlayerUrl()
    {
        if (_webView.CoreWebView2 is null) return;
        var liteParam = _settings.PerfMode switch
        {
            "ultra" => "2",
            "full" => "0",
            _ => "1"
        };
        var url = $"{_server.LocalBaseUrl}/led-show.html?clean=1&lite={liteParam}&app=1";
        _webView.CoreWebView2.Navigate(url);
    }

    private void PopulateMonitors()
    {
        _cboMonitor.Items.Clear();
        var screens = Screen.AllScreens;
        for (var i = 0; i < screens.Length; i++)
        {
            var sc = screens[i];
            var tag = sc.Primary ? "Chính" : "Phụ";
            _cboMonitor.Items.Add($"Màn {i + 1} ({tag} {sc.Bounds.Width}×{sc.Bounds.Height})");
        }
        if (_cboMonitor.Items.Count == 0) _cboMonitor.Items.Add("Màn 1");
        var idx = Math.Clamp(_settings.MonitorIndex, 0, _cboMonitor.Items.Count - 1);
        _cboMonitor.SelectedIndex = idx;
    }

    private void ApplyMonitorAndWindowMode(bool fullscreen)
    {
        _isFullscreen = fullscreen;
        var screens = Screen.AllScreens;
        var idx = screens.Length > 0 ? Math.Clamp(_settings.MonitorIndex, 0, screens.Length - 1) : 0;
        var target = screens.Length > 0 ? screens[idx] : Screen.PrimaryScreen;

        if (fullscreen && target is not null)
        {
            WindowState = FormWindowState.Normal;
            FormBorderStyle = FormBorderStyle.None;
            Bounds = target.Bounds;
            TopMost = _settings.AlwaysOnTop;
        }
        else
        {
            TopMost = false;
            FormBorderStyle = FormBorderStyle.Sizable;
            WindowState = FormWindowState.Normal;
            if (target is not null)
            {
                var w = Math.Min(1280, target.WorkingArea.Width - 60);
                var h = Math.Min(820, target.WorkingArea.Height - 60);
                Bounds = new Rectangle(
                    target.WorkingArea.Left + (target.WorkingArea.Width - w) / 2,
                    target.WorkingArea.Top + (target.WorkingArea.Height - h) / 2,
                    w, h);
            }
        }
    }

    private void ToggleFullscreen()
    {
        _settings.StartFullscreen = !_isFullscreen;
        _settings.Save(_dataDir);
        ApplyMonitorAndWindowMode(_settings.StartFullscreen);
    }

    private void ShowTopDock()
    {
        _topDock.Visible = true;
        _topDock.BringToFront();
        _hideDockTimer.Stop();
        _hideDockTimer.Start();
    }

    private void OnMainKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.F2)
        {
            if (_topDock.Visible) _topDock.Visible = false;
            else ShowTopDock();
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.F11)
        {
            ToggleFullscreen();
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.F5)
        {
            LoadPlayerUrl();
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Escape && _isFullscreen)
        {
            ApplyMonitorAndWindowMode(false);
            ShowTopDock();
            e.Handled = true;
        }
    }

    private NotifyIcon BuildTrayIcon()
    {
        var menu = new ContextMenuStrip();

        var miShowDock = new ToolStripMenuItem("⚙ Hiện / Ẩn thanh công cụ (F2)");
        miShowDock.Click += (_, _) =>
        {
            Show();
            Activate();
            if (_topDock.Visible) _topDock.Visible = false; else ShowTopDock();
        };

        var miQr = new ToolStripMenuItem($"📱 Hiện mã QR điều khiển ({_server.LanControlUrl})");
        miQr.Click += (_, _) =>
        {
            using var dlg = new QrDialog(_server.LanControlUrl);
            dlg.ShowDialog(this);
        };

        var miControl = new ToolStripMenuItem("🌐 Mở Bảng Điều Khiển trên trình duyệt");
        miControl.Click += (_, _) => OpenControlInBrowser();

        var miSync = new ToolStripMenuItem("☁ Đồng bộ từ Cloud ngay");
        miSync.Click += async (_, _) => await _cloudSync.PullNowAsync();

        var miGpu = new ToolStripMenuItem("🖥 Tăng tốc GPU (Tắt nếu máy cũ bị giật)")
        {
            Checked = _settings.HardwareAcceleration,
            CheckOnClick = true
        };
        miGpu.Click += (_, _) =>
        {
            _settings.HardwareAcceleration = miGpu.Checked;
            _settings.Save(_dataDir);
            MessageBox.Show(
                "Đã lưu cài đặt GPU. Vui lòng tắt và mở lại PassionLedShow để áp dụng!",
                "PassionLedShow",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        };

        var miAutoStart = new ToolStripMenuItem("🚀 Tự khởi động cùng Windows")
        {
            Checked = IsAutoStartEnabled(),
            CheckOnClick = true
        };
        miAutoStart.Click += (_, _) => SetAutoStart(miAutoStart.Checked);

        var miClearCache = new ToolStripMenuItem("🧹 Xóa bộ nhớ đệm ảnh ổ cứng");
        miClearCache.Click += (_, _) =>
        {
            var n = _imageCache.ClearCache();
            ShowTrayBalloon("Đã dọn cache ảnh", $"Đã xóa {n} tệp ảnh đệm.");
        };

        var miExit = new ToolStripMenuItem("✕ Thoát PassionLedShow");
        miExit.Click += (_, _) => ExitApplication();

        menu.Items.AddRange(new ToolStripItem[]
        {
            miShowDock, miQr, miControl, new ToolStripSeparator(),
            miSync, miGpu, miAutoStart, miClearCache, new ToolStripSeparator(),
            miExit
        });

        var icon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = $"PassionLedShow — {_server.LanControlUrl}",
            ContextMenuStrip = menu,
            Visible = true
        };
        icon.DoubleClick += (_, _) =>
        {
            Show();
            Activate();
            ShowTopDock();
        };
        return icon;
    }

    private void OpenControlInBrowser()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _server.LocalBaseUrl + "/led-show.html",
                UseShellExecute = true
            });
        }
        catch { }
    }

    private static bool IsAutoStartEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(AutoStartRegKey, false);
            return key?.GetValue(AutoStartValueName) is string s && !string.IsNullOrWhiteSpace(s);
        }
        catch { return false; }
    }

    private static void SetAutoStart(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(AutoStartRegKey, true);
            if (key is null) return;
            if (enable)
            {
                var exePath = Environment.ProcessPath ?? Application.ExecutablePath;
                key.SetValue(AutoStartValueName, $"\"{exePath}\"");
            }
            else
            {
                key.DeleteValue(AutoStartValueName, false);
            }
        }
        catch { }
    }

    private void ShowTrayBalloon(string title, string text)
    {
        try
        {
            _trayIcon.ShowBalloonTip(3500, title, text, ToolTipIcon.Info);
        }
        catch { }
    }

    private static void KeepDisplayAwake()
    {
        try
        {
            SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED);
        }
        catch { }
    }

    private void ExitApplication()
    {
        _isClosingCleanly = true;
        Close();
    }

    private void OnMainClosing(object? sender, FormClosingEventArgs e)
    {
        if (!_isClosingCleanly && e.CloseReason == CloseReason.UserClosing)
        {
            _isClosingCleanly = true;
        }
        _keepAwakeTimer.Stop();
        _hideDockTimer.Stop();
        try { SetThreadExecutionState(ES_CONTINUOUS); } catch { }
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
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

    private static Button MakeBarButton(string text, Color bg, Color fg)
    {
        var b = new Button
        {
            Text = text,
            AutoSize = true,
            Height = 30,
            FlatStyle = FlatStyle.Flat,
            BackColor = bg,
            ForeColor = fg,
            Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
            Padding = new Padding(6, 0, 6, 0),
            Margin = new Padding(4, 2, 0, 0),
            Cursor = Cursors.Hand
        };
        b.FlatAppearance.BorderColor = Color.FromArgb(71, 85, 105);
        return b;
    }
}
