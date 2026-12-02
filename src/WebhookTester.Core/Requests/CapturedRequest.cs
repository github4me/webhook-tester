namespace WebhookTester.Core.Requests;

public sealed record HeaderEntry(string Name, string Value);

/// <summary>What the app sent back to the webhook sender.</summary>
public sealed record SentResponse(int StatusCode, string Body);

/// <summary>
/// Outcome of forwarding a captured request to a local address.
/// <see cref="StatusCode"/> is null and <see cref="Error"/> is set when the target
/// could not be reached or did not answer in time.
/// </summary>
public sealed record ForwardResult(
    string TargetUrl,
    int? StatusCode,
    long DurationMs,
    string? Error,
    IReadOnlyList<HeaderEntry> ResponseHeaders,
    byte[] ResponseBody)
{
    public string? ResponseContentType => HeaderLookup.Find(ResponseHeaders, "Content-Type");
}

public sealed record CapturedRequest(
    Guid Id,
    DateTimeOffset ReceivedAt,
    string Method,
    string Path,
    string QueryString,
    string Protocol,
    IReadOnlyList<HeaderEntry> Headers,
    byte[] Body,
    bool BodyTooLarge,
    SentResponse Response,
    ForwardResult? Forward = null)
{
    public string? ContentType => HeaderLookup.Find(Headers, "Content-Type");

    /// <summary>The original sender as reported by Cloudflare, when the request came through the tunnel.</summary>
    public string? SenderAddress => HeaderLookup.Find(Headers, "Cf-Connecting-Ip");
}

internal static class HeaderLookup
{
    public static string? Find(IReadOnlyList<HeaderEntry> headers, string name)
    {
        foreach (var header in headers)
        {
            if (string.Equals(header.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return header.Value;
            }
        }

        return null;
    }
}
