using System.Collections.ObjectModel;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WebhookTester.App.Services;
using WebhookTester.Core.Forwarding;
using WebhookTester.Core.Listening;
using WebhookTester.Core.Requests;
using WebhookTester.Core.Tunnel;

namespace WebhookTester.App.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    private const string EmbeddedCloudflaredName = "cloudflared.bin";

    private readonly ResponseSettings _responseSettings = new();
    private readonly WebhookListener _listener;
    private readonly RequestLog _log = new();
    private TunnelManager? _tunnel;
    private string? _lastConnectedUrl;
    private bool _changingAll;
    private bool _isShutDown;

    public MainWindowViewModel(IUiServices ui)
    {
        Ui = ui;
        Response = new ResponseSettingsViewModel(_responseSettings);

        _listener = new WebhookListener(_responseSettings);
        _listener.RequestCaptured += request => Ui.Post(() => AddRequest(request));
        _listener.TurnedAway += () => Ui.Post(RefreshPausedText);
    }

    /// <summary>The cloudflared version bundled into this build.</summary>
    public static string CloudflaredVersion { get; } =
        typeof(MainWindowViewModel).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "CloudflaredVersion")?.Value
        ?? "unknown";

    public ResponseSettingsViewModel Response { get; }

    /// <summary>Captured requests, newest first.</summary>
    public ObservableCollection<RequestItemViewModel> Requests { get; } = [];

    /// <summary>The parsed Forward to address, or null when the box is empty or invalid.</summary>
    public Uri? ForwardTarget { get; private set; }

    internal IUiServices Ui { get; }

    internal RequestForwarder Forwarder { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConnected), nameof(IsWorking), nameof(IsDown))]
    public partial TunnelState State { get; set; } = TunnelState.Starting;

    public bool IsConnected => State == TunnelState.Connected;

    public bool IsWorking => State is TunnelState.Starting or TunnelState.Reconnecting;

    public bool IsDown => State is TunnelState.Failed or TunnelState.Disconnected or TunnelState.Stopped;

    [ObservableProperty]
    public partial string StatusText { get; set; } = "Starting";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CopyUrlCommand))]
    public partial string? PublicUrl { get; set; }

    [ObservableProperty]
    public partial string? LocalUrl { get; set; }

    [ObservableProperty]
    public partial string? TunnelMessage { get; set; }

    [ObservableProperty]
    public partial string? UrlChangedNotice { get; set; }

    [ObservableProperty]
    public partial string CopyLabel { get; set; } = "Copy";

    [ObservableProperty]
    public partial string RestartLabel { get; set; } = "Restart tunnel";

    [ObservableProperty]
    public partial bool IsListening { get; set; } = true;

    [ObservableProperty]
    public partial string ListeningLabel { get; set; } = "Pause listening";

    [ObservableProperty]
    public partial string? PausedText { get; set; }

    [ObservableProperty]
    public partial string ForwardTargetText { get; set; } = string.Empty;

    /// <summary>Why the Forward to address cannot be used as typed, or null when there is nothing to say.</summary>
    [ObservableProperty]
    public partial string? ForwardTargetError { get; set; }

    /// <summary>True when the Forward to address can take every incoming request.</summary>
    [ObservableProperty]
    public partial bool CanAutoForward { get; set; }

    /// <summary>While on, each request is forwarded as soon as it is captured.</summary>
    [ObservableProperty]
    public partial bool IsAutoForwardOn { get; set; }

    [ObservableProperty]
    public partial string AutoForwardLabel { get; set; } = "Auto forward: off";

    [ObservableProperty]
    public partial string ToggleAllLabel { get; set; } = "Expand all";

    [ObservableProperty]
    public partial string CountText { get; set; } = "0 requests";

    [ObservableProperty]
    public partial string? DroppedNotice { get; set; }

    private bool HasRequests => Requests.Count > 0;

    /// <summary>Starts the local listener, unpacks cloudflared, and opens the tunnel.</summary>
    public async Task InitializeAsync()
    {
        try
        {
            await _listener.StartAsync();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.Net.Sockets.SocketException)
        {
            ShowFailure($"The local listener could not start: {ex.Message}");
            return;
        }

        LocalUrl = _listener.LocalUrl;
        await StartTunnelAsync();
    }

    public async Task ShutdownAsync()
    {
        if (_isShutDown)
        {
            return;
        }

        _isShutDown = true;

        // cloudflared first, so the public URL goes away before the listener does.
        if (_tunnel is not null)
        {
            await _tunnel.DisposeAsync();
        }

        await _listener.DisposeAsync();
        Forwarder.Dispose();
    }

    internal void OnItemExpansionChanged()
    {
        if (!_changingAll)
        {
            RefreshListState();
        }
    }

    partial void OnForwardTargetTextChanged(string value) => RefreshForwardTarget();

    // The app's own addresses decide whether auto forward would loop, so they are checked again when they change.
    partial void OnPublicUrlChanged(string? value) => RefreshForwardTarget();

    partial void OnLocalUrlChanged(string? value) => RefreshForwardTarget();

    partial void OnIsAutoForwardOnChanged(bool value) =>
        AutoForwardLabel = value ? "Auto forward: on" : "Auto forward: off";

    private void RefreshForwardTarget()
    {
        var text = ForwardTargetText?.Trim() ?? string.Empty;
        var valid = RequestForwarder.TryParseTarget(text, out var target);
        var isThisApp = valid && TargetIsThisApp(target!);

        ForwardTarget = valid ? target : null;
        ForwardTargetError = text.Length > 0 && !valid
            ? "Enter an http or https address."
            : isThisApp ? "This is the app's own address. Auto forward is unavailable." : null;

        CanAutoForward = valid && !isThisApp;
        if (!CanAutoForward)
        {
            IsAutoForwardOn = false;
        }

        foreach (var request in Requests)
        {
            request.RefreshCanForward();
        }
    }

    /// <summary>
    /// Forwarding every request to the app's own listener or public URL would capture each
    /// forward as a new request and forward that too, without end.
    /// </summary>
    private bool TargetIsThisApp(Uri target)
    {
        if (LocalUrl is not null && target.IsLoopback && target.Port == _listener.Port)
        {
            return true;
        }

        return Uri.TryCreate(PublicUrl, UriKind.Absolute, out var publicUri)
            && string.Equals(target.Host, publicUri.Host, StringComparison.OrdinalIgnoreCase);
    }

    [RelayCommand(CanExecute = nameof(CanCopyUrl))]
    private async Task CopyUrlAsync()
    {
        if (PublicUrl is null)
        {
            return;
        }

        await Ui.SetClipboardTextAsync(PublicUrl);
        UrlChangedNotice = null;
        CopyLabel = "Copied";
        await Task.Delay(TimeSpan.FromSeconds(1.5));
        CopyLabel = "Copy";
    }

    private bool CanCopyUrl() => PublicUrl is not null;

    [RelayCommand]
    private async Task RestartTunnelAsync()
    {
        if (LocalUrl is null)
        {
            // The listener never started, so start from the beginning.
            await InitializeAsync();
        }
        else
        {
            await StartTunnelAsync();
        }
    }

    [RelayCommand]
    private void ToggleListening()
    {
        IsListening = !IsListening;
        _listener.IsPaused = !IsListening;
        ListeningLabel = IsListening ? "Pause listening" : "Start listening";
        RefreshPausedText();
    }

    [RelayCommand(CanExecute = nameof(HasRequests))]
    private void ToggleAll()
    {
        var expand = Requests.Any(request => !request.IsExpanded);

        _changingAll = true;
        try
        {
            foreach (var request in Requests)
            {
                request.IsExpanded = expand;
            }
        }
        finally
        {
            _changingAll = false;
        }

        RefreshListState();
    }

    [RelayCommand(CanExecute = nameof(HasRequests))]
    private async Task ClearAllAsync()
    {
        if (!await Ui.ConfirmAsync("Clear all captured requests? Unsaved requests will be lost."))
        {
            return;
        }

        Requests.Clear();
        _log.Clear();
        DroppedNotice = null;
        RefreshListState();
    }

    [RelayCommand(CanExecute = nameof(HasRequests))]
    private Task SaveAllAsync()
    {
        var exportedAt = DateTimeOffset.Now;
        var oldestFirst = Requests.Reverse().Select(request => request.Request);

        return Ui.SaveTextFileAsync(
            RequestExporter.SuggestFileName(exportedAt),
            RequestExporter.ToJson(oldestFirst, exportedAt, PublicUrl));
    }

    [RelayCommand]
    private void ShowAbout() => Ui.ShowAbout();

    private async Task StartTunnelAsync()
    {
        if (_tunnel is null)
        {
            State = TunnelState.Starting;
            StatusText = "Starting";
            TunnelMessage = null;

            string cloudflaredPath;
            try
            {
                // Unpacking copies about 50 MB on first launch, so it runs off the UI thread.
                cloudflaredPath = await Task.Run(() => CloudflaredBinary.EnsureExtracted(
                    () => typeof(MainWindowViewModel).Assembly.GetManifestResourceStream(EmbeddedCloudflaredName),
                    CloudflaredVersion,
                    CloudflaredBinary.DefaultBaseDirectory));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                ShowFailure($"cloudflared could not be unpacked: {ex.Message}\nFolder: {CloudflaredBinary.DefaultBaseDirectory}");
                return;
            }

            if (_isShutDown)
            {
                return;
            }

            _tunnel = new TunnelManager(cloudflaredPath);
            _tunnel.StatusChanged += status => Ui.Post(() => ApplyTunnelStatus(status));
        }

        await _tunnel.StartAsync(_listener.Port);
    }

    private void ApplyTunnelStatus(TunnelStatus status)
    {
        if (_isShutDown)
        {
            return;
        }

        State = status.State;
        StatusText = status.State switch
        {
            TunnelState.Starting => "Starting",
            TunnelState.Connected => "Connected",
            TunnelState.Reconnecting => "Reconnecting",
            TunnelState.Disconnected => "Disconnected",
            TunnelState.Failed => "Failed",
            _ => "Stopped",
        };

        if (status.State == TunnelState.Connected && status.PublicUrl is not null)
        {
            if (_lastConnectedUrl is not null && _lastConnectedUrl != status.PublicUrl)
            {
                UrlChangedNotice = "The URL changed. Update your webhook sender.";
            }

            _lastConnectedUrl = status.PublicUrl;
        }

        PublicUrl = status.PublicUrl;
        TunnelMessage = status.Message;
        RestartLabel = status.State == TunnelState.Failed ? "Retry" : "Restart tunnel";
    }

    private void ShowFailure(string message)
    {
        State = TunnelState.Failed;
        StatusText = "Failed";
        PublicUrl = null;
        TunnelMessage = message;
        RestartLabel = "Retry";
    }

    private void AddRequest(CapturedRequest request)
    {
        if (_isShutDown)
        {
            return;
        }

        var evicted = _log.Add(request);
        var item = new RequestItemViewModel(request, this);
        Requests.Insert(0, item);

        // Evicted requests are the oldest, so they sit at the end of the newest-first list.
        foreach (var old in evicted)
        {
            var last = Requests.Count - 1;
            if (last >= 0 && Requests[last].Request.Id == old.Id)
            {
                Requests.RemoveAt(last);
            }
        }

        if (evicted.Count > 0)
        {
            DroppedNotice = "Older requests were dropped to stay within limits.";
        }

        RefreshListState();

        // The sender already has its reply, so the forward result only shows in the entry.
        if (IsAutoForwardOn && item.ForwardCommand.CanExecute(null))
        {
            item.ForwardCommand.Execute(null);
        }
    }

    private void RefreshListState()
    {
        CountText = Requests.Count == 1 ? "1 request" : $"{Requests.Count} requests";
        ToggleAllLabel = Requests.Count > 0 && Requests.All(request => request.IsExpanded) ? "Collapse all" : "Expand all";

        ToggleAllCommand.NotifyCanExecuteChanged();
        ClearAllCommand.NotifyCanExecuteChanged();
        SaveAllCommand.NotifyCanExecuteChanged();
    }

    private void RefreshPausedText()
    {
        if (IsListening)
        {
            PausedText = null;
            return;
        }

        var count = _listener.TurnedAwayCount;
        PausedText = count == 1 ? "Paused. 1 request turned away." : $"Paused. {count} requests turned away.";
    }
}
