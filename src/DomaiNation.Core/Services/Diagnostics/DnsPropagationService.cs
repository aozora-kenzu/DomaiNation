using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using DomaiNation.Core.Models;
using DomaiNation.Core.Services.Logging;

namespace DomaiNation.Core.Services.Diagnostics;

/// <summary>
/// Layanan pengecekan propagasi DNS lintas resolver publik via DNS-over-HTTPS (Cloudflare, Google, Quad9)
/// ditambah verifikasi resolver lokal sistem operasi.
/// </summary>
public sealed class DnsPropagationService
{
    private static readonly (string Name, string UrlTemplate)[] DohResolvers =
    [
        ("Cloudflare (1.1.1.1)", "https://cloudflare-dns.com/dns-query?name={0}&type={1}"),
        ("Google DNS (8.8.8.8)", "https://dns.google/resolve?name={0}&type={1}"),
        ("Quad9 (9.9.9.9)", "https://dns.quad9.net:5053/dns-query?name={0}&type={1}")
    ];

    private readonly HttpClient _http;
    private readonly ActivityLogService? _logger;

    public DnsPropagationService(HttpClient httpClient, ActivityLogService? logger = null)
    {
        _http = httpClient;
        _logger = logger;
    }

    public async Task<DnsPropagationResult> CheckAsync(string hostname, string recordType = "A", CancellationToken ct = default)
    {
        var cleanHost = hostname.Trim().TrimEnd('.');
        var cleanType = string.IsNullOrWhiteSpace(recordType) ? "A" : recordType.Trim().ToUpperInvariant();

        _logger?.Info("DNS-DIAG", $"Checking DNS propagation for {cleanHost} ({cleanType})...");

        var tasks = DohResolvers
            .Select(r => QueryDohResolverAsync(r.Name, r.UrlTemplate, cleanHost, cleanType, ct))
            .ToList();

        if (cleanType is "A" or "AAAA")
        {
            tasks.Add(QueryLocalResolverAsync(cleanHost, cleanType));
        }

        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        _logger?.Ok("DNS-DIAG", $"Completed DNS propagation check for {cleanHost} ({cleanType}).");

        return new DnsPropagationResult
        {
            Hostname = cleanHost,
            RecordType = cleanType,
            CheckedAt = DateTimeOffset.UtcNow,
            Results = results.ToList()
        };
    }

    private async Task<DnsPropagationResolverResult> QueryDohResolverAsync(
        string resolverName,
        string urlTemplate,
        string host,
        string recordType,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var url = string.Format(urlTemplate, Uri.EscapeDataString(host), Uri.EscapeDataString(recordType));

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/dns-json"));

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(10));

            using var resp = await _http.SendAsync(req, timeoutCts.Token).ConfigureAwait(false);
            var json = await resp.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
            sw.Stop();

            if (!resp.IsSuccessStatusCode)
            {
                return new DnsPropagationResolverResult
                {
                    ResolverName = resolverName,
                    ResolverEndpoint = url,
                    Success = false,
                    StatusCode = (int)resp.StatusCode,
                    LatencyMs = sw.ElapsedMilliseconds,
                    ErrorMessage = $"HTTP {(int)resp.StatusCode}"
                };
            }

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var dnsStatus = root.TryGetProperty("Status", out var st) && st.TryGetInt32(out var code) ? code : -1;
            var answers = new List<string>();

            if (root.TryGetProperty("Answer", out var ansArr) && ansArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var ans in ansArr.EnumerateArray())
                {
                    var data = ans.TryGetProperty("data", out var d) ? d.GetString() : null;
                    var ttl = ans.TryGetProperty("TTL", out var t) && t.TryGetInt32(out var tv) ? tv : 0;
                    if (!string.IsNullOrWhiteSpace(data))
                    {
                        answers.Add(ttl > 0 ? $"{data} (TTL {ttl}s)" : data);
                    }
                }
            }

            return new DnsPropagationResolverResult
            {
                ResolverName = resolverName,
                ResolverEndpoint = url,
                Success = dnsStatus == 0 && answers.Count > 0,
                StatusCode = dnsStatus,
                LatencyMs = sw.ElapsedMilliseconds,
                Answers = answers,
                ErrorMessage = dnsStatus != 0 ? $"RCODE {dnsStatus}" : (answers.Count == 0 ? "No answer returned" : null)
            };
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new DnsPropagationResolverResult
            {
                ResolverName = resolverName,
                ResolverEndpoint = url,
                Success = false,
                LatencyMs = sw.ElapsedMilliseconds,
                ErrorMessage = ex.Message
            };
        }
    }

    private static async Task<DnsPropagationResolverResult> QueryLocalResolverAsync(string host, string recordType)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host).ConfigureAwait(false);
            sw.Stop();

            var filtered = addresses
                .Where(a => recordType == "AAAA"
                    ? a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6
                    : a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                .Select(a => a.ToString())
                .Distinct()
                .ToList();

            return new DnsPropagationResolverResult
            {
                ResolverName = "Local OS Resolver",
                ResolverEndpoint = "System.Net.Dns",
                Success = filtered.Count > 0,
                StatusCode = 0,
                LatencyMs = sw.ElapsedMilliseconds,
                Answers = filtered,
                ErrorMessage = filtered.Count == 0 ? $"No {recordType} records resolved locally" : null
            };
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new DnsPropagationResolverResult
            {
                ResolverName = "Local OS Resolver",
                ResolverEndpoint = "System.Net.Dns",
                Success = false,
                LatencyMs = sw.ElapsedMilliseconds,
                ErrorMessage = ex.Message
            };
        }
    }
}
