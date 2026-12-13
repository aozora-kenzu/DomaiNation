namespace DomaiNation.Core.Services.Storage;

/// <summary>
/// Menyediakan jalur portabel terpusat relatif terhadap lokasi eksekusi DomaiNation.exe (./data).
/// Tidak pernah menggunakan Windows Registry atau %AppData%.
/// </summary>
public sealed class PortablePaths
{
    public string BaseDirectory { get; }
    public string DataDirectory { get; }
    public string LogsDirectory { get; }
    public string BinDirectory { get; }
    public string UpdatesDirectory { get; }
    public string ExportsDirectory { get; }

    public string AccountsFilePath => Path.Combine(DataDirectory, "accounts.json");
    public string ZonesCacheFilePath => Path.Combine(DataDirectory, "zones-cache.json");
    public string SettingsFilePath => Path.Combine(DataDirectory, "settings.json");
    public string WindowStateFilePath => Path.Combine(DataDirectory, "window-state.json");
    public string MainLogFilePath => Path.Combine(LogsDirectory, "domaination.log");
    public string PortableCloudflaredPath => Path.Combine(BinDirectory, "cloudflared.exe");

    public PortablePaths(string? customBaseDirectory = null)
    {
        BaseDirectory = string.IsNullOrWhiteSpace(customBaseDirectory)
            ? AppContext.BaseDirectory
            : customBaseDirectory;

        DataDirectory = Path.Combine(BaseDirectory, "data");
        LogsDirectory = Path.Combine(DataDirectory, "logs");
        BinDirectory = Path.Combine(DataDirectory, "bin");
        UpdatesDirectory = Path.Combine(DataDirectory, "updates");
        ExportsDirectory = Path.Combine(DataDirectory, "exports");
    }

    public void EnsureDirectories()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(LogsDirectory);
        Directory.CreateDirectory(BinDirectory);
        Directory.CreateDirectory(UpdatesDirectory);
        Directory.CreateDirectory(ExportsDirectory);
    }
}
