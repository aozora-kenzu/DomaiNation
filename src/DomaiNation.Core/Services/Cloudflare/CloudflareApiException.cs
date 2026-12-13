namespace DomaiNation.Core.Services.Cloudflare;

public sealed class CloudflareApiErrorDetail
{
    public int Code { get; set; }
    public string Message { get; set; } = string.Empty;
}

public sealed class CloudflareApiException : Exception
{
    public int StatusCode { get; }
    public IReadOnlyList<CloudflareApiErrorDetail> Errors { get; }

    public CloudflareApiException(string message, int statusCode, IReadOnlyList<CloudflareApiErrorDetail>? errors = null)
        : base(message)
    {
        StatusCode = statusCode;
        Errors = errors ?? [];
    }
}
