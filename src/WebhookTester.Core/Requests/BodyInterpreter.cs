using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace WebhookTester.Core.Requests;

public enum BodyKind
{
    Empty,
    Json,
    InvalidJson,
    Form,
    Text,
    Binary,
}

/// <summary>A body prepared for display. <see cref="Text"/> is null for empty and binary bodies.</summary>
public sealed record BodyView(
    BodyKind Kind,
    string? Text,
    IReadOnlyList<KeyValuePair<string, string>>? Fields,
    long SizeBytes,
    bool Truncated);

public static class BodyInterpreter
{
    /// <summary>Bodies larger than this are shown cut off and unformatted.</summary>
    public const int DisplayLimitBytes = 256 * 1024;

    private static readonly JsonSerializerOptions IndentedJson = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static BodyView Interpret(string? contentType, byte[] body)
    {
        if (body.Length == 0)
        {
            return new BodyView(BodyKind.Empty, null, null, 0, false);
        }

        var text = DecodeText(contentType, body);
        if (text is null)
        {
            return new BodyView(BodyKind.Binary, null, null, body.Length, false);
        }

        if (body.Length > DisplayLimitBytes)
        {
            return new BodyView(BodyKind.Text, TakePrefix(text, DisplayLimitBytes), null, body.Length, true);
        }

        var mediaType = ParseContentType(contentType).MediaType;

        if (IsJsonMediaType(mediaType))
        {
            return TryFormatJson(text, out var formatted)
                ? new BodyView(BodyKind.Json, formatted, null, body.Length, false)
                : new BodyView(BodyKind.InvalidJson, text, null, body.Length, false);
        }

        if (mediaType == "application/x-www-form-urlencoded")
        {
            return new BodyView(BodyKind.Form, text, ParsePairs(text), body.Length, false);
        }

        // Many senders post JSON without saying so.
        if ((mediaType is null || mediaType == "text/plain") && LooksLikeJson(text) && TryFormatJson(text, out var sniffed))
        {
            return new BodyView(BodyKind.Json, sniffed, null, body.Length, false);
        }

        return new BodyView(BodyKind.Text, text, null, body.Length, false);
    }

    /// <summary>Returns the body as text, or null when it is not text in its declared or default encoding.</summary>
    public static string? DecodeText(string? contentType, byte[] body)
    {
        if (body.Length == 0)
        {
            return string.Empty;
        }

        var (mediaType, charset) = ParseContentType(contentType);

        string text;
        try
        {
            text = ResolveStrictEncoding(charset).GetString(body);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }

        // A declared text type is trusted. Anything else must also look like text.
        if (!IsTextMediaType(mediaType) && text.Contains('\0'))
        {
            return null;
        }

        return text;
    }

    /// <summary>Splits a query string or form body into decoded name and value pairs.</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> ParsePairs(string queryOrForm)
    {
        var pairs = new List<KeyValuePair<string, string>>();
        foreach (var entry in QueryHelpers.ParseQuery(queryOrForm))
        {
            foreach (var value in entry.Value)
            {
                pairs.Add(new KeyValuePair<string, string>(entry.Key, value ?? string.Empty));
            }
        }

        return pairs;
    }

    /// <summary>Cuts text to at most <paramref name="maxChars"/> characters without splitting a surrogate pair.</summary>
    public static string TakePrefix(string text, int maxChars)
    {
        if (text.Length <= maxChars)
        {
            return text;
        }

        var length = char.IsHighSurrogate(text[maxChars - 1]) ? maxChars - 1 : maxChars;
        return text[..length];
    }

    private static (string? MediaType, string? Charset) ParseContentType(string? contentType)
    {
        if (!string.IsNullOrWhiteSpace(contentType) && MediaTypeHeaderValue.TryParse(contentType, out var parsed))
        {
            return (parsed.MediaType?.ToLowerInvariant(), parsed.CharSet?.Trim('"'));
        }

        return (null, null);
    }

    private static Encoding ResolveStrictEncoding(string? charset)
    {
        if (!string.IsNullOrWhiteSpace(charset))
        {
            try
            {
                return Encoding.GetEncoding(charset, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
            }
            catch (ArgumentException)
            {
                // Unknown charset name: fall through to UTF-8.
            }
        }

        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    }

    private static bool IsJsonMediaType(string? mediaType) =>
        mediaType is not null
        && (mediaType == "application/json" || mediaType.EndsWith("+json", StringComparison.Ordinal));

    private static bool IsTextMediaType(string? mediaType) =>
        mediaType is not null
        && (mediaType.StartsWith("text/", StringComparison.Ordinal)
            || IsJsonMediaType(mediaType)
            || mediaType == "application/xml"
            || mediaType.EndsWith("+xml", StringComparison.Ordinal)
            || mediaType == "application/x-www-form-urlencoded"
            || mediaType == "application/javascript");

    private static bool LooksLikeJson(string text)
    {
        var trimmed = text.AsSpan().TrimStart();
        return trimmed.Length > 0 && (trimmed[0] == '{' || trimmed[0] == '[');
    }

    private static bool TryFormatJson(string text, out string formatted)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            formatted = JsonSerializer.Serialize(document.RootElement, IndentedJson);
            return true;
        }
        catch (JsonException)
        {
            formatted = string.Empty;
            return false;
        }
    }
}
