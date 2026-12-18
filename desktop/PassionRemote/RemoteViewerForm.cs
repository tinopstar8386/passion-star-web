using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows.Forms;

namespace PassionRemote
{
    internal class RemoteViewerForm : Form
    {
        private readonly AppConfig _config;
        private readonly string _targetName;
        private string _targetAddress;
        private readonly int _targetPort;
        private string _pin;
        private readonly Queue<string> _fallbackPins = new Queue<string>();
        private bool _rememberPinOnSuccess;
        private readonly bool _silentMode;
        private readonly Action<string, string, int> _openChatCallback;
        private readonly Func<string> _refreshAddressCallback;

        private RemoteClientSession _session;
        private readonly Panel _toolbar;
        private readonly RemoteCanvasPanel _canvas;
        private readonly Label _lblStats;
        private readonly PillDropdown _ddQuality;
        private readonly PillDropdown _ddMonitor;
        private readonly PillDropdown _ddShortcuts;
        private readonly RoundButton _btnFullscreen;
        private readonly RoundButton _btnAudio;
        private readonly PillDropdown _ddVolume;
        private readonly Label _lblOverlay;
        private readonly RoundButton _btnReconnect;

        private WaveOutAudioPlayer _audioPlayer;
        private bool _audioEnabled = false; // Mặc định tắt tiếng khi mở xem màn hình
        private int _audioPacketsReceived;
        private int _autoReconnectCount;
        private volatile bool _userClosing;
        private int _currentMonitor = 0;
        private QualityPreset _currentPreset;
        private bool _viewOnly;
        private readonly RoundButton _btnModeToggle;
        private bool _isFullscreen;
        private FormBorderStyle _savedBorder;
        private FormWindowState _savedState;
        private Rectangle _savedBounds;
        private int _repaintPending;

        public RemoteViewerForm(
            AppConfig config,
            string targetName,
            string targetAddress,
            int targetPort,
            string pin,
            Action<string, string, int> openChatCallback,
            bool viewOnly = false,
            bool silentMode = false,
            bool rememberPinOnSuccess = false,
            Func<string> refreshAddressCallback = null,
            IEnumerable<string> fallbackPins = null)
        {
            _config = config;
            _targetName = string.IsNullOrEmpty(targetName) ? targetAddress : targetName;
            _targetAddress = targetAddress;
            _targetPort = targetPort > 0 ? targetPort : config.Port;
            _pin = pin;
            if (fallbackPins != null)
            {
                foreach (var fp in fallbackPins)
                {
                    if (!string.IsNullOrEmpty(fp) && !string.Equals(fp, pin, StringComparison.Ordinal))
                        _fallbackPins.Enqueue(fp);
                }
            }
            _rememberPinOnSuccess = rememberPinOnSuccess;
            _silentMode = silentMode;
            _openChatCallback = openChatCallback;
            _refreshAddressCallback = refreshAddressCallback;
            _viewOnly = viewOnly;

            _currentPreset = NetworkHelpers.IsWebSocketAddress(targetAddress)
                ? QualityPreset.Balanced
                : QualityPreset.UltraLan;

            Text = (silentMode ? "[NGẦM] " : (viewOnly ? "[CHỈ XEM] " : "")) + "PassionRemote — " + _targetName + " (" + _targetAddress + ")";
            Size = new Size(1260, 760);
            MinimumSize = new Size(920, 480);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(14, 16, 20);
            KeyPreview = true;
            Icon = Theme.CreateAppIcon();
            NativeMethods.ApplyDarkTitleBar(Handle, true, Theme.IsDarkTheme);

            _audioPlayer = new WaveOutAudioPlayer { Muted = true, Volume = 0.85f };

            // Top Toolbar
            _toolbar = new Panel
            {
                Dock = DockStyle.Top,
                Height = 46,
                BackColor = Theme.BgSurface,
                Padding = new Padding(10, 7, 10, 7)
            };

            _lblStats = new Label
            {
                Text = "Đang kết nối tới " + _targetName + "...",
                Font = Theme.FontSemiBold(8.6f),
                ForeColor = Theme.AccentHover,
                Location = new Point(10, 13),
                Size = new Size(216, 22),
                AutoEllipsis = true
            };

            _ddQuality = new PillDropdown
            {
                Location = new Point(230, 7),
                Size = new Size(134, 32)
            };
            _ddQuality.SetItems(new[]
            {
                new PillDropdownItem("lan", "Siêu mượt (LAN)", Theme.Success, QualityPreset.UltraLan),
                new PillDropdownItem("bal", "Cân bằng", Theme.Accent, QualityPreset.Balanced),
                new PillDropdownItem("low", "Tiết kiệm (4G)", Theme.Warning, QualityPreset.LowBandwidth)
            }, (int)_currentPreset);
            _ddQuality.SelectionChanged += item =>
            {
                _currentPreset = (QualityPreset)item.Tag;
                if (_session != null) _session.ApplyQualityPreset(_currentMonitor, _currentPreset, true);
                _canvas.Focus();
            };

            _ddMonitor = new PillDropdown
            {
                Location = new Point(370, 7),
                Size = new Size(120, 32)
            };
            _ddMonitor.SetItems(new[] { new PillDropdownItem("0", "Màn hình 1", Theme.Indigo, 0) }, 0);
            _ddMonitor.SelectionChanged += item =>
            {
                _currentMonitor = (int)item.Tag;
                if (_session != null) _session.ApplyQualityPreset(_currentMonitor, _currentPreset, true);
                _canvas.Focus();
            };

            _ddShortcuts = new PillDropdown
            {
                Location = new Point(496, 7),
                Size = new Size(94, 32),
                PrefixLabel = "Phím tắt",
                ShowSelectionInText = false
            };
            _ddShortcuts.SetItems(new[]
            {
                new PillDropdownItem("wind", "Win + D (Desktop)", Theme.Accent, RemoteSpecialAction.WinD),
                new PillDropdownItem("alttab", "Alt + Tab", Theme.Accent, RemoteSpecialAction.AltTab),
                new PillDropdownItem("task", "Task Manager", Theme.Warning, RemoteSpecialAction.TaskManager),
                new PillDropdownItem("winr", "Win + R (Run)", Theme.Indigo, RemoteSpecialAction.WinR),
                new PillDropdownItem("lock", "Khóa máy đích", Theme.Danger, RemoteSpecialAction.LockPC)
            });
            _ddShortcuts.SelectionChanged += item =>
            {
                if (_session != null) _session.SendSpecialAction((RemoteSpecialAction)item.Tag);
                _canvas.Focus();
            };

            _btnAudio = RoundButton.CreateSecondary("Loa: Tắt", 86, 32);
            _btnAudio.Font = Theme.FontSemiBold(8.3f);
            _btnAudio.Location = new Point(596, 7);
            _btnAudio.Click += (s, e) =>
            {
                ToggleRemoteAudio();
                _canvas.Focus();
            };

            _ddVolume = new PillDropdown
            {
                Location = new Point(686, 7),
                Size = new Size(76, 32)
            };
            _ddVolume.SetItems(new[]
            {
                new PillDropdownItem("100", "100%", Theme.Success, 1.0f),
                new PillDropdownItem("85", "85%", Theme.Success, 0.85f),
                new PillDropdownItem("60", "60%", Theme.Accent, 0.60f),
                new PillDropdownItem("35", "35%", Theme.Warning, 0.35f),
                new PillDropdownItem("15", "15%", Theme.Warning, 0.15f)
            }, 1);
            _ddVolume.SelectionChanged += item =>
            {
                if (_audioPlayer != null) _audioPlayer.Volume = (float)item.Tag;
                if (!_audioEnabled) ToggleRemoteAudio();
                _canvas.Focus();
            };

            var btnPushClip = RoundButton.CreateSecondary("Gửi Clip", 68, 32);
            btnPushClip.Font = Theme.FontSemiBold(8.2f);
            btnPushClip.Location = new Point(768, 7);
            btnPushClip.Click += (s, e) =>
            {
                if (_session != null)
                {
                    string txt = InputInjector.GetClipboardTextSta();
                    if (!string.IsNullOrEmpty(txt))
                    {
                        _session.PushClipboardToRemote(txt);
                        FlashStatus("Đã gửi Clipboard sang máy đích ✓", Theme.Success);
                    }
                }
                _canvas.Focus();
            };

            var btnPullClip = RoundButton.CreateSecondary("Lấy Clip", 68, 32);
            btnPullClip.Font = Theme.FontSemiBold(8.2f);
            btnPullClip.Location = new Point(840, 7);
            btnPullClip.Click += (s, e) =>
            {
                if (_session != null) _session.PullClipboardFromRemote();
                _canvas.Focus();
            };

            var btnChat = new RoundButton
            {
                Text = "Nhắn tin",
                Font = Theme.FontSemiBold(8.2f),
                NormalColor = Theme.Indigo,
                HoverColor = Theme.IndigoHover,
                Location = new Point(914, 7),
                Size = new Size(68, 32)
            };
            btnChat.Click += (s, e) =>
            {
                if (_openChatCallback != null)
                    _openChatCallback(_targetName, _targetAddress, _targetPort);
            };

            _btnModeToggle = new RoundButton
            {
                Text = _viewOnly ? "Chỉ xem" : "Điều khiển",
                Font = Theme.FontSemiBold(8.2f),
                NormalColor = _viewOnly ? Theme.Warning : Theme.Success,
                HoverColor = _viewOnly ? Color.FromArgb(251, 191, 36) : Color.FromArgb(52, 211, 153),
                Location = new Point(988, 7),
                Size = new Size(80, 32)
            };
            _btnModeToggle.Click += (s, e) =>
            {
                _viewOnly = !_viewOnly;
                _canvas.ViewOnly = _viewOnly;
                _btnModeToggle.Text = _viewOnly ? "Chỉ xem" : "Điều khiển";
                _btnModeToggle.NormalColor = _viewOnly ? Theme.Warning : Theme.Success;
                _btnModeToggle.HoverColor = _viewOnly ? Color.FromArgb(251, 191, 36) : Color.FromArgb(52, 211, 153);
                _btnModeToggle.Invalidate();
                Text = (_viewOnly ? "[CHỈ XEM] " : "") + "PassionRemote — " + _targetName + " (" + _targetAddress + ")";
                _canvas.Focus();
            };

            _btnFullscreen = RoundButton.CreateSecondary("F11", 42, 32);
            _btnFullscreen.Font = Theme.FontSemiBold(8.2f);
            _btnFullscreen.Location = new Point(1074, 7);
            _btnFullscreen.Click += (s, e) => { ToggleFullscreen(); _canvas.Focus(); };

            var btnDisconnect = new RoundButton
            {
                Text = "Ngắt",
                Font = Theme.FontSemiBold(8.2f),
                NormalColor = Color.FromArgb(185, 28, 28),
                HoverColor = Theme.Danger,
                Location = new Point(1122, 7),
                Size = new Size(56, 32)
            };
            btnDisconnect.Click += (s, e) => Close();

            _toolbar.Controls.AddRange(new Control[]
            {
                _lblStats, _ddQuality, _ddMonitor, _ddShortcuts, _btnAudio, _ddVolume,
                btnPushClip, btnPullClip, btnChat, _btnModeToggle, _btnFullscreen, btnDisconnect
            });

            // Canvas
            _canvas = new RemoteCanvasPanel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(9, 13, 24),
                ViewOnly = _viewOnly
            };

            _lblOverlay = new Label
            {
                Text = "Đang thiết lập kết nối bảo mật AES-256 tới " + _targetName + "...",
                Font = Theme.FontSemiBold(12f),
                ForeColor = Theme.TextSecondary,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                BackColor = Color.FromArgb(200, 14, 16, 22)
            };
            _btnReconnect = new RoundButton
            {
                Text = "↻ Kết nối lại ngay",
                Font = Theme.FontBold(9.5f),
                NormalColor = Theme.Accent,
                HoverColor = Theme.AccentHover,
                Size = new Size(168, 38),
                Visible = false
            };
            _btnReconnect.Click += (s, e) =>
            {
                _autoReconnectCount = 0;
                _btnReconnect.Visible = false;
                StartConnectAsync(true);
            };
            _canvas.SizeChanged += (s, e) =>
            {
                if (_btnReconnect != null)
                    _btnReconnect.Location = new Point((_canvas.ClientSize.Width - _btnReconnect.Width) / 2, (_canvas.ClientSize.Height / 2) + 54);
            };
            _canvas.Controls.Add(_btnReconnect);
            _canvas.Controls.Add(_lblOverlay);
            _btnReconnect.BringToFront();

            Controls.Add(_canvas);
            Controls.Add(_toolbar);

            Shown += (s, e) => StartConnectAsync(false);
            FormClosing += (s, e) =>
            {
                _userClosing = true;
                if (_session != null)
                {
                    try { _session.SetRemoteAudioEnabled(false); } catch { }
                    _session.Dispose();
                    _session = null;
                }
                if (_audioPlayer != null)
                {
                    _audioPlayer.Dispose();
                    _audioPlayer = null;
                }
            };
        }

        private void ToggleRemoteAudio()
        {
            _audioEnabled = !_audioEnabled;
            if (_audioPlayer != null)
            {
                _audioPlayer.Muted = !_audioEnabled;
                if (!_audioEnabled) _audioPlayer.ResetPlayback();
            }
            if (_session != null) _session.SetRemoteAudioEnabled(_audioEnabled);

            if (_audioEnabled)
            {
                Interlocked.Exchange(ref _audioPacketsReceived, 0);
                _btnAudio.Text = "Loa: Bật";
                _btnAudio.NormalColor = Theme.Success;
                _btnAudio.HoverColor = Color.FromArgb(52, 211, 153);
                _btnAudio.BorderColor = Color.Transparent;
                _btnAudio.ForeColor = Color.White;
                FlashStatus("Đang bật âm thanh từ " + _targetName + "...", Theme.Success);

                // If no audio chunk arrives after 2.8s, warn user clearly (e.g. Client still on old <v2.6 or silent)
                new Thread(() =>
                {
                    Thread.Sleep(2800);
                    if (_audioEnabled && Volatile.Read(ref _audioPacketsReceived) == 0 && !IsDisposed)
                    {
                        FlashStatus("Chưa có âm thanh — cần cập nhật Client lên v2.6+ hoặc máy đích chưa phát tiếng", Theme.Warning);
                    }
                }) { IsBackground = true }.Start();
            }
            else
            {
                _btnAudio.Text = "Loa: Tắt";
                _btnAudio.NormalColor = Theme.BgElevated;
                _btnAudio.HoverColor = Theme.Border;
                _btnAudio.BorderColor = Theme.Border;
                _btnAudio.ForeColor = Theme.TextPrimary;
                FlashStatus("Đã tắt âm thanh", Theme.TextSecondary);
            }
            _btnAudio.Invalidate();
        }

        private void StartConnectAsync(bool refreshTunnelFirst = false)
        {
            if (IsDisposed || _userClosing) return;
            _btnReconnect.Visible = false;
            _lblOverlay.Visible = true;
            if (_pin == RemoteClientSession.PartnerApprovalToken)
            {
                _lblOverlay.ForeColor = Theme.Accent;
                _lblOverlay.Text = "Đã gửi yêu cầu kết nối tới " + _targetName + " — đang đợi máy đối tác chấp nhận...";
                _lblStats.Text = "Đang đợi đối tác chấp nhận...";
            }
            else
            {
                _lblOverlay.ForeColor = Theme.TextSecondary;
                _lblOverlay.Text = refreshTunnelFirst
                    ? ("Đang làm mới đường hầm Internet và kết nối lại tới " + _targetName + "...")
                    : ("Đang thiết lập kết nối bảo mật AES-256 tới " + _targetName + "...");
                _lblStats.Text = refreshTunnelFirst ? "Đang kết nối lại..." : ("Đang kết nối tới " + _targetName + "...");
            }

            var t = new Thread(() =>
            {
                try
                {
                    if (_session != null)
                    {
                        try { _session.Dispose(); } catch { }
                        _session = null;
                    }

                    if (refreshTunnelFirst && _refreshAddressCallback != null)
                    {
                        string freshUrl = _refreshAddressCallback();
                        if (!string.IsNullOrEmpty(freshUrl))
                            _targetAddress = freshUrl;
                    }

                    var sess = new RemoteClientSession(_config);
                    sess.FrameUpdated += OnFrameUpdated;
                    sess.StatsUpdated += OnStatsUpdated;
                    sess.AudioChunkReceived += chunk =>
                    {
                        if (Interlocked.Increment(ref _audioPacketsReceived) == 1 && _audioEnabled)
                            FlashStatus("Đang phát âm thanh từ " + _targetName + " ✓", Theme.Success);
                        var player = _audioPlayer;
                        if (player != null && _audioEnabled)
                            player.FeedEncodedPacket(chunk);
                    };
                    sess.ClipboardReceived += OnClipboardReceived;
                    sess.Disconnected += OnSessionDisconnected;

                    sess.ConnectRemote(_targetAddress, _targetPort, _pin, _currentPreset, _silentMode);
                    _session = sess;
                    _autoReconnectCount = 0;
                    if (_audioEnabled) sess.SetRemoteAudioEnabled(true);
                    string pinToStore = (_rememberPinOnSuccess && _pin != RemoteClientSession.PartnerApprovalToken) ? _pin : null;
                    _config.UpsertSavedPeer(sess.RemoteHostId, sess.RemoteHostName, _targetAddress, _targetPort, pinToStore, null, null, sess.RemoteDeviceCode, true);

                    BeginInvoke(new Action(() =>
                    {
                        if (IsDisposed) return;
                        _lblOverlay.Visible = false;
                        _btnReconnect.Visible = false;
                        Text = (_silentMode ? "[NGẦM] " : (_viewOnly ? "[CHỈ XEM] " : "")) + "PassionRemote — " + _targetName + " (" + _targetAddress + ")";
                        _canvas.AttachSession(sess);

                        if (sess.RemoteMonitors != null && sess.RemoteMonitors.Count > 0)
                        {
                            var items = new List<PillDropdownItem>();
                            for (int i = 0; i < sess.RemoteMonitors.Count; i++)
                                items.Add(new PillDropdownItem(i.ToString(), sess.RemoteMonitors[i], Theme.Accent, i));
                            _ddMonitor.SetItems(items, 0);
                        }
                        _canvas.Focus();
                    }));
                }
                catch (RemoteAuthFailedException authEx)
                {
                    if (!_userClosing && !IsDisposed && _fallbackPins.Count > 0)
                    {
                        _pin = _fallbackPins.Dequeue();
                        _rememberPinOnSuccess = false;
                        try { BeginInvoke(new Action(() => StartConnectAsync(false))); } catch { }
                        return;
                    }
                    BeginInvoke(new Action(() =>
                    {
                        if (IsDisposed) return;
                        var retry = ConnectionRequestDialog.Show(this, _targetName, authEx.Message, true);
                        if (retry.Confirmed)
                        {
                            _pin = retry.RequestPartnerApproval ? RemoteClientSession.PartnerApprovalToken : retry.SecurityCode;
                            _rememberPinOnSuccess = !retry.RequestPartnerApproval && retry.RememberCode;
                            StartConnectAsync(false);
                        }
                        else
                        {
                            Close();
                        }
                    }));
                }
                catch (Exception ex)
                {
                    if (!_userClosing && !IsDisposed && _refreshAddressCallback != null && !refreshTunnelFirst && _autoReconnectCount < 1)
                    {
                        _autoReconnectCount++;
                        Thread.Sleep(800);
                        try { BeginInvoke(new Action(() => StartConnectAsync(true))); } catch { }
                        return;
                    }
                    BeginInvoke(new Action(() =>
                    {
                        if (IsDisposed) return;
                        string friendly = FormatFriendlyConnectionError(ex.Message);
                        _lblOverlay.Visible = true;
                        _lblOverlay.ForeColor = Theme.Danger;
                        _lblOverlay.Text = "Không thể kết nối: " + friendly + "\n\nĐường hầm Internet tạm thời chưa sẵn sàng hoặc máy đích vừa đổi mạng.";
                        _btnReconnect.Location = new Point((_canvas.ClientSize.Width - _btnReconnect.Width) / 2, (_canvas.ClientSize.Height / 2) + 54);
                        _btnReconnect.Visible = true;
                        _btnReconnect.BringToFront();
                        _lblStats.ForeColor = Theme.Danger;
                        _lblStats.Text = "Kết nối thất bại";
                    }));
                }
            }) { IsBackground = true, Name = "ViewerConnect" };
            t.Start();
        }

        private static string FormatFriendlyConnectionError(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "Mất tín hiệu từ máy đích.";
            if (raw.IndexOf("Unable to connect to the remote server", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Đường hầm Internet (Cloudflare Tunnel) cũ đã đóng hoặc chưa kịp mở xong.";
            if (raw.IndexOf("closed the WebSocket connection", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Đường hầm Internet (Cloudflare Tunnel) vừa bị ngắt kết nối đột ngột.";
            return raw;
        }

        private void OnFrameUpdated()
        {
            if (IsDisposed) return;
            if (Interlocked.CompareExchange(ref _repaintPending, 1, 0) == 0)
            {
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        Interlocked.Exchange(ref _repaintPending, 0);
                        if (!IsDisposed) _canvas.Invalidate();
                    }));
                }
                catch
                {
                    Interlocked.Exchange(ref _repaintPending, 0);
                }
            }
        }

        private void OnStatsUpdated(ConnectionStats stats)
        {
            if (IsDisposed) return;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    if (IsDisposed) return;
                    string mode = stats.IsInternetTunnel ? "Internet" : "LAN";
                    _lblStats.ForeColor = stats.IsInternetTunnel ? Theme.AccentHover : Theme.Success;
                    _lblStats.Text = string.Format("{0} • {1}ms • {2} FPS • {3} KB/s",
                        mode, stats.PingMs, stats.Fps, stats.KbPerSec);
                }));
            }
            catch { }
        }

        private void OnClipboardReceived(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            InputInjector.SetClipboardTextSta(text);
            FlashStatus("Đã chép Clipboard từ máy đích ✓", Theme.Success);
        }

        private void OnSessionDisconnected(string reason)
        {
            if (IsDisposed || _userClosing) return;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    if (IsDisposed || _userClosing) return;
                    string friendly = FormatFriendlyConnectionError(reason);

                    if (_autoReconnectCount < 3)
                    {
                        _autoReconnectCount++;
                        _lblOverlay.Visible = true;
                        _lblOverlay.ForeColor = Theme.Warning;
                        _lblOverlay.Text = friendly + "\n\nĐang tự động kết nối lại (lần " + _autoReconnectCount + "/3)...";
                        _lblStats.ForeColor = Theme.Warning;
                        _lblStats.Text = "Đang tự kết nối lại (" + _autoReconnectCount + "/3)...";

                        var retryTimer = new System.Windows.Forms.Timer { Interval = 1500 };
                        retryTimer.Tick += (ts, te) =>
                        {
                            retryTimer.Stop();
                            retryTimer.Dispose();
                            if (!IsDisposed && !_userClosing)
                                StartConnectAsync(_refreshAddressCallback != null);
                        };
                        retryTimer.Start();
                        return;
                    }

                    _lblOverlay.Visible = true;
                    _lblOverlay.ForeColor = Theme.Warning;
                    _lblOverlay.Text = friendly + "\n\nBấm nút bên dưới để mở lại kết nối ngay.";
                    _btnReconnect.Location = new Point((_canvas.ClientSize.Width - _btnReconnect.Width) / 2, (_canvas.ClientSize.Height / 2) + 54);
                    _btnReconnect.Visible = true;
                    _btnReconnect.BringToFront();
                    _lblStats.ForeColor = Theme.Warning;
                    _lblStats.Text = "Đã ngắt kết nối";
                }));
            }
            catch { }
        }

        private void FlashStatus(string msg, Color color)
        {
            if (IsDisposed) return;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    if (IsDisposed) return;
                    _lblStats.ForeColor = color;
                    _lblStats.Text = msg;
                }));
            }
            catch { }
        }

        private void ToggleFullscreen()
        {
            if (!_isFullscreen)
            {
                _savedBorder = FormBorderStyle;
                _savedState = WindowState;
                _savedBounds = Bounds;
                FormBorderStyle = FormBorderStyle.None;
                WindowState = FormWindowState.Normal;
                Bounds = Screen.FromControl(this).Bounds;
                _isFullscreen = true;
                _btnFullscreen.Text = "Thoát";
            }
            else
            {
                FormBorderStyle = _savedBorder;
                WindowState = _savedState;
                if (_savedState == FormWindowState.Normal) Bounds = _savedBounds;
                _isFullscreen = false;
                _btnFullscreen.Text = "F11";
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.F11)
            {
                ToggleFullscreen();
                return true;
            }

            if (_session != null && _session.IsConnected && _canvas.Focused && !_viewOnly)
            {
                Keys keyCode = keyData & Keys.KeyCode;
                if (keyCode == Keys.Tab || keyCode == Keys.Up || keyCode == Keys.Down ||
                    keyCode == Keys.Left || keyCode == Keys.Right || keyCode == Keys.Escape)
                {
                    _session.SendKey(RemoteKeyEventType.KeyDown, (ushort)keyCode, 0, 0);
                    return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private class RemoteCanvasPanel : Control
        {
            private RemoteClientSession _session;
            private Rectangle _imageRect = Rectangle.Empty;
            private long _lastMoveSentTicks;
            private static readonly long MoveThrottleTicks = Stopwatch.Frequency / 60; // ~60Hz max
            public bool ViewOnly { get; set; }

            public RemoteCanvasPanel()
            {
                DoubleBuffered = true;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
                TabStop = true;
            }

            public void AttachSession(RemoteClientSession session)
            {
                _session = session;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(BackColor);
                if (_session == null) return;

                Size src = _session.GetCanvasSize();
                if (src.Width <= 0 || src.Height <= 0) return;

                _imageRect = ComputeFitRect(ClientSize, src);
                e.Graphics.InterpolationMode = (_imageRect.Width == src.Width && _imageRect.Height == src.Height)
                    ? InterpolationMode.NearestNeighbor
                    : InterpolationMode.Bilinear;
                e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
                _session.RenderLatestFrame(e.Graphics, _imageRect);
            }

            private static Rectangle ComputeFitRect(Size container, Size image)
            {
                if (container.Width <= 0 || container.Height <= 0 || image.Width <= 0 || image.Height <= 0)
                    return Rectangle.Empty;
                double ratio = Math.Min((double)container.Width / image.Width, (double)container.Height / image.Height);
                int w = Math.Max(1, (int)Math.Round(image.Width * ratio));
                int h = Math.Max(1, (int)Math.Round(image.Height * ratio));
                int x = (container.Width - w) / 2;
                int y = (container.Height - h) / 2;
                return new Rectangle(x, y, w, h);
            }

            private bool TryNormalizePoint(Point pt, out ushort nx, out ushort ny)
            {
                nx = 0; ny = 0;
                if (_imageRect.Width <= 1 || _imageRect.Height <= 1) return false;
                double rx = (double)(pt.X - _imageRect.X) / (_imageRect.Width - 1);
                double ry = (double)(pt.Y - _imageRect.Y) / (_imageRect.Height - 1);
                if (rx < 0) rx = 0; if (rx > 1) rx = 1;
                if (ry < 0) ry = 0; if (ry > 1) ry = 1;
                nx = (ushort)Math.Round(rx * 65535.0);
                ny = (ushort)Math.Round(ry * 65535.0);
                return true;
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (ViewOnly || _session == null || !_session.IsConnected) return;
                long now = Stopwatch.GetTimestamp();
                if (now - _lastMoveSentTicks < MoveThrottleTicks) return;
                _lastMoveSentTicks = now;

                ushort nx, ny;
                if (TryNormalizePoint(e.Location, out nx, out ny))
                    _session.SendMouse(RemoteMouseEventType.Move, nx, ny, 0);
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                Focus();
                if (ViewOnly || _session == null || !_session.IsConnected) return;
                ushort nx, ny;
                if (!TryNormalizePoint(e.Location, out nx, out ny)) return;

                if (e.Button == MouseButtons.Left) _session.SendMouse(RemoteMouseEventType.LeftDown, nx, ny, 0);
                else if (e.Button == MouseButtons.Right) _session.SendMouse(RemoteMouseEventType.RightDown, nx, ny, 0);
                else if (e.Button == MouseButtons.Middle) _session.SendMouse(RemoteMouseEventType.MiddleDown, nx, ny, 0);
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                if (ViewOnly || _session == null || !_session.IsConnected) return;
                ushort nx, ny;
                if (!TryNormalizePoint(e.Location, out nx, out ny)) return;

                if (e.Button == MouseButtons.Left) _session.SendMouse(RemoteMouseEventType.LeftUp, nx, ny, 0);
                else if (e.Button == MouseButtons.Right) _session.SendMouse(RemoteMouseEventType.RightUp, nx, ny, 0);
                else if (e.Button == MouseButtons.Middle) _session.SendMouse(RemoteMouseEventType.MiddleUp, nx, ny, 0);
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                base.OnMouseWheel(e);
                if (ViewOnly || _session == null || !_session.IsConnected) return;
                ushort nx, ny;
                if (TryNormalizePoint(e.Location, out nx, out ny))
                    _session.SendMouse(RemoteMouseEventType.Wheel, nx, ny, (short)e.Delta);
            }

            protected override void OnLostFocus(EventArgs e)
            {
                base.OnLostFocus(e);
                if (_session == null || !_session.IsConnected) return;
                // Release modifier keys so they never get stuck on remote PC when switching windows
                _session.SendKey(RemoteKeyEventType.KeyUp, 0x10, 0, 0); // Shift
                _session.SendKey(RemoteKeyEventType.KeyUp, 0x11, 0, 0); // Ctrl
                _session.SendKey(RemoteKeyEventType.KeyUp, 0x12, 0, 0); // Alt
                _session.SendKey(RemoteKeyEventType.KeyUp, 0x5B, 0, 0); // LWin
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                if (ViewOnly || _session == null || !_session.IsConnected) return;
                if (e.KeyCode == Keys.F11) return;
                _session.SendKey(RemoteKeyEventType.KeyDown, (ushort)e.KeyCode, 0, 0);
                e.Handled = true;
            }

            protected override void OnKeyUp(KeyEventArgs e)
            {
                base.OnKeyUp(e);
                if (ViewOnly || _session == null || !_session.IsConnected) return;
                if (e.KeyCode == Keys.F11) return;
                _session.SendKey(RemoteKeyEventType.KeyUp, (ushort)e.KeyCode, 0, 0);
                e.Handled = true;
            }

            protected override void OnKeyPress(KeyPressEventArgs e)
            {
                base.OnKeyPress(e);
                if (ViewOnly || _session == null || !_session.IsConnected) return;
                // Forward non-ASCII characters (e.g., Vietnamese typed via local UniKey/EVKey) directly as Unicode
                if (e.KeyChar > 127)
                {
                    _session.SendKey(RemoteKeyEventType.UnicodeChar, 0, 0, (ushort)e.KeyChar);
                    e.Handled = true;
                }
            }
        }
    }
}
