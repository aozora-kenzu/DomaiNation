using DomaiNation.Core.Models;

namespace DomaiNation.Core.Services.Cloudflare;

public interface ICloudflareApiClient
{
    TimeSpan RequestTimeout { get; set; }

    Task<TokenVerifyResult> VerifyTokenAsync(string apiToken, CancellationToken ct = default);
    Task<List<ZoneInfo>> ListZonesAsync(string apiToken, CloudflareAccountRecord account, CancellationToken ct = default);
    Task<ZoneInfo> GetZoneAsync(string apiToken, string zoneId, CloudflareAccountRecord account, CancellationToken ct = default);
    Task<ZoneInfo> CreateZoneAsync(string apiToken, string domainName, string? cfAccountId, CloudflareAccountRecord account, CancellationToken ct = default);
    Task CheckZoneActivationAsync(string apiToken, string zoneId, CancellationToken ct = default);

    Task<List<DnsRecordInfo>> ListDnsRecordsAsync(string apiToken, string zoneId, string? filterType = null, CancellationToken ct = default);
    Task<DnsRecordInfo> CreateDnsRecordAsync(string apiToken, string zoneId, DnsRecordUpsertRequest request, CancellationToken ct = default);
    Task<DnsRecordInfo> UpdateDnsRecordAsync(string apiToken, string zoneId, string recordId, DnsRecordUpsertRequest request, CancellationToken ct = default);
    Task<DnsRecordInfo> SetDnsRecordProxiedAsync(string apiToken, string zoneId, string recordId, bool proxied, CancellationToken ct = default);
    Task DeleteDnsRecordAsync(string apiToken, string zoneId, string recordId, CancellationToken ct = default);
    Task<string> ExportDnsBindAsync(string apiToken, string zoneId, CancellationToken ct = default);
    Task<DnsBindImportResult> ImportDnsBindAsync(string apiToken, string zoneId, string bindContent, bool proxied = false, CancellationToken ct = default);

    Task<ZoneSummaryInfo> GetZoneSummaryAsync(string apiToken, ZoneInfo cachedZone, CloudflareAccountRecord account, CancellationToken ct = default);
    Task<SslSettingsInfo> GetSslSettingsAsync(string apiToken, string zoneId, CancellationToken ct = default);
    Task UpdateSslModeAsync(string apiToken, string zoneId, string mode, CancellationToken ct = default);
    Task UpdateAlwaysUseHttpsAsync(string apiToken, string zoneId, bool enabled, CancellationToken ct = default);
    Task UpdateAutomaticHttpsRewritesAsync(string apiToken, string zoneId, bool enabled, CancellationToken ct = default);
    Task UpdateMinTlsVersionAsync(string apiToken, string zoneId, string version, CancellationToken ct = default);

    Task<CachingSettingsInfo> GetCachingSettingsAsync(string apiToken, string zoneId, CancellationToken ct = default);
    Task SetDevelopmentModeAsync(string apiToken, string zoneId, bool enabled, CancellationToken ct = default);
    Task PurgeEverythingAsync(string apiToken, string zoneId, CancellationToken ct = default);
    Task PurgeUrlsAsync(string apiToken, string zoneId, IReadOnlyList<string> urls, CancellationToken ct = default);

    Task<SecuritySettingsInfo> GetSecuritySettingsAsync(string apiToken, string zoneId, CancellationToken ct = default);
    Task UpdateSecurityLevelAsync(string apiToken, string zoneId, string level, CancellationToken ct = default);
    Task UpdateBotFightModeAsync(string apiToken, string zoneId, bool enabled, CancellationToken ct = default);
    Task<IpAccessRuleInfo> CreateIpAccessRuleAsync(string apiToken, string zoneId, IpAccessRuleCreateRequest request, CancellationToken ct = default);
    Task DeleteIpAccessRuleAsync(string apiToken, string zoneId, string ruleId, CancellationToken ct = default);

    Task<List<RedirectRuleInfo>> ListRedirectRulesAsync(string apiToken, string zoneId, CancellationToken ct = default);
    Task<List<RedirectRuleInfo>> SaveRedirectRulesAsync(string apiToken, string zoneId, IReadOnlyList<RedirectRuleInfo> rules, CancellationToken ct = default);

    Task<List<CloudflareTunnelInfo>> ListTunnelsAsync(string apiToken, string cfAccountId, CloudflareAccountRecord account, CancellationToken ct = default);
    Task<CloudflareTunnelInfo> CreateTunnelAsync(string apiToken, string cfAccountId, string name, CloudflareAccountRecord account, CancellationToken ct = default);
    Task DeleteTunnelAsync(string apiToken, string cfAccountId, string tunnelId, bool forceCleanConnections = false, CancellationToken ct = default);
    Task<string> GetTunnelTokenAsync(string apiToken, string cfAccountId, string tunnelId, CancellationToken ct = default);
    Task<TunnelConfigInfo> GetTunnelConfigAsync(string apiToken, string cfAccountId, string tunnelId, CancellationToken ct = default);
    Task<TunnelConfigInfo> PutTunnelConfigAsync(string apiToken, string cfAccountId, string tunnelId, IReadOnlyList<TunnelIngressRuleInfo> ingress, string fallbackService = "http_status:404", CancellationToken ct = default);
    Task<List<TunnelRouteInfo>> ListTunnelRoutesAsync(string apiToken, string cfAccountId, string? tunnelId = null, CancellationToken ct = default);
    Task<TunnelRouteInfo> CreateTunnelRouteAsync(string apiToken, string cfAccountId, string network, string tunnelId, string? comment = null, CancellationToken ct = default);
    Task DeleteTunnelRouteAsync(string apiToken, string cfAccountId, string routeId, CancellationToken ct = default);
    Task<List<ZeroTrustAccessAppInfo>> ListAccessApplicationsAsync(string apiToken, string cfAccountId, CloudflareAccountRecord account, CancellationToken ct = default);
}
