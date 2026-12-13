using System.Text.Json.Serialization;

namespace DomaiNation.Core.Models;

/// <summary>
/// Representasi akun Cloudflare yang disimpan secara lokal di data/accounts.json
/// dengan token API terenkripsi menggunakan Windows DPAPI.
/// </summary>
public sealed class CloudflareAccountRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Label { get; set; } = string.Empty;

    public string BadgeColor { get; set; } = "#4c8bf5";

    /// <summary>
    /// Token Cloudflare API terenkripsi DPAPI dalam format Base64 (CurrentUser scope).
    /// </summary>
    public string EncryptedTokenBase64 { get; set; } = string.Empty;

    /// <summary>
    /// Token ter-masking untuk tampilan aman di UI (contoh: cf_••••••••••••x92a).
    /// </summary>
    public string TokenHint { get; set; } = string.Empty;

    public string? CfAccountId { get; set; }

    public string? CfAccountName { get; set; }

    public List<CfRemoteAccount> DetectedAccounts { get; set; } = [];

    public string Status { get; set; } = "unknown";

    public string? TokenExpiresOn { get; set; }

    public int ZoneCount { get; set; }

    public DateTimeOffset? LastSyncedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public bool IsActive { get; set; }

    [JsonIgnore]
    public string DisplayAccountId => string.IsNullOrWhiteSpace(CfAccountId) ? "-" : CfAccountId;
}

public sealed class CfRemoteAccount
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
}

public sealed class TokenVerifyResult
{
    public bool IsValid { get; set; }
    public string Status { get; set; } = "invalid";
    public string? TokenId { get; set; }
    public string? ExpiresOn { get; set; }
    public string Message { get; set; } = string.Empty;
    public List<CfRemoteAccount> Accounts { get; set; } = [];
}

public sealed class AccountsStoreFile
{
    public int SchemaVersion { get; set; } = 1;
    public string? ActiveAccountId { get; set; }
    public List<CloudflareAccountRecord> Accounts { get; set; } = [];
}
