using System.Text.RegularExpressions;

namespace DomaiNation.Core.Services.Security;

/// <summary>
/// Utilitas masking token API Cloudflare dan sanitasi pesan log
/// agar kredensial sensitif tidak pernah tampil utuh di UI maupun file log.
/// </summary>
public static partial class SecretMasker
{
    [GeneratedRegex(@"(?i)(Bearer\s+)([A-Za-z0-9_\-\.=]{8,})", RegexOptions.Compiled)]
    private static partial Regex BearerTokenRegex();

    [GeneratedRegex(@"(?i)(--token\s+)([A-Za-z0-9_\-\.=+/]{8,})", RegexOptions.Compiled)]
    private static partial Regex CliTokenRegex();

    /// <summary>
    /// Mengubah token mentah menjadi format ter-masking seperti cf_••••••••••••x92a.
    /// </summary>
    public static string MaskToken(string? rawToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return "cf_••••••••••••";
        }

        var trimmed = rawToken.Trim();
        if (trimmed.Length <= 8)
        {
            return "cf_••••••••";
        }

        var tail = trimmed[^4..];
        var prefix = trimmed.StartsWith("cf_", StringComparison.OrdinalIgnoreCase)
            ? trimmed[..3]
            : "cf_";

        return $"{prefix}••••••••••••{tail}";
    }

    /// <summary>
    /// Menyensor header Bearer token, argumen --token, dan token eksplisit pada teks log.
    /// </summary>
    public static string SanitizeLogText(string? text, string? knownSecret = null)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var result = text;

        if (!string.IsNullOrWhiteSpace(knownSecret) && knownSecret.Length >= 8)
        {
            result = result.Replace(knownSecret, MaskToken(knownSecret), StringComparison.Ordinal);
        }

        result = BearerTokenRegex().Replace(result, m => $"{m.Groups[1].Value}{MaskToken(m.Groups[2].Value)}");
        result = CliTokenRegex().Replace(result, m => $"{m.Groups[1].Value}{MaskToken(m.Groups[2].Value)}");

        return result;
    }
}
