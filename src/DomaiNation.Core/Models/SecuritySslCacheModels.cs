namespace DomaiNation.Core.Models;

public sealed class SslSettingsInfo
{
    public string Mode { get; set; } = "full";
    public bool AlwaysUseHttps { get; set; }
    public bool AutomaticHttpsRewrites { get; set; }
    public string MinTlsVersion { get; set; } = "1.2";
    public bool UniversalSslEnabled { get; set; }
    public List<CertificatePackInfo> Certificates { get; set; } = [];
}

public sealed class CertificatePackInfo
{
    public string Id { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public List<string> Hosts { get; set; } = [];
    public int? ValidityDays { get; set; }
    public string? ExpiresOn { get; set; }

    public string HostsDisplay => Hosts.Count == 0 ? "-" : string.Join(", ", Hosts);
}

public sealed class CachingSettingsInfo
{
    public bool DevelopmentMode { get; set; }
    public int DevelopmentModeTimeRemaining { get; set; }
    public int MinutesRemaining => Math.Max(0, (int)Math.Round(DevelopmentModeTimeRemaining / 60.0));
}

public sealed class SecuritySettingsInfo
{
    public string SecurityLevel { get; set; } = "medium";
    public bool UnderAttackMode => string.Equals(SecurityLevel, "under_attack", StringComparison.OrdinalIgnoreCase);
    public bool BotFightMode { get; set; }
    public List<IpAccessRuleInfo> IpRules { get; set; } = [];
}

public sealed class IpAccessRuleInfo
{
    public string Id { get; set; } = string.Empty;
    public string Mode { get; set; } = "block";
    public string Target { get; set; } = "ip";
    public string Value { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public string? CreatedOn { get; set; }
}

public sealed class IpAccessRuleCreateRequest
{
    public string Mode { get; set; } = "block";
    public string Target { get; set; } = "ip";
    public string Value { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
}
