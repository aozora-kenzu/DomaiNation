using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DomaiNation.Core.Models;
using DomaiNation.Core.Services.Logging;
using DomaiNation.Core.Services.Security;

namespace DomaiNation.Core.Services.Cloudflare;

/// <summary>
/// Client HTTP REST API v4 Cloudflare yang modular, strongly-typed, dan null-safe,
/// mendukung User API Token, Scoped Zone Token, maupun Account-Owned API Token.
/// </summary>
public sealed class CloudflareApiClient : ICloudflareApiClient
{
    public const string DefaultBaseUrl = "https://api.cloudflare.com/client/v4";

    private readonly HttpClient _http;
    private readonly ActivityLogService? _logger;
    private readonly string _baseUrl;
    private readonly string _userAgentHeader;

    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(25);

    public CloudflareApiClient(HttpClient httpClient, ActivityLogService? logger = null, string? baseUrl = null)
    {
        _http = httpClient;
        _logger = logger;
        _baseUrl = (baseUrl ?? DefaultBaseUrl).TrimEnd('/');

        var ver = Assembly.GetEntryAssembly()?.GetName().Version
                  ?? Assembly.GetExecutingAssembly().GetName().Version;
        var verStr = ver is not null ? $"{ver.Major}.{ver.Minor}.{ver.Build}" : "1.0.0";
        _userAgentHeader = $"DomaiNation/{verStr}";
    }

    // ==================== CORE HTTP ENGINE ====================

    private async Task<JsonElement> SendJsonAsync(
        string apiToken,
        HttpMethod method,
        string endpoint,
        object? payload = null,
        HttpContent? rawContent = null,
        bool suppressErrorLog = false,
        CancellationToken ct = default)
    {
        var token = DpapiTokenProtector.NormalizeRawToken(apiToken);
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new CloudflareApiException("Cloudflare API Token is empty.", 401);
        }

        var url = $"{_baseUrl}{endpoint}";

        using var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (!req.Headers.UserAgent.Any())
        {
            req.Headers.UserAgent.ParseAdd(_userAgentHeader);
        }

        if (rawContent is not null)
        {
            req.Content = rawContent;
        }
        else if (payload is not null)
        {
            var bodyJson = JsonSerializer.Serialize(payload);
            req.Content = new StringContent(bodyJson, Encoding.UTF8, "application/json");
        }

        _logger?.Info("CF-API", $"{method.Method} {endpoint}", token);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (RequestTimeout > TimeSpan.Zero && RequestTimeout != Timeout.InfiniteTimeSpan)
        {
            timeoutCts.CancelAfter(RequestTimeout);
        }

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(req, timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            if (!suppressErrorLog)
            {
                _logger?.Error("CF-API", $"Timeout on {method.Method} {endpoint}", token);
            }
            throw new CloudflareApiException("Cloudflare API request timed out.", 504);
        }
        catch (HttpRequestException ex)
        {
            if (!suppressErrorLog)
            {
                _logger?.Error("CF-API", $"Network error on {method.Method} {endpoint}: {ex.Message}", token);
            }
            throw new CloudflareApiException($"Network error contacting Cloudflare API: {ex.Message}", 502);
        }

        using (response)
        {
            string rawText;
            try
            {
                rawText = await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                if (!suppressErrorLog)
                {
                    _logger?.Error("CF-API", $"Timeout reading response for {method.Method} {endpoint}", token);
                }
                throw new CloudflareApiException("Cloudflare API request timed out.", 504);
            }

            // Tangani respons kosong 204 No Content / 2xx dengan aman
            if (response.IsSuccessStatusCode && string.IsNullOrWhiteSpace(rawText))
            {
                using var emptyDoc = JsonDocument.Parse("{\"success\":true,\"result\":null}");
                return emptyDoc.RootElement.Clone();
            }

            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(rawText);
            }
            catch (JsonException)
            {
                if (!suppressErrorLog)
                {
                    _logger?.Error("CF-API", $"Invalid JSON response (HTTP {(int)response.StatusCode}) for {endpoint}", token);
                }
                throw new CloudflareApiException($"Invalid response from Cloudflare API (HTTP {(int)response.StatusCode}).", (int)response.StatusCode);
            }

            using (doc)
            {
                var root = doc.RootElement.Clone();
                var success = root.ValueKind == JsonValueKind.Object &&
                              root.TryGetProperty("success", out var successProp) &&
                              successProp.ValueKind == JsonValueKind.True;

                if (!response.IsSuccessStatusCode || !success)
                {
                    var errors = ParseErrors(root);
                    var msg = errors.Count > 0
                        ? string.Join("; ", errors.Select(e => $"{e.Message} ({e.Code})"))
                        : $"Cloudflare API failed with HTTP {(int)response.StatusCode}.";

                    if (!suppressErrorLog)
                    {
                        _logger?.Error("CF-API", $"{method.Method} {endpoint} -> HTTP {(int)response.StatusCode}: {msg}", token);
                    }
                    throw new CloudflareApiException(msg, (int)response.StatusCode, errors);
                }

                return root;
            }
        }
    }

    // ==================== SAFE JSON ACCESS HELPERS ====================

    private static List<CloudflareApiErrorDetail> ParseErrors(JsonElement root)
    {
        var list = new List<CloudflareApiErrorDetail>();
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("errors", out var errs) ||
            errs.ValueKind != JsonValueKind.Array)
        {
            return list;
        }

        foreach (var item in errs.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var code = GetInt(item, "code");
            var msg = GetStr(item, "message", "Unknown error");
            list.Add(new CloudflareApiErrorDetail { Code = code, Message = msg });
        }

        return list;
    }

    private static bool TryGetResultObject(JsonElement root, out JsonElement result)
    {
        if (root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty("result", out var r) &&
            r.ValueKind == JsonValueKind.Object)
        {
            result = r;
            return true;
        }

        result = default;
        return false;
    }

    private static bool TryGetResultArray(JsonElement root, out JsonElement result)
    {
        if (root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty("result", out var r) &&
            r.ValueKind == JsonValueKind.Array)
        {
            result = r;
            return true;
        }

        result = default;
        return false;
    }

    private static string GetStr(JsonElement el, string prop, string fallback = "")
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(prop, out var p))
        {
            return fallback;
        }

        return p.ValueKind switch
        {
            JsonValueKind.String => p.GetString() ?? fallback,
            JsonValueKind.Number => p.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => fallback
        };
    }

    private static string? GetNullableStr(JsonElement el, string prop)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(prop, out var p))
        {
            return null;
        }

        return p.ValueKind == JsonValueKind.String ? p.GetString() : null;
    }

    private static bool GetBool(JsonElement el, string prop, bool fallback = false)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(prop, out var p))
        {
            return fallback;
        }

        return p.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String => string.Equals(p.GetString(), "true", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(p.GetString(), "on", StringComparison.OrdinalIgnoreCase),
            _ => fallback
        };
    }

    private static int GetInt(JsonElement el, string prop, int fallback = 0)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(prop, out var p))
        {
            return fallback;
        }

        if (p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var v)) return v;
        if (p.ValueKind == JsonValueKind.String && int.TryParse(p.GetString(), out var vs)) return vs;
        return fallback;
    }

    private static int? GetNullableInt(JsonElement el, string prop)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(prop, out var p))
        {
            return null;
        }

        if (p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var v)) return v;
        if (p.ValueKind == JsonValueKind.String && int.TryParse(p.GetString(), out var vs)) return vs;
        return null;
    }

    private static List<string> GetStrList(JsonElement el, string prop)
    {
        var list = new List<string>();
        if (el.ValueKind == JsonValueKind.Object &&
            el.TryGetProperty(prop, out var p) &&
            p.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in p.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    var s = item.GetString();
                    if (!string.IsNullOrWhiteSpace(s))
                    {
                        list.Add(s);
                    }
                }
            }
        }
        return list;
    }

    private static int GetTotalPages(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty("result_info", out var info) &&
            info.ValueKind == JsonValueKind.Object)
        {
            var tp = GetInt(info, "total_pages", 1);
            return tp < 1 ? 1 : tp;
        }
        return 1;
    }

    // ==================== ACCOUNTS & TOKEN VERIFICATION ====================

    /// <summary>
    /// Memverifikasi User API Token, Scoped Zone Token, maupun Account-Owned API Token
    /// dengan fallback cerdas ke /accounts dan /zones.
    /// </summary>
    public async Task<TokenVerifyResult> VerifyTokenAsync(string apiToken, CancellationToken ct = default)
    {
        string? status = null;
        string? tokenId = null;
        string? expiresOn = null;
        Exception? verifyError = null;

        try
        {
            var root = await SendJsonAsync(apiToken, HttpMethod.Get, "/user/tokens/verify", suppressErrorLog: true, ct: ct).ConfigureAwait(false);
            if (TryGetResultObject(root, out var result))
            {
                status = GetStr(result, "status", "active");
                tokenId = GetNullableStr(result, "id");
                expiresOn = GetNullableStr(result, "expires_on");
            }
            else
            {
                status = "active";
            }
        }
        catch (CloudflareApiException ex)
        {
            verifyError = ex;
        }

        // Ambil daftar akun jika token memiliki Account:Read (dengan pagination)
        var accounts = new List<CfRemoteAccount>();
        try
        {
            var page = 1;
            var totalPages = 1;
            while (page <= totalPages && page <= 20)
            {
                var accRoot = await SendJsonAsync(apiToken, HttpMethod.Get, $"/accounts?per_page=50&page={page}", suppressErrorLog: true, ct: ct).ConfigureAwait(false);
                if (TryGetResultArray(accRoot, out var accArr))
                {
                    foreach (var a in accArr.EnumerateArray())
                    {
                        var id = GetStr(a, "id");
                        var name = GetStr(a, "name", id);
                        if (!string.IsNullOrWhiteSpace(id) &&
                            accounts.All(existing => !string.Equals(existing.Id, id, StringComparison.OrdinalIgnoreCase)))
                        {
                            accounts.Add(new CfRemoteAccount { Id = id, Name = name });
                        }
                    }
                }

                totalPages = GetTotalPages(accRoot);
                page++;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Token mungkin hanya punya izin per-zone tanpa Account:Read
        }

        // Jika /user/tokens/verify gagal (misal Account-Owned API Token), coba verifikasi via /accounts/{id}/tokens/verify atau /zones
        if (string.IsNullOrWhiteSpace(status))
        {
            if (accounts.Count > 0)
            {
                try
                {
                    var accVerify = await SendJsonAsync(
                        apiToken,
                        HttpMethod.Get,
                        $"/accounts/{Uri.EscapeDataString(accounts[0].Id)}/tokens/verify",
                        suppressErrorLog: true,
                        ct: ct).ConfigureAwait(false);
                    if (TryGetResultObject(accVerify, out var accVerRes))
                    {
                        status = GetStr(accVerRes, "status", "active");
                        tokenId = GetNullableStr(accVerRes, "id");
                        expiresOn = GetNullableStr(accVerRes, "expires_on");
                    }
                    else
                    {
                        status = "active";
                    }
                }
                catch
                {
                    // /accounts sukses berarti token valid
                    status = "active";
                }
            }
            else
            {
                // Fallback terakhir: coba akses /zones?per_page=5 untuk token yang scoped khusus Zone
                try
                {
                    var zRoot = await SendJsonAsync(apiToken, HttpMethod.Get, "/zones?per_page=5", suppressErrorLog: true, ct: ct).ConfigureAwait(false);
                    status = "active";
                    if (TryGetResultArray(zRoot, out var zArr))
                    {
                        foreach (var z in zArr.EnumerateArray())
                        {
                            if (z.ValueKind == JsonValueKind.Object &&
                                z.TryGetProperty("account", out var aEl) &&
                                aEl.ValueKind == JsonValueKind.Object)
                            {
                                var aid = GetStr(aEl, "id");
                                var aname = GetStr(aEl, "name", aid);
                                if (!string.IsNullOrWhiteSpace(aid) &&
                                    accounts.All(existing => !string.Equals(existing.Id, aid, StringComparison.OrdinalIgnoreCase)))
                                {
                                    accounts.Add(new CfRemoteAccount { Id = aid, Name = aname });
                                }
                            }
                        }
                    }
                }
                catch
                {
                    if (verifyError is CloudflareApiException cfEx)
                    {
                        _logger?.Error("CF-API", $"Token verification failed: {cfEx.Message}", apiToken);
                        throw cfEx;
                    }
                    throw;
                }
            }
        }

        var isValid = string.Equals(status, "active", StringComparison.OrdinalIgnoreCase);
        _logger?.Ok("CF-API", $"Token verified ({status}), detected {accounts.Count} account(s).", apiToken);

        return new TokenVerifyResult
        {
            IsValid = isValid,
            Status = status,
            TokenId = tokenId,
            ExpiresOn = expiresOn,
            Accounts = accounts,
            Message = isValid
                ? $"Token is active ({accounts.Count} account(s) detected)."
                : $"Token status: {status}"
        };
    }

    // ==================== ZONES / DOMAINS ====================

    private static ZoneInfo MapZone(JsonElement raw, CloudflareAccountRecord account)
    {
        var planName = "Free";
        if (raw.ValueKind == JsonValueKind.Object &&
            raw.TryGetProperty("plan", out var planEl) &&
            planEl.ValueKind == JsonValueKind.Object)
        {
            planName = GetStr(planEl, "name", "Free");
        }

        var cfAccId = account.CfAccountId;
        var cfAccName = account.CfAccountName;
        if (raw.ValueKind == JsonValueKind.Object &&
            raw.TryGetProperty("account", out var accEl) &&
            accEl.ValueKind == JsonValueKind.Object)
        {
            cfAccId = GetNullableStr(accEl, "id") ?? cfAccId;
            cfAccName = GetNullableStr(accEl, "name") ?? cfAccName;
        }

        return new ZoneInfo
        {
            ZoneId = GetStr(raw, "id"),
            Name = GetStr(raw, "name"),
            Status = GetStr(raw, "status", "unknown"),
            Paused = GetBool(raw, "paused"),
            DevelopmentModeSeconds = GetInt(raw, "development_mode"),
            PlanName = planName,
            NameServers = GetStrList(raw, "name_servers"),
            OriginalNameServers = GetStrList(raw, "original_name_servers"),
            CfAccountId = cfAccId,
            CfAccountName = cfAccName,
            AccountRecordId = account.Id,
            AccountLabel = account.Label,
            AccountBadgeColor = account.BadgeColor,
            UpdatedAt = DateTimeOffset.UtcNow
        };
    }

    public async Task<List<ZoneInfo>> ListZonesAsync(string apiToken, CloudflareAccountRecord account, CancellationToken ct = default)
    {
        var allZones = new List<ZoneInfo>();
        var page = 1;
        var totalPages = 1;

        while (page <= totalPages && page <= 40)
        {
            var root = await SendJsonAsync(
                apiToken,
                HttpMethod.Get,
                $"/zones?per_page=50&page={page}&order=name&direction=asc",
                ct: ct).ConfigureAwait(false);

            if (TryGetResultArray(root, out var arr))
            {
                foreach (var item in arr.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object)
                    {
                        allZones.Add(MapZone(item, account));
                    }
                }
            }

            totalPages = GetTotalPages(root);
            page++;
        }

        _logger?.Ok("CF-API", $"Synced {allZones.Count} zone(s) for account '{account.Label}'.", apiToken);
        return allZones;
    }

    public async Task<ZoneInfo> GetZoneAsync(string apiToken, string zoneId, CloudflareAccountRecord account, CancellationToken ct = default)
    {
        var root = await SendJsonAsync(apiToken, HttpMethod.Get, $"/zones/{Uri.EscapeDataString(zoneId)}", ct: ct).ConfigureAwait(false);
        if (!TryGetResultObject(root, out var res))
        {
            throw new CloudflareApiException("Cloudflare returned an empty zone object.", 500);
        }
        return MapZone(res, account);
    }

    public async Task<ZoneInfo> CreateZoneAsync(string apiToken, string domainName, string? cfAccountId, CloudflareAccountRecord account, CancellationToken ct = default)
    {
        var payload = new Dictionary<string, object>
        {
            ["name"] = domainName.Trim().ToLowerInvariant(),
            ["type"] = "full",
            ["jump_start"] = true
        };

        if (!string.IsNullOrWhiteSpace(cfAccountId))
        {
            payload["account"] = new Dictionary<string, string> { ["id"] = cfAccountId };
        }

        var root = await SendJsonAsync(apiToken, HttpMethod.Post, "/zones", payload, ct: ct).ConfigureAwait(false);
        if (!TryGetResultObject(root, out var res))
        {
            throw new CloudflareApiException("Cloudflare did not return the created zone details.", 500);
        }

        var zone = MapZone(res, account);
        _logger?.Ok("CF-API", $"Added domain '{zone.Name}' to '{account.Label}'.", apiToken);
        return zone;
    }

    public async Task CheckZoneActivationAsync(string apiToken, string zoneId, CancellationToken ct = default)
    {
        await SendJsonAsync(apiToken, HttpMethod.Put, $"/zones/{Uri.EscapeDataString(zoneId)}/activation_check", ct: ct).ConfigureAwait(false);
        _logger?.Ok("CF-API", $"Triggered nameserver activation check for zone {zoneId}.", apiToken);
    }

    // ==================== DNS RECORDS ====================

    private static DnsRecordInfo MapDnsRecord(JsonElement raw, string fallbackZoneId)
    {
        DateTimeOffset? createdOn = DateTimeOffset.TryParse(GetNullableStr(raw, "created_on"), out var c) ? c : null;
        DateTimeOffset? modifiedOn = DateTimeOffset.TryParse(GetNullableStr(raw, "modified_on"), out var m) ? m : null;

        var type = GetStr(raw, "type", "A").ToUpperInvariant();
        var content = GetStr(raw, "content");
        var priority = GetNullableInt(raw, "priority");

        if (raw.TryGetProperty("data", out var dataEl) && dataEl.ValueKind == JsonValueKind.Object)
        {
            switch (type)
            {
                case "SRV":
                {
                    priority ??= GetNullableInt(dataEl, "priority");
                    if (string.IsNullOrWhiteSpace(content))
                    {
                        var target = GetStr(dataEl, "target");
                        if (!string.IsNullOrWhiteSpace(target))
                        {
                            var weight = GetNullableInt(dataEl, "weight") ?? 0;
                            var port = GetNullableInt(dataEl, "port") ?? 0;
                            content = $"{weight} {port} {target}";
                        }
                    }
                    break;
                }

                case "CAA":
                {
                    if (string.IsNullOrWhiteSpace(content))
                    {
                        var tag = GetStr(dataEl, "tag");
                        if (!string.IsNullOrWhiteSpace(tag))
                        {
                            var flags = GetNullableInt(dataEl, "flags") ?? 0;
                            var val = GetStr(dataEl, "value");
                            content = $"{flags} {tag} \"{val}\"";
                        }
                    }
                    break;
                }

                case "HTTPS":
                case "SVCB":
                {
                    if (string.IsNullOrWhiteSpace(content))
                    {
                        var target = GetStr(dataEl, "target");
                        if (!string.IsNullOrWhiteSpace(target))
                        {
                            var svcPrio = GetNullableInt(dataEl, "priority") ?? 1;
                            var val = GetStr(dataEl, "value");
                            content = string.IsNullOrWhiteSpace(val) ? $"{svcPrio} {target}" : $"{svcPrio} {target} {val}";
                        }
                    }
                    break;
                }
            }
        }

        return new DnsRecordInfo
        {
            Id = GetStr(raw, "id"),
            ZoneId = GetStr(raw, "zone_id", fallbackZoneId),
            Type = type,
            Name = GetStr(raw, "name"),
            Content = content,
            Ttl = GetInt(raw, "ttl", 1),
            Proxied = GetBool(raw, "proxied"),
            Proxiable = GetBool(raw, "proxiable"),
            Priority = priority,
            Comment = GetStr(raw, "comment"),
            Tags = GetStrList(raw, "tags"),
            CreatedOn = createdOn,
            ModifiedOn = modifiedOn
        };
    }

    public async Task<List<DnsRecordInfo>> ListDnsRecordsAsync(string apiToken, string zoneId, string? filterType = null, CancellationToken ct = default)
    {
        var allRecords = new List<DnsRecordInfo>();
        var page = 1;
        var totalPages = 1;
        var typeQuery = !string.IsNullOrWhiteSpace(filterType) && !filterType.Equals("ALL", StringComparison.OrdinalIgnoreCase)
            ? $"&type={Uri.EscapeDataString(filterType)}"
            : string.Empty;

        while (page <= totalPages && page <= 50)
        {
            var root = await SendJsonAsync(
                apiToken,
                HttpMethod.Get,
                $"/zones/{Uri.EscapeDataString(zoneId)}/dns_records?per_page=100&page={page}{typeQuery}",
                ct: ct).ConfigureAwait(false);

            if (TryGetResultArray(root, out var arr))
            {
                foreach (var item in arr.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object)
                    {
                        allRecords.Add(MapDnsRecord(item, zoneId));
                    }
                }
            }

            totalPages = GetTotalPages(root);
            page++;
        }

        _logger?.Ok("CF-API", $"Loaded {allRecords.Count} DNS record(s) for zone {zoneId}.", apiToken);
        return allRecords;
    }

    private static Dictionary<string, object> BuildDnsPayload(DnsRecordUpsertRequest req)
    {
        var type = req.Type.Trim().ToUpperInvariant();
        var isProxied = req.Proxied.GetValueOrDefault() && DnsRecordUpsertRequest.IsProxiableType(type);

        // Cloudflare mensyaratkan TTL = 1 (Auto) ketika Proxied = true
        var ttl = isProxied ? 1 : (req.Ttl <= 1 ? 1 : req.Ttl);
        var content = req.Content.Trim();

        var payload = new Dictionary<string, object>
        {
            ["type"] = type,
            ["name"] = req.Name.Trim(),
            ["ttl"] = ttl
        };

        // Cloudflare API v4 mensyaratkan objek terstruktur "data" untuk tipe SRV, CAA, HTTPS, dan SVCB
        if (TryBuildStructuredDnsData(type, content, req.Priority, out var dataObj))
        {
            payload["data"] = dataObj;
        }
        else
        {
            payload["content"] = content;

            if (req.Priority.HasValue && type == "MX")
            {
                payload["priority"] = req.Priority.Value;
            }
        }

        if (req.Proxied.HasValue && DnsRecordUpsertRequest.IsProxiableType(type))
        {
            payload["proxied"] = isProxied;
        }

        if (req.Comment is not null)
        {
            payload["comment"] = req.Comment.Trim();
        }

        return payload;
    }

    private static bool TryBuildStructuredDnsData(string type, string content, int? priority, out Dictionary<string, object> data)
    {
        data = [];
        var parts = content.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);

        switch (type)
        {
            case "SRV":
            {
                // Format didukung: "weight port target" (priority diambil dari field Priority) atau "priority weight port target"
                if (parts.Length >= 4 &&
                    int.TryParse(parts[0], out var srvPrio) &&
                    int.TryParse(parts[1], out var srvWeight) &&
                    int.TryParse(parts[2], out var srvPort))
                {
                    data["priority"] = srvPrio;
                    data["weight"] = srvWeight;
                    data["port"] = srvPort;
                    data["target"] = parts[3].TrimEnd('.');
                    return true;
                }

                if (parts.Length >= 3 &&
                    int.TryParse(parts[0], out var w) &&
                    int.TryParse(parts[1], out var p))
                {
                    data["priority"] = priority ?? 10;
                    data["weight"] = w;
                    data["port"] = p;
                    data["target"] = parts[2].TrimEnd('.');
                    return true;
                }

                throw new CloudflareApiException(
                    "SRV record content must follow 'weight port target' (e.g. '10 5060 sip.example.com') or 'priority weight port target'.",
                    400);
            }

            case "CAA":
            {
                // Format: "<flags> <tag> <value>" (misal: 0 issue "letsencrypt.org")
                if (parts.Length >= 3 && int.TryParse(parts[0], out var flags))
                {
                    var tag = parts[1].Trim().ToLowerInvariant();
                    var rawVal = string.Join(" ", parts.Skip(2)).Trim();
                    if (rawVal.Length >= 2 && rawVal.StartsWith('"') && rawVal.EndsWith('"'))
                    {
                        rawVal = rawVal[1..^1];
                    }

                    data["flags"] = flags;
                    data["tag"] = tag;
                    data["value"] = rawVal;
                    return true;
                }

                throw new CloudflareApiException(
                    "CAA record content must follow '<flags> <tag> <value>' (e.g. '0 issue letsencrypt.org').",
                    400);
            }

            case "HTTPS":
            case "SVCB":
            {
                // Format: "<priority> <target> [params]" (misal: 1 . alpn="h2,h3")
                if (parts.Length >= 2 && int.TryParse(parts[0], out var svcPrio))
                {
                    data["priority"] = svcPrio;
                    data["target"] = parts[1].Trim();
                    data["value"] = parts.Length > 2 ? string.Join(" ", parts.Skip(2)).Trim() : string.Empty;
                    return true;
                }

                throw new CloudflareApiException(
                    $"{type} record content must follow '<priority> <target> [params]' (e.g. '1 . alpn=\"h2,h3\"').",
                    400);
            }

            default:
                return false;
        }
    }

    public async Task<DnsRecordInfo> CreateDnsRecordAsync(string apiToken, string zoneId, DnsRecordUpsertRequest request, CancellationToken ct = default)
    {
        var payload = BuildDnsPayload(request);
        var root = await SendJsonAsync(apiToken, HttpMethod.Post, $"/zones/{Uri.EscapeDataString(zoneId)}/dns_records", payload, ct: ct).ConfigureAwait(false);
        if (!TryGetResultObject(root, out var res))
        {
            throw new CloudflareApiException("Cloudflare did not return the created DNS record.", 500);
        }
        var created = MapDnsRecord(res, zoneId);
        _logger?.Ok("CF-API", $"Created DNS {created.Type} {created.Name} -> {created.Content}.", apiToken);
        return created;
    }

    public async Task<DnsRecordInfo> UpdateDnsRecordAsync(string apiToken, string zoneId, string recordId, DnsRecordUpsertRequest request, CancellationToken ct = default)
    {
        var payload = BuildDnsPayload(request);
        var root = await SendJsonAsync(
            apiToken,
            HttpMethod.Patch,
            $"/zones/{Uri.EscapeDataString(zoneId)}/dns_records/{Uri.EscapeDataString(recordId)}",
            payload,
            ct: ct).ConfigureAwait(false);

        if (!TryGetResultObject(root, out var res))
        {
            throw new CloudflareApiException("Cloudflare did not return the updated DNS record.", 500);
        }
        var updated = MapDnsRecord(res, zoneId);
        _logger?.Ok("CF-API", $"Updated DNS {updated.Type} {updated.Name} -> {updated.Content}.", apiToken);
        return updated;
    }

    public async Task<DnsRecordInfo> SetDnsRecordProxiedAsync(string apiToken, string zoneId, string recordId, bool proxied, CancellationToken ct = default)
    {
        var payload = new Dictionary<string, object> { ["proxied"] = proxied };
        if (proxied)
        {
            payload["ttl"] = 1;
        }

        var root = await SendJsonAsync(
            apiToken,
            HttpMethod.Patch,
            $"/zones/{Uri.EscapeDataString(zoneId)}/dns_records/{Uri.EscapeDataString(recordId)}",
            payload,
            ct: ct).ConfigureAwait(false);

        if (!TryGetResultObject(root, out var res))
        {
            throw new CloudflareApiException("Cloudflare did not return the updated DNS record.", 500);
        }
        var updated = MapDnsRecord(res, zoneId);
        _logger?.Ok("CF-API", $"Set proxy {(proxied ? "Proxied (Orange)" : "DNS Only")} on {updated.Name}.", apiToken);
        return updated;
    }

    public async Task DeleteDnsRecordAsync(string apiToken, string zoneId, string recordId, CancellationToken ct = default)
    {
        await SendJsonAsync(
            apiToken,
            HttpMethod.Delete,
            $"/zones/{Uri.EscapeDataString(zoneId)}/dns_records/{Uri.EscapeDataString(recordId)}",
            ct: ct).ConfigureAwait(false);
        _logger?.Ok("CF-API", $"Deleted DNS record {recordId}.", apiToken);
    }

    public async Task<string> ExportDnsBindAsync(string apiToken, string zoneId, CancellationToken ct = default)
    {
        var token = DpapiTokenProtector.NormalizeRawToken(apiToken);
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new CloudflareApiException("Cloudflare API Token is empty.", 401);
        }

        var endpoint = $"/zones/{Uri.EscapeDataString(zoneId)}/dns_records/export";
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{_baseUrl}{endpoint}");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.UserAgent.ParseAdd(_userAgentHeader);

        _logger?.Info("CF-API", $"GET {endpoint}", token);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (RequestTimeout > TimeSpan.Zero && RequestTimeout != Timeout.InfiniteTimeSpan)
        {
            timeoutCts.CancelAfter(RequestTimeout);
        }

        HttpResponseMessage resp;
        try
        {
            resp = await _http.SendAsync(req, timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            _logger?.Error("CF-API", $"Timeout on GET {endpoint}", token);
            throw new CloudflareApiException("Cloudflare API request timed out while exporting BIND zone file.", 504);
        }
        catch (HttpRequestException ex)
        {
            _logger?.Error("CF-API", $"Network error on GET {endpoint}: {ex.Message}", token);
            throw new CloudflareApiException($"Network error exporting BIND zone file: {ex.Message}", 502);
        }

        using (resp)
        {
            var text = await resp.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                throw new CloudflareApiException($"Failed to export DNS BIND file (HTTP {(int)resp.StatusCode}).", (int)resp.StatusCode);
            }

            _logger?.Ok("CF-API", $"Exported BIND zone file for {zoneId}.", token);
            return text;
        }
    }

    public async Task<DnsBindImportResult> ImportDnsBindAsync(string apiToken, string zoneId, string bindContent, bool proxied = false, CancellationToken ct = default)
    {
        using var form = new MultipartFormDataContent();
        var fileBytes = Encoding.UTF8.GetBytes(bindContent);
        var fileContent = new ByteArrayContent(fileBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        form.Add(fileContent, "file", "records.txt");
        form.Add(new StringContent(proxied ? "true" : "false"), "proxied");

        var root = await SendJsonAsync(
            apiToken,
            HttpMethod.Post,
            $"/zones/{Uri.EscapeDataString(zoneId)}/dns_records/import",
            rawContent: form,
            ct: ct).ConfigureAwait(false);

        var res = new DnsBindImportResult();
        if (TryGetResultObject(root, out var result))
        {
            res.RecordsAdded = GetInt(result, "recs_added");
            res.TotalRecordsParsed = GetInt(result, "total_records_parsed");
        }

        _logger?.Ok("CF-API", $"Imported BIND DNS records: {res.RecordsAdded}/{res.TotalRecordsParsed} added.", apiToken);
        return res;
    }

    // ==================== ZONE SETTINGS, SSL, CACHING, SECURITY ====================

    private async Task<Dictionary<string, JsonElement>> TryGetZoneSettingsMapAsync(string apiToken, string zoneId, CancellationToken ct)
    {
        var map = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var root = await SendJsonAsync(apiToken, HttpMethod.Get, $"/zones/{Uri.EscapeDataString(zoneId)}/settings", suppressErrorLog: true, ct: ct).ConfigureAwait(false);
            if (TryGetResultArray(root, out var arr))
            {
                foreach (var item in arr.EnumerateArray())
                {
                    var id = GetStr(item, "id");
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        map[id] = item.Clone();
                    }
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger?.Warn("CF-API", $"Zone settings unavailable for {zoneId}: {ex.Message}", apiToken);
        }
        return map;
    }

    private static string ReadSettingString(Dictionary<string, JsonElement> map, string key, string fallback)
    {
        if (map.TryGetValue(key, out var item))
        {
            return GetStr(item, "value", fallback);
        }
        return fallback;
    }

    private static bool ReadSettingOnOff(Dictionary<string, JsonElement> map, string key)
    {
        if (map.TryGetValue(key, out var item))
        {
            return GetBool(item, "value");
        }
        return false;
    }

    private static int ReadSettingTimeRemaining(Dictionary<string, JsonElement> map, string key)
    {
        return map.TryGetValue(key, out var item) ? GetInt(item, "time_remaining") : 0;
    }

    public async Task<ZoneSummaryInfo> GetZoneSummaryAsync(string apiToken, ZoneInfo cachedZone, CloudflareAccountRecord account, CancellationToken ct = default)
    {
        var zoneTask = SafeGetZoneAsync(apiToken, cachedZone, account, ct);
        var settingsTask = TryGetZoneSettingsMapAsync(apiToken, cachedZone.ZoneId, ct);
        var universalSslTask = GetUniversalSslEnabledAsync(apiToken, cachedZone.ZoneId, ct);
        var botFightTask = GetBotFightModeAsync(apiToken, cachedZone.ZoneId, ct);
        var dnsCountTask = SafeCountDnsRecordsAsync(apiToken, cachedZone.ZoneId, ct);

        await Task.WhenAll(zoneTask, settingsTask, universalSslTask, botFightTask, dnsCountTask).ConfigureAwait(false);

        var freshZone = zoneTask.Result;
        var settings = settingsTask.Result;
        var sslMode = ReadSettingString(settings, "ssl", freshZone.SslMode);
        freshZone.SslMode = sslMode;

        return new ZoneSummaryInfo
        {
            Zone = freshZone,
            SslMode = sslMode,
            MinTlsVersion = ReadSettingString(settings, "min_tls_version", "1.2"),
            UniversalSslEnabled = universalSslTask.Result,
            SecurityLevel = ReadSettingString(settings, "security_level", "medium"),
            BotFightMode = botFightTask.Result,
            DevelopmentMode = ReadSettingOnOff(settings, "development_mode") || freshZone.IsDevelopmentMode,
            DevelopmentModeRemainingSeconds = ReadSettingTimeRemaining(settings, "development_mode"),
            DnsRecordCount = dnsCountTask.Result
        };
    }

    private async Task<ZoneInfo> SafeGetZoneAsync(string apiToken, ZoneInfo fallback, CloudflareAccountRecord account, CancellationToken ct)
    {
        try
        {
            return await GetZoneAsync(apiToken, fallback.ZoneId, account, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return fallback;
        }
    }

    private async Task<int> SafeCountDnsRecordsAsync(string apiToken, string zoneId, CancellationToken ct)
    {
        try
        {
            var records = await ListDnsRecordsAsync(apiToken, zoneId, ct: ct).ConfigureAwait(false);
            return records.Count;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return 0;
        }
    }

    public async Task<SslSettingsInfo> GetSslSettingsAsync(string apiToken, string zoneId, CancellationToken ct = default)
    {
        var settingsTask = TryGetZoneSettingsMapAsync(apiToken, zoneId, ct);
        var universalTask = GetUniversalSslEnabledAsync(apiToken, zoneId, ct);
        var certsTask = ListCertificatePacksAsync(apiToken, zoneId, ct);

        await Task.WhenAll(settingsTask, universalTask, certsTask).ConfigureAwait(false);
        var settings = settingsTask.Result;

        return new SslSettingsInfo
        {
            Mode = ReadSettingString(settings, "ssl", "full"),
            AlwaysUseHttps = ReadSettingOnOff(settings, "always_use_https"),
            AutomaticHttpsRewrites = ReadSettingOnOff(settings, "automatic_https_rewrites"),
            MinTlsVersion = ReadSettingString(settings, "min_tls_version", "1.2"),
            UniversalSslEnabled = universalTask.Result,
            Certificates = certsTask.Result
        };
    }

    private async Task<bool> GetUniversalSslEnabledAsync(string apiToken, string zoneId, CancellationToken ct)
    {
        try
        {
            var root = await SendJsonAsync(apiToken, HttpMethod.Get, $"/zones/{Uri.EscapeDataString(zoneId)}/ssl/universal/settings", suppressErrorLog: true, ct: ct).ConfigureAwait(false);
            return TryGetResultObject(root, out var res) && GetBool(res, "enabled");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }

    private async Task<List<CertificatePackInfo>> ListCertificatePacksAsync(string apiToken, string zoneId, CancellationToken ct)
    {
        var list = new List<CertificatePackInfo>();
        try
        {
            var root = await SendJsonAsync(apiToken, HttpMethod.Get, $"/zones/{Uri.EscapeDataString(zoneId)}/ssl/certificate_packs?status=all", suppressErrorLog: true, ct: ct).ConfigureAwait(false);
            if (TryGetResultArray(root, out var arr))
            {
                foreach (var pack in arr.EnumerateArray())
                {
                    if (pack.ValueKind != JsonValueKind.Object) continue;
                    string? expiresOn = null;
                    if (pack.TryGetProperty("certificates", out var certsArr) && certsArr.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var c in certsArr.EnumerateArray())
                        {
                            expiresOn = GetNullableStr(c, "expires_on");
                            if (!string.IsNullOrWhiteSpace(expiresOn)) break;
                        }
                    }

                    list.Add(new CertificatePackInfo
                    {
                        Id = GetStr(pack, "id"),
                        Type = GetStr(pack, "type"),
                        Status = GetStr(pack, "status"),
                        Hosts = GetStrList(pack, "hosts"),
                        ValidityDays = GetNullableInt(pack, "validity_days"),
                        ExpiresOn = expiresOn
                    });
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Token mungkin tidak memiliki izin SSL and Certificates:Read
        }
        return list;
    }

    private async Task PatchZoneSettingAsync(string apiToken, string zoneId, string settingId, object value, CancellationToken ct)
    {
        await SendJsonAsync(
            apiToken,
            HttpMethod.Patch,
            $"/zones/{Uri.EscapeDataString(zoneId)}/settings/{Uri.EscapeDataString(settingId)}",
            new Dictionary<string, object> { ["value"] = value },
            ct: ct).ConfigureAwait(false);

        _logger?.Ok("CF-API", $"Updated zone setting '{settingId}' = '{value}'.", apiToken);
    }

    public Task UpdateSslModeAsync(string apiToken, string zoneId, string mode, CancellationToken ct = default)
        => PatchZoneSettingAsync(apiToken, zoneId, "ssl", mode, ct);

    public Task UpdateAlwaysUseHttpsAsync(string apiToken, string zoneId, bool enabled, CancellationToken ct = default)
        => PatchZoneSettingAsync(apiToken, zoneId, "always_use_https", enabled ? "on" : "off", ct);

    public Task UpdateAutomaticHttpsRewritesAsync(string apiToken, string zoneId, bool enabled, CancellationToken ct = default)
        => PatchZoneSettingAsync(apiToken, zoneId, "automatic_https_rewrites", enabled ? "on" : "off", ct);

    public Task UpdateMinTlsVersionAsync(string apiToken, string zoneId, string version, CancellationToken ct = default)
        => PatchZoneSettingAsync(apiToken, zoneId, "min_tls_version", version, ct);

    public async Task<CachingSettingsInfo> GetCachingSettingsAsync(string apiToken, string zoneId, CancellationToken ct = default)
    {
        var root = await SendJsonAsync(apiToken, HttpMethod.Get, $"/zones/{Uri.EscapeDataString(zoneId)}/settings/development_mode", ct: ct).ConfigureAwait(false);
        if (!TryGetResultObject(root, out var res))
        {
            return new CachingSettingsInfo();
        }

        return new CachingSettingsInfo
        {
            DevelopmentMode = GetBool(res, "value"),
            DevelopmentModeTimeRemaining = GetInt(res, "time_remaining")
        };
    }

    public Task SetDevelopmentModeAsync(string apiToken, string zoneId, bool enabled, CancellationToken ct = default)
        => PatchZoneSettingAsync(apiToken, zoneId, "development_mode", enabled ? "on" : "off", ct);

    public async Task PurgeEverythingAsync(string apiToken, string zoneId, CancellationToken ct = default)
    {
        await SendJsonAsync(
            apiToken,
            HttpMethod.Post,
            $"/zones/{Uri.EscapeDataString(zoneId)}/purge_cache",
            new Dictionary<string, object> { ["purge_everything"] = true },
            ct: ct).ConfigureAwait(false);

        _logger?.Ok("CF-API", $"Purged all cache for zone {zoneId}.", apiToken);
    }

    public async Task PurgeUrlsAsync(string apiToken, string zoneId, IReadOnlyList<string> urls, CancellationToken ct = default)
    {
        await SendJsonAsync(
            apiToken,
            HttpMethod.Post,
            $"/zones/{Uri.EscapeDataString(zoneId)}/purge_cache",
            new Dictionary<string, object> { ["files"] = urls },
            ct: ct).ConfigureAwait(false);

        _logger?.Ok("CF-API", $"Purged {urls.Count} custom URL(s) for zone {zoneId}.", apiToken);
    }

    public async Task<SecuritySettingsInfo> GetSecuritySettingsAsync(string apiToken, string zoneId, CancellationToken ct = default)
    {
        var secLevelTask = SafeGetSecurityLevelAsync(apiToken, zoneId, ct);
        var botFightTask = GetBotFightModeAsync(apiToken, zoneId, ct);
        var ipRulesTask = ListIpAccessRulesAsync(apiToken, zoneId, ct);

        await Task.WhenAll(secLevelTask, botFightTask, ipRulesTask).ConfigureAwait(false);

        return new SecuritySettingsInfo
        {
            SecurityLevel = secLevelTask.Result,
            BotFightMode = botFightTask.Result,
            IpRules = ipRulesTask.Result
        };
    }

    private async Task<string> SafeGetSecurityLevelAsync(string apiToken, string zoneId, CancellationToken ct)
    {
        try
        {
            var secRoot = await SendJsonAsync(apiToken, HttpMethod.Get, $"/zones/{Uri.EscapeDataString(zoneId)}/settings/security_level", suppressErrorLog: true, ct: ct).ConfigureAwait(false);
            return TryGetResultObject(secRoot, out var res) ? GetStr(res, "value", "medium") : "medium";
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger?.Warn("CF-API", $"Security level unavailable: {ex.Message}", apiToken);
            return "medium";
        }
    }

    public Task UpdateSecurityLevelAsync(string apiToken, string zoneId, string level, CancellationToken ct = default)
        => PatchZoneSettingAsync(apiToken, zoneId, "security_level", level, ct);

    private async Task<bool> GetBotFightModeAsync(string apiToken, string zoneId, CancellationToken ct)
    {
        try
        {
            var root = await SendJsonAsync(apiToken, HttpMethod.Get, $"/zones/{Uri.EscapeDataString(zoneId)}/bot_management", suppressErrorLog: true, ct: ct).ConfigureAwait(false);
            return TryGetResultObject(root, out var res) && GetBool(res, "fight_mode");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }

    public async Task UpdateBotFightModeAsync(string apiToken, string zoneId, bool enabled, CancellationToken ct = default)
    {
        try
        {
            await SendJsonAsync(
                apiToken,
                HttpMethod.Put,
                $"/zones/{Uri.EscapeDataString(zoneId)}/bot_management",
                new Dictionary<string, object> { ["fight_mode"] = enabled },
                ct: ct).ConfigureAwait(false);

            _logger?.Ok("CF-API", $"Updated Bot Fight Mode = {enabled}.", apiToken);
        }
        catch (CloudflareApiException ex) when (ex.StatusCode == 403)
        {
            throw new CloudflareApiException(
                "Bot Fight Mode requires 'Zone -> Bot Management: Edit' permission on your API Token.",
                403);
        }
    }

    private async Task<List<IpAccessRuleInfo>> ListIpAccessRulesAsync(string apiToken, string zoneId, CancellationToken ct)
    {
        var list = new List<IpAccessRuleInfo>();
        try
        {
            var page = 1;
            var totalPages = 1;
            while (page <= totalPages && page <= 20)
            {
                var root = await SendJsonAsync(
                    apiToken,
                    HttpMethod.Get,
                    $"/zones/{Uri.EscapeDataString(zoneId)}/firewall/access_rules/rules?per_page=100&page={page}",
                    suppressErrorLog: true,
                    ct: ct).ConfigureAwait(false);

                if (TryGetResultArray(root, out var arr))
                {
                    foreach (var r in arr.EnumerateArray())
                    {
                        if (r.ValueKind != JsonValueKind.Object) continue;
                        var hasCfg = r.TryGetProperty("configuration", out var cfg) && cfg.ValueKind == JsonValueKind.Object;
                        list.Add(new IpAccessRuleInfo
                        {
                            Id = GetStr(r, "id"),
                            Mode = GetStr(r, "mode", "block"),
                            Target = hasCfg ? GetStr(cfg, "target", "ip") : "ip",
                            Value = hasCfg ? GetStr(cfg, "value") : string.Empty,
                            Notes = GetStr(r, "notes"),
                            CreatedOn = GetNullableStr(r, "created_on")
                        });
                    }
                }

                totalPages = GetTotalPages(root);
                page++;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger?.Warn("CF-API", $"IP Access Rules unavailable (check Firewall Services:Read permission): {ex.Message}", apiToken);
        }
        return list;
    }

    public async Task<IpAccessRuleInfo> CreateIpAccessRuleAsync(string apiToken, string zoneId, IpAccessRuleCreateRequest request, CancellationToken ct = default)
    {
        var value = string.Equals(request.Target, "country", StringComparison.OrdinalIgnoreCase)
            ? request.Value.Trim().ToUpperInvariant()
            : request.Value.Trim();

        var payload = new Dictionary<string, object>
        {
            ["mode"] = request.Mode,
            ["configuration"] = new Dictionary<string, string>
            {
                ["target"] = request.Target,
                ["value"] = value
            },
            ["notes"] = request.Notes.Trim()
        };

        var root = await SendJsonAsync(apiToken, HttpMethod.Post, $"/zones/{Uri.EscapeDataString(zoneId)}/firewall/access_rules/rules", payload, ct: ct).ConfigureAwait(false);
        var hasRes = TryGetResultObject(root, out var r);
        JsonElement cfg = default;
        var hasCfg = hasRes && r.TryGetProperty("configuration", out cfg) && cfg.ValueKind == JsonValueKind.Object;

        var rule = new IpAccessRuleInfo
        {
            Id = hasRes ? GetStr(r, "id") : string.Empty,
            Mode = hasRes ? GetStr(r, "mode", request.Mode) : request.Mode,
            Target = hasCfg ? GetStr(cfg, "target", request.Target) : request.Target,
            Value = hasCfg ? GetStr(cfg, "value", value) : value,
            Notes = hasRes ? GetStr(r, "notes") : request.Notes,
            CreatedOn = hasRes ? GetNullableStr(r, "created_on") : null
        };

        _logger?.Ok("CF-API", $"Added IP Access Rule: {rule.Mode} {rule.Target}={rule.Value}.", apiToken);
        return rule;
    }

    public async Task DeleteIpAccessRuleAsync(string apiToken, string zoneId, string ruleId, CancellationToken ct = default)
    {
        await SendJsonAsync(
            apiToken,
            HttpMethod.Delete,
            $"/zones/{Uri.EscapeDataString(zoneId)}/firewall/access_rules/rules/{Uri.EscapeDataString(ruleId)}",
            ct: ct).ConfigureAwait(false);

        _logger?.Ok("CF-API", $"Deleted IP Access Rule {ruleId}.", apiToken);
    }

    // ==================== SINGLE REDIRECT RULES ====================

    private static RedirectRuleInfo MapRedirectRule(JsonElement raw, int index)
    {
        var isDynamic = false;
        var targetUrl = string.Empty;
        var statusCode = 301;
        var preserveQs = false;

        if (raw.ValueKind == JsonValueKind.Object &&
            raw.TryGetProperty("action_parameters", out var ap) &&
            ap.ValueKind == JsonValueKind.Object &&
            ap.TryGetProperty("from_value", out var fv) &&
            fv.ValueKind == JsonValueKind.Object)
        {
            statusCode = GetInt(fv, "status_code", 301);
            preserveQs = GetBool(fv, "preserve_query_string");
            if (fv.TryGetProperty("target_url", out var tu) && tu.ValueKind == JsonValueKind.Object)
            {
                var expr = GetNullableStr(tu, "expression");
                if (!string.IsNullOrEmpty(expr))
                {
                    isDynamic = true;
                    targetUrl = expr;
                }
                else
                {
                    targetUrl = GetStr(tu, "value");
                }
            }
        }

        return new RedirectRuleInfo
        {
            Id = GetStr(raw, "id", $"rule-{index}"),
            Description = GetStr(raw, "description"),
            Enabled = raw.ValueKind != JsonValueKind.Object || !raw.TryGetProperty("enabled", out var en) || en.ValueKind != JsonValueKind.False,
            Expression = GetStr(raw, "expression"),
            TargetUrl = targetUrl,
            TargetUrlType = isDynamic ? "dynamic" : "static",
            StatusCode = statusCode,
            PreserveQueryString = preserveQs
        };
    }

    public async Task<List<RedirectRuleInfo>> ListRedirectRulesAsync(string apiToken, string zoneId, CancellationToken ct = default)
    {
        try
        {
            var root = await SendJsonAsync(
                apiToken,
                HttpMethod.Get,
                $"/zones/{Uri.EscapeDataString(zoneId)}/rulesets/phases/http_request_dynamic_redirect/entrypoint",
                suppressErrorLog: true,
                ct: ct).ConfigureAwait(false);

            var list = new List<RedirectRuleInfo>();
            if (TryGetResultObject(root, out var res) &&
                res.TryGetProperty("rules", out var rulesArr) &&
                rulesArr.ValueKind == JsonValueKind.Array)
            {
                var idx = 0;
                foreach (var r in rulesArr.EnumerateArray())
                {
                    if (string.Equals(GetStr(r, "action"), "redirect", StringComparison.OrdinalIgnoreCase))
                    {
                        list.Add(MapRedirectRule(r, idx++));
                    }
                }
            }
            return list;
        }
        catch (CloudflareApiException ex) when (ex.StatusCode == 404)
        {
            return [];
        }
        catch (CloudflareApiException ex) when (ex.StatusCode == 403)
        {
            throw new CloudflareApiException(
                "Single Redirect Rules require 'Zone -> Single Redirect: Edit' (or 'Dynamic URL Redirects' / 'Transform Rules') permission on your API Token.",
                403);
        }
    }

    public async Task<List<RedirectRuleInfo>> SaveRedirectRulesAsync(string apiToken, string zoneId, IReadOnlyList<RedirectRuleInfo> rules, CancellationToken ct = default)
    {
        var cfRules = rules.Select(r =>
        {
            var targetUrlObj = string.Equals(r.TargetUrlType, "dynamic", StringComparison.OrdinalIgnoreCase)
                ? new Dictionary<string, object> { ["expression"] = r.TargetUrl }
                : new Dictionary<string, object> { ["value"] = r.TargetUrl };

            var dict = new Dictionary<string, object>
            {
                ["description"] = r.Description,
                ["enabled"] = r.Enabled,
                ["expression"] = r.Expression,
                ["action"] = "redirect",
                ["action_parameters"] = new Dictionary<string, object>
                {
                    ["from_value"] = new Dictionary<string, object>
                    {
                        ["status_code"] = r.StatusCode,
                        ["target_url"] = targetUrlObj,
                        ["preserve_query_string"] = r.PreserveQueryString
                    }
                }
            };

            if (!string.IsNullOrWhiteSpace(r.Id) && !r.Id.StartsWith("new-", StringComparison.OrdinalIgnoreCase))
            {
                dict["id"] = r.Id;
            }

            return dict;
        }).ToList();

        var payload = new Dictionary<string, object>
        {
            ["name"] = "Single Redirect Rules",
            ["kind"] = "zone",
            ["phase"] = "http_request_dynamic_redirect",
            ["rules"] = cfRules
        };

        JsonElement root;
        try
        {
            root = await SendJsonAsync(
                apiToken,
                HttpMethod.Put,
                $"/zones/{Uri.EscapeDataString(zoneId)}/rulesets/phases/http_request_dynamic_redirect/entrypoint",
                payload,
                ct: ct).ConfigureAwait(false);
        }
        catch (CloudflareApiException ex) when (ex.StatusCode == 403)
        {
            throw new CloudflareApiException(
                "Saving Single Redirect Rules requires 'Zone -> Single Redirect: Edit' (or 'Dynamic URL Redirects' / 'Transform Rules') permission on your API Token.",
                403);
        }

        var updated = new List<RedirectRuleInfo>();
        if (TryGetResultObject(root, out var res) &&
            res.TryGetProperty("rules", out var rulesArr) &&
            rulesArr.ValueKind == JsonValueKind.Array)
        {
            var idx = 0;
            foreach (var r in rulesArr.EnumerateArray())
            {
                if (string.Equals(GetStr(r, "action"), "redirect", StringComparison.OrdinalIgnoreCase))
                {
                    updated.Add(MapRedirectRule(r, idx++));
                }
            }
        }

        _logger?.Ok("CF-API", $"Saved {updated.Count} Single Redirect rule(s) for zone {zoneId}.", apiToken);
        return updated;
    }

    // ==================== ZERO TRUST: TUNNELS, ROUTES & ACCESS ====================

    private static CloudflareTunnelInfo MapTunnel(JsonElement raw, string cfAccountId, CloudflareAccountRecord account)
    {
        var conns = new List<TunnelConnectionInfo>();
        if (raw.ValueKind == JsonValueKind.Object &&
            raw.TryGetProperty("connections", out var connArr) &&
            connArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var c in connArr.EnumerateArray())
            {
                if (c.ValueKind != JsonValueKind.Object) continue;
                conns.Add(new TunnelConnectionInfo
                {
                    Id = GetStr(c, "id"),
                    ColoName = GetStr(c, "colo_name", "-"),
                    IsPendingReconnect = GetBool(c, "is_pending_reconnect"),
                    OriginIp = GetStr(c, "origin_ip", "-"),
                    OpenedAt = GetStr(c, "opened_at"),
                    ClientId = GetStr(c, "client_id"),
                    ClientVersion = GetStr(c, "client_version", "-")
                });
            }
        }

        var configSrc = GetStr(raw, "config_src", "cloudflare");
        var remoteConfig = GetBool(raw, "remote_config", string.Equals(configSrc, "cloudflare", StringComparison.OrdinalIgnoreCase));

        return new CloudflareTunnelInfo
        {
            Id = GetStr(raw, "id"),
            Name = GetStr(raw, "name"),
            Status = GetStr(raw, "status", conns.Count > 0 ? "healthy" : "inactive"),
            ConfigSource = configSrc,
            RemoteConfig = remoteConfig,
            CreatedAt = GetNullableStr(raw, "created_at"),
            ConnsActiveAt = GetNullableStr(raw, "conns_active_at"),
            Connections = conns,
            AccountRecordId = account.Id,
            AccountLabel = account.Label,
            AccountBadgeColor = account.BadgeColor,
            CfAccountId = cfAccountId
        };
    }

    public async Task<List<CloudflareTunnelInfo>> ListTunnelsAsync(string apiToken, string cfAccountId, CloudflareAccountRecord account, CancellationToken ct = default)
    {
        var list = new List<CloudflareTunnelInfo>();
        var page = 1;
        var totalPages = 1;

        while (page <= totalPages && page <= 20)
        {
            var root = await SendJsonAsync(
                apiToken,
                HttpMethod.Get,
                $"/accounts/{Uri.EscapeDataString(cfAccountId)}/cfd_tunnel?is_deleted=false&per_page=100&page={page}",
                ct: ct).ConfigureAwait(false);

            if (TryGetResultArray(root, out var arr))
            {
                foreach (var item in arr.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object)
                    {
                        list.Add(MapTunnel(item, cfAccountId, account));
                    }
                }
            }

            totalPages = GetTotalPages(root);
            page++;
        }

        _logger?.Ok("CF-API", $"Loaded {list.Count} tunnel(s) for '{account.Label}'.", apiToken);
        return list;
    }

    public async Task<CloudflareTunnelInfo> CreateTunnelAsync(string apiToken, string cfAccountId, string name, CloudflareAccountRecord account, CancellationToken ct = default)
    {
        var secretBytes = RandomNumberGenerator.GetBytes(32);
        var payload = new Dictionary<string, object>
        {
            ["name"] = name.Trim(),
            ["config_src"] = "cloudflare",
            ["tunnel_secret"] = Convert.ToBase64String(secretBytes)
        };

        var root = await SendJsonAsync(
            apiToken,
            HttpMethod.Post,
            $"/accounts/{Uri.EscapeDataString(cfAccountId)}/cfd_tunnel",
            payload,
            ct: ct).ConfigureAwait(false);

        if (!TryGetResultObject(root, out var res))
        {
            throw new CloudflareApiException("Cloudflare did not return the created tunnel object.", 500);
        }

        var tunnel = MapTunnel(res, cfAccountId, account);
        _logger?.Ok("CF-API", $"Created Cloudflare Tunnel '{tunnel.Name}' ({tunnel.Id}).", apiToken);
        return tunnel;
    }

    public async Task DeleteTunnelAsync(string apiToken, string cfAccountId, string tunnelId, bool forceCleanConnections = false, CancellationToken ct = default)
    {
        var acc = Uri.EscapeDataString(cfAccountId);
        var tid = Uri.EscapeDataString(tunnelId);
        if (forceCleanConnections)
        {
            try
            {
                await SendJsonAsync(apiToken, HttpMethod.Delete, $"/accounts/{acc}/cfd_tunnel/{tid}/connections", suppressErrorLog: true, ct: ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // Lanjutkan hapus tunnel jika tidak ada koneksi aktif
            }
        }

        await SendJsonAsync(apiToken, HttpMethod.Delete, $"/accounts/{acc}/cfd_tunnel/{tid}", ct: ct).ConfigureAwait(false);
        _logger?.Ok("CF-API", $"Deleted Cloudflare Tunnel {tunnelId}.", apiToken);
    }

    public async Task<string> GetTunnelTokenAsync(string apiToken, string cfAccountId, string tunnelId, CancellationToken ct = default)
    {
        var root = await SendJsonAsync(
            apiToken,
            HttpMethod.Get,
            $"/accounts/{Uri.EscapeDataString(cfAccountId)}/cfd_tunnel/{Uri.EscapeDataString(tunnelId)}/token",
            ct: ct).ConfigureAwait(false);

        if (root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty("result", out var res) &&
            res.ValueKind == JsonValueKind.String)
        {
            return res.GetString() ?? string.Empty;
        }

        return string.Empty;
    }

    public async Task<TunnelConfigInfo> GetTunnelConfigAsync(string apiToken, string cfAccountId, string tunnelId, CancellationToken ct = default)
    {
        try
        {
            var root = await SendJsonAsync(
                apiToken,
                HttpMethod.Get,
                $"/accounts/{Uri.EscapeDataString(cfAccountId)}/cfd_tunnel/{Uri.EscapeDataString(tunnelId)}/configurations",
                suppressErrorLog: true,
                ct: ct).ConfigureAwait(false);

            // Tunnel baru yang belum dikonfigurasi sering mengembalikan result: null
            if (!TryGetResultObject(root, out var result))
            {
                return new TunnelConfigInfo { TunnelId = tunnelId, FallbackService = "http_status:404" };
            }

            var version = GetInt(result, "version");
            var ingressList = new List<TunnelIngressRuleInfo>();
            var fallback = "http_status:404";

            if (result.TryGetProperty("config", out var cfg) &&
                cfg.ValueKind == JsonValueKind.Object &&
                cfg.TryGetProperty("ingress", out var ingArr) &&
                ingArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var rule in ingArr.EnumerateArray())
                {
                    if (rule.ValueKind != JsonValueKind.Object) continue;
                    var hostname = GetNullableStr(rule, "hostname");
                    var service = GetStr(rule, "service", "http_status:404");

                    if (string.IsNullOrWhiteSpace(hostname))
                    {
                        fallback = service;
                        continue;
                    }

                    TunnelOriginRequestInfo? originReq = null;
                    if (rule.TryGetProperty("originRequest", out var orEl) && orEl.ValueKind == JsonValueKind.Object)
                    {
                        var noTls = GetBool(orEl, "noTLSVerify");
                        var hostHdr = GetNullableStr(orEl, "httpHostHeader");
                        var sni = GetNullableStr(orEl, "originServerName");
                        Dictionary<string, JsonElement>? extraProps = null;

                        foreach (var prop in orEl.EnumerateObject())
                        {
                            if (prop.Name.Equals("noTLSVerify", StringComparison.OrdinalIgnoreCase) ||
                                prop.Name.Equals("httpHostHeader", StringComparison.OrdinalIgnoreCase) ||
                                prop.Name.Equals("originServerName", StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            extraProps ??= new Dictionary<string, JsonElement>(StringComparer.Ordinal);
                            extraProps[prop.Name] = prop.Value.Clone();
                        }

                        var parsedOrigin = new TunnelOriginRequestInfo
                        {
                            NoTlsVerify = noTls,
                            HttpHostHeader = hostHdr,
                            OriginServerName = sni,
                            AdditionalProperties = extraProps
                        };

                        if (parsedOrigin.HasAnySetting)
                        {
                            originReq = parsedOrigin;
                        }
                    }

                    ingressList.Add(new TunnelIngressRuleInfo
                    {
                        Hostname = hostname,
                        Path = GetNullableStr(rule, "path"),
                        Service = service,
                        OriginRequest = originReq
                    });
                }
            }

            return new TunnelConfigInfo
            {
                TunnelId = tunnelId,
                Version = version,
                Ingress = ingressList,
                FallbackService = fallback
            };
        }
        catch (CloudflareApiException ex) when (ex.StatusCode == 404)
        {
            return new TunnelConfigInfo { TunnelId = tunnelId, FallbackService = "http_status:404" };
        }
    }

    public async Task<TunnelConfigInfo> PutTunnelConfigAsync(
        string apiToken,
        string cfAccountId,
        string tunnelId,
        IReadOnlyList<TunnelIngressRuleInfo> ingress,
        string fallbackService = "http_status:404",
        CancellationToken ct = default)
    {
        var cfIngress = new List<Dictionary<string, object>>();

        foreach (var rule in ingress)
        {
            var entry = new Dictionary<string, object>
            {
                ["hostname"] = rule.Hostname.Trim(),
                ["service"] = rule.Service.Trim()
            };

            if (!string.IsNullOrWhiteSpace(rule.Path))
            {
                entry["path"] = rule.Path.Trim();
            }

            if (rule.OriginRequest is not null)
            {
                var orDict = new Dictionary<string, object>();
                if (rule.OriginRequest.AdditionalProperties is { Count: > 0 })
                {
                    foreach (var kv in rule.OriginRequest.AdditionalProperties)
                    {
                        orDict[kv.Key] = kv.Value;
                    }
                }
                if (rule.OriginRequest.NoTlsVerify)
                {
                    orDict["noTLSVerify"] = true;
                }
                if (!string.IsNullOrWhiteSpace(rule.OriginRequest.HttpHostHeader))
                {
                    orDict["httpHostHeader"] = rule.OriginRequest.HttpHostHeader.Trim();
                }
                if (!string.IsNullOrWhiteSpace(rule.OriginRequest.OriginServerName))
                {
                    orDict["originServerName"] = rule.OriginRequest.OriginServerName.Trim();
                }
                if (orDict.Count > 0)
                {
                    entry["originRequest"] = orDict;
                }
            }

            cfIngress.Add(entry);
        }

        // Catch-all wajib di urutan terakhir
        cfIngress.Add(new Dictionary<string, object>
        {
            ["service"] = string.IsNullOrWhiteSpace(fallbackService) ? "http_status:404" : fallbackService
        });

        var payload = new Dictionary<string, object>
        {
            ["config"] = new Dictionary<string, object>
            {
                ["ingress"] = cfIngress
            }
        };

        var root = await SendJsonAsync(
            apiToken,
            HttpMethod.Put,
            $"/accounts/{Uri.EscapeDataString(cfAccountId)}/cfd_tunnel/{Uri.EscapeDataString(tunnelId)}/configurations",
            payload,
            ct: ct).ConfigureAwait(false);

        var ver = TryGetResultObject(root, out var res) ? GetInt(res, "version") : 0;
        _logger?.Ok("CF-API", $"Updated tunnel ingress config (v{ver}, {ingress.Count} public hostname(s)).", apiToken);

        return new TunnelConfigInfo
        {
            TunnelId = tunnelId,
            Version = ver,
            Ingress = ingress.ToList(),
            FallbackService = string.IsNullOrWhiteSpace(fallbackService) ? "http_status:404" : fallbackService
        };
    }

    public async Task<List<TunnelRouteInfo>> ListTunnelRoutesAsync(string apiToken, string cfAccountId, string? tunnelId = null, CancellationToken ct = default)
    {
        var list = new List<TunnelRouteInfo>();
        var page = 1;
        var totalPages = 1;

        while (page <= totalPages && page <= 20)
        {
            var qs = $"is_deleted=false&per_page=100&page={page}";
            if (!string.IsNullOrWhiteSpace(tunnelId))
            {
                qs += $"&tunnel_id={Uri.EscapeDataString(tunnelId)}";
            }

            var root = await SendJsonAsync(
                apiToken,
                HttpMethod.Get,
                $"/accounts/{Uri.EscapeDataString(cfAccountId)}/teamnet/routes?{qs}",
                suppressErrorLog: true,
                ct: ct).ConfigureAwait(false);

            if (TryGetResultArray(root, out var arr))
            {
                foreach (var r in arr.EnumerateArray())
                {
                    if (r.ValueKind != JsonValueKind.Object) continue;
                    list.Add(new TunnelRouteInfo
                    {
                        Id = GetStr(r, "id"),
                        Network = GetStr(r, "network"),
                        TunnelId = GetStr(r, "tunnel_id"),
                        TunnelName = GetNullableStr(r, "tunnel_name"),
                        Comment = GetStr(r, "comment"),
                        VirtualNetworkId = GetNullableStr(r, "virtual_network_id"),
                        CreatedAt = GetStr(r, "created_at")
                    });
                }
            }

            totalPages = GetTotalPages(root);
            page++;
        }

        return list;
    }

    public async Task<TunnelRouteInfo> CreateTunnelRouteAsync(string apiToken, string cfAccountId, string network, string tunnelId, string? comment = null, CancellationToken ct = default)
    {
        var payload = new Dictionary<string, object>
        {
            ["network"] = network.Trim(),
            ["tunnel_id"] = tunnelId,
            ["comment"] = comment?.Trim() ?? string.Empty
        };

        var root = await SendJsonAsync(
            apiToken,
            HttpMethod.Post,
            $"/accounts/{Uri.EscapeDataString(cfAccountId)}/teamnet/routes",
            payload,
            ct: ct).ConfigureAwait(false);

        var hasRes = TryGetResultObject(root, out var r);
        var route = new TunnelRouteInfo
        {
            Id = hasRes ? GetStr(r, "id") : string.Empty,
            Network = hasRes ? GetStr(r, "network", network) : network,
            TunnelId = hasRes ? GetStr(r, "tunnel_id", tunnelId) : tunnelId,
            TunnelName = hasRes ? GetNullableStr(r, "tunnel_name") : null,
            Comment = hasRes ? GetStr(r, "comment") : (comment ?? string.Empty),
            VirtualNetworkId = hasRes ? GetNullableStr(r, "virtual_network_id") : null,
            CreatedAt = hasRes ? GetStr(r, "created_at") : string.Empty
        };

        _logger?.Ok("CF-API", $"Added private CIDR route {route.Network} to tunnel {tunnelId}.", apiToken);
        return route;
    }

    public async Task DeleteTunnelRouteAsync(string apiToken, string cfAccountId, string routeId, CancellationToken ct = default)
    {
        await SendJsonAsync(
            apiToken,
            HttpMethod.Delete,
            $"/accounts/{Uri.EscapeDataString(cfAccountId)}/teamnet/routes/{Uri.EscapeDataString(routeId)}",
            ct: ct).ConfigureAwait(false);

        _logger?.Ok("CF-API", $"Deleted private CIDR route {routeId}.", apiToken);
    }

    public async Task<List<ZeroTrustAccessAppInfo>> ListAccessApplicationsAsync(string apiToken, string cfAccountId, CloudflareAccountRecord account, CancellationToken ct = default)
    {
        var list = new List<ZeroTrustAccessAppInfo>();
        try
        {
            var page = 1;
            var totalPages = 1;
            while (page <= totalPages && page <= 20)
            {
                var root = await SendJsonAsync(
                    apiToken,
                    HttpMethod.Get,
                    $"/accounts/{Uri.EscapeDataString(cfAccountId)}/access/apps?per_page=100&page={page}",
                    suppressErrorLog: true,
                    ct: ct).ConfigureAwait(false);

                if (TryGetResultArray(root, out var arr))
                {
                    foreach (var app in arr.EnumerateArray())
                    {
                        if (app.ValueKind != JsonValueKind.Object) continue;
                        var policyCount = 0;
                        if (app.TryGetProperty("policies", out var pol) && pol.ValueKind == JsonValueKind.Array)
                        {
                            policyCount = pol.GetArrayLength();
                        }

                        list.Add(new ZeroTrustAccessAppInfo
                        {
                            Id = GetStr(app, "id"),
                            Name = GetStr(app, "name"),
                            Domain = GetStr(app, "domain"),
                            Type = GetStr(app, "type", "self_hosted"),
                            SessionDuration = GetStr(app, "session_duration", "24h"),
                            PolicyCount = policyCount,
                            AccountLabel = account.Label,
                            AccountBadgeColor = account.BadgeColor
                        });
                    }
                }

                totalPages = GetTotalPages(root);
                page++;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Token mungkin belum memiliki izin Access: Apps & Policies Read
        }

        return list;
    }
}
