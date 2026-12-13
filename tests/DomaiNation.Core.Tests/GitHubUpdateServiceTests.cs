using DomaiNation.Core.Services.Update;
using Xunit;

namespace DomaiNation.Core.Tests;

public sealed class GitHubUpdateServiceTests
{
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
}
