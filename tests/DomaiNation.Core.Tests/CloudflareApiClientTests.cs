using System.Net;
using System.Text;
using System.Text.Json;
using DomaiNation.Core.Models;
using DomaiNation.Core.Services.Cloudflare;
using DomaiNation.Core.Services.Logging;
using DomaiNation.Core.Services.Storage;
using Xunit;

namespace DomaiNation.Core.Tests;

public sealed class CloudflareApiClientTests
{
    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => handler(request);
    }

    private static HttpResponseMessage JsonResp(string json, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task VerifyTokenAsync_DetectsStatusAndAccounts()
    {
        var handler = new StubHttpMessageHandler(req =>
        {
            Assert.Equal("Bearer", req.Headers.Authorization?.Scheme);
            Assert.Equal("cf_secret_token_9999", req.Headers.Authorization?.Parameter);

            var path = req.RequestUri!.PathAndQuery;
            if (path.EndsWith("/user/tokens/verify", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResp("""{"success":true,"errors":[],"messages":[],"result":{"id":"tok-1","status":"active"}}"""));
            }

            if (path.Contains("/accounts", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResp("""{"success":true,"errors":[],"messages":[],"result":[{"id":"acc-abc","name":"AKZ Cloud"}]}"""));
            }

            return Task.FromResult(JsonResp("""{"success":false,"errors":[{"code":404,"message":"Not found"}]}""", HttpStatusCode.NotFound));
        });

        using var http = new HttpClient(handler);
        var client = new CloudflareApiClient(http);

        var res = await client.VerifyTokenAsync("cf_secret_token_9999");

        Assert.True(res.IsValid);
        Assert.Equal("active", res.Status);
        Assert.Single(res.Accounts);
        Assert.Equal("acc-abc", res.Accounts[0].Id);
        Assert.Equal("AKZ Cloud", res.Accounts[0].Name);
    }

    [Fact]
    public async Task PutTunnelConfigAsync_AppendsCatchAllRuleAutomatically()
    {
        string? capturedBody = null;
        var handler = new StubHttpMessageHandler(async req =>
        {
            capturedBody = await req.Content!.ReadAsStringAsync();
            return JsonResp("""{"success":true,"errors":[],"messages":[],"result":{"version":3}}""");
        });

        using var http = new HttpClient(handler);
        var client = new CloudflareApiClient(http);

        var cfg = await client.PutTunnelConfigAsync("cf_tok_12345678", "acc-1", "tun-1",
        [
            new TunnelIngressRuleInfo { Hostname = "app.example.com", Service = "http://localhost:8080" }
        ]);

        Assert.Equal(3, cfg.Version);
        Assert.NotNull(capturedBody);

        using var doc = JsonDocument.Parse(capturedBody);
        var ingress = doc.RootElement.GetProperty("config").GetProperty("ingress");
        Assert.Equal(2, ingress.GetArrayLength());
        Assert.Equal("app.example.com", ingress[0].GetProperty("hostname").GetString());
        Assert.Equal("http_status:404", ingress[1].GetProperty("service").GetString());
    }

    [Fact]
    public async Task FailedApiCall_ThrowsCloudflareApiExceptionAndMasksTokenInLog()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "DomaiNation.LogTest", Guid.NewGuid().ToString("N"));
        var logger = new ActivityLogService(new PortablePaths(tempDir));

        var handler = new StubHttpMessageHandler(_ =>
            Task.FromResult(JsonResp("""{"success":false,"errors":[{"code":10000,"message":"Authentication error"}]}""", HttpStatusCode.Unauthorized)));

        using var http = new HttpClient(handler);
        var client = new CloudflareApiClient(http, logger);

        const string rawToken = "cf_very_secret_token_4321";
        var ex = await Assert.ThrowsAsync<CloudflareApiException>(() => client.VerifyTokenAsync(rawToken));

        Assert.Equal(401, ex.StatusCode);
        Assert.Contains("Authentication error", ex.Message, StringComparison.Ordinal);

        var logs = logger.GetSnapshot();
        Assert.All(logs, entry => Assert.DoesNotContain(rawToken, entry.Message, StringComparison.Ordinal));

        try { Directory.Delete(tempDir, recursive: true); } catch { }
    }

    [Fact]
    public async Task VerifyTokenAsync_FallsBackToAccountsAndZonesForAccountOwnedTokens()
    {
        var handler = new StubHttpMessageHandler(req =>
        {
            var path = req.RequestUri!.PathAndQuery;
            if (path.EndsWith("/user/tokens/verify", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResp("""{"success":false,"errors":[{"code":1000,"message":"Invalid API Token"}]}""", HttpStatusCode.Unauthorized));
            }

            if (path.Contains("/accounts?per_page", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResp("""{"success":true,"errors":[],"messages":[],"result":[{"id":"acc-owned-1","name":"Org Account"}]}"""));
            }

            if (path.Contains("/accounts/acc-owned-1/tokens/verify", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResp("""{"success":true,"errors":[],"messages":[],"result":{"id":"acctok-1","status":"active"}}"""));
            }

            return Task.FromResult(JsonResp("""{"success":true,"result":[]}"""));
        });

        using var http = new HttpClient(handler);
        var client = new CloudflareApiClient(http);

        // Termasuk uji sanitasi prefix "Bearer " & newline pada token input
        var res = await client.VerifyTokenAsync("  Bearer cf_account_token_5555\r\n");

        Assert.True(res.IsValid);
        Assert.Equal("active", res.Status);
        Assert.Single(res.Accounts);
        Assert.Equal("acc-owned-1", res.Accounts[0].Id);
    }

    [Fact]
    public async Task GetTunnelConfigAsync_HandlesNullResultGracefully()
    {
        var handler = new StubHttpMessageHandler(_ =>
            Task.FromResult(JsonResp("""{"success":true,"errors":[],"messages":[],"result":null}""")));

        using var http = new HttpClient(handler);
        var client = new CloudflareApiClient(http);

        var cfg = await client.GetTunnelConfigAsync("cf_tok_12345678", "acc-1", "tun-empty");

        Assert.Equal("tun-empty", cfg.TunnelId);
        Assert.Empty(cfg.Ingress);
        Assert.Equal("http_status:404", cfg.FallbackService);
    }

    [Fact]
    public async Task CreateDnsRecordAsync_ForcesAutoTtlWhenProxiedIsTrue()
    {
        string? capturedBody = null;
        var handler = new StubHttpMessageHandler(async req =>
        {
            capturedBody = await req.Content!.ReadAsStringAsync();
            return JsonResp("""{"success":true,"result":{"id":"rec-1","type":"A","name":"app.example.com","content":"1.2.3.4","ttl":1,"proxied":true,"proxiable":true}}""");
        });

        using var http = new HttpClient(handler);
        var client = new CloudflareApiClient(http);

        var created = await client.CreateDnsRecordAsync("cf_tok_12345678", "zone-1", new DnsRecordUpsertRequest
        {
            Type = "A",
            Name = "app.example.com",
            Content = "1.2.3.4",
            Ttl = 3600,
            Proxied = true
        });

        Assert.Equal(1, created.Ttl);
        Assert.NotNull(capturedBody);
        using var doc = JsonDocument.Parse(capturedBody);
        Assert.Equal(1, doc.RootElement.GetProperty("ttl").GetInt32());
        Assert.True(doc.RootElement.GetProperty("proxied").GetBoolean());
    }

    [Fact]
    public async Task DeleteDnsRecordAsync_Handles204NoContentWithoutError()
    {
        var handler = new StubHttpMessageHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent)));

        using var http = new HttpClient(handler);
        var client = new CloudflareApiClient(http);

        await client.DeleteDnsRecordAsync("cf_tok_12345678", "zone-1", "rec-1");
    }

    [Fact]
    public async Task GetZoneSummaryAsync_DegradesGracefullyWhenSubPermissionsAreMissing()
    {
        var handler = new StubHttpMessageHandler(req =>
        {
            var path = req.RequestUri!.PathAndQuery;
            if (path.EndsWith("/zones/z-1", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResp("""{"success":true,"result":{"id":"z-1","name":"example.com","status":"active","name_servers":["ns1.cf.com","ns2.cf.com"],"plan":{"name":"Free"}}}"""));
            }

            // Semua sub-endpoint lain mengembalikan 403 Forbidden
            return Task.FromResult(JsonResp("""{"success":false,"errors":[{"code":9109,"message":"Unauthorized to access requested resource"}]}""", HttpStatusCode.Forbidden));
        });

        using var http = new HttpClient(handler);
        var client = new CloudflareApiClient(http);
        var acc = new CloudflareAccountRecord { Id = "a-1", Label = "Main" };
        var cached = new ZoneInfo { ZoneId = "z-1", Name = "example.com", AccountRecordId = "a-1" };

        var summary = await client.GetZoneSummaryAsync("cf_tok_12345678", cached, acc);

        Assert.Equal("example.com", summary.Zone.Name);
        Assert.Equal("active", summary.Zone.Status);
        Assert.Equal(2, summary.Zone.NameServers.Count);
        Assert.Equal(0, summary.DnsRecordCount);
    }

    [Fact]
    public async Task ListRedirectRulesAsync_On403_ThrowsActionablePermissionMessage()
    {
        var handler = new StubHttpMessageHandler(_ =>
            Task.FromResult(JsonResp("""{"success":false,"errors":[{"code":0,"message":"request is not authorized"}]}""", HttpStatusCode.Forbidden)));

        using var http = new HttpClient(handler);
        var client = new CloudflareApiClient(http);

        var ex = await Assert.ThrowsAsync<CloudflareApiException>(() =>
            client.ListRedirectRulesAsync("cf_tok_12345678", "zone-1"));

        Assert.Equal(403, ex.StatusCode);
        Assert.Contains("Single Redirect", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UpdateBotFightModeAsync_On403_ThrowsActionablePermissionMessage()
    {
        var handler = new StubHttpMessageHandler(_ =>
            Task.FromResult(JsonResp("""{"success":false,"errors":[{"code":10000,"message":"Authentication error"}]}""", HttpStatusCode.Forbidden)));

        using var http = new HttpClient(handler);
        var client = new CloudflareApiClient(http);

        var ex = await Assert.ThrowsAsync<CloudflareApiException>(() =>
            client.UpdateBotFightModeAsync("cf_tok_12345678", "zone-1", enabled: true));

        Assert.Equal(403, ex.StatusCode);
        Assert.Contains("Bot Management", ex.Message, StringComparison.Ordinal);
    }
}
