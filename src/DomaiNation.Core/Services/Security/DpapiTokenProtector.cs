using System.Security.Cryptography;
using System.Text;

namespace DomaiNation.Core.Services.Security;

public interface ITokenProtector
{
    string Protect(string plainToken);
    string Unprotect(string protectedBase64);
}

/// <summary>
/// Enkripsi token Cloudflare API secara lokal menggunakan Windows DPAPI (CurrentUser)
/// sehingga token terikat pada akun Windows aktif tanpa menyimpan master key di Registry.
/// </summary>
public sealed class DpapiTokenProtector : ITokenProtector
{
    private static readonly byte[] AppEntropy = Encoding.UTF8.GetBytes("DomaiNation.Portable.DPAPI.v1::AKZTeam");

    public static string NormalizeRawToken(string rawToken)
    {
        var cleaned = (rawToken ?? string.Empty).Trim();
        if (cleaned.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            cleaned = cleaned[7..].Trim();
        }
        // Hapus newline atau spasi nyasar saat copy-paste token
        cleaned = cleaned.Replace("\r", string.Empty).Replace("\n", string.Empty).Trim();
        return cleaned;
    }

    public string Protect(string plainToken)
    {
        var normalized = NormalizeRawToken(plainToken);
        ArgumentException.ThrowIfNullOrWhiteSpace(normalized);

        var plainBytes = Encoding.UTF8.GetBytes(normalized);
        var encrypted = ProtectedData.Protect(plainBytes, AppEntropy, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(encrypted);
    }

    public string Unprotect(string protectedBase64)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(protectedBase64);

        try
        {
            var encryptedBytes = Convert.FromBase64String(protectedBase64.Trim());
            var plainBytes = ProtectedData.Unprotect(encryptedBytes, AppEntropy, DataProtectionScope.CurrentUser);
            return NormalizeRawToken(Encoding.UTF8.GetString(plainBytes));
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            throw new InvalidOperationException(
                "Unable to decrypt stored Cloudflare API Token (Windows DPAPI is bound to this user/machine). Edit the account and re-enter the API Token.",
                ex);
        }
    }
}
