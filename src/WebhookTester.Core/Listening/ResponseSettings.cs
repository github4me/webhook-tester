using System.Text.Json;
using WebhookTester.Core.Requests;

namespace WebhookTester.Core.Listening;

/// <summary>
/// The fixed response sent to every webhook sender. Written from the UI thread and read
/// from listener threads, so the status code and body are always swapped together.
/// </summary>
public sealed class ResponseSettings
{
    public const int MinStatusCode = 200;
    public const int MaxStatusCode = 599;

    private readonly Lock _gate = new();
    private SentResponse _current = new(200, string.Empty);

    public int StatusCode => Snapshot().StatusCode;

    public string Body => Snapshot().Body;

    /// <summary>Returns false and changes nothing when the code is outside 200 to 599.</summary>
    public bool TrySetStatusCode(int code)
    {
        if (code < MinStatusCode || code > MaxStatusCode)
        {
            return false;
        }

        lock (_gate)
        {
            _current = _current with { StatusCode = code };
        }

        return true;
    }

    public void SetBody(string? body)
    {
        lock (_gate)
        {
            _current = _current with { Body = body ?? string.Empty };
        }
    }

    public SentResponse Snapshot()
    {
        lock (_gate)
        {
            return _current;
        }
    }

    /// <summary>HTTP does not allow a body with 204 or 304.</summary>
    public static bool BodyIsSent(int statusCode) => statusCode is not (204 or 304);

    /// <summary>Empty text counts as valid, because it means no body.</summary>
    public static bool IsValidJson(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        try
        {
            using var document = JsonDocument.Parse(text);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
