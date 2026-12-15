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

        [STAThread]
        private static int Main(string[] args)
        {
            NativeMethods.EnablePerMonitorDpiAwareness();
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)12288 | SecurityProtocolType.Tls12;

            if (args != null && args.Any(a => string.Equals(a, "--self-test", StringComparison.OrdinalIgnoreCase)))
            {
                return RunSelfTests();
            }

            bool createdNew;
            _singleInstanceMutex = new Mutex(true, "PassionRemote_SingleInstance_Mutex_v1", out createdNew);
            if (!createdNew)
            {
                MessageBox.Show(
                    "PassionRemote đang chạy ngầm ở khay hệ thống (góc phải dưới thanh Taskbar).",
                    "PassionRemote",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return 0;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool startMinimized = args != null && args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));
            var config = AppConfig.Load();
            using (var mainForm = new MainDashboardForm(config, startMinimized))
            {
                Application.Run(mainForm);
            }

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
                // 1. Crypto AES-256 + HMAC test
                byte[] n1 = CryptoHelper.GenerateRandomBytes(16);
                byte[] n2 = CryptoHelper.GenerateRandomBytes(16);
                byte[] h1 = CryptoHelper.ComputeAuthHmac("123456", n1, n2);
                byte[] h2 = CryptoHelper.ComputeAuthHmac("123456", n1, n2);
                byte[] hBad = CryptoHelper.ComputeAuthHmac("654321", n1, n2);
                assert("HMAC Auth match & reject",
                    CryptoHelper.FixedTimeEquals(h1, h2) && !CryptoHelper.FixedTimeEquals(h1, hBad), "");

                byte[] key = CryptoHelper.DeriveSessionKey("123456", n1, n2);
                byte[] plain = Encoding.UTF8.GetBytes("Xin chào PassionRemote — tiếng Việt có dấu 100%!");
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
                        f2 == null || !f2.IsFullFrame,
                        f2 == null ? "0 KB idle (unchanged)" : (f2.Tiles.Count + " dirty tiles"));
                }

                // 3. Spin up ephemeral host on random high port
                int testPort = 47931;
                var hostCfg = new AppConfig
                {
                    MachineId = "TEST_HOST_01",
                    MachineName = "SelfTestHost",
                    Pin = "739204",
                    Port = testPort,
                    AllowLanMessagesWithoutPin = false
                };
                var clientCfg = new AppConfig
                {
                    MachineId = "TEST_CLIENT_01",
                    MachineName = "SelfTestClient",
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

                    // 3a. Wrong PIN rejected over Direct TCP
                    var badRes = RemoteClientSession.SendQuickMessage(clientCfg, "127.0.0.1", testPort, "000000", "Should fail", "127.0.0.1");
                    assert("TCP wrong PIN rejected", !badRes.Success && badRes.WrongPinOrAuthRequired, badRes.ErrorMessage);

                    // 3b. Correct PIN Quick Message over Direct TCP
                    var tcpMsgRes = RemoteClientSession.SendQuickMessage(clientCfg, "127.0.0.1", testPort, hostCfg.Pin, "Lời nhắn test qua TCP LAN!", "127.0.0.1");
                    bool gotTcpChat = chatEvent.Wait(3000);
                    assert("TCP Quick Message delivery", tcpMsgRes.Success && gotTcpChat && receivedMsgText == "Lời nhắn test qua TCP LAN!", receivedMsgText);

                    // 3c. Correct PIN Quick Message over WebSocket (simulating Cloudflare Tunnel!)
                    chatEvent.Reset();
                    receivedMsgText = null;
                    var wsMsgRes = RemoteClientSession.SendQuickMessage(clientCfg, "ws://127.0.0.1:" + testPort + "/ws", testPort, hostCfg.Pin, "Lời nhắn test qua WebSocket Tunnel!", "127.0.0.1");
                    bool gotWsChat = chatEvent.Wait(3000);
                    assert("WebSocket Tunnel Quick Message", wsMsgRes.Success && gotWsChat && receivedMsgText == "Lời nhắn test qua WebSocket Tunnel!", receivedMsgText);

                    // 3d. File transfer over WebSocket
                    string tmpSrc = Path.Combine(Path.GetTempPath(), "passionremote_test_sample.txt");
                    File.WriteAllText(tmpSrc, "PassionRemote File Transfer OK — 2026!", Encoding.UTF8);
                    var fileRes = RemoteClientSession.SendQuickFile(clientCfg, "ws://127.0.0.1:" + testPort + "/ws", testPort, hostCfg.Pin, tmpSrc, "127.0.0.1");
                    bool gotFile = fileEvent.Wait(3000);
                    bool fileMatches = gotFile && File.Exists(receivedFilePath) && File.ReadAllText(receivedFilePath, Encoding.UTF8) == "PassionRemote File Transfer OK — 2026!";
                    assert("WebSocket File Transfer integrity", fileRes.Success && fileMatches, receivedFilePath);
                    try { File.Delete(tmpSrc); } catch { }
                    try { if (!string.IsNullOrEmpty(receivedFilePath)) File.Delete(receivedFilePath); } catch { }

                    // 3e. Full Remote Desktop streaming over Direct TCP
                    var gotTcpFrame = new ManualResetEventSlim(false);
                    using (var remoteSess = new RemoteClientSession(clientCfg))
                    {
                        remoteSess.FrameUpdated += () => gotTcpFrame.Set();
                        remoteSess.ConnectRemote("127.0.0.1", testPort, hostCfg.Pin, QualityPreset.UltraLan);
                        bool frameOk = gotTcpFrame.Wait(4000);
                        var sz = remoteSess.GetCanvasSize();
                        assert("TCP Remote Desktop live frame", frameOk && sz.Width > 0 && sz.Height > 0, sz.Width + "x" + sz.Height);
                    }

                    // 3f. Full Remote Desktop streaming over WebSocket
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

            string reportPath = Path.Combine(AppConfig.AppDataDir, "selftest_last.log");
            File.WriteAllText(reportPath, log.ToString(), Encoding.UTF8);
            return failures == 0 ? 0 : 1;
        }
    }
}
