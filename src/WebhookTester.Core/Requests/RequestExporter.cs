using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WebhookTester.Core.Requests;

/// <summary>Writes captured requests as JSON for saving to a file. Nothing is redacted.</summary>
public static class RequestExporter
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string ToJson(CapturedRequest request) =>
        JsonSerializer.Serialize(ToDto(request), Options);

    public static string ToJson(IEnumerable<CapturedRequest> oldestFirst, DateTimeOffset exportedAt, string? tunnelUrl)
    {
        var requests = oldestFirst.Select(ToDto).ToList();
        return JsonSerializer.Serialize(new ExportDto(exportedAt, tunnelUrl, requests.Count, requests), Options);
    }

    /// <summary>For example <c>webhook-20261202-140211-POST.json</c>.</summary>
    public static string SuggestFileName(CapturedRequest request)
    {
        var method = new string(request.Method.Where(char.IsAsciiLetter).ToArray()).ToUpperInvariant();
        if (method.Length == 0)
        {
            method = "REQUEST";
        }

        return $"webhook-{Stamp(request.ReceivedAt)}-{method}.json";
    }

    /// <summary>For example <c>webhooks-20261202-140500.json</c>.</summary>
    public static string SuggestFileName(DateTimeOffset exportedAt) => $"webhooks-{Stamp(exportedAt)}.json";

    private static string Stamp(DateTimeOffset time) =>
        time.ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

    private static RequestDto ToDto(CapturedRequest request)
    {
        var (body, bodyBase64) = SplitBody(request.ContentType, request.Body);

        return new RequestDto(
            request.Id,
            request.ReceivedAt,
            request.Method,
            request.Path,
            request.QueryString,
            BodyInterpreter.ParsePairs(request.QueryString).Select(p => new NameValueDto(p.Key, p.Value)).ToList(),
            ToDtos(request.Headers),
            request.SenderAddress,
            request.ContentType,
            request.Body.Length,
            body,
            bodyBase64,
            request.BodyTooLarge,
            RawRequestBuilder.Build(request),
            new ResponseDto(request.Response.StatusCode, request.Response.Body),
            request.Forward is null ? null : ToDto(request.Forward));
    }

    private static ForwardDto ToDto(ForwardResult forward)
    {
        var (body, bodyBase64) = SplitBody(forward.ResponseContentType, forward.ResponseBody);

        return new ForwardDto(
            forward.TargetUrl,
            forward.StatusCode,
            forward.DurationMs,
            forward.Error,
            ToDtos(forward.ResponseHeaders),
            body,
            bodyBase64);
    }

    private static List<NameValueDto> ToDtos(IReadOnlyList<HeaderEntry> headers) =>
        headers.Select(h => new NameValueDto(h.Name, h.Value)).ToList();

    /// <summary>Text bodies are saved as text; anything else as base64.</summary>
    private static (string? Text, string? Base64) SplitBody(string? contentType, byte[] body)
    {
        if (body.Length == 0)
        {
            return (string.Empty, null);
        }

        var text = BodyInterpreter.DecodeText(contentType, body);
        return text is null ? (null, Convert.ToBase64String(body)) : (text, null);
    }

    private sealed record NameValueDto(string Name, string Value);

    private sealed record ResponseDto(int StatusCode, string Body);

    private sealed record ForwardDto(
        string TargetUrl,
        int? StatusCode,
        long DurationMs,
        string? Error,
        IReadOnlyList<NameValueDto> ResponseHeaders,
        string? ResponseBody,
        string? ResponseBodyBase64);

    private sealed record RequestDto(
        Guid Id,
        DateTimeOffset ReceivedAt,
        string Method,
        string Path,
        string QueryString,
        IReadOnlyList<NameValueDto> Query,
        IReadOnlyList<NameValueDto> Headers,
        string? SenderAddress,
        string? ContentType,
        long BodySize,
        string? Body,
        string? BodyBase64,
        bool BodyTooLarge,
        string Raw,
        ResponseDto Response,
        ForwardDto? Forward);

    private sealed record ExportDto(
        DateTimeOffset ExportedAt,
        string? TunnelUrl,
        int Count,
        IReadOnlyList<RequestDto> Requests);
}
