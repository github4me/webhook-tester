using System.Text;

namespace WebhookTester.Core.Requests;

/// <summary>
/// Rebuilds a captured request as HTTP text. The result is faithful to the content the
/// listener received, not a byte-for-byte copy of what the sender put on the wire.
/// </summary>
public static class RawRequestBuilder
{
    /// <summary>The complete request text.</summary>
    public static string Build(CapturedRequest request) => Build(request, int.MaxValue);

    /// <summary>The request text with the body cut at the display limit.</summary>
    public static string BuildPreview(CapturedRequest request) => Build(request, BodyInterpreter.DisplayLimitBytes);

    private static string Build(CapturedRequest request, int maxBodyChars)
    {
        var builder = new StringBuilder();
        builder.Append(request.Method).Append(' ')
            .Append(request.Path).Append(request.QueryString).Append(' ')
            .Append(request.Protocol).Append("\r\n");

        foreach (var header in request.Headers)
        {
            builder.Append(header.Name).Append(": ").Append(header.Value).Append("\r\n");
        }

        builder.Append("\r\n");

        if (request.Body.Length > 0)
        {
            var text = BodyInterpreter.DecodeText(request.ContentType, request.Body);
            if (text is null)
            {
                builder.Append("[binary content, ").Append(request.Body.Length).Append(" bytes]");
            }
            else
            {
                builder.Append(BodyInterpreter.TakePrefix(text, maxBodyChars));
            }
        }

        return builder.ToString();
    }
}
