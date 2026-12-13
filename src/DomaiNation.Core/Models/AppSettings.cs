namespace DomaiNation.Core.Models;

public sealed class AppSettings
{
    public int SchemaVersion { get; set; } = 1;
    public string CloudflaredPath { get; set; } = string.Empty;
    public int AutoRefreshIntervalSeconds { get; set; } = 0; // 0 = manual
    public bool CheckUpdatesOnStartup { get; set; } = true;
    public bool AutoSyncOnStartup { get; set; } = false;
    public int ApiTimeoutSeconds { get; set; } = 25;
    public string? LastSelectedZoneId { get; set; }
}

public sealed class WindowStateData
{
    public double Width { get; set; } = 1360;
    public double Height { get; set; } = 840;
    public int? X { get; set; }
    public int? Y { get; set; }
    public bool IsMaximized { get; set; }
    public bool SidebarCollapsed { get; set; }
    public bool InspectorVisible { get; set; }
    public bool LogDrawerVisible { get; set; }
    public bool TreeWorkspaceExpanded { get; set; } = true;
    public bool TreeActiveDomainExpanded { get; set; } = true;
    public bool TreeSystemExpanded { get; set; } = true;
}

public enum ActivityLogLevel
{
    Info,
    Ok,
    Warn,
    Error,
    Cmd
}

public sealed class ActivityLogEntry
{
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.Now;
    public ActivityLogLevel Level { get; set; } = ActivityLogLevel.Info;
    public string Source { get; set; } = "App";
    public string Message { get; set; } = string.Empty;

    public string TimestampText => Timestamp.ToString("HH:mm:ss");
    public string LevelTag => Level.ToString().ToUpperInvariant();
    public string FormattedLine => $"[{TimestampText}] [{LevelTag,-5}] [{Source}] {Message}";
}

public sealed class UpdateCheckResult
{
    public bool IsUpdateAvailable { get; set; }
    public string CurrentVersion { get; set; } = "1.0.0";
    public string LatestVersion { get; set; } = "1.0.0";
    public string? ReleaseTag { get; set; }
    public string? ReleaseNotes { get; set; }
    public string? ReleaseUrl { get; set; }
    public string? AssetDownloadUrl { get; set; }
    public string? AssetFileName { get; set; }
    public string? Sha256DownloadUrl { get; set; }
    public string? ErrorMessage { get; set; }
}

public sealed class UpdateProgressInfo
{
    public string Stage { get; set; } = string.Empty;
    public double Percent { get; set; }
}
