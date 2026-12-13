using DomaiNation.Core.Services.Tunnel;
using Xunit;

namespace DomaiNation.Core.Tests;

public sealed class LocalCloudflaredRunnerTests
{
    [Fact]
    public void BuildStartInfo_PassesTunnelTokenViaEnvironmentVariableNotCliArgs()
    {
        const string secretToken = "eyJhIjoiMTIzNDU2Nzg5MCIsInQiOiJ0dW5uZWwtc2VjcmV0In0=";

        var psi = LocalCloudflaredRunner.BuildStartInfo("cloudflared.exe", $"  {secretToken}  ");

        Assert.Equal(["tunnel", "--no-autoupdate", "run"], psi.ArgumentList);
        Assert.DoesNotContain(psi.ArgumentList, arg => arg.Contains(secretToken, StringComparison.Ordinal));
        Assert.DoesNotContain("--token", psi.ArgumentList);
        Assert.True(psi.Environment.TryGetValue("TUNNEL_TOKEN", out var envVal));
        Assert.Equal(secretToken, envVal);
    }
}
