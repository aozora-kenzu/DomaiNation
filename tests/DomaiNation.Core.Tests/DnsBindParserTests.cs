using DomaiNation.Core.Models;
using DomaiNation.Core.Services.Cloudflare;
using Xunit;

namespace DomaiNation.Core.Tests;

public sealed class DnsBindParserTests
{
    [Fact]
    public void ExportAndParseJson_RoundTripsRecordsAccurately()
    {
        var records = new List<DnsRecordInfo>
        {
            new() { Type = "A", Name = "example.com", Content = "203.0.113.10", Ttl = 1, Proxied = true, Proxiable = true, Comment = "Origin" },
            new() { Type = "MX", Name = "example.com", Content = "mail.example.com", Ttl = 3600, Priority = 10 }
        };

        var json = DnsBindParser.ExportToJson("example.com", "zone-123", records);
        var parsed = DnsBindParser.ParseJsonRecords(json);

        Assert.Equal(2, parsed.Count);
        Assert.Equal("A", parsed[0].Type);
        Assert.Equal("203.0.113.10", parsed[0].Content);
        Assert.True(parsed[0].Proxied);
        Assert.Equal(10, parsed[1].Priority);
    }

    [Fact]
    public void ParseBindText_HandlesA_Cname_TxtAndMxRecords()
    {
        const string bind = """
            ;; Exported zone file
            $TTL 300
            @ 300 IN A 198.51.100.42 ; primary web
            www.example.com. 1 IN CNAME example.com.
            example.com. 3600 IN MX 10 mail.example.com.
            _dmarc.example.com. 300 IN TXT "v=DMARC1; p=quarantine"
            """;

        var parsed = DnsBindParser.ParseBindText(bind, "example.com");

        Assert.Equal(4, parsed.Count);
        Assert.Equal("example.com", parsed[0].Name);
        Assert.Equal("198.51.100.42", parsed[0].Content);
        Assert.Equal("CNAME", parsed[1].Type);
        Assert.Equal("example.com", parsed[1].Content);
        Assert.Equal("MX", parsed[2].Type);
        Assert.Equal(10, parsed[2].Priority);
        Assert.Equal("v=DMARC1; p=quarantine", parsed[3].Content);
    }
}
