using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using WebhookTester.Core.Requests;

namespace WebhookTester.Core.Forwarding;

/// <summary>
/// Sends a captured request on to an address the user chose, usually a service on this
/// machine, and reports what came back. Used when the user clicks Forward on a request,
/// and for every incoming request while Auto forward is on.
/// </summary>
public sealed class RequestForwarder : IDisposable
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private const int MaxResponseBytes = 10 * 1024 * 1024;

    // Connection-level headers describe one hop and must not be passed on. Host and
    // Content-Length are set by HttpClient for the new request.
    private static readonly HashSet<string> SkippedRequestHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Connection",
        "Keep-Alive",
        "Transfer-Encoding",
        "Upgrade",
        "TE",
        "Trailer",
        "Proxy-Authenticate",
        "Proxy-Authorization",
        "Host",
        "Content-Length",
    };

    private readonly HttpClient _client = CreateClient(skipCertificateChecks: false);

    // Local development certificates are usually untrusted, so checks are skipped for
    // loopback targets only. This client is never used for any other host.
    private readonly HttpClient _loopbackClient = CreateClient(skipCertificateChecks: true);

    /// <summary>Accepts an absolute http or https URL and nothing else.</summary>
    public static bool TryParseTarget(string? text, [NotNullWhen(true)] out Uri? target)
    {
        target = null;
        if (string.IsNullOrWhiteSpace(text)
            || !Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || uri.Host.Length == 0)
        {
            return false;
        }

        target = uri;
        return true;
    }

    /// <summary>
    /// Joins the target with the captured path and query. A path on the target is kept as a
    /// prefix: <c>http://localhost:8123/api</c> plus <c>/hook</c> gives <c>/api/hook</c>.
    /// A request to the root adds nothing, so a target that names an endpoint is hit exactly:
    /// <c>http://localhost:8123/api/hook</c> plus <c>/</c> gives <c>/api/hook</c>, not <c>/api/hook/</c>,
    /// which a strict endpoint would refuse.
    /// </summary>
    public static Uri BuildTargetUrl(Uri target, string path, string queryString)
    {
        if (path is "" or "/")
        {
            return new Uri(target.GetLeftPart(UriPartial.Authority) + target.AbsolutePath + queryString);
        }

        var prefix = target.AbsolutePath.TrimEnd('/');
        var suffix = path.StartsWith('/') ? path : "/" + path;
        return new Uri(target.GetLeftPart(UriPartial.Authority) + prefix + suffix + queryString);
    }

    /// <summary>Never throws for network failures or timeouts. They come back in <see cref="ForwardResult.Error"/>.</summary>
    public async Task<ForwardResult> ForwardAsync(Uri target, CapturedRequest request, CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        var targetUrl = target.ToString();

        try
        {
            var url = BuildTargetUrl(target, request.Path, request.QueryString);
            targetUrl = url.ToString();

            using var message = BuildMessage(url, request);
            var client = target.IsLoopback ? _loopbackClient : _client;

            using var response = await client.SendAsync(message, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);

            var headers = response.Headers
                .Concat(response.Content.Headers)
                .SelectMany(header => header.Value.Select(value => new HeaderEntry(header.Key, value)))
                .ToList();

            return new ForwardResult(targetUrl, (int)response.StatusCode, stopwatch.ElapsedMilliseconds, null, headers, body);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Failed(targetUrl, stopwatch, $"No response within {Timeout.TotalSeconds:0} seconds.");
        }
        catch (OperationCanceledException)
        {
            return Failed(targetUrl, stopwatch, "Cancelled.");
        }
        catch (HttpRequestException ex)
        {
            return Failed(targetUrl, stopwatch, ex.InnerException?.Message ?? ex.Message);
        }
        catch (Exception ex) when (ex is UriFormatException or FormatException or ArgumentException or InvalidOperationException)
        {
            // An address or method that cannot be turned into a request.
            return Failed(targetUrl, stopwatch, ex.Message);
        }
    }

    public void Dispose()
    {
        _client.Dispose();
        _loopbackClient.Dispose();
    }

    private static HttpRequestMessage BuildMessage(Uri url, CapturedRequest request)
    {
        var message = new HttpRequestMessage(new HttpMethod(request.Method), url);
        if (request.Body.Length > 0)
        {
            message.Content = new ByteArrayContent(request.Body);
        }

        string? originalHost = null;
        var hasForwardedHost = false;

        foreach (var header in request.Headers)
        {
            if (string.Equals(header.Name, "Host", StringComparison.OrdinalIgnoreCase))
            {
                originalHost = header.Value;
            }

            if (string.Equals(header.Name, "X-Forwarded-Host", StringComparison.OrdinalIgnoreCase))
            {
                hasForwardedHost = true;
            }

            if (SkippedRequestHeaders.Contains(header.Name))
            {
                continue;
            }

            // Content headers such as Content-Type belong on the content, not the message.
            if (!message.Headers.TryAddWithoutValidation(header.Name, header.Value))
            {
                message.Content?.Headers.TryAddWithoutValidation(header.Name, header.Value);
            }
        }

        if (originalHost is not null && !hasForwardedHost)
        {
            message.Headers.TryAddWithoutValidation("X-Forwarded-Host", originalHost);
        }

        return message;
    }

    private static ForwardResult Failed(string targetUrl, Stopwatch stopwatch, string error) =>
        new(targetUrl, null, stopwatch.ElapsedMilliseconds, error, [], []);

    private static HttpClient CreateClient(bool skipCertificateChecks)
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            UseCookies = false,
            UseProxy = false,
        };

        if (skipCertificateChecks)
        {
            handler.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;
        }

        return new HttpClient(handler, disposeHandler: true)
        {
            Timeout = Timeout,
            MaxResponseContentBufferSize = MaxResponseBytes,
        };
    }
}
