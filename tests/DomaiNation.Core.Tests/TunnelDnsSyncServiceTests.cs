using System.Net;
using System.Text;
using DomaiNation.Core.Models;
using DomaiNation.Core.Services.Cloudflare;
using DomaiNation.Core.Services.Tunnel;
using Xunit;

namespace DomaiNation.Core.Tests;

public sealed class TunnelDnsSyncServiceTests
{
    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(handler(request));
    }

    private static HttpResponseMessage JsonResp(string json, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static CloudflareTunnelInfo CreateTunnel() => new()
    {
        Id = "tun-123",
        Name = "edge-tun",
        AccountRecordId = "acc-1"
    };

    private static List<ZoneInfo> CreateZones() =>
    [
        new() { ZoneId = "z-1", Name = "example.com", AccountRecordId = "acc-1" }
    ];

    [Fact]
    public async Task SyncHostnameCnameAsync_CreatesNewCnameAndDeletesPreviousManagedCname()
    {
        var calls = new List<string>();
        var handler = new StubHttpMessageHandler(req =>
        {
            var path = req.RequestUri!.PathAndQuery;
            calls.Add($"{req.Method.Method} {path}");

            if (req.Method == HttpMethod.Get && path.Contains("/dns_records", StringComparison.Ordinal))
            {
                return JsonResp("""
                {
                  "success": true,
                  "result_info": { "page": 1, "total_pages": 1 },
                  "result": [
                    {
                      "id": "rec-old",
                      "type": "CNAME",
                      "name": "old.example.com",
                      "content": "tun-123.cfargotunnel.com",
                      "comment": "Managed by DomaiNation Tunnel (edge-tun)"
                    }
                  ]
                }
                """);
            }

            if (req.Method == HttpMethod.Post && path.EndsWith("/dns_records", StringComparison.Ordinal))
            {
                return JsonResp("""{"success":true,"result":{"id":"rec-new","type":"CNAME","name":"new.example.com","content":"tun-123.cfargotunnel.com"}}""");
            }

            if (req.Method == HttpMethod.Delete && path.EndsWith("/dns_records/rec-old", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            return JsonResp("""{"success":true,"result":{}}""");
        });

        using var http = new HttpClient(handler);
        var cf = new CloudflareApiClient(http);

        var result = await TunnelDnsSyncService.SyncHostnameCnameAsync(
            cf,
            "cf_tok_12345678",
            CreateZones(),
            CreateTunnel(),
            newHost: "new.example.com",
            previousHost: "old.example.com",
            remainingUsesPreviousHost: false);

        Assert.False(result.HasPartialFailure);
        Assert.Contains("created", result.SummaryNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("removed", result.SummaryNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(calls, c => c.StartsWith("POST ", StringComparison.Ordinal));
        Assert.Contains(calls, c => c == "DELETE /client/v4/zones/z-1/dns_records/rec-old");
    }

    [Fact]
    public async Task CleanupDeletedHostnameCnameAsync_DeletesOnlyManagedCnameAndSkipsWhenStillUsed()
    {
        var deletedIds = new List<string>();
        var handler = new StubHttpMessageHandler(req =>
        {
            var path = req.RequestUri!.PathAndQuery;
            if (req.Method == HttpMethod.Get)
            {
                return JsonResp("""
                {
                  "success": true,
                  "result_info": { "page": 1, "total_pages": 1 },
                  "result": [
                    {
                      "id": "rec-managed",
                      "type": "CNAME",
                      "name": "app.example.com",
                      "content": "tun-123.cfargotunnel.com",
                      "comment": "Managed by DomaiNation Tunnel (edge-tun)"
                    },
                    {
                      "id": "rec-manual",
                      "type": "CNAME",
                      "name": "manual.example.com",
                      "content": "tun-123.cfargotunnel.com",
                      "comment": "Custom manual record"
                    }
                  ]
                }
                """);
            }

            if (req.Method == HttpMethod.Delete)
            {
                deletedIds.Add(path.Split('/').Last());
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            return JsonResp("""{"success":true,"result":{}}""");
        });

        using var http = new HttpClient(handler);
        var cf = new CloudflareApiClient(http);

        // Masih dipakai oleh rule lain -> tidak dihapus
        var skipped = await TunnelDnsSyncService.CleanupDeletedHostnameCnameAsync(
            cf, "cf_tok_12345678", CreateZones(), CreateTunnel(), "app.example.com", remainingUsesDeletedHost: true);
        Assert.Empty(deletedIds);
        Assert.Equal(string.Empty, skipped.SummaryNote);

        // Bukan record managed DomaiNation -> tidak dihapus
        await TunnelDnsSyncService.CleanupDeletedHostnameCnameAsync(
            cf, "cf_tok_12345678", CreateZones(), CreateTunnel(), "manual.example.com", remainingUsesDeletedHost: false);
        Assert.Empty(deletedIds);

        // Record managed DomaiNation -> dihapus
        var removed = await TunnelDnsSyncService.CleanupDeletedHostnameCnameAsync(
            cf, "cf_tok_12345678", CreateZones(), CreateTunnel(), "app.example.com", remainingUsesDeletedHost: false);
        Assert.Single(deletedIds);
        Assert.Equal("rec-managed", deletedIds[0]);
        Assert.False(removed.HasPartialFailure);
    }

    [Fact]
    public async Task SyncHostnameCnameAsync_ReportsPartialFailureWhenDnsApiFails()
    {
        var handler = new StubHttpMessageHandler(_ =>
            JsonResp("""{"success":false,"errors":[{"code":9109,"message":"DNS permission missing"}]}""", HttpStatusCode.Forbidden));

        using var http = new HttpClient(handler);
        var cf = new CloudflareApiClient(http);

        var result = await TunnelDnsSyncService.SyncHostnameCnameAsync(
            cf,
            "cf_tok_12345678",
            CreateZones(),
            CreateTunnel(),
            newHost: "fail.example.com");

        Assert.True(result.HasPartialFailure);
        Assert.Contains("failed", result.SummaryNote, StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(result.WarningMessage));
    }

    [Fact]
    public async Task SyncHostnameCnameAsync_SkipsConflictingExternalCnameUnlessTakeoverApproved()
    {
        var calls = new List<string>();
        var handler = new StubHttpMessageHandler(req =>
        {
            var path = req.RequestUri!.PathAndQuery;
            calls.Add($"{req.Method.Method} {path}");

            if (req.Method == HttpMethod.Get && path.Contains("/dns_records", StringComparison.Ordinal))
            {
                return JsonResp("""
                {
                  "success": true,
                  "result_info": { "page": 1, "total_pages": 1 },
                  "result": [
                    {
                      "id": "rec-ext",
                      "type": "CNAME",
                      "name": "shop.example.com",
                      "content": "shops.myshopify.com",
                      "comment": "External storefront"
                    }
                  ]
                }
                """);
            }

            if (req.Method == HttpMethod.Patch && path.EndsWith("/dns_records/rec-ext", StringComparison.Ordinal))
            {
                return JsonResp("""{"success":true,"result":{"id":"rec-ext","type":"CNAME","name":"shop.example.com","content":"tun-123.cfargotunnel.com"}}""");
            }

            return JsonResp("""{"success":true,"result":{}}""");
        });

        using var http = new HttpClient(handler);
        var cf = new CloudflareApiClient(http);

        // Default: jangan timpa CNAME milik layanan lain
        var conflict = await TunnelDnsSyncService.SyncHostnameCnameAsync(
            cf,
            "cf_tok_12345678",
            CreateZones(),
            CreateTunnel(),
            newHost: "shop.example.com");

        Assert.True(conflict.HasPartialFailure);
        Assert.True(conflict.HasConflictingCname);
        Assert.Equal("rec-ext", conflict.ConflictingRecordId);
        Assert.Equal("shops.myshopify.com", conflict.ConflictingRecordTarget);
        Assert.DoesNotContain(calls, c => c.StartsWith("PATCH ", StringComparison.Ordinal));

        // Setelah konfirmasi eksplisit: izinkan pengambilalihan
        var takeover = await TunnelDnsSyncService.SyncHostnameCnameAsync(
            cf,
            "cf_tok_12345678",
            CreateZones(),
            CreateTunnel(),
            newHost: "shop.example.com",
            allowOverwriteConflictingCname: true);

        Assert.False(takeover.HasPartialFailure);
        Assert.False(takeover.HasConflictingCname);
        Assert.Contains("updated", takeover.SummaryNote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(calls, c => c == "PATCH /client/v4/zones/z-1/dns_records/rec-ext");
    }

    [Fact]
    public async Task SyncHostnameCnameAsync_UpdatesExistingCnamePointingToSameTunnel()
    {
        var calls = new List<string>();
        var handler = new StubHttpMessageHandler(req =>
        {
            var path = req.RequestUri!.PathAndQuery;
            calls.Add($"{req.Method.Method} {path}");

            if (req.Method == HttpMethod.Get)
            {
                return JsonResp("""
                {
                  "success": true,
                  "result_info": { "page": 1, "total_pages": 1 },
                  "result": [
                    {
                      "id": "rec-same",
                      "type": "CNAME",
                      "name": "app.example.com",
                      "content": "tun-123.cfargotunnel.com",
                      "comment": ""
                    }
                  ]
                }
                """);
            }

            return JsonResp("""{"success":true,"result":{"id":"rec-same","type":"CNAME","name":"app.example.com","content":"tun-123.cfargotunnel.com"}}""");
        });

        using var http = new HttpClient(handler);
        var cf = new CloudflareApiClient(http);

        var result = await TunnelDnsSyncService.SyncHostnameCnameAsync(
            cf,
            "cf_tok_12345678",
            CreateZones(),
            CreateTunnel(),
            newHost: "app.example.com");

        Assert.False(result.HasPartialFailure);
        Assert.False(result.HasConflictingCname);
        Assert.Contains(calls, c => c == "PATCH /client/v4/zones/z-1/dns_records/rec-same");
    }
}
