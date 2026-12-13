namespace DomaiNation.Core.Models;

public sealed class RedirectRuleInfo
{
    public string Id { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public string Expression { get; set; } = string.Empty;
    public string TargetUrl { get; set; } = string.Empty;
    public string TargetUrlType { get; set; } = "static"; // "static" or "dynamic"
    public int StatusCode { get; set; } = 301;
    public bool PreserveQueryString { get; set; } = true;
}

public sealed class RedirectRuleUpsertRequest
{
    public string Description { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public string Expression { get; set; } = string.Empty;
    public string TargetUrl { get; set; } = string.Empty;
    public string TargetUrlType { get; set; } = "static";
    public int StatusCode { get; set; } = 301;
    public bool PreserveQueryString { get; set; } = true;
}

public sealed class DnsPropagationResolverResult
{
    public string ResolverName { get; set; } = string.Empty;
    public string ResolverEndpoint { get; set; } = string.Empty;
    public bool Success { get; set; }
    public int StatusCode { get; set; }
    public long LatencyMs { get; set; }
    public List<string> Answers { get; set; } = [];
    public string? ErrorMessage { get; set; }

    public string AnswersDisplay => Answers.Count > 0 ? string.Join(" | ", Answers) : (ErrorMessage ?? "No records");
}

public sealed class DnsPropagationResult
{
    public string Hostname { get; set; } = string.Empty;
    public string RecordType { get; set; } = "A";
    public DateTimeOffset CheckedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<DnsPropagationResolverResult> Results { get; set; } = [];
}
