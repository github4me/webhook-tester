using System.ComponentModel;
using System.Diagnostics;

namespace WebhookTester.Core.Tunnel;

public enum TunnelState
{
    Stopped,
    Starting,
    Connected,

    /// <summary>cloudflared is running but has no live connection. It retries by itself and keeps the same URL.</summary>
    Reconnecting,

    /// <summary>cloudflared exited after the tunnel had been up. A restart gives a new URL.</summary>
    Disconnected,

    /// <summary>The tunnel never came up.</summary>
    Failed,
}

public sealed record TunnelStatus(TunnelState State, string? PublicUrl, string? Message);

/// <summary>
/// Runs cloudflared as a child process to open a quick tunnel to a local port, and turns
/// what it prints into a status the window can show.
/// </summary>
public sealed class TunnelManager : IAsyncDisposable
{
    public static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(30);

    private const int KeptOutputLines = 10;

    private readonly string _cloudflaredPath;

    // Start, stop, and restart run one at a time, so two quick clicks never leave two processes.
    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private readonly Lock _gate = new();
    private Session? _session;
    private TunnelStatus _status = new(TunnelState.Stopped, null, null);

    public TunnelManager(string cloudflaredPath)
    {
        _cloudflaredPath = cloudflaredPath;
    }

    public TunnelStatus Status
    {
        get
        {
            lock (_gate)
            {
                return _status;
            }
        }
    }

    /// <summary>Raised on a background thread.</summary>
    public event Action<TunnelStatus>? StatusChanged;

    /// <summary>Starts a tunnel to the given local port, replacing any tunnel already running.</summary>
    public async Task StartAsync(int port)
    {
        await _lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            StopSession();
            StartSession(port);
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    public Task RestartAsync(int port) => StartAsync(port);

    public async Task StopAsync()
    {
        await _lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            StopSession();
            Publish(new TunnelStatus(TunnelState.Stopped, null, null));
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
    }

    private void StartSession(int port)
    {
        var session = new Session();
        lock (_gate)
        {
            _session = session;
        }

        Publish(new TunnelStatus(TunnelState.Starting, null, null));

        var startInfo = new ProcessStartInfo(_cloudflaredPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add("tunnel");
        startInfo.ArgumentList.Add("--url");
        startInfo.ArgumentList.Add($"http://127.0.0.1:{port}");
        startInfo.ArgumentList.Add("--no-autoupdate");

        Process process;
        try
        {
            process = Process.Start(startInfo) ?? throw new InvalidOperationException("The process did not start.");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            lock (_gate)
            {
                session.Ended = true;
            }

            Publish(new TunnelStatus(
                TunnelState.Failed,
                null,
                $"cloudflared could not be started: {ex.Message}\nFile: {_cloudflaredPath}"));
            return;
        }

        session.Process = process;

        if (OperatingSystem.IsWindows())
        {
            ChildProcessJob.TryAssign(process);
        }

        process.OutputDataReceived += (_, e) => OnOutputLine(session, e.Data);
        process.ErrorDataReceived += (_, e) => OnOutputLine(session, e.Data);
        process.Exited += (_, _) => OnExited(session);
        process.EnableRaisingEvents = true;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        _ = WatchStartTimeoutAsync(session);
    }

    private void StopSession()
    {
        Session? session;
        lock (_gate)
        {
            session = _session;
            _session = null;
            if (session is not null)
            {
                session.Ended = true;
            }
        }

        if (session is null)
        {
            return;
        }

        session.StartTimeoutCancellation.Cancel();
        Kill(session.Process);
        session.Process?.Dispose();
    }

    private void OnOutputLine(Session session, string? line)
    {
        if (line is null)
        {
            return;
        }

        TunnelStatus? next = null;
        lock (_gate)
        {
            if (session.Ended || !ReferenceEquals(session, _session))
            {
                return;
            }

            session.RecentLines.Enqueue(line);
            while (session.RecentLines.Count > KeptOutputLines)
            {
                session.RecentLines.Dequeue();
            }

            session.Url ??= CloudflaredOutputParser.TryGetUrl(line);

            switch (CloudflaredOutputParser.Classify(line))
            {
                case TunnelLogEvent.ConnectionRegistered:
                    session.HasConnection = true;
                    break;
                case TunnelLogEvent.ConnectionLost:
                    session.HasConnection = false;
                    break;
            }

            if (session.Url is not null && session.HasConnection)
            {
                session.WasConnected = true;
                next = new TunnelStatus(TunnelState.Connected, session.Url, null);
            }
            else if (session.WasConnected)
            {
                next = new TunnelStatus(
                    TunnelState.Reconnecting,
                    session.Url,
                    "Connection to Cloudflare was lost. Reconnecting with the same URL.");
            }
        }

        if (next is not null)
        {
            if (next.State == TunnelState.Connected)
            {
                session.StartTimeoutCancellation.Cancel();
            }

            Publish(next);
        }
    }

    private void OnExited(Session session)
    {
        try
        {
            // Waits for the last output lines, so the message below includes the real reason.
            session.Process?.WaitForExit();
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            // The process object was already disposed by a stop request.
        }

        TunnelStatus status;
        lock (_gate)
        {
            if (session.Ended || !ReferenceEquals(session, _session))
            {
                return;
            }

            session.Ended = true;
            status = session.WasConnected
                ? new TunnelStatus(
                    TunnelState.Disconnected,
                    null,
                    "cloudflared stopped unexpectedly. Restart the tunnel to get a new URL.")
                : new TunnelStatus(
                    TunnelState.Failed,
                    null,
                    WithRecentOutput(
                        FindBlockingConfig() is { } config
                            ? $"Quick tunnels do not work while {config} exists. Rename or move that file, then retry."
                            : "cloudflared exited before the tunnel was ready.",
                        session));
        }

        session.StartTimeoutCancellation.Cancel();
        Publish(status);
    }

    private async Task WatchStartTimeoutAsync(Session session)
    {
        try
        {
            await Task.Delay(StartTimeout, session.StartTimeoutCancellation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        TunnelStatus status;
        lock (_gate)
        {
            if (session.Ended || session.WasConnected || !ReferenceEquals(session, _session))
            {
                return;
            }

            session.Ended = true;
            status = new TunnelStatus(
                TunnelState.Failed,
                null,
                WithRecentOutput(
                    $"No tunnel within {StartTimeout.TotalSeconds:0} seconds. Check the internet connection, then retry.",
                    session));
        }

        Kill(session.Process);
        Publish(status);
    }

    private void Publish(TunnelStatus status)
    {
        lock (_gate)
        {
            if (_status == status)
            {
                return;
            }

            _status = status;
        }

        StatusChanged?.Invoke(status);
    }

    private static void Kill(Process? process)
    {
        if (process is null)
        {
            return;
        }

        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(3000);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // Already gone, or already disposed.
        }
    }

    private static string WithRecentOutput(string message, Session session) =>
        session.RecentLines.Count == 0
            ? message
            : $"{message}\n\nLast output from cloudflared:\n{string.Join('\n', session.RecentLines)}";

    /// <summary>cloudflared refuses to open a quick tunnel when one of these files exists.</summary>
    private static string? FindBlockingConfig()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrEmpty(home))
        {
            return null;
        }

        foreach (var folder in (string[])[".cloudflared", ".cloudflare-warp", "cloudflare-warp"])
        {
            foreach (var file in (string[])["config.yml", "config.yaml"])
            {
                var path = Path.Combine(home, folder, file);
                if (File.Exists(path))
                {
                    return path;
                }
            }
        }

        return null;
    }

    /// <summary>One run of cloudflared. Fields are read and written under the manager's lock.</summary>
    private sealed class Session
    {
        public Process? Process;
        public string? Url;
        public bool HasConnection;
        public bool WasConnected;
        public bool Ended;
        public readonly Queue<string> RecentLines = new();
        public readonly CancellationTokenSource StartTimeoutCancellation = new();
    }
}
