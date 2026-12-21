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

    [Fact]
    public void ExportAndParseBind_RoundTripsSrvPriorityAndSkipsMalformedSrv()
    {
        var records = new List<DnsRecordInfo>
        {
            new()
            {
                Type = "SRV",
                Name = "_sip._tcp.example.com",
                Content = "20 5060 sip.example.com",
                Ttl = 300,
                Priority = 5
            },
            new()
            {
                Type = "SRV",
                Name = "_xmpp._tcp.example.com",
                Content = "10 5222 xmpp.example.com.",
                Ttl = 600,
                Priority = 0
            }
        };

        var bind = DnsBindParser.ExportToBind("example.com", records);
        Assert.Contains("_sip._tcp.example.com.\t300\tIN\tSRV\t5\t20 5060 sip.example.com", bind);
        Assert.Contains("_xmpp._tcp.example.com.\t600\tIN\tSRV\t0\t10 5222 xmpp.example.com.", bind);

        var bindWithMalformed = bind + "\n" +
            "_bad1._tcp.example.com. 300 IN SRV 20 5060 sip.example.com.\n" +
            "_bad2._tcp.example.com. 300 IN SRV -1 20 5060 sip.example.com.\n" +
            "_bad3._tcp.example.com. 300 IN SRV 70000 20 5060 sip.example.com.\n";

        var parsed = DnsBindParser.ParseBindText(bindWithMalformed, "example.com");

        Assert.Equal(2, parsed.Count);

        Assert.Equal("SRV", parsed[0].Type);
        Assert.Equal("_sip._tcp.example.com", parsed[0].Name);
        Assert.Equal(300, parsed[0].Ttl);
        Assert.Equal(5, parsed[0].Priority);
        Assert.Equal("20 5060 sip.example.com", parsed[0].Content);

        Assert.Equal("SRV", parsed[1].Type);
        Assert.Equal("_xmpp._tcp.example.com", parsed[1].Name);
        Assert.Equal(600, parsed[1].Ttl);
        Assert.Equal(0, parsed[1].Priority);
        Assert.Equal("10 5222 xmpp.example.com", parsed[1].Content);
    }
}
