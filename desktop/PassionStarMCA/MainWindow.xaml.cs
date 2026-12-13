using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using PassionStarMCA.Capture;
using PassionStarMCA.Services;

namespace PassionStarMCA;

public partial class MainWindow : Window
{
    private sealed class RoomBrowserSlot
    {
        public required string RoomId { get; init; }
        public required WebView2 View { get; init; }
        public required TikTokCaptureBridge Bridge { get; init; }
        public required BackupWebSocketClient BackupWs { get; init; }
        public bool IsMuted { get; set; } = true;
        public bool UltraLightMode { get; set; }
    }

    private const int ServerPort = 5888;
    private const string BackstageLiveNowUrl = "https://live-backstage.tiktok.com/portal/anchor/live?sortBy=1&sortOrder=descend&tab=liveRoom";
    private readonly string _appDir;
    private readonly string _dataDir;
    private readonly RoomManager _rooms;
    private readonly GiftClipDownloader _clipDownloader;
    private readonly LocalOverlayServer _server;
    private readonly Dictionary<string, RoomBrowserSlot> _browserSlots = new();
    private readonly SemaphoreSlim _slotInitLock = new(1, 1);
    private readonly SemaphoreSlim _backstageInitLock = new(1, 1);
    private readonly SemaphoreSlim _backstageConnectLock = new(1, 1);
    private readonly SemaphoreSlim _clipViewerLaunchLock = new(1, 1);
    private readonly HashSet<string> _autoConnectedHandles = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _clipViewerStartedSlots = new(StringComparer.OrdinalIgnoreCase);
    private System.Windows.Threading.DispatcherTimer? _backstageDomMetricsTimer;

    private CoreWebView2Environment? _sharedBackstageEnv;
    private Window? _bgViewersWindow;
    private Grid? _bgViewersHost;
    private BackstageCaptureBridge? _backstageBridge;
    private bool _backstageInitialized;
    private bool _backstageAutoConnect = true;
    private bool _autoRedirectedAfterLogin;
    private int _backstageTraceCount;
    private int _backstageDiscoveredCount;
    private CancellationTokenSource? _autoConnectDebounceCts;
    private string _viewMode = "dashboard"; // dashboard | split | live | backstage
    private bool _suppressRoomComboEvent;

    public MainWindow()
    {
        InitializeComponent();

        _appDir = AppContext.BaseDirectory;
        _dataDir = Path.Combine(_appDir, "data");
        string wwwroot = Path.Combine(_appDir, "wwwroot");

        _rooms = new RoomManager(_dataDir, ServerPort);
        _clipDownloader = new GiftClipDownloader(_dataDir);
        _server = new LocalOverlayServer(_rooms, wwwroot, ServerPort, _clipDownloader, GetBackstageDebugAsync);

        _clipDownloader.StatsChanged += stats =>
        {
            Dispatcher.BeginInvoke(() => UpdateClipDownloadButton(stats));
        };

        _rooms.OverviewChanged += overview =>
        {
            Dispatcher.BeginInvoke(() => UpdateTopStatusBar(overview));
        };

        _rooms.RoomCommandRequested += HandleRoomActionFromWeb;

        Loaded += OnWindowLoaded;
        Closing += OnWindowClosing;
    }

    private async void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await _server.StartAsync();

            RefreshRoomCombo(_rooms.GetOverview());
            SyncControlsForActiveRoom();
            UpdateClipDownloadButton(_clipDownloader.GetSummary());

            // 1. Dashboard WebView2
            var dashEnv = await CoreWebView2Environment.CreateAsync(
                userDataFolder: Path.Combine(_dataDir, "webview2-dashboard"));
            await DashboardWebView.EnsureCoreWebView2Async(dashEnv);
            DashboardWebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
            DashboardWebView.CoreWebView2.Settings.AreDevToolsEnabled = true;
            DashboardWebView.Source = new Uri($"{_server.BaseUrl}/index.html");

            // Open straight to LIVE Backstage (LIVE ngay) on launch so all LIVE rooms auto-capture immediately with 0 clicks
            SetViewMode("backstage");
            await EnsureBackstageInitializedAsync();

            // Auto-start backup WS for any room configured with BackupWsAutoConnect
            foreach (var r in _rooms.GetRoomList())
            {
                var snap = _rooms.GetEngine(r.RoomId).GetSnapshot();
                if (snap.Settings.BackupWsAutoConnect && !string.IsNullOrWhiteSpace(snap.Settings.BackupWsUrl))
                {
                    var slot = await GetOrCreateSlotAsync(r.RoomId);
                    _ = slot.BackupWs.StartAsync(snap.Settings.BackupWsUrl);
                }
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Không thể khởi tạo PassionStar MCA v2.0:\n{ex.Message}\n\nHãy đảm bảo máy đã cài Microsoft Edge WebView2 Runtime.",
                "Lỗi khởi động",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private async Task<CoreWebView2Environment> GetOrCreateSharedBackstageEnvAsync()
    {
        if (_sharedBackstageEnv is not null) return _sharedBackstageEnv;
        string bsProfile = Path.Combine(_dataDir, "profiles", "backstage");
        Directory.CreateDirectory(bsProfile);
        _sharedBackstageEnv = await CoreWebView2Environment.CreateAsync(userDataFolder: bsProfile);
        return _sharedBackstageEnv;
    }

    private Grid EnsureBackgroundViewersHost()
    {
        if (_bgViewersHost is not null) return _bgViewersHost;
        _bgViewersHost = new Grid { Background = Brushes.Black };
        _bgViewersWindow = new Window
        {
            Title = "PassionStarMCA Background Viewers",
            Width = 1280,
            Height = 720,
            Left = -32000,
            Top = -32000,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Focusable = false,
            Content = _bgViewersHost
        };
        _bgViewersWindow.Show();
        return _bgViewersHost;
    }

    private async Task<RoomBrowserSlot> GetOrCreateSlotAsync(string roomId, bool forceIsolatedProfile = false)
    {
        if (_browserSlots.TryGetValue(roomId, out var existing))
            return existing;

        await _slotInitLock.WaitAsync();
        try
        {
            if (_browserSlots.TryGetValue(roomId, out existing))
                return existing;

            var engine = _rooms.GetEngine(roomId);
            var snap = engine.GetSnapshot();

            string proxy = (snap.Settings.ProxyUrl ?? "").Trim();
            CoreWebView2Environment roomEnv;

            if (!forceIsolatedProfile && string.IsNullOrEmpty(proxy))
            {
                // Share the logged-in Backstage WebView2 environment to save ~70% RAM and inherit TikTok session cookies
                roomEnv = await GetOrCreateSharedBackstageEnvAsync();
            }
            else
            {
                // Isolated profile folder (separate cookies/nick TikTok or custom Proxy)
                string profileDir = Path.Combine(_dataDir, "profiles", roomId);
                Directory.CreateDirectory(profileDir);

                CoreWebView2EnvironmentOptions? envOpts = !string.IsNullOrEmpty(proxy)
                    ? new CoreWebView2EnvironmentOptions($"--proxy-server={proxy}")
                    : null;

                roomEnv = await CoreWebView2Environment.CreateAsync(
                    browserExecutableFolder: null,
                    userDataFolder: profileDir,
                    options: envOpts);
            }

            var wv = new WebView2
            {
                DefaultBackgroundColor = System.Drawing.Color.Black,
                Visibility = Visibility.Visible
            };
            // Mount in the visible off-screen 1280x720 helper window first so EnsureCoreWebView2Async ALWAYS completes
            // immediately and TikTok's gift animation player stays active even when viewing Backstage/Dashboard!
            EnsureBackgroundViewersHost().Children.Add(wv);

            await wv.EnsureCoreWebView2Async(roomEnv);
            wv.CoreWebView2.IsMuted = true;
            // IMPORTANT: Do NOT override UserAgent with a hardcoded Chrome version (keeps UA matching real Sec-CH-UA to avoid TikTok HTTP 403!)

            var bridge = new TikTokCaptureBridge(wv.CoreWebView2, engine, _clipDownloader)
            {
                UltraLightMode = snap.Settings.UltraLightMode
            };
            await bridge.AttachAsync();

            var slot = new RoomBrowserSlot
            {
                RoomId = roomId,
                View = wv,
                Bridge = bridge,
                BackupWs = new BackupWebSocketClient(engine),
                IsMuted = true,
                UltraLightMode = snap.Settings.UltraLightMode
            };

            wv.CoreWebView2.NavigationCompleted += async (_, args) =>
            {
                string currentUrl = wv.Source?.ToString() ?? "";
                if (currentUrl.Contains("tiktok.com", StringComparison.OrdinalIgnoreCase))
                {
                    bool liveViaBackstage = _backstageBridge?.IsRoomStreamingInBackstage(null, ExtractChannelName(currentUrl)) ?? false;
                    if (currentUrl.Contains("/login", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!liveViaBackstage) engine.MarkRoomLoginRequired();
                        return;
                    }

                    await bridge.ApplySafeUltraLightAsync(slot.UltraLightMode);
                    bool isLiveUrl = currentUrl.Contains("/live", StringComparison.OrdinalIgnoreCase) &&
                                     currentUrl.Contains("/@", StringComparison.OrdinalIgnoreCase);
                    if (!isLiveUrl)
                    {
                        if (!liveViaBackstage) engine.MarkRoomOffline("Phòng chưa phát LIVE");
                    }
                    else if (!liveViaBackstage)
                    {
                        engine.UpdateRoomConnection(
                            channel: ExtractChannelName(currentUrl),
                            url: currentUrl,
                            isConnected: false,
                            captureMode: args.IsSuccess ? "Đang kiểm tra trạng thái LIVE..." : "Lỗi tải trang TikTok");
                    }
                }
            };

            _browserSlots[roomId] = slot;
            UpdateVisibleLiveSlot();
            return slot;
        }
        finally
        {
            _slotInitLock.Release();
        }
    }

    private void UpdateTopStatusBar(MultiRoomOverviewDto overview)
    {
        RefreshRoomCombo(overview);

        bool anyWarning = overview.Rooms.Any(r => r.HealthStatus is "warning" or "reconnecting");
        if (anyWarning)
        {
            StatusDot.Fill = new SolidColorBrush(Color.FromRgb(239, 68, 68));
        }
        else if (overview.ConnectedCount > 0)
        {
            StatusDot.Fill = new SolidColorBrush(Color.FromRgb(34, 197, 94));
        }
        else
        {
            StatusDot.Fill = new SolidColorBrush(Color.FromRgb(100, 116, 139));
        }

        TxtCaptureStatus.Text = overview.GrandActualRoomDiamonds > overview.GrandTotalDiamonds
            ? $"{overview.ConnectedCount}/{overview.Rooms.Count} phòng LIVE • Thực tế: {overview.GrandActualRoomDiamonds:N0} xu (vừa bắt: {overview.GrandTotalGifts:N0} quà / +{overview.GrandTotalDiamonds:N0} xu)"
            : $"{overview.ConnectedCount}/{overview.Rooms.Count} phòng LIVE • {overview.GrandTotalGifts:N0} quà ({overview.GrandTotalDiamonds:N0} xu)";
    }

    private void RefreshRoomCombo(MultiRoomOverviewDto overview)
    {
        _suppressRoomComboEvent = true;
        try
        {
            bool rebuild = CmbActiveRoom.Items.Count != overview.Rooms.Count;
            if (!rebuild)
            {
                for (int i = 0; i < overview.Rooms.Count; i++)
                {
                    if (CmbActiveRoom.Items[i] is ComboBoxItem ci && (string?)ci.Tag != overview.Rooms[i].RoomId)
                    {
                        rebuild = true;
                        break;
                    }
                }
            }

            if (rebuild)
            {
                CmbActiveRoom.Items.Clear();
                foreach (var r in overview.Rooms)
                {
                    CmbActiveRoom.Items.Add(new ComboBoxItem
                    {
                        Tag = r.RoomId,
                        Content = r.IsConnected ? $"● {r.Label}" : r.Label
                    });
                }
            }
            else
            {
                for (int i = 0; i < overview.Rooms.Count; i++)
                {
                    if (CmbActiveRoom.Items[i] is ComboBoxItem ci)
                    {
                        var r = overview.Rooms[i];
                        ci.Content = r.IsConnected ? $"● {r.Label}" : r.Label;
                    }
                }
            }

            for (int i = 0; i < CmbActiveRoom.Items.Count; i++)
            {
                if (CmbActiveRoom.Items[i] is ComboBoxItem ci && (string?)ci.Tag == overview.ActiveRoomId)
                {
                    CmbActiveRoom.SelectedIndex = i;
                    break;
                }
            }
        }
        finally
        {
            _suppressRoomComboEvent = false;
        }
    }

    private void SyncControlsForActiveRoom()
    {
        string activeId = _rooms.ActiveRoomId;
        var snap = _rooms.GetEngine(activeId).GetSnapshot();
        TxtChannel.Text = snap.Room.Channel ?? "";

        bool isMuted = _browserSlots.TryGetValue(activeId, out var slot) ? slot.IsMuted : true;
        bool ultra = slot?.UltraLightMode ?? snap.Settings.UltraLightMode;

        BtnMute.Content = isMuted ? "🔇 Tắt tiếng" : "🔊 Bật tiếng";
        BtnUltraLight.Content = ultra ? "⏸ Ẩn video: BẬT" : "🎬 Video: BẬT";
        BtnUltraLight.Background = ultra
            ? new SolidColorBrush(Color.FromRgb(5, 150, 105))
            : new SolidColorBrush(Color.FromRgb(30, 41, 59));

        UpdateVisibleLiveSlot();
    }

    private void UpdateVisibleLiveSlot()
    {
        string activeId = _rooms.ActiveRoomId;
        bool showLivePane = _viewMode is "split" or "live";
        var bgHost = EnsureBackgroundViewersHost();

        foreach (var kv in _browserSlots)
        {
            var wv = kv.Value.View;
            bool shouldShowInMain = showLivePane && kv.Key == activeId;
            Grid targetParent = shouldShowInMain ? LiveRoomsHost : bgHost;

            if (!ReferenceEquals(wv.Parent, targetParent))
            {
                if (wv.Parent is Panel oldParent)
                    oldParent.Children.Remove(wv);
                targetParent.Children.Add(wv);
            }
            wv.Visibility = Visibility.Visible;
        }
    }

    private void HandleRoomActionFromWeb(string roomId, string commandJson)
    {
        Dispatcher.BeginInvoke(async () =>
        {
            try
            {
                using var doc = JsonDocument.Parse(commandJson);
                var root = doc.RootElement;
                string action = root.TryGetProperty("action", out var a) ? a.GetString() ?? "" : "";

                switch (action)
                {
                    case "activate-room":
                        _rooms.SetActiveRoom(roomId);
                        SyncControlsForActiveRoom();
                        break;

                    case "connect":
                        string ch = root.TryGetProperty("channel", out var c) ? c.GetString() ?? "" : "";
                        if (!string.IsNullOrWhiteSpace(ch))
                        {
                            bool showSplit = root.TryGetProperty("showLive", out var sl) && sl.GetBoolean();
                            await NavigateRoomAsync(roomId, ch, openSplitPane: showSplit);
                        }
                        break;

                    case "reload":
                    case "auto-reload":
                        if (_browserSlots.TryGetValue(roomId, out var rSlot))
                            rSlot.View.CoreWebView2?.Reload();
                        break;

                    case "toggle-ultralight":
                        await SetRoomUltraLightAsync(roomId, !_rooms.GetEngine(roomId).GetSnapshot().Room.UltraLightMode);
                        break;

                    case "set-ultralight":
                        bool enabled = root.TryGetProperty("enabled", out var en) && en.GetBoolean();
                        await SetRoomUltraLightAsync(roomId, enabled);
                        break;

                    case "hide-video-all":
                        bool hideAll = root.TryGetProperty("enabled", out var ha) && ha.GetBoolean();
                        foreach (var item in _rooms.GetRoomList())
                            await SetRoomUltraLightAsync(item.RoomId, hideAll);
                        break;

                    case "toggle-mute":
                        await ToggleRoomMuteAsync(roomId);
                        break;

                    case "backup-connect":
                        string bUrl = root.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";
                        var bSlot = await GetOrCreateSlotAsync(roomId);
                        _ = bSlot.BackupWs.StartAsync(bUrl);
                        break;

                    case "backup-disconnect":
                        if (_browserSlots.TryGetValue(roomId, out var bdSlot))
                            _ = bdSlot.BackupWs.StopAsync();
                        break;

                    case "show-live":
                        _rooms.SetActiveRoom(roomId);
                        SyncControlsForActiveRoom();
                        SetViewMode("split");
                        break;

                    case "show-live-full":
                        _rooms.SetActiveRoom(roomId);
                        SyncControlsForActiveRoom();
                        SetViewMode("live");
                        break;

                    case "open-tiktok-login":
                        await OpenTikTokLoginAsync(roomId);
                        break;

                    case "open-backstage":
                        SetViewMode("backstage");
                        await EnsureBackstageInitializedAsync();
                        break;

                    case "open-dashboard":
                        SetViewMode("dashboard");
                        break;

                    case "backstage-connect-all":
                        await EnsureBackstageInitializedAsync();
                        await ConnectAllDiscoveredBackstageRoomsAsync(isAuto: false);
                        break;

                    case "apply-proxy":
                        await CloseRoomBrowserAsync(roomId);
                        break;

                    case "close-room":
                        await CloseRoomBrowserAsync(roomId);
                        break;

                    case "open-data-folder":
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                        {
                            FileName = _dataDir,
                            UseShellExecute = true
                        });
                        break;

                    case "open-clips-folder":
                        OpenGiftClipsFolder();
                        break;
                }
            }
            catch { /* ignore */ }
        });
    }

    private async Task NavigateRoomAsync(string roomId, string input, bool openSplitPane, bool? ultraLightOverride = null, bool preserveConnectedState = false)
    {
        string trimmed = input.Trim();
        if (string.IsNullOrEmpty(trimmed)) return;

        string url = (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                      trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            ? trimmed
            : $"https://www.tiktok.com/@{trimmed.TrimStart('@').Trim('/')}/live";

        var engine = _rooms.GetEngine(roomId);
        if (!preserveConnectedState)
            engine.UpdateRoomConnection(ExtractChannelName(url), url, false, "Đang mở phòng LIVE...");

        var slot = await GetOrCreateSlotAsync(roomId);
        if (ultraLightOverride.HasValue)
        {
            slot.UltraLightMode = ultraLightOverride.Value;
            engine.SetUltraLightMode(ultraLightOverride.Value);
        }
        slot.View.CoreWebView2.Navigate(url);

        if (roomId == _rooms.ActiveRoomId)
            TxtChannel.Text = ExtractChannelName(url);

        if (openSplitPane && _viewMode == "dashboard")
        {
            _rooms.SetActiveRoom(roomId);
            SyncControlsForActiveRoom();
            SetViewMode("split");
        }
    }

    private async Task EnsureBackgroundClipViewerAsync(string slotId, string cleanHandle)
    {
        if (!_clipDownloader.Enabled || string.IsNullOrWhiteSpace(cleanHandle)) return;
        string key = $"{slotId}:{cleanHandle.ToLowerInvariant()}";
        if (!_clipViewerStartedSlots.Add(key)) return;

        await _clipViewerLaunchLock.WaitAsync();
        try
        {
            string url = $"https://www.tiktok.com/@{cleanHandle.TrimStart('@')}/live";
            await NavigateRoomAsync(slotId, url, openSplitPane: false, ultraLightOverride: true, preserveConnectedState: true);
            await Task.Delay(400); // gentle stagger across rooms so all 6 open fast without spiking CPU
        }
        catch { /* ignore */ }
        finally
        {
            _clipViewerLaunchLock.Release();
        }
    }

    private async Task CloseRoomBrowserAsync(string roomId)
    {
        if (!_browserSlots.Remove(roomId, out var slot)) return;
        await slot.BackupWs.DisposeAsync();
        if (slot.View.Parent is Panel parent)
            parent.Children.Remove(slot.View);
        slot.View.Dispose();
    }

    private async Task SetRoomUltraLightAsync(string roomId, bool enabled)
    {
        _rooms.GetEngine(roomId).SetUltraLightMode(enabled);
        if (_browserSlots.TryGetValue(roomId, out var slot))
        {
            slot.UltraLightMode = enabled;
            await slot.Bridge.ApplySafeUltraLightAsync(enabled);
        }
        if (roomId == _rooms.ActiveRoomId)
            SyncControlsForActiveRoom();
    }

    private async Task ToggleRoomMuteAsync(string roomId)
    {
        var slot = await GetOrCreateSlotAsync(roomId);
        slot.IsMuted = !slot.IsMuted;
        if (slot.View.CoreWebView2 is not null)
            slot.View.CoreWebView2.IsMuted = slot.IsMuted;
        _rooms.GetEngine(roomId).SetRoomMuted(slot.IsMuted);
        if (roomId == _rooms.ActiveRoomId)
            SyncControlsForActiveRoom();
    }

    private static string ExtractChannelName(string url)
    {
        try
        {
            var idx = url.IndexOf("/@", StringComparison.Ordinal);
            if (idx >= 0)
            {
                var sub = url[(idx + 1)..];
                var slash = sub.IndexOf('/');
                return slash > 0 ? sub[..slash] : sub;
            }
        }
        catch { /* ignore */ }
        return url;
    }

    private async Task<object> GetBackstageDebugAsync()
    {
        if (_backstageBridge is null) return new { ready = false };
        var apis = _backstageBridge.GetRecentApiSamples();
        string dom = await Dispatcher.InvokeAsync(() => _backstageBridge.InspectBackstageDomSampleAsync()).Task.Unwrap();
        return new
        {
            ready = true,
            discovered = _backstageBridge.GetDiscoveredRooms(),
            apiUrls = apis.Keys.ToList(),
            apiSamples = apis,
            domSample = dom
        };
    }

    private void SetViewMode(string mode)
    {
        _viewMode = mode;
        var primary = (Style)Application.Current.Resources["PrimaryBtn"];
        var normal = (Style)Application.Current.Resources["TopBtn"];

        BtnViewDashboard.Style = mode == "dashboard" ? primary : normal;
        BtnViewSplit.Style = mode == "split" ? primary : normal;
        BtnViewLive.Style = mode == "live" ? primary : normal;
        BtnViewBackstage.Style = mode == "backstage" ? primary : normal;

        if (mode == "dashboard")
        {
            ColDashboard.Width = new GridLength(1, GridUnitType.Star);
            ColSplitter.Width = new GridLength(0);
            ColLiveRoom.Width = new GridLength(0);
            ColBackstage.Width = new GridLength(0);
            MainSplitter.Visibility = Visibility.Collapsed;

            // Keep hidden WebView2 hosts spanning full width (never 0x0!) so Chromium never throttles WebSockets or clip downloads!
            Grid.SetColumn(LiveRoomsHost, 0);
            Grid.SetColumnSpan(LiveRoomsHost, 4);
            LiveRoomsHost.IsHitTestVisible = false;

            Grid.SetColumn(BackstagePane, 0);
            Grid.SetColumnSpan(BackstagePane, 4);
            BackstagePane.IsHitTestVisible = false;
            BackstagePane.Visibility = Visibility.Hidden;

            DashboardWebView.Visibility = Visibility.Visible;
        }
        else if (mode == "split")
        {
            ColDashboard.Width = new GridLength(1.45, GridUnitType.Star);
            ColSplitter.Width = new GridLength(5);
            ColLiveRoom.Width = new GridLength(1, GridUnitType.Star);
            ColBackstage.Width = new GridLength(0);
            MainSplitter.Visibility = Visibility.Visible;

            Grid.SetColumn(LiveRoomsHost, 2);
            Grid.SetColumnSpan(LiveRoomsHost, 1);
            LiveRoomsHost.IsHitTestVisible = true;

            Grid.SetColumn(BackstagePane, 0);
            Grid.SetColumnSpan(BackstagePane, 4);
            BackstagePane.IsHitTestVisible = false;
            BackstagePane.Visibility = Visibility.Hidden;

            DashboardWebView.Visibility = Visibility.Visible;
        }
        else if (mode == "live")
        {
            ColDashboard.Width = new GridLength(0);
            ColSplitter.Width = new GridLength(0);
            ColLiveRoom.Width = new GridLength(1, GridUnitType.Star);
            ColBackstage.Width = new GridLength(0);
            MainSplitter.Visibility = Visibility.Collapsed;

            Grid.SetColumn(LiveRoomsHost, 2);
            Grid.SetColumnSpan(LiveRoomsHost, 1);
            LiveRoomsHost.IsHitTestVisible = true;

            Grid.SetColumn(BackstagePane, 0);
            Grid.SetColumnSpan(BackstagePane, 4);
            BackstagePane.IsHitTestVisible = false;
            BackstagePane.Visibility = Visibility.Hidden;

            DashboardWebView.Visibility = Visibility.Hidden;
        }
        else // backstage
        {
            ColDashboard.Width = new GridLength(0);
            ColSplitter.Width = new GridLength(0);
            ColLiveRoom.Width = new GridLength(0);
            ColBackstage.Width = new GridLength(1, GridUnitType.Star);
            MainSplitter.Visibility = Visibility.Collapsed;

            // Keep hidden LiveRoomsHost spanning full window bounds so background clip-catcher WebViews run at full speed!
            Grid.SetColumn(LiveRoomsHost, 0);
            Grid.SetColumnSpan(LiveRoomsHost, 4);
            LiveRoomsHost.IsHitTestVisible = false;

            Grid.SetColumn(BackstagePane, 3);
            Grid.SetColumnSpan(BackstagePane, 1);
            BackstagePane.IsHitTestVisible = true;
            BackstagePane.Visibility = Visibility.Visible;

            DashboardWebView.Visibility = Visibility.Hidden;
        }

        UpdateVisibleLiveSlot();
    }

    private async Task EnsureBackstageInitializedAsync()
    {
        if (_backstageInitialized) return;

        await _backstageInitLock.WaitAsync();
        try
        {
            if (_backstageInitialized) return;
            _backstageInitialized = true;

            var env = await GetOrCreateSharedBackstageEnvAsync();
            await BackstageWebView.EnsureCoreWebView2Async(env);
            BackstageWebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
            BackstageWebView.CoreWebView2.Settings.AreDevToolsEnabled = true;

            _backstageBridge = new BackstageCaptureBridge(BackstageWebView.CoreWebView2, _rooms, _dataDir, _clipDownloader);
            _backstageBridge.TraceCountChanged += cnt =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    _backstageTraceCount = cnt;
                    UpdateBackstageSniffButton();
                });
            };
            _backstageBridge.DiscoveredRoomsChanged += rooms =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    _backstageDiscoveredCount = rooms.Count;
                    UpdateBackstageConnectAllButton();
                    if (_backstageAutoConnect && rooms.Count > 0)
                        ScheduleBackstageAutoConnect();
                });
            };
            _backstageBridge.RoomResolvedWithHandle += (slotId, rid, handle, nick) =>
            {
                // Backstage itself renders & emits the exact video/mp4 gift clip Blobs for all 6 rooms cleanly,
                // so we do NOT spawn 6 extra heavy background TikTok tabs unless the user explicitly opens them!
            };
            await _backstageBridge.AttachAsync();

            // Periodic Backstage DOM diamond/coin sync (every 10s while on LIVE ngay)
            _backstageDomMetricsTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(10)
            };
            _backstageDomMetricsTimer.Tick += async (_, _) =>
            {
                try
                {
                    string cur = BackstageWebView.Source?.ToString() ?? "";
                    if (_backstageBridge is not null && cur.Contains("/portal/anchor/live", StringComparison.OrdinalIgnoreCase))
                        await _backstageBridge.ScanDomRoomDiamondsAsync();
                }
                catch { /* ignore */ }
            };
            _backstageDomMetricsTimer.Start();

            BackstageWebView.CoreWebView2.SourceChanged += (_, _) =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (BackstageWebView.Source is not null)
                        TxtBackstageUrl.Text = BackstageWebView.Source.ToString();
                });
            };

            BackstageWebView.CoreWebView2.NavigationCompleted += async (_, args) =>
            {
                string currentUrl = BackstageWebView.Source?.ToString() ?? "";

                // If TikTok Backstage redirects to root or /portal/overview right after login, jump straight to LIVE ngay!
                if (!_autoRedirectedAfterLogin &&
                    currentUrl.Contains("live-backstage.tiktok.com", StringComparison.OrdinalIgnoreCase) &&
                    !currentUrl.Contains("login", StringComparison.OrdinalIgnoreCase) &&
                    !currentUrl.Contains("/portal/anchor/live", StringComparison.OrdinalIgnoreCase) &&
                    (currentUrl.TrimEnd('/').Equals("https://live-backstage.tiktok.com", StringComparison.OrdinalIgnoreCase) ||
                     currentUrl.Contains("/portal/overview", StringComparison.OrdinalIgnoreCase) ||
                     currentUrl.Contains("/portal/home", StringComparison.OrdinalIgnoreCase)))
                {
                    _autoRedirectedAfterLogin = true;
                    BackstageWebView.CoreWebView2.Navigate(BackstageLiveNowUrl);
                    return;
                }

                // When LIVE ngay page loads, scan DOM after React finishes rendering so handles & real diamonds are synced
                if (currentUrl.Contains("/portal/anchor/live", StringComparison.OrdinalIgnoreCase) && _backstageBridge is not null)
                {
                    await Task.Delay(1800);
                    var found = await _backstageBridge.ScanDomLiveRoomsAsync();
                    await _backstageBridge.ScanDomRoomDiamondsAsync();
                    _backstageDiscoveredCount = found.Count;
                    UpdateBackstageConnectAllButton();
                    if (_backstageAutoConnect && found.Count > 0)
                        ScheduleBackstageAutoConnect();
                }
            };

            TxtBackstageUrl.Text = BackstageLiveNowUrl;
            BackstageWebView.CoreWebView2.Navigate(BackstageLiveNowUrl);
        }
        finally
        {
            _backstageInitLock.Release();
        }
    }

    private void ScheduleBackstageAutoConnect()
    {
        _autoConnectDebounceCts?.Cancel();
        var cts = new CancellationTokenSource();
        _autoConnectDebounceCts = cts;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(1400, cts.Token);
                await Dispatcher.InvokeAsync(async () =>
                {
                    if (_backstageAutoConnect)
                        await ConnectAllDiscoveredBackstageRoomsAsync(isAuto: true);
                });
            }
            catch (TaskCanceledException) { }
            catch { /* ignore */ }
        });
    }

    private async Task ConnectAllDiscoveredBackstageRoomsAsync(bool isAuto)
    {
        if (_backstageBridge is null) return;
        if (!await _backstageConnectLock.WaitAsync(0)) return;

        try
        {
            await _backstageBridge.ScanDomLiveRoomsAsync();
            var discovered = _backstageBridge.GetDiscoveredRooms();
            _backstageDiscoveredCount = discovered.Count;

            var targets = discovered
                .Where(r => !string.IsNullOrWhiteSpace(r.CleanHandle))
                .ToList();

            if (targets.Count == 0)
            {
                UpdateBackstageConnectAllButton();
                if (!isAuto)
                {
                    BtnBackstageConnectAll.Content = "⏳ Chưa thấy phòng LIVE — hãy bấm 📡 LIVE ngay";
                    _ = Task.Delay(2600).ContinueWith(_ => Dispatcher.BeginInvoke(UpdateBackstageConnectAllButton));
                }
                return;
            }

            int launched = 0;
            int alreadyLiveInBackstage = 0;
            foreach (var info in targets)
            {
                string handleKey = info.CleanHandle.ToLowerInvariant();
                string slotId = _backstageBridge.ResolveOrBindSlot(info.TiktokRoomId, info.CleanHandle, info.Nickname);
                var snap = _rooms.GetEngine(slotId).GetSnapshot();

                if (_backstageBridge.IsRoomStreamingInBackstage(info.TiktokRoomId, info.CleanHandle))
                {
                    alreadyLiveInBackstage++;
                    continue;
                }

                bool alreadyRunning = snap.Room.IsConnected || (isAuto && _autoConnectedHandles.Contains(handleKey));
                if (alreadyRunning) continue;

                _autoConnectedHandles.Add(handleKey);
                await NavigateRoomAsync(slotId, info.LiveUrl, openSplitPane: false, ultraLightOverride: true);
                launched++;

                // Gentle stagger so WebView2 doesn't spike CPU when opening extra rooms
                await Task.Delay(450);
            }

            UpdateBackstageConnectAllButton();
            if (!isAuto)
            {
                if (launched > 0)
                    BtnBackstageConnectAll.Content = $"✅ Đã bật thêm {launched} phòng LIVE!";
                else if (alreadyLiveInBackstage > 0)
                    BtnBackstageConnectAll.Content = $"✅ Đang tự bắt {alreadyLiveInBackstage} phòng trên Backstage!";
                _ = Task.Delay(2600).ContinueWith(_ => Dispatcher.BeginInvoke(UpdateBackstageConnectAllButton));
            }
        }
        finally
        {
            _backstageConnectLock.Release();
        }
    }

    private void UpdateBackstageConnectAllButton()
    {
        BtnBackstageConnectAll.Content = $"⚡ Bắt tất cả phòng LIVE ({_backstageDiscoveredCount})";
    }

    private void UpdateBackstageAutoConnectButton()
    {
        BtnBackstageAutoConnect.Content = _backstageAutoConnect ? "🤖 Tự bắt: BẬT" : "🤖 Tự bắt: TẮT";
        BtnBackstageAutoConnect.Background = _backstageAutoConnect
            ? new SolidColorBrush(Color.FromRgb(5, 150, 105))
            : new SolidColorBrush(Color.FromRgb(30, 41, 59));
    }

    private void UpdateClipDownloadButton(GiftClipStatsDto stats)
    {
        BtnClipAutoDownload.Content = stats.Enabled
            ? $"📥 Tải clip quà: BẬT ({stats.TotalFiles})"
            : $"📥 Tải clip quà: TẮT ({stats.TotalFiles})";
        BtnClipAutoDownload.Background = stats.Enabled
            ? new SolidColorBrush(Color.FromRgb(3, 105, 161))
            : new SolidColorBrush(Color.FromRgb(30, 41, 59));
    }

    private void OnToggleClipDownloadClick(object sender, RoutedEventArgs e)
    {
        _clipDownloader.Enabled = !_clipDownloader.Enabled;
        UpdateClipDownloadButton(_clipDownloader.GetSummary());
    }

    private void OpenGiftClipsFolder()
    {
        Directory.CreateDirectory(_clipDownloader.ClipsDir);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = _clipDownloader.ClipsDir,
            UseShellExecute = true
        });
    }

    private void OnOpenGiftClipsFolderClick(object sender, RoutedEventArgs e)
    {
        OpenGiftClipsFolder();
    }

    private void UpdateBackstageSniffButton()
    {
        bool on = _backstageBridge?.SniffEnabled ?? false;
        BtnBackstageSniff.Content = on
            ? $"🔴 ĐANG GHI API ({_backstageTraceCount})"
            : $"🔍 Ghi API ({_backstageTraceCount})";
        BtnBackstageSniff.Background = on
            ? new SolidColorBrush(Color.FromRgb(220, 38, 38))
            : new SolidColorBrush(Color.FromRgb(30, 41, 59));
    }

    private async void OnViewBackstageClick(object sender, RoutedEventArgs e)
    {
        SetViewMode("backstage");
        await EnsureBackstageInitializedAsync();
    }

    private async void OnBackstageLiveNowClick(object sender, RoutedEventArgs e)
    {
        await EnsureBackstageInitializedAsync();
        TxtBackstageUrl.Text = BackstageLiveNowUrl;
        BackstageWebView.CoreWebView2?.Navigate(BackstageLiveNowUrl);
    }

    private async void OnBackstageConnectAllClick(object sender, RoutedEventArgs e)
    {
        await EnsureBackstageInitializedAsync();
        await ConnectAllDiscoveredBackstageRoomsAsync(isAuto: false);
    }

    private void OnToggleBackstageAutoConnectClick(object sender, RoutedEventArgs e)
    {
        _backstageAutoConnect = !_backstageAutoConnect;
        UpdateBackstageAutoConnectButton();
        if (_backstageAutoConnect && _backstageDiscoveredCount > 0)
            ScheduleBackstageAutoConnect();
    }

    private async void OnBackstageGoClick(object sender, RoutedEventArgs e)
    {
        await EnsureBackstageInitializedAsync();
        string url = TxtBackstageUrl.Text.Trim();
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            url = "https://" + url;
        BackstageWebView.CoreWebView2?.Navigate(url);
    }

    private void OnBackstageUrlKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) OnBackstageGoClick(sender, e);
    }

    private void OnBackstageReloadClick(object sender, RoutedEventArgs e)
    {
        BackstageWebView.CoreWebView2?.Reload();
    }

    private async void OnToggleBackstageSniffClick(object sender, RoutedEventArgs e)
    {
        await EnsureBackstageInitializedAsync();
        if (_backstageBridge is null) return;
        _backstageBridge.SniffEnabled = !_backstageBridge.SniffEnabled;
        UpdateBackstageSniffButton();
    }

    private void OnOpenBackstageTraceClick(object sender, RoutedEventArgs e)
    {
        string tracePath = Path.Combine(_dataDir, "backstage_trace.json");
        string target = File.Exists(tracePath) ? tracePath : _dataDir;
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = target,
            UseShellExecute = true
        });
    }

    private void OnActiveRoomSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressRoomComboEvent) return;
        if (CmbActiveRoom.SelectedItem is ComboBoxItem ci && ci.Tag is string roomId)
        {
            _rooms.SetActiveRoom(roomId);
            SyncControlsForActiveRoom();
        }
    }

    private void OnViewDashboardClick(object sender, RoutedEventArgs e) => SetViewMode("dashboard");
    private void OnViewSplitClick(object sender, RoutedEventArgs e) => SetViewMode("split");
    private void OnViewLiveClick(object sender, RoutedEventArgs e) => SetViewMode("live");

    private async void OnConnectClick(object sender, RoutedEventArgs e)
    {
        await NavigateRoomAsync(_rooms.ActiveRoomId, TxtChannel.Text, openSplitPane: false);
    }

    private async void OnChannelKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            await NavigateRoomAsync(_rooms.ActiveRoomId, TxtChannel.Text, openSplitPane: false);
    }

    private async void OnToggleUltraLightClick(object sender, RoutedEventArgs e)
    {
        string id = _rooms.ActiveRoomId;
        bool current = _rooms.GetEngine(id).GetSnapshot().Room.UltraLightMode;
        await SetRoomUltraLightAsync(id, !current);
    }

    private async void OnToggleMuteClick(object sender, RoutedEventArgs e)
    {
        await ToggleRoomMuteAsync(_rooms.ActiveRoomId);
    }

    private async Task OpenTikTokLoginAsync(string roomId)
    {
        _rooms.SetActiveRoom(roomId);
        SyncControlsForActiveRoom();
        await CloseRoomBrowserAsync(roomId);
        var slot = await GetOrCreateSlotAsync(roomId, forceIsolatedProfile: true);
        // Navigate to TikTok homepage (direct /login without cookies/referrer can return HTTP 403 from TikTok WAF)
        slot.View.CoreWebView2.Navigate("https://www.tiktok.com/");
        SetViewMode("split");
    }

    private async void OnTikTokLoginClick(object sender, RoutedEventArgs e)
    {
        await OpenTikTokLoginAsync(_rooms.ActiveRoomId);
    }

    private void OnReloadLiveClick(object sender, RoutedEventArgs e)
    {
        if (_browserSlots.TryGetValue(_rooms.ActiveRoomId, out var slot))
            slot.View.CoreWebView2?.Reload();
    }

    private async void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _backstageDomMetricsTimer?.Stop();
        try { _bgViewersWindow?.Close(); } catch { }
        foreach (var slot in _browserSlots.Values)
            await slot.BackupWs.DisposeAsync();
        _clipDownloader.Dispose();
        _rooms.Dispose();
        await _server.DisposeAsync();
    }
}
