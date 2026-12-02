using System.Text.RegularExpressions;

namespace WebhookTester.Core.Tunnel;

public enum TunnelLogEvent
{
    None,
    ConnectionRegistered,
    ConnectionLost,
}

/// <summary>
/// Reads the lines cloudflared prints. The wording was confirmed against cloudflared
/// 2026.11.2 (its real output and its source). Check it again when the pinned version changes.
/// </summary>
public static partial class CloudflaredOutputParser
{
    // Example: "INF |  https://calm-river-1234.trycloudflare.com    |"
    [GeneratedRegex(@"https://[a-z0-9-]+\.trycloudflare\.com", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex QuickTunnelUrl();

    /// <summary>Returns the public quick tunnel URL if the line contains one.</summary>
    public static string? TryGetUrl(string line)
    {
        var match = QuickTunnelUrl().Match(line);
        return match.Success ? match.Value : null;
    }

    public static TunnelLogEvent Classify(string line)
    {
        // "Retrying connection in up to 1s" follows every dropped connection.
        // "Unregistered tunnel connection" is printed on an orderly disconnect.
        if (line.Contains("Retrying connection in up to", StringComparison.Ordinal)
            || line.Contains("Unregistered tunnel connection", StringComparison.Ordinal))
        {
            return TunnelLogEvent.ConnectionLost;
        }

        // Example: "INF Registered tunnel connection connIndex=0 ... protocol=quic"
        if (line.Contains("Registered tunnel connection", StringComparison.Ordinal))
        {
            return TunnelLogEvent.ConnectionRegistered;
        }

        return TunnelLogEvent.None;
    }
}
