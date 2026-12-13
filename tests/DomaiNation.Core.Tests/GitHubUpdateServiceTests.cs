using System.Net;
using System.Text;
using DomaiNation.Core.Models;
using DomaiNation.Core.Services.Storage;
using DomaiNation.Core.Services.Update;
using Xunit;

namespace DomaiNation.Core.Tests;

public sealed class GitHubUpdateServiceTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> fn) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(fn(request));
    }

    [Theory]
    [InlineData("v1.0.1", "1.0.0", true)]
    [InlineData("v2.0.0", "1.9.9", true)]
    [InlineData("v1.0.0", "1.0.0", false)]
    [InlineData("1.0.0", "1.2.0", false)]
    public void IsNewerVersion_ComparesSemVerCorrectly(string candidate, string current, bool expected)
    {
        Assert.Equal(expected, GitHubUpdateService.IsNewerVersion(candidate, current));
    }

    [Fact]
    public void ParseSha256Hash_ExtractsValid64HexChars()
    {
        const string hash = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";
        var parsed = GitHubUpdateService.ParseSha256Hash($"{hash}  DomaiNation.exe\r\n");

        Assert.Equal(hash, parsed);
        Assert.Null(GitHubUpdateService.ParseSha256Hash("not-a-hash"));
    }

    [Fact]
    public async Task ComputeFileSha256Async_MatchesKnownEmptyFileHash()
    {
        var tmp = Path.GetTempFileName();
        try
        {
            var actual = await GitHubUpdateService.ComputeFileSha256Async(tmp);
            Assert.Equal("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", actual);
        }
        finally
        {
            File.Delete(tmp);
        }
    }

    [Fact]
    public async Task CheckForUpdateAsync_PrefersVerifiedZipWhenExeChecksumIsMissing()
    {
        const string json = """
            {
              "tag_name": "v1.0.1",
              "html_url": "https://example.test/releases/tag/v1.0.1",
              "body": "Bug fixes",
              "assets": [
                { "name": "DomaiNation.exe", "browser_download_url": "https://example.test/DomaiNation.exe" },
                { "name": "DomaiNation-v1.0.1-win-x64-portable.zip", "browser_download_url": "https://example.test/portable.zip" },
                { "name": "DomaiNation-v1.0.1-win-x64-portable.zip.sha256", "browser_download_url": "https://example.test/portable.zip.sha256" }
              ]
            }
            """;

        using var http = new HttpClient(new StubHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") }));
        var svc = new GitHubUpdateService(http, new PortablePaths(Path.GetTempPath()));

        var res = await svc.CheckForUpdateAsync("1.0.0");

        Assert.True(res.IsUpdateAvailable);
        Assert.Equal("DomaiNation-v1.0.1-win-x64-portable.zip", res.AssetFileName);
        Assert.Equal("https://example.test/portable.zip.sha256", res.Sha256DownloadUrl);
    }

    [Fact]
    public async Task DownloadAndVerifyUpdateAsync_RejectsPathTraversalAssetName()
    {
        using var http = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        var svc = new GitHubUpdateService(http, new PortablePaths(Path.GetTempPath()));

        var badRelease = new UpdateCheckResult
        {
            LatestVersion = "1.0.1",
            AssetFileName = "..\\..\\evil.exe",
            AssetDownloadUrl = "https://example.test/evil.exe",
            Sha256DownloadUrl = "https://example.test/evil.exe.sha256"
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.DownloadAndVerifyUpdateAsync(badRelease));
    }
}
