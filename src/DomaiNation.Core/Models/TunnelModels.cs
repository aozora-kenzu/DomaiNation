using System.Text.Json;

namespace DomaiNation.Core.Models;

public sealed class TunnelConnectionInfo
{
    public string Id { get; set; } = string.Empty;
    public string ColoName { get; set; } = "-";
    public bool IsPendingReconnect { get; set; }
    public string OriginIp { get; set; } = "-";
    public string OpenedAt { get; set; } = string.Empty;
    public string ClientId { get; set; } = string.Empty;
    public string ClientVersion { get; set; } = "-";
}

public sealed class CloudflareTunnelInfo
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Status { get; set; } = "inactive";
    public string ConfigSource { get; set; } = "cloudflare";
    public bool RemoteConfig { get; set; } = true;
    public string? CreatedAt { get; set; }
    public string? ConnsActiveAt { get; set; }
    public List<TunnelConnectionInfo> Connections { get; set; } = [];

    // Metadata keterkaitan ke akun lokal
    public string AccountRecordId { get; set; } = string.Empty;
    public string AccountLabel { get; set; } = string.Empty;
    public string AccountBadgeColor { get; set; } = "#4c8bf5";
    public string CfAccountId { get; set; } = string.Empty;

    public int ConnectorCount => Connections.Count;

    public string ConnectorsSummary
    {
        get
        {
            if (Connections.Count == 0) return "0 active";
            var colos = Connections
                .Select(c => c.ColoName)
                .Where(c => !string.IsNullOrWhiteSpace(c) && c != "-")
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            return colos.Count > 0 ? $"{Connections.Count} ({string.Join(", ", colos)})" : $"{Connections.Count} active";
        }
    }
}

public sealed class TunnelOriginRequestInfo
{
    public bool NoTlsVerify { get; set; }
    public string? HttpHostHeader { get; set; }
    public string? OriginServerName { get; set; }
    public Dictionary<string, JsonElement>? AdditionalProperties { get; set; }

    public bool HasAnySetting =>
        NoTlsVerify ||
        !string.IsNullOrWhiteSpace(HttpHostHeader) ||
        !string.IsNullOrWhiteSpace(OriginServerName) ||
        (AdditionalProperties is { Count: > 0 });

    public TunnelOriginRequestInfo Clone() => new()
    {
        NoTlsVerify = NoTlsVerify,
        HttpHostHeader = HttpHostHeader,
        OriginServerName = OriginServerName,
        AdditionalProperties = AdditionalProperties is { Count: > 0 }
            ? AdditionalProperties.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.Ordinal)
            : null
    };
}

public sealed class TunnelIngressRuleInfo
{
    public string Hostname { get; set; } = string.Empty;
    public string? Path { get; set; }
    public string Service { get; set; } = "http://localhost:8080";
    public TunnelOriginRequestInfo? OriginRequest { get; set; }

    public string DisplayUrl => string.IsNullOrWhiteSpace(Path) ? $"https://{Hostname}" : $"https://{Hostname}{Path}";
}

public sealed class TunnelConfigInfo
{
    public string TunnelId { get; set; } = string.Empty;
    public int Version { get; set; }
    public List<TunnelIngressRuleInfo> Ingress { get; set; } = [];
    public string FallbackService { get; set; } = "http_status:404";
}

public sealed class TunnelRouteInfo
{
    public string Id { get; set; } = string.Empty;
    public string Network { get; set; } = string.Empty;
    public string TunnelId { get; set; } = string.Empty;
    public string? TunnelName { get; set; }
    public string Comment { get; set; } = string.Empty;
    public string? VirtualNetworkId { get; set; }
    public string CreatedAt { get; set; } = string.Empty;
}

public sealed class ZeroTrustAccessAppInfo
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Domain { get; set; } = string.Empty;
    public string Type { get; set; } = "self_hosted";
    public string SessionDuration { get; set; } = "24h";
    public int PolicyCount { get; set; }
    public string AccountLabel { get; set; } = string.Empty;
    public string AccountBadgeColor { get; set; } = "#4c8bf5";
}

public sealed class LocalTunnelProcessStatus
{
    public bool IsRunning { get; set; }
    public string? TunnelId { get; set; }
    public string? TunnelName { get; set; }
    public int? ProcessId { get; set; }
    public string? ExecutablePath { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
}
