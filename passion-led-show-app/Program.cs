using System.Windows.Forms;

namespace PassionLedShow;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(true, "PassionStar_LedShow_Lite_SingleInstance_v1", out var isNew);
        if (!isNew)
        {
            MessageBox.Show(
                "PassionLedShow đang chạy sẵn rồi! Hãy nhìn góc dưới bên phải thanh Taskbar (khay hệ thống) hoặc bấm F2 trên màn hình chiếu.",
                "PassionLedShow",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();

        var baseDir = AppContext.BaseDirectory;
        var wwwrootDir = Path.Combine(baseDir, "wwwroot");
        var dataDir = Path.Combine(baseDir, "data");
        Directory.CreateDirectory(dataDir);

        var settings = AppSettings.Load(dataDir);
        settings.Save(dataDir);

        var store = new ConfigStore(dataDir);
        using var hub = new WebSocketHub();
        using var imageCache = new ImageCacheService(dataDir);
        using var cloudSync = new CloudSyncService(store, hub, settings);

        LanServer? server = null;
        try
        {
            server = new LanServer(wwwrootDir, settings.Port, store, hub, cloudSync, imageCache, settings);
            server.StartAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Không thể khởi động máy chủ nội bộ ở cổng {settings.Port} (có thể cổng đang bận).\n\nChi tiết: {ex.Message}",
                "PassionLedShow — Lỗi cổng LAN",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return;
        }

        cloudSync.Start();

        try
        {
            using var form = new MainForm(server, store, hub, cloudSync, imageCache, settings, dataDir);
            Application.Run(form);
        }
        finally
        {
            server.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }
}
