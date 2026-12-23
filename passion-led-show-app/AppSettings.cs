using System.Text.Json;

namespace PassionLedShow;

public sealed class AppSettings
{
    public int Port { get; set; } = 5890;
    public int MonitorIndex { get; set; } = 0;
    /// <summary>lite | ultra | full</summary>
    public string PerfMode { get; set; } = "lite";
    public bool StartFullscreen { get; set; } = true;
    public bool HardwareAcceleration { get; set; } = true;
    public bool AutoSyncCloud { get; set; } = true;
    public bool AlwaysOnTop { get; set; } = false;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static string GetSettingsPath(string dataDir) => Path.Combine(dataDir, "app_settings.json");

    public static AppSettings Load(string dataDir)
    {
        try
        {
            var path = GetSettingsPath(dataDir);
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                var parsed = JsonSerializer.Deserialize<AppSettings>(json, JsonOpts);
                if (parsed is not null)
                {
                    if (parsed.Port < 1024 || parsed.Port > 65535) parsed.Port = 5890;
                    if (parsed.PerfMode is not ("lite" or "ultra" or "full")) parsed.PerfMode = "lite";
                    return parsed;
                }
            }
        }
        catch { }

        return new AppSettings();
    }

    public void Save(string dataDir)
    {
        try
        {
            Directory.CreateDirectory(dataDir);
            var path = GetSettingsPath(dataDir);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOpts));
            File.Move(tmp, path, overwrite: true);
        }
        catch { }
    }
}
