namespace DomaiNation.Core.Models;

/// <summary>
/// Model domain (Zone) Cloudflare lintas akun yang di-cache secara portabel di data/zones-cache.json.
/// </summary>
public sealed class ZoneInfo
{
    public string ZoneId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Status { get; set; } = "unknown";
    public bool Paused { get; set; }
    public int DevelopmentModeSeconds { get; set; }
    public bool IsDevelopmentMode => DevelopmentModeSeconds > 0;
    public string PlanName { get; set; } = "Free";
    public string SslMode { get; set; } = "full";
    public List<string> NameServers { get; set; } = [];
    public List<string> OriginalNameServers { get; set; } = [];
    public string? CfAccountId { get; set; }
    public string? CfAccountName { get; set; }

    // Metadata keterkaitan ke akun lokal DomaiNation
    public string AccountRecordId { get; set; } = string.Empty;
    public string AccountLabel { get; set; } = string.Empty;
    public string AccountBadgeColor { get; set; } = "#4c8bf5";
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class ZoneSummaryInfo
{
    public ZoneInfo Zone { get; set; } = new();
    public string SslMode { get; set; } = "full";
    public string MinTlsVersion { get; set; } = "1.2";
    public bool UniversalSslEnabled { get; set; }
    public string SecurityLevel { get; set; } = "medium";
    public bool UnderAttackMode => string.Equals(SecurityLevel, "under_attack", StringComparison.OrdinalIgnoreCase);
    public bool BotFightMode { get; set; }
    public bool DevelopmentMode { get; set; }
    public int DevelopmentModeRemainingSeconds { get; set; }
    public int DnsRecordCount { get; set; }
}

public sealed class ZonesCacheFile
{
    public int SchemaVersion { get; set; } = 1;
    public DateTimeOffset? LastSyncedAt { get; set; }
    public List<ZoneInfo> Zones { get; set; } = [];
}

public sealed class SyncZonesSummary
{
    public int AccountsSynced { get; set; }
    public int ZonesTotal { get; set; }
    public List<string> Errors { get; set; } = [];
}
