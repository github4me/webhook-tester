using System.Net;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WebhookTester.Core.Requests;

namespace WebhookTester.Core.Listening;

/// <summary>
/// Accepts any request on a loopback-only port, records it, and answers with the
/// configured response. The Cloudflare tunnel is the only route in from outside.
/// </summary>
public sealed class WebhookListener : IAsyncDisposable
{
    public const long MaxBodyBytes = 10L * 1024 * 1024;

    private readonly ResponseSettings _settings;
    private WebApplication? _app;
    private volatile bool _isPaused;
    private int _turnedAwayCount;

    public WebhookListener(ResponseSettings settings)
    {
        _settings = settings;
    }

    public int Port { get; private set; }

    public string LocalUrl => $"http://127.0.0.1:{Port}";

    /// <summary>While paused, senders receive 503 and nothing is recorded.</summary>
    public bool IsPaused
    {
        get => _isPaused;
        set
        {
            if (value && !_isPaused)
            {
                Interlocked.Exchange(ref _turnedAwayCount, 0);
            }

            _isPaused = value;
        }
    }

    /// <summary>Requests refused since the current pause began.</summary>
    public int TurnedAwayCount => Volatile.Read(ref _turnedAwayCount);

    /// <summary>Raised on a background thread for every recorded request.</summary>
    public event Action<CapturedRequest>? RequestCaptured;

    /// <summary>Raised on a background thread when a request is refused because listening is paused.</summary>
    public event Action? TurnedAway;

    public async Task StartAsync()
    {
        if (_app is not null)
        {
            throw new InvalidOperationException("The listener is already started.");
        }

        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
        {
            // Port 0 lets the operating system pick a free port.
            options.Listen(IPAddress.Loopback, 0);
            options.Limits.MaxRequestBodySize = MaxBodyBytes;
            options.AddServerHeader = false;
        });

        var app = builder.Build();
        app.Run(HandleAsync);
        await app.StartAsync().ConfigureAwait(false);

        Port = new Uri(app.Urls.First()).Port;
        _app = app;
    }

    public async ValueTask DisposeAsync()
    {
        var app = Interlocked.Exchange(ref _app, null);
        if (app is null)
        {
            return;
        }

        try
        {
            await app.StopAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Shutdown timed out with requests in flight. Disposing below ends them.
        }

        await app.DisposeAsync().ConfigureAwait(false);
    }

    private async Task HandleAsync(HttpContext context)
    {
        if (_isPaused)
        {
            Interlocked.Increment(ref _turnedAwayCount);
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            Notify(() => TurnedAway?.Invoke());
            return;
        }

        var request = context.Request;
        var receivedAt = DateTimeOffset.Now;

        byte[] body;
        var bodyTooLarge = false;
        try
        {
            using var buffer = new MemoryStream();
            await request.Body.CopyToAsync(buffer, context.RequestAborted).ConfigureAwait(false);
            body = buffer.ToArray();
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            body = [];
            bodyTooLarge = true;
        }

        var configured = _settings.Snapshot();
        var sendBody = !bodyTooLarge
            && configured.Body.Length > 0
            && ResponseSettings.BodyIsSent(configured.StatusCode)
            && !HttpMethods.IsHead(request.Method);

        var sent = bodyTooLarge
            ? new SentResponse(StatusCodes.Status413PayloadTooLarge, string.Empty)
            : new SentResponse(configured.StatusCode, sendBody ? configured.Body : string.Empty);

        var (path, queryString) = SplitTarget(context);
        var captured = new CapturedRequest(
            Guid.NewGuid(),
            receivedAt,
            request.Method,
            path,
            queryString,
            request.Protocol,
            CopyHeaders(request.Headers),
            body,
            bodyTooLarge,
            sent);

        try
        {
            context.Response.StatusCode = sent.StatusCode;
            if (sendBody)
            {
                var bytes = Encoding.UTF8.GetBytes(sent.Body);
                context.Response.ContentType = "application/json; charset=utf-8";
                context.Response.ContentLength = bytes.Length;
                await context.Response.Body.WriteAsync(bytes, context.RequestAborted).ConfigureAwait(false);
            }
        }
        finally
        {
            // The request was received even if the sender hung up before reading the reply.
            Notify(() => RequestCaptured?.Invoke(captured));
        }
    }

    /// <summary>Uses the request target exactly as sent, so percent-encoding is preserved.</summary>
    private static (string Path, string QueryString) SplitTarget(HttpContext context)
    {
        var rawTarget = context.Features.Get<IHttpRequestFeature>()?.RawTarget;
        if (string.IsNullOrEmpty(rawTarget))
        {
            return (context.Request.Path.Value ?? "/", context.Request.QueryString.Value ?? string.Empty);
        }

        var queryStart = rawTarget.IndexOf('?');
        return queryStart < 0
            ? (rawTarget, string.Empty)
            : (rawTarget[..queryStart], rawTarget[queryStart..]);
    }

    private static List<HeaderEntry> CopyHeaders(IHeaderDictionary headers)
    {
        var entries = new List<HeaderEntry>(headers.Count);
        foreach (var header in headers)
        {
            foreach (var value in header.Value)
            {
                entries.Add(new HeaderEntry(header.Key, value ?? string.Empty));
            }
        }

        return entries;
    }

    /// <summary>A failing subscriber must never break the HTTP response.</summary>
    private static void Notify(Action raise)
    {
        try
        {
            raise();
        }
        catch (Exception)
        {
            // Deliberately ignored: subscribers are UI code and the sender must still get its reply.
        }
    }
}
