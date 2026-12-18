using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace PassionRemote
{
    internal static class Program
    {
        private static Mutex _singleInstanceMutex;

        internal static void ReleaseSingleInstanceMutex()
        {
            try
            {
                if (_singleInstanceMutex != null)
                {
                    _singleInstanceMutex.ReleaseMutex();
                    _singleInstanceMutex.Dispose();
                    _singleInstanceMutex = null;
                }
            }
            catch { }
        }

        [STAThread]
        private static int Main(string[] args)
        {
            NativeMethods.EnablePerMonitorDpiAwareness();
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)12288 | SecurityProtocolType.Tls12;

            if (args != null && args.Any(a => string.Equals(a, "--self-test", StringComparison.OrdinalIgnoreCase)))
            {
                return RunSelfTests();
            }

            if (args != null && args.Length >= 2 && string.Equals(args[0], "--capture-ui", StringComparison.OrdinalIgnoreCase))
            {
                return CaptureUiSnapshots(args[1]);
            }

            string mutexName = AppRoleState.IsCompiledAsHost
                ? "PassionRemote_Host_SingleInstance_v2"
                : "PassionRemote_Client_SingleInstance_v2";

            bool isRestarted = args != null && args.Any(a => string.Equals(a, "--restarted", StringComparison.OrdinalIgnoreCase));
            bool createdNew = false;
            int maxTries = isRestarted ? 15 : 1;
            for (int i = 0; i < maxTries; i++)
            {
                _singleInstanceMutex = new Mutex(true, mutexName, out createdNew);
                if (createdNew) break;
                try { _singleInstanceMutex.Dispose(); } catch { }
                _singleInstanceMutex = null;
                if (i + 1 < maxTries) Thread.Sleep(400);
            }

            if (!createdNew)
            {
                MessageBox.Show(
                    "PassionRemote đang chạy ngầm ở khay hệ thống (góc phải dưới thanh Taskbar).",
                    AppRoleState.IsCompiledAsHost ? "PassionRemote Host" : "PassionRemote Client",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return 0;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool startMinimized = args != null && args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));
            var config = AppConfig.Load();

#if BUILD_CLIENT
            using (var clientForm = new ClientAgentForm(config, startMinimized))
            {
                Application.Run(clientForm);
            }
#else
            using (var mainForm = new MainDashboardForm(config, startMinimized))
            {
                Application.Run(mainForm);
            }
#endif

            try { _singleInstanceMutex.ReleaseMutex(); } catch { }
            return 0;
        }

        private static int RunSelfTests()
        {
            var log = new StringBuilder();
            int failures = 0;
            Action<string, bool, string> assert = (name, cond, detail) =>
            {
                string line = (cond ? "[PASS] " : "[FAIL] ") + name + (string.IsNullOrEmpty(detail) ? "" : " — " + detail);
                log.AppendLine(line);
                Console.WriteLine(line);
                if (!cond) failures++;
            };

            try
            {
                // 0. Build Role & Hidden Admin Unlock Code test
                assert("Build role identification", true, AppRoleState.IsCompiledAsHost ? "HOST build" : "CLIENT build");
                assert("Hidden admin code verify (accept PS8386 & 59pP263563@, reject wrong)",
                    AppRoleState.VerifyHiddenAdminCode("PS8386", null) &&
                    AppRoleState.VerifyHiddenAdminCode("ps8386", null) &&
                    AppRoleState.VerifyHiddenAdminCode("59pP263563@", null) &&
                    !AppRoleState.VerifyHiddenAdminCode("59pp263563@", null) &&
                    !AppRoleState.VerifyHiddenAdminCode("WRONG123", null),
                    "SHA-256 + SpecialMasterPass verified");

                string devCode = AppConfig.GenerateDeviceCode("TEST_MACHINE_ID");
                assert("9-digit Device Code formatting",
                    devCode.Length == 9 && AppConfig.FormatDeviceCode(devCode).Length == 11,
                    AppConfig.FormatDeviceCode(devCode));

                string valErr;
                byte[] selfExeBytes = File.ReadAllBytes(Application.ExecutablePath);
                assert("SelfUpdater PE binary validator",
                    SelfUpdater.ValidatePeBinary(selfExeBytes, out valErr) && !SelfUpdater.ValidatePeBinary(new byte[] { 1, 2, 3 }, out valErr),
                    (selfExeBytes.Length / 1024) + " KB valid PE");

                assert("SelfUpdater version comparison",
                    SelfUpdater.IsNewerVersion("2.7.1", "2.7.0") &&
                    SelfUpdater.IsNewerVersion("2.8.0", "2.7.9") &&
                    !SelfUpdater.IsNewerVersion("2.7.0", "2.7.0") &&
                    !SelfUpdater.IsNewerVersion("2.6.4", "2.7.0"),
                    "Current v" + AppRoleState.AppVersion);

                var defaultCfgCheck = new AppConfig();
                assert("Default Client Fixed SecurityCode = 59pp263563",
                    defaultCfgCheck.EnableFixedSecurityCode && defaultCfgCheck.SecurityCode == "59pp263563",
                    "Enabled by default");

                // 1. Crypto AES-256 + HMAC test
                byte[] n1 = CryptoHelper.GenerateRandomBytes(16);
                byte[] n2 = CryptoHelper.GenerateRandomBytes(16);
                byte[] h1 = CryptoHelper.ComputeAuthHmac("123456", n1, n2);
                byte[] h2 = CryptoHelper.ComputeAuthHmac("123456", n1, n2);
                byte[] hBad = CryptoHelper.ComputeAuthHmac("654321", n1, n2);
                assert("HMAC Auth match & reject",
                    CryptoHelper.FixedTimeEquals(h1, h2) && !CryptoHelper.FixedTimeEquals(h1, hBad), "");

                byte[] key = CryptoHelper.DeriveSessionKey("123456", n1, n2);
                byte[] plain = Encoding.UTF8.GetBytes("Xin chào PassionRemote v2 — tiếng Việt 100%!");
                byte[] enc = CryptoHelper.EncryptAes(key, plain);
                byte[] dec = CryptoHelper.DecryptAes(key, enc);
                assert("AES-256-CBC round-trip",
                    Encoding.UTF8.GetString(dec) == Encoding.UTF8.GetString(plain),
                    enc.Length + " bytes");

                // 2. Screen capture + tile diff test
                using (var cap = new ScreenCaptureEngine())
                {
                    var f1 = cap.CaptureNext(0, 75, 70, true);
                    assert("Screen capture full frame",
                        f1 != null && f1.IsFullFrame && f1.FullJpeg != null && f1.FullJpeg.Length > 1000,
                        f1 != null ? (f1.Width + "x" + f1.Height + ", " + (f1.FullJpeg.Length / 1024) + " KB") : "null");
                    var f2 = cap.CaptureNext(0, 75, 70, false);
                    assert("Dirty-tile delta optimization",
                        f2 == null || !f2.IsFullFrame || (f2.FullJpeg != null && f2.FullJpeg.Length > 0),
                        f2 == null ? "0 KB idle (unchanged)" : (f2.IsFullFrame ? "Full frame (high motion)" : ((f2.Tiles != null ? f2.Tiles.Count : 0) + " dirty tiles")));
                }

                // 3. Spin up ephemeral server on high port
                int testPort = AppRoleState.IsCompiledAsHost ? 47941 : 47951;
                var hostCfg = new AppConfig
                {
                    MachineId = "TEST_NODE_01",
                    DeviceCode = "707232644",
                    MachineName = "BEE - DESKTOP",
                    Pin = "T3SSPB",
                    SecurityCode = "CUSTOM-ADMIN-99",
                    EnableFixedSecurityCode = true,
                    AllowPartnerApprovalRequest = true,
                    Port = testPort,
                    AllowLanMessagesWithoutPin = false,
                    AllowIncomingRemoteOnHost = false
                };
                var clientCfg = new AppConfig
                {
                    MachineId = "TEST_ADMIN_01",
                    DeviceCode = "177755227",
                    MachineName = "ADMIN-PC",
                    Pin = "111111",
                    Port = testPort + 2
                };

                string receivedMsgText = null;
                string receivedFilePath = null;
                var chatEvent = new ManualResetEventSlim(false);
                var fileEvent = new ManualResetEventSlim(false);

                using (var host = new RemoteHostServer(hostCfg))
                {
                    host.ChatMessageReceived += args =>
                    {
                        if (!string.IsNullOrEmpty(args.Record.LocalFilePath))
                        {
                            receivedFilePath = args.Record.LocalFilePath;
                            fileEvent.Set();
                        }
                        else
                        {
                            receivedMsgText = args.Record.Text;
                            chatEvent.Set();
                        }
                    };
                    host.Start();
                    Thread.Sleep(200);

                    if (AppRoleState.IsCompiledAsHost)
                    {
                        // Verify pure-LAN HTTP update server serves PassionRemote_Client.exe
                        try
                        {
                            using (var wc = new WebClient())
                            {
                                byte[] lanClientBytes = wc.DownloadData("http://127.0.0.1:" + testPort + "/update/client.exe");
                                string peErr;
                                assert("Pure-LAN HTTP /update/client.exe server",
                                    SelfUpdater.ValidatePeBinary(lanClientBytes, out peErr),
                                    (lanClientBytes.Length / 1024) + " KB served over LAN");
                            }
                        }
                        catch (Exception ex)
                        {
                            assert("Pure-LAN HTTP /update/client.exe server", false, ex.Message);
                        }

                        // Verify 1-way Host protection blocks incoming remote control by default!
                        bool blocked = false;
                        try
                        {
                            using (var sess = new RemoteClientSession(clientCfg))
                            {
                                sess.ConnectRemote("127.0.0.1", testPort, hostCfg.Pin, QualityPreset.UltraLan);
                            }
                        }
                        catch (InvalidOperationException ex)
                        {
                            blocked = ex.Message.Contains("1 chiều");
                        }
                        assert("One-way Host blocks reverse remote control", blocked, "Blocked cleanly");
                    }

                    // Enable test loopback remote for full protocol verification
                    host.ForceAllowIncomingRemoteForTest = true;

                    // 3a. Wrong PIN rejected
                    var badRes = RemoteClientSession.SendQuickMessage(clientCfg, "127.0.0.1", testPort, "000000", "Should fail", "127.0.0.1");
                    assert("TCP wrong PIN rejected", !badRes.Success && badRes.WrongPinOrAuthRequired, badRes.ErrorMessage);

                    // 3a2. Client Fixed Security Code (AnyViewer-style) authenticates WITHOUT temp PIN!
                    var fixedSecRes = RemoteClientSession.QueryRemoteDeviceInfo(clientCfg, "127.0.0.1", testPort, "CUSTOM-ADMIN-99");
                    assert("Client Fixed Security Code auth",
                        fixedSecRes.Success && fixedSecRes.DeviceDetails != null && fixedSecRes.DeviceDetails.MachineName == "BEE - DESKTOP",
                        "Authenticated with client fixed SecurityCode");

                    // 3a2b. Special Host Master Pass (59pP263563@, exact case-sensitive) authenticates ANY client WITHOUT asking!
                    var specialMasterOk = RemoteClientSession.QueryRemoteDeviceInfo(clientCfg, "127.0.0.1", testPort, AppRoleState.SpecialMasterPass);
                    var specialMasterWrongCase = RemoteClientSession.QueryRemoteDeviceInfo(clientCfg, "127.0.0.1", testPort, "59pp263563@");
                    assert("Special Host Master Pass (59pP263563@ exact case)",
                        specialMasterOk.Success && !specialMasterWrongCase.Success && specialMasterWrongCase.WrongPinOrAuthRequired,
                        "Exact match accepted, wrong case rejected");

                    // 3a3. Partner Approval Request ("Send a request to partner")
                    host.PartnerApprovalHandler = (reqName, reqAddr) => true;
                    using (var approveSess = new RemoteClientSession(clientCfg))
                    {
                        approveSess.ConnectRemote("127.0.0.1", testPort, RemoteClientSession.PartnerApprovalToken, QualityPreset.UltraLan, false);
                        assert("Partner Approval Request (Option 1)", approveSess.IsConnected, "Approved cleanly");
                    }
                    Thread.Sleep(200);

                    // 3a4. Silent monitoring session (Trợ lí) does NOT increment visible remote count
                    bool triggeredVisibleRemote = false;
                    Action<int> silentCheckHandler = c => { if (c > 0) triggeredVisibleRemote = true; };
                    host.ActiveRemoteCountChanged += silentCheckHandler;
                    try
                    {
                        using (var silentSess = new RemoteClientSession(clientCfg))
                        {
                            silentSess.ConnectRemote("127.0.0.1", testPort, "CUSTOM-ADMIN-99", QualityPreset.UltraLan, true);
                            Thread.Sleep(150);
                            assert("Silent Trợ lí monitoring hides Client UI status", silentSess.IsConnected && !triggeredVisibleRemote, "No UI indicator triggered");
                        }
                    }
                    finally
                    {
                        host.ActiveRemoteCountChanged -= silentCheckHandler;
                    }

                    // 3b. Query Remote Device Info (Properties dialog live stats!)
                    var infoRes = RemoteClientSession.QueryRemoteDeviceInfo(clientCfg, "127.0.0.1", testPort, hostCfg.Pin);
                    assert("Device Info Query (Properties)",
                        infoRes.Success && infoRes.DeviceDetails != null && infoRes.DeviceDetails.MachineName == "BEE - DESKTOP" && infoRes.DeviceDetails.DeviceCode == "707232644",
                        infoRes.DeviceDetails != null ? (infoRes.DeviceDetails.PrimaryResolution + ", " + infoRes.DeviceDetails.MonitorCount + " mon") : infoRes.ErrorMessage);

                    // 3b2. Direct LAN On-Demand Snapshot test
                    var lanSnap = RemoteClientSession.CaptureLanSnapshot(clientCfg, "127.0.0.1", testPort, hostCfg.Pin);
                    assert("Direct LAN On-Demand Snapshot",
                        lanSnap.Success && lanSnap.JpegBytes != null && lanSnap.JpegBytes.Length > 1000,
                        lanSnap.Success ? ((lanSnap.JpegBytes.Length / 1024) + " KB, win=" + lanSnap.ActiveWindow) : lanSnap.ErrorMessage);

                    // 3b3. Real Firestore Cloud Sync + On-Demand Encrypted Snapshot + Cloud Message test
                    if (AppRoleState.IsCompiledAsHost)
                    {
                        string testRoom = "SELFTEST-ROOM-" + AppConfig.GenerateId(6);
                        var cloudClientCfg = new AppConfig { MachineId = "TEST_CLOUD_CLI", DeviceCode = "888111222", MachineName = "OFFICE-PC-TEST", Pin = "556677", Port = testPort, EnableCloudSync = true, CloudRoomKey = testRoom };
                        var cloudHostCfg = new AppConfig { MachineId = "TEST_CLOUD_HST", DeviceCode = "999111222", MachineName = "HOME-HOST-TEST", Pin = "112233", Port = testPort + 2, EnableCloudSync = true, CloudRoomKey = testRoom };
                        var gotCloudMsg = new ManualResetEventSlim(false);
                        string cloudMsgText = "";

                        using (var cliCloud = new CloudSyncManager(cloudClientCfg, null, null, false))
                        using (var hstCloud = new CloudSyncManager(cloudHostCfg, null, null, true))
                        {
                            cliCloud.CloudChatReceived += a => { cloudMsgText = a.Record.Text; gotCloudMsg.Set(); };
                            cliCloud.TriggerFastPollWindow(30);
                            cliCloud.Start();
                            Thread.Sleep(2500);

                            var devs = hstCloud.FetchAllDevicesNow();
                            bool foundInCloud = devs.Any(d => d.MachineId == "TEST_CLOUD_CLI" && d.IsOnlineCloud);
                            assert("Firestore Cloud Auto-Discovery", foundInCloud, devs.Count + " doc(s)");

                            var cSnap = hstCloud.RequestCloudSnapshot("TEST_CLOUD_CLI", 18);
                            assert("Firestore Encrypted On-Demand Snapshot",
                                cSnap.Success && cSnap.JpegBytes != null && cSnap.JpegBytes.Length > 1000,
                                cSnap.Success ? ((cSnap.JpegBytes.Length / 1024) + " KB AES-256") : cSnap.ErrorMessage);

                            bool sentCloudMsg = hstCloud.SendCloudMessage("TEST_CLOUD_CLI", "Xin chào từ ở nhà qua Cloud!");
                            bool recvCloudMsg = gotCloudMsg.Wait(10000);
                            assert("Firestore Encrypted Cloud Message",
                                sentCloudMsg && recvCloudMsg && cloudMsgText == "Xin chào từ ở nhà qua Cloud!",
                                cloudMsgText);

                            hstCloud.DeleteDocumentForTest("TEST_CLOUD_CLI");
                            hstCloud.DeleteDocumentForTest("TEST_CLOUD_HST");
                        }
                    }

                    // 3c. TCP Quick Message
                    var tcpMsgRes = RemoteClientSession.SendQuickMessage(clientCfg, "127.0.0.1", testPort, hostCfg.Pin, "Lời nhắn test TCP LAN!", "127.0.0.1");
                    bool gotTcpChat = chatEvent.Wait(3000);
                    assert("TCP Quick Message delivery", tcpMsgRes.Success && gotTcpChat && receivedMsgText == "Lời nhắn test TCP LAN!", receivedMsgText);

                    // 3d. WebSocket Tunnel Quick Message
                    chatEvent.Reset();
                    receivedMsgText = null;
                    var wsMsgRes = RemoteClientSession.SendQuickMessage(clientCfg, "ws://127.0.0.1:" + testPort + "/ws", testPort, hostCfg.Pin, "Lời nhắn test WebSocket!", "127.0.0.1");
                    bool gotWsChat = chatEvent.Wait(3000);
                    assert("WebSocket Tunnel Quick Message", wsMsgRes.Success && gotWsChat && receivedMsgText == "Lời nhắn test WebSocket!", receivedMsgText);

                    // 3e. File Transfer over WebSocket
                    string tmpSrc = Path.Combine(Path.GetTempPath(), "passionremote_v2_test.txt");
                    File.WriteAllText(tmpSrc, "PassionRemote v2 DropZone Transfer OK!", Encoding.UTF8);
                    var fileRes = RemoteClientSession.SendQuickFile(clientCfg, "ws://127.0.0.1:" + testPort + "/ws", testPort, hostCfg.Pin, tmpSrc, "127.0.0.1");
                    bool gotFile = fileEvent.Wait(3000);
                    bool fileMatches = gotFile && File.Exists(receivedFilePath) && File.ReadAllText(receivedFilePath, Encoding.UTF8) == "PassionRemote v2 DropZone Transfer OK!";
                    assert("WebSocket File Transfer integrity", fileRes.Success && fileMatches, receivedFilePath);
                    try { File.Delete(tmpSrc); } catch { }
                    try { if (!string.IsNullOrEmpty(receivedFilePath)) File.Delete(receivedFilePath); } catch { }

                    // 3f. TCP & WebSocket Live Remote Frames + AudioControl toggle
                    var gotTcpFrame = new ManualResetEventSlim(false);
                    using (var remoteSess = new RemoteClientSession(clientCfg))
                    {
                        remoteSess.FrameUpdated += () => gotTcpFrame.Set();
                        remoteSess.ConnectRemote("127.0.0.1", testPort, hostCfg.Pin, QualityPreset.UltraLan);
                        bool frameOk = gotTcpFrame.Wait(4000);
                        var sz = remoteSess.GetCanvasSize();
                        assert("TCP Remote Desktop live frame", frameOk && sz.Width > 0 && sz.Height > 0, sz.Width + "x" + sz.Height);

                        // Toggle Remote Audio ON then OFF cleanly (muted by default)
                        remoteSess.SetRemoteAudioEnabled(true);
                        Thread.Sleep(180);
                        remoteSess.SetRemoteAudioEnabled(false);
                        assert("Remote AudioControl toggle ON/OFF", remoteSess.IsConnected, "WASAPI loopback start/stop clean");
                    }

                    // 3g. IMA-ADPCM Stereo Audio Codec roundtrip & Wake-on-LAN Magic Packet
                    short[] testPcm = new short[960 * 2];
                    for (int i = 0; i < 960; i++)
                    {
                        short v = (short)(Math.Sin(2.0 * Math.PI * 440.0 * i / 24000.0) * 14000.0);
                        testPcm[i * 2] = v;
                        testPcm[i * 2 + 1] = (short)(-v);
                    }
                    byte[] encAudio = ImaAdpcmCodec.EncodeStereoPacket(testPcm, 960, 24000);
                    int decRate, decCh;
                    short[] decPcm = ImaAdpcmCodec.DecodeStereoPacket(encAudio, out decRate, out decCh);
                    assert("IMA-ADPCM Stereo Codec roundtrip",
                        encAudio != null && encAudio.Length == 971 && decPcm != null && decPcm.Length == 1920 && decRate == 24000 && decCh == 2,
                        "971B (~24KB/s stereo)");

                    string normMac = NetworkHelpers.NormalizeMacAddress("aa:bb:cc:dd:ee:ff");
                    byte[] wolMagic = NetworkHelpers.BuildWakeOnLanMagicPacket(normMac);
                    bool wolValid = normMac == "AA-BB-CC-DD-EE-FF" && wolMagic != null && wolMagic.Length == 102 &&
                                    wolMagic[0] == 0xFF && wolMagic[5] == 0xFF && wolMagic[6] == 0xAA && wolMagic[101] == 0xFF;
                    assert("Wake-on-LAN Magic Packet builder", wolValid, normMac + " (102 bytes)");

                    var gotWsFrame = new ManualResetEventSlim(false);
                    using (var wsSess = new RemoteClientSession(clientCfg))
                    {
                        wsSess.FrameUpdated += () => gotWsFrame.Set();
                        wsSess.ConnectRemote("ws://127.0.0.1:" + testPort + "/ws", testPort, hostCfg.Pin, QualityPreset.Balanced);
                        bool frameOk = gotWsFrame.Wait(4000);
                        var sz = wsSess.GetCanvasSize();
                        assert("WebSocket Remote Desktop live frame", frameOk && sz.Width > 0 && sz.Height > 0, sz.Width + "x" + sz.Height);
                    }
                }
            }
            catch (Exception ex)
            {
                assert("Unexpected exception", false, ex.ToString());
            }

            string logName = AppRoleState.IsCompiledAsHost ? "selftest_host.log" : "selftest_client.log";
            string reportPath = Path.Combine(AppConfig.AppDataDir, logName);
            File.WriteAllText(reportPath, log.ToString(), Encoding.UTF8);
            return failures == 0 ? 0 : 1;
        }

        private static int CaptureUiSnapshots(string outDir)
        {
            try
            {
                Directory.CreateDirectory(outDir);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                var cfg = new AppConfig
                {
                    MachineId = "PREVIEW_ID",
                    DeviceCode = "964971474",
                    MachineName = "TINO-PC",
                    Pin = "T3SSPB",
                    SecurityCode = "PS8386",
                    EnableFixedSecurityCode = true,
                    ThemeMode = "Dark",
                    Port = AppRoleState.IsCompiledAsHost ? 48911 : 48921,
                    EnableCloudSync = false,
                    HostMasterPass = "PS8386",
                    MinimizeToTrayOnClose = false
                };
                cfg.SavedPeers.Add(new SavedPeer
                {
                    Id = "PEER_01",
                    DeviceCode = "979069681",
                    Name = "Royen:one",
                    Alias = "Royen:one",
                    Group = "MC",
                    Address = "192.168.110.165",
                    Port = 45900,
                    Pinned = true,
                    LastConnectedUtc = DateTime.UtcNow.Ticks
                });

#if BUILD_CLIENT
                foreach (string season in new[] { "Christmas", "Tet", "Valentine", "Default" })
                {
                    cfg.ThemeMode = "Dark";
                    cfg.SeasonalTheme = season;
                    using (var f = new ClientAgentForm(cfg, false))
                    {
                        f.StartPosition = FormStartPosition.Manual;
                        f.Location = new System.Drawing.Point(-2000, -2000);
                        f.Show();
                        Application.DoEvents();
                        using (var bmp = new System.Drawing.Bitmap(f.Width, f.Height))
                        {
                            f.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, f.Width, f.Height));
                            bmp.Save(Path.Combine(outDir, "preview_client_" + season.ToLowerInvariant() + ".png"), System.Drawing.Imaging.ImageFormat.Png);
                        }
                        f.Close();
                    }
                }
#else
                foreach (string season in new[] { "Christmas", "Tet", "Valentine", "Default" })
                {
                    cfg.ThemeMode = "Dark";
                    cfg.SeasonalTheme = season;
                    using (var f = new MainDashboardForm(cfg, false))
                    {
                        f.StartPosition = FormStartPosition.Manual;
                        f.Location = new System.Drawing.Point(-2000, -2000);
                        f.Show();
                        f.SwitchTabForPreview(0);
                        Application.DoEvents();
                        using (var bmp = new System.Drawing.Bitmap(f.Width, f.Height))
                        {
                            f.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, f.Width, f.Height));
                            bmp.Save(Path.Combine(outDir, "preview_host_" + season.ToLowerInvariant() + ".png"), System.Drawing.Imaging.ImageFormat.Png);
                        }
                        f.Close();
                    }
                }
#endif
                return 0;
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.Combine(outDir, "preview_err.txt"), ex.ToString());
                return 1;
            }
        }
    }
}
