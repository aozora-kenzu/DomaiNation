namespace DomaiNation.Core.Models;

/// <summary>
/// Representasi DNS Record Cloudflare lengkap.
/// </summary>
public sealed class DnsRecordInfo
{
    public string Id { get; set; } = string.Empty;
    public string ZoneId { get; set; } = string.Empty;
    public string Type { get; set; } = "A";
    public string Name { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public int Ttl { get; set; } = 1;
    public bool Proxied { get; set; }
    public bool Proxiable { get; set; }
    public int? Priority { get; set; }
    public string Comment { get; set; } = string.Empty;
    public List<string> Tags { get; set; } = [];
    public DateTimeOffset? CreatedOn { get; set; }
    public DateTimeOffset? ModifiedOn { get; set; }

    public string TtlDisplay => Ttl <= 1 ? "Auto" : $"{Ttl}s";

    public string ContentDisplay => Priority.HasValue ? $"[{Priority.Value}] {Content}" : Content;
}

public sealed class DnsRecordUpsertRequest
{
    public string Type { get; set; } = "A";
    public string Name { get; set; } = "@";
    public string Content { get; set; } = string.Empty;
    public int Ttl { get; set; } = 1;
    public bool? Proxied { get; set; }
    public int? Priority { get; set; }
    public string? Comment { get; set; }

    public static bool IsProxiableType(string? recordType) =>
        recordType?.ToUpperInvariant() is "A" or "AAAA" or "CNAME";
}

public sealed class DnsBindImportResult
{
    public int RecordsAdded { get; set; }
    public int TotalRecordsParsed { get; set; }
}

public sealed class DnsJsonExportEnvelope
{
    public string ExportedBy { get; set; } = "DomaiNation";
    public string ZoneName { get; set; } = string.Empty;
    public string ZoneId { get; set; } = string.Empty;
    public DateTimeOffset ExportedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<DnsRecordUpsertRequest> Records { get; set; } = [];
}
