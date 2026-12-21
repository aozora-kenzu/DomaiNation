using System.Text;
using System.Text.Json;
using DomaiNation.Core.Models;

namespace DomaiNation.Core.Services.Cloudflare;

/// <summary>
/// Utilitas konversi & parsing DNS Records ke/dari format JSON dan BIND zone file (.txt).
/// </summary>
public static class DnsBindParser
{
    private static readonly HashSet<string> SupportedTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "A", "AAAA", "CNAME", "TXT", "MX", "NS", "SRV", "CAA", "PTR", "HTTPS", "SVCB"
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public static string ExportToJson(string zoneName, string zoneId, IEnumerable<DnsRecordInfo> records)
    {
        var envelope = new DnsJsonExportEnvelope
        {
            ZoneName = zoneName,
            ZoneId = zoneId,
            ExportedAt = DateTimeOffset.UtcNow,
            Records = records.Select(r => new DnsRecordUpsertRequest
            {
                Type = r.Type,
                Name = r.Name,
                Content = r.Content,
                Ttl = r.Ttl,
                Proxied = r.Proxiable ? r.Proxied : false,
                Priority = r.Priority,
                Comment = string.IsNullOrWhiteSpace(r.Comment) ? null : r.Comment
            }).ToList()
        };

        return JsonSerializer.Serialize(envelope, JsonOptions);
    }

    public static string ExportToBind(string zoneName, IEnumerable<DnsRecordInfo> records)
    {
        var sb = new StringBuilder();
        sb.AppendLine($";; Domain:     {zoneName}");
        sb.AppendLine($";; Exported:   {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss} UTC by DomaiNation");
        sb.AppendLine();

        foreach (var r in records)
        {
            var ttl = r.Ttl <= 1 ? 1 : r.Ttl;
            var fqdn = r.Name.EndsWith('.') ? r.Name : $"{r.Name}.";
            var content = r.Type.Equals("TXT", StringComparison.OrdinalIgnoreCase) && !r.Content.StartsWith('"')
                ? $"\"{r.Content.Replace("\"", "\\\"")}\""
                : r.Content;

            if (r.Type.Equals("MX", StringComparison.OrdinalIgnoreCase))
            {
                var prio = r.Priority ?? 10;
                sb.AppendLine($"{fqdn}\t{ttl}\tIN\tMX\t{prio}\t{content}");
            }
            else if (r.Type.Equals("SRV", StringComparison.OrdinalIgnoreCase))
            {
                var srvTokens = content.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
                if (srvTokens.Length >= 4 &&
                    int.TryParse(srvTokens[0], out var inlinePrio) &&
                    int.TryParse(srvTokens[1], out _) &&
                    int.TryParse(srvTokens[2], out _))
                {
                    var prio = r.Priority ?? inlinePrio;
                    var rest = string.Join(" ", srvTokens.Skip(1));
                    sb.AppendLine($"{fqdn}\t{ttl}\tIN\tSRV\t{prio}\t{rest}");
                }
                else
                {
                    var prio = r.Priority ?? 10;
                    sb.AppendLine($"{fqdn}\t{ttl}\tIN\tSRV\t{prio}\t{content}");
                }
            }
            else
            {
                sb.AppendLine($"{fqdn}\t{ttl}\tIN\t{r.Type.ToUpperInvariant()}\t{content}");
            }
        }

        return sb.ToString();
    }

    public static List<DnsRecordUpsertRequest> ParseJsonRecords(string jsonContent)
    {
        if (string.IsNullOrWhiteSpace(jsonContent))
        {
            return [];
        }

        var trimmed = jsonContent.Trim();
        if (trimmed.StartsWith('['))
        {
            return JsonSerializer.Deserialize<List<DnsRecordUpsertRequest>>(trimmed, JsonOptions) ?? [];
        }

        var envelope = JsonSerializer.Deserialize<DnsJsonExportEnvelope>(trimmed, JsonOptions);
        return envelope?.Records ?? [];
    }

    /// <summary>
    /// Mem-parsing baris-baris file BIND sederhana menjadi daftar request DNS record.
    /// </summary>
    public static List<DnsRecordUpsertRequest> ParseBindText(string bindContent, string zoneName)
    {
        var results = new List<DnsRecordUpsertRequest>();
        if (string.IsNullOrWhiteSpace(bindContent))
        {
            return results;
        }

        var lines = bindContent.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith(';') || line.StartsWith('$'))
            {
                continue;
            }

            // Potong komentar inline (kecuali di dalam tanda kutip TXT)
            var commentIdx = FindInlineCommentIndex(line);
            if (commentIdx >= 0)
            {
                line = line[..commentIdx].Trim();
            }

            if (string.IsNullOrEmpty(line))
            {
                continue;
            }

            var tokens = TokenizeBindLine(line);
            if (tokens.Count < 4)
            {
                continue;
            }

            var idx = 0;
            var name = tokens[idx++].TrimEnd('.');
            if (name == "@")
            {
                name = zoneName;
            }

            var ttl = 1;
            if (idx < tokens.Count && int.TryParse(tokens[idx], out var parsedTtl))
            {
                ttl = parsedTtl <= 1 ? 1 : parsedTtl;
                idx++;
            }

            if (idx < tokens.Count && tokens[idx].Equals("IN", StringComparison.OrdinalIgnoreCase))
            {
                idx++;
            }

            if (idx >= tokens.Count)
            {
                continue;
            }

            var type = tokens[idx++].ToUpperInvariant();
            if (!SupportedTypes.Contains(type) || idx >= tokens.Count)
            {
                continue;
            }

            int? priority = null;
            string content;
            if (type == "MX")
            {
                if (!int.TryParse(tokens[idx], out var prio) || prio < 0 || prio > 65535)
                {
                    continue;
                }

                priority = prio;
                idx++;
                if (idx >= tokens.Count)
                {
                    continue;
                }

                content = string.Join(" ", tokens.Skip(idx)).Trim().TrimEnd('.');
            }
            else if (type == "SRV")
            {
                // Format BIND SRV standar: <priority> <weight> <port> <target>
                if (tokens.Count - idx < 4 ||
                    !int.TryParse(tokens[idx], out var srvPrio) || srvPrio < 0 || srvPrio > 65535 ||
                    !int.TryParse(tokens[idx + 1], out var srvWeight) || srvWeight < 0 || srvWeight > 65535 ||
                    !int.TryParse(tokens[idx + 2], out var srvPort) || srvPort < 0 || srvPort > 65535)
                {
                    continue;
                }

                priority = srvPrio;
                var rawTarget = tokens[idx + 3].Trim();
                var srvTarget = rawTarget == "." ? "." : rawTarget.TrimEnd('.');
                if (string.IsNullOrWhiteSpace(srvTarget))
                {
                    continue;
                }

                content = $"{srvWeight} {srvPort} {srvTarget}";
            }
            else
            {
                content = string.Join(" ", tokens.Skip(idx)).Trim();
                if (type == "TXT" && content.Length >= 2 && content.StartsWith('"') && content.EndsWith('"'))
                {
                    content = content[1..^1].Replace("\\\"", "\"");
                }
                else if (type is "CNAME" or "NS" or "PTR")
                {
                    content = content.TrimEnd('.');
                }
            }

            results.Add(new DnsRecordUpsertRequest
            {
                Type = type,
                Name = name,
                Content = content,
                Ttl = ttl,
                Priority = priority,
                Proxied = false
            });
        }

        return results;
    }

    private static int FindInlineCommentIndex(string line)
    {
        var inQuotes = false;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"' && (i == 0 || line[i - 1] != '\\'))
            {
                inQuotes = !inQuotes;
            }
            else if (line[i] == ';' && !inQuotes)
            {
                return i;
            }
        }

        return -1;
    }

    private static List<string> TokenizeBindLine(string line)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == '"' && (i == 0 || line[i - 1] != '\\'))
            {
                inQuotes = !inQuotes;
                current.Append(ch);
            }
            else if (char.IsWhiteSpace(ch) && !inQuotes)
            {
                if (current.Length > 0)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                }
            }
            else
            {
                current.Append(ch);
            }
        }

        if (current.Length > 0)
        {
            tokens.Add(current.ToString());
        }

        return tokens;
    }
}
