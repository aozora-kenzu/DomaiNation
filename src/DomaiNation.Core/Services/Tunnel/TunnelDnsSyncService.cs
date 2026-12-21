using DomaiNation.Core.Models;
using DomaiNation.Core.Services.Cloudflare;
using DomaiNation.Core.Services.Logging;

namespace DomaiNation.Core.Services.Tunnel;

public sealed class TunnelDnsSyncResult
{
    public string SummaryNote { get; set; } = string.Empty;
    public bool HasPartialFailure { get; set; }
    public string? WarningMessage { get; set; }
    public bool HasConflictingCname { get; set; }
    public string? ConflictingRecordId { get; set; }
    public string? ConflictingRecordTarget { get; set; }
}

/// <summary>
/// Layanan sinkronisasi dan cleanup DNS CNAME untuk Cloudflare Tunnel Public Hostnames.
/// </summary>
public static class TunnelDnsSyncService
{
    public const string ManagedCommentPrefix = "Managed by DomaiNation Tunnel";

    public static bool IsManagedTunnelCname(DnsRecordInfo record, string tunnelId)
    {
        if (!record.Type.Equals("CNAME", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var expectedTarget = $"{tunnelId}.cfargotunnel.com";
        var actualTarget = record.Content.Trim().TrimEnd('.');
        if (!actualTarget.Equals(expectedTarget, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return record.Comment.Trim().StartsWith(ManagedCommentPrefix, StringComparison.OrdinalIgnoreCase);
    }

    public static ZoneInfo? FindMatchingZone(IReadOnlyList<ZoneInfo> zones, string accountRecordId, string hostname)
    {
        var normalizedHost = hostname.Trim().TrimEnd('.');
        return zones
            .Where(z => z.AccountRecordId.Equals(accountRecordId, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(z => z.Name.Length)
            .FirstOrDefault(z => normalizedHost.Equals(z.Name, StringComparison.OrdinalIgnoreCase) ||
                                 normalizedHost.EndsWith("." + z.Name, StringComparison.OrdinalIgnoreCase));
    }

    public static async Task<TunnelDnsSyncResult> SyncHostnameCnameAsync(
        ICloudflareApiClient cf,
        string token,
        IReadOnlyList<ZoneInfo> zones,
        CloudflareTunnelInfo tunnel,
        string newHost,
        string? previousHost = null,
        bool remainingUsesPreviousHost = false,
        ActivityLogService? logger = null,
        CancellationToken ct = default,
        bool allowOverwriteConflictingCname = false)
    {
        var result = new TunnelDnsSyncResult();
        var notes = new List<string>();
        var warnings = new List<string>();

        var matchingZone = FindMatchingZone(zones, tunnel.AccountRecordId, newHost);
        if (matchingZone is not null)
        {
            try
            {
                var cnameTarget = $"{tunnel.Id}.cfargotunnel.com";
                var existingDns = await cf.ListDnsRecordsAsync(token, matchingZone.ZoneId, ct: ct).ConfigureAwait(false);
                var existingRec = existingDns.FirstOrDefault(r => r.Name.Equals(newHost, StringComparison.OrdinalIgnoreCase));

                var dnsReq = new DnsRecordUpsertRequest
                {
                    Type = "CNAME",
                    Name = newHost,
                    Content = cnameTarget,
                    Ttl = 1,
                    Proxied = true,
                    Comment = $"{ManagedCommentPrefix} ({tunnel.Name})"
                };

                if (existingRec is not null && existingRec.Type.Equals("CNAME", StringComparison.OrdinalIgnoreCase))
                {
                    var actualTarget = existingRec.Content.Trim().TrimEnd('.');
                    var pointsToThisTunnel = actualTarget.Equals(cnameTarget, StringComparison.OrdinalIgnoreCase);

                    if (pointsToThisTunnel || allowOverwriteConflictingCname)
                    {
                        await cf.UpdateDnsRecordAsync(token, matchingZone.ZoneId, existingRec.Id, dnsReq, ct).ConfigureAwait(false);
                        notes.Add(" + DNS CNAME updated");
                    }
                    else
                    {
                        result.HasPartialFailure = true;
                        result.HasConflictingCname = true;
                        result.ConflictingRecordId = existingRec.Id;
                        result.ConflictingRecordTarget = actualTarget;
                        notes.Add($" (DNS skipped: existing CNAME points to {actualTarget})");
                        warnings.Add($"Existing CNAME for {newHost} points to '{actualTarget}'. Confirm takeover to overwrite it.");
                        logger?.Warn("Tunnels", $"Skipped CNAME sync for {newHost} because an existing CNAME points to '{actualTarget}' instead of '{cnameTarget}'.");
                    }
                }
                else if (existingRec is null)
                {
                    await cf.CreateDnsRecordAsync(token, matchingZone.ZoneId, dnsReq, ct).ConfigureAwait(false);
                    notes.Add(" + DNS CNAME created");
                }
                else
                {
                    result.HasPartialFailure = true;
                    notes.Add($" (DNS skipped: existing {existingRec.Type} record conflicts)");
                    warnings.Add($"Existing {existingRec.Type} record conflicts with {newHost}.");
                    logger?.Warn("Tunnels", $"Skipped CNAME sync for {newHost} because an existing {existingRec.Type} record already exists.");
                }
            }
            catch (Exception ex)
            {
                result.HasPartialFailure = true;
                notes.Add(" (DNS CNAME sync failed)");
                warnings.Add(ex.Message);
                logger?.Warn("Tunnels", $"Ingress saved, but DNS CNAME sync failed for {newHost}: {ex.Message}");
            }
        }

        if (!string.IsNullOrWhiteSpace(previousHost) &&
            !previousHost.Equals(newHost, StringComparison.OrdinalIgnoreCase) &&
            !remainingUsesPreviousHost)
        {
            var cleanup = await CleanupDeletedHostnameCnameAsync(
                cf,
                token,
                zones,
                tunnel,
                previousHost,
                remainingUsesDeletedHost: false,
                logger,
                ct).ConfigureAwait(false);

            if (!string.IsNullOrEmpty(cleanup.SummaryNote))
            {
                notes.Add(cleanup.SummaryNote);
            }

            if (cleanup.HasPartialFailure)
            {
                result.HasPartialFailure = true;
                if (!string.IsNullOrWhiteSpace(cleanup.WarningMessage))
                {
                    warnings.Add(cleanup.WarningMessage);
                }
            }
        }

        result.SummaryNote = string.Concat(notes);
        if (warnings.Count > 0)
        {
            result.WarningMessage = string.Join(" ", warnings);
        }

        return result;
    }

    public static async Task<TunnelDnsSyncResult> CleanupDeletedHostnameCnameAsync(
        ICloudflareApiClient cf,
        string token,
        IReadOnlyList<ZoneInfo> zones,
        CloudflareTunnelInfo tunnel,
        string deletedHost,
        bool remainingUsesDeletedHost = false,
        ActivityLogService? logger = null,
        CancellationToken ct = default)
    {
        var result = new TunnelDnsSyncResult();
        if (remainingUsesDeletedHost || string.IsNullOrWhiteSpace(deletedHost))
        {
            return result;
        }

        var matchingZone = FindMatchingZone(zones, tunnel.AccountRecordId, deletedHost);
        if (matchingZone is null)
        {
            return result;
        }

        try
        {
            var existingDns = await cf.ListDnsRecordsAsync(token, matchingZone.ZoneId, ct: ct).ConfigureAwait(false);
            var staleRecords = existingDns
                .Where(r => r.Name.Equals(deletedHost, StringComparison.OrdinalIgnoreCase) &&
                            IsManagedTunnelCname(r, tunnel.Id))
                .ToList();

            if (staleRecords.Count == 0)
            {
                return result;
            }

            foreach (var rec in staleRecords)
            {
                await cf.DeleteDnsRecordAsync(token, matchingZone.ZoneId, rec.Id, ct).ConfigureAwait(false);
            }

            result.SummaryNote = $" + old DNS CNAME removed ({deletedHost})";
        }
        catch (Exception ex)
        {
            result.HasPartialFailure = true;
            result.WarningMessage = ex.Message;
            result.SummaryNote = $" (DNS CNAME cleanup failed for {deletedHost})";
            logger?.Warn("Tunnels", $"Tunnel ingress updated, but failed cleaning up managed CNAME {deletedHost}: {ex.Message}");
        }

        return result;
    }
}
