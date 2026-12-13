using DomaiNation.Core.Services.Security;
using Xunit;

namespace DomaiNation.Core.Tests;

public sealed class SecretMaskerAndDpapiTests
{
    [Fact]
    public void MaskToken_PreservesPrefixAndLastFourChars()
    {
        var masked = SecretMasker.MaskToken("cf_live_token_secret_value_x92a");
        Assert.Equal("cf_••••••••••••x92a", masked);
    }

    [Fact]
    public void MaskToken_WithoutPrefix_StillUsesCfMask()
    {
        var masked = SecretMasker.MaskToken("AbCdEfGhIjKlMnOpQrStUvWxYz1234");
        Assert.Equal("cf_••••••••••••1234", masked);
    }

    [Fact]
    public void SanitizeLogText_RedactsBearerCliAndExplicitSecrets()
    {
        const string secret = "mySuperSecretToken9876";
        var raw = $"Authorization: Bearer {secret} | cloudflared run --token {secret} | raw={secret}";

        var sanitized = SecretMasker.SanitizeLogText(raw, secret);

        Assert.DoesNotContain(secret, sanitized, StringComparison.Ordinal);
        Assert.Contains("9876", sanitized, StringComparison.Ordinal);
    }

    [Fact]
    public void DpapiTokenProtector_RoundTripEncryptsAndDecryptsToken()
    {
        var protector = new DpapiTokenProtector();
        const string original = "cf_test_token_1234567890_abcdef";

        var protectedBase64 = protector.Protect(original);
        Assert.NotEqual(original, protectedBase64);
        Assert.DoesNotContain(original, protectedBase64, StringComparison.Ordinal);

        var restored = protector.Unprotect(protectedBase64);
        Assert.Equal(original, restored);
    }
}
