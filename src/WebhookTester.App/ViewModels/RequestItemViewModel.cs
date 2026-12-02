using System.Globalization;
using System.Net.Http.Headers;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WebhookTester.Core.Requests;

namespace WebhookTester.App.ViewModels;

public sealed record NameValue(string Name, string Value);

public static class SizeFormatter
{
    public static string Format(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:0.#} KB"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024.0):0.#} MB"),
    };
}

/// <summary>A body ready to show: text, or name and value pairs, with an optional note. Always plain text.</summary>
public sealed class BodyDisplay
{
    public string? Text { get; private init; }

    public IReadOnlyList<NameValue>? Fields { get; private init; }

    public string? Note { get; private init; }

    public static BodyDisplay TooLarge { get; } =
        new() { Note = "Body too large (over 10 MB). The sender received 413." };

    public static BodyDisplay From(string? contentType, byte[] body)
    {
        var view = BodyInterpreter.Interpret(contentType, body);
        return view.Kind switch
        {
            BodyKind.Empty => new BodyDisplay { Note = "(no body)" },
            BodyKind.Binary => new BodyDisplay { Note = $"Binary content, {view.SizeBytes:N0} bytes" },
            BodyKind.Form => new BodyDisplay
            {
                Fields = view.Fields!.Select(field => new NameValue(field.Key, field.Value)).ToList(),
            },
            BodyKind.InvalidJson => new BodyDisplay
            {
                Text = view.Text,
                Note = "Content type says JSON but the body does not parse. Shown as plain text.",
            },
            _ => new BodyDisplay
            {
                Text = view.Text,
                Note = view.Truncated
                    ? $"Showing the first 256 KB of {SizeFormatter.Format(view.SizeBytes)}. Copy raw and Save include everything."
                    : null,
            },
        };
    }
}

/// <summary>The parsed view of a request. Built the first time an entry is expanded, not when it arrives.</summary>
public sealed class RequestDetails
{
    public const string RawNote =
        "Rebuilt from what the listener received. Not a byte-for-byte copy: the request passed through Cloudflare first.";

    private RequestDetails(CapturedRequest request)
    {
        Sender = request.SenderAddress ?? "(not sent through the tunnel)";
        Query = BodyInterpreter.ParsePairs(request.QueryString).Select(p => new NameValue(p.Key, p.Value)).ToList();
        Headers = request.Headers.Select(h => new NameValue(h.Name, h.Value)).ToList();
        Body = request.BodyTooLarge ? BodyDisplay.TooLarge : BodyDisplay.From(request.ContentType, request.Body);
        RawText = RawRequestBuilder.BuildPreview(request);
        Reply = request.Response.Body.Length == 0
            ? $"{request.Response.StatusCode}, no body"
            : $"{request.Response.StatusCode}, body: {request.Response.Body}";
    }

    public string Sender { get; }

    public IReadOnlyList<NameValue> Query { get; }

    public bool HasQuery => Query.Count > 0;

    public IReadOnlyList<NameValue> Headers { get; }

    public string HeadersTitle => $"Headers ({Headers.Count})";

    public BodyDisplay Body { get; }

    public string RawText { get; }

    /// <summary>What the app sent back to the sender.</summary>
    public string Reply { get; }

    public static RequestDetails From(CapturedRequest request) => new(request);
}

/// <summary>What the local service returned when the request was forwarded.</summary>
public sealed class ForwardDetails
{
    private ForwardDetails(ForwardResult result)
    {
        Headers = result.ResponseHeaders.Select(h => new NameValue(h.Name, h.Value)).ToList();
        Body = BodyDisplay.From(result.ResponseContentType, result.ResponseBody);
    }

    public IReadOnlyList<NameValue> Headers { get; }

    public string HeadersTitle => $"Response headers ({Headers.Count})";

    public BodyDisplay Body { get; }

    public static ForwardDetails? From(ForwardResult result) => result.Error is null ? new(result) : null;
}

/// <summary>One captured request in the list.</summary>
public partial class RequestItemViewModel : ViewModelBase
{
    private readonly MainWindowViewModel _owner;

    public RequestItemViewModel(CapturedRequest request, MainWindowViewModel owner)
    {
        _owner = owner;
        Request = request;

        TimeText = request.ReceivedAt.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
        Target = request.Path + request.QueryString;
        SizeText = request.Body.Length > 0 ? SizeFormatter.Format(request.Body.Length) : string.Empty;
        ReplyText = $"→ {request.Response.StatusCode}";
        ContentTypeText = request switch
        {
            { BodyTooLarge: true } => "(body too large)",
            { Body.Length: 0 } => "(no body)",
            _ => MediaTypeOnly(request.ContentType) ?? "(no content type)",
        };
    }

    /// <summary>The captured request, including the latest forward result once it has been forwarded.</summary>
    [ObservableProperty]
    public partial CapturedRequest Request { get; private set; }

    public string TimeText { get; }

    public string Method => Request.Method;

    /// <summary>Path and query string as the sender wrote them.</summary>
    public string Target { get; }

    public string ContentTypeText { get; }

    public string SizeText { get; }

    public string ReplyText { get; }

    public string RawNote => RequestDetails.RawNote;

    /// <summary>True until the entry is expanded for the first time.</summary>
    [ObservableProperty]
    public partial bool IsNew { get; private set; } = true;

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    public partial bool IsRawExpanded { get; set; }

    [ObservableProperty]
    public partial RequestDetails? Details { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ForwardCommand))]
    public partial bool IsForwarding { get; private set; }

    [ObservableProperty]
    public partial string? ForwardSummary { get; private set; }

    [ObservableProperty]
    public partial bool ForwardFailed { get; private set; }

    [ObservableProperty]
    public partial ForwardDetails? ForwardDetails { get; private set; }

    /// <summary>Called when the Forward to address changes, because that decides whether Forward is available.</summary>
    public void RefreshCanForward() => ForwardCommand.NotifyCanExecuteChanged();

    partial void OnIsExpandedChanged(bool value)
    {
        if (value)
        {
            IsNew = false;
            Details ??= RequestDetails.From(Request);
        }

        _owner.OnItemExpansionChanged();
    }

    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = !IsExpanded;

    [RelayCommand]
    private Task CopyRawAsync() => _owner.Ui.SetClipboardTextAsync(RawRequestBuilder.Build(Request));

    [RelayCommand]
    private Task SaveAsync() =>
        _owner.Ui.SaveTextFileAsync(RequestExporter.SuggestFileName(Request), RequestExporter.ToJson(Request));

    private bool CanForward() => !IsForwarding && !Request.BodyTooLarge && _owner.ForwardTarget is not null;

    [RelayCommand(CanExecute = nameof(CanForward))]
    private async Task ForwardAsync()
    {
        var target = _owner.ForwardTarget;
        if (target is null)
        {
            return;
        }

        IsForwarding = true;
        ForwardFailed = false;
        ForwardSummary = "Forwarding...";

        try
        {
            var result = await _owner.Forwarder.ForwardAsync(target, Request);

            // Keeping the result on the request means Save and Save all include it.
            Request = Request with { Forward = result };
            ForwardDetails = ForwardDetails.From(result);
            ForwardFailed = result.Error is not null;
            ForwardSummary = result.Error is null
                ? $"Forwarded to {result.TargetUrl}: {result.StatusCode} in {result.DurationMs} ms"
                : $"Forward to {result.TargetUrl} failed: {result.Error}";
        }
        finally
        {
            IsForwarding = false;
        }
    }

    private static string? MediaTypeOnly(string? contentType) =>
        !string.IsNullOrWhiteSpace(contentType) && MediaTypeHeaderValue.TryParse(contentType, out var parsed)
            ? parsed.MediaType
            : contentType;
}
