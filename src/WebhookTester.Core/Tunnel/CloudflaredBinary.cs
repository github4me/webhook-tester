namespace WebhookTester.Core.Tunnel;

/// <summary>
/// Unpacks the cloudflared program that ships inside the app. An operating system cannot
/// run a program from inside another file, so it is copied out once per version.
/// </summary>
public static class CloudflaredBinary
{
    public static string DefaultBaseDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WebhookTester");

    /// <summary>
    /// Returns the path of a runnable cloudflared at
    /// <c>&lt;base&gt;/cloudflared/&lt;version&gt;/cloudflared[.exe]</c>, unpacking it first if it
    /// is missing or incomplete.
    /// </summary>
    public static string EnsureExtracted(Func<Stream?> openEmbedded, string version, string baseDirectory)
    {
        using var source = openEmbedded()
            ?? throw new InvalidOperationException(
                "The bundled cloudflared was not found inside the app. Rebuild the app so cloudflared is embedded.");

        var directory = Path.Combine(baseDirectory, "cloudflared", version);
        var fileName = OperatingSystem.IsWindows() ? "cloudflared.exe" : "cloudflared";
        var path = Path.Combine(directory, fileName);

        if (IsIntact(path, source.Length))
        {
            return path;
        }

        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, $"{fileName}.{Guid.NewGuid():N}.tmp");

        try
        {
            using (var target = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                source.CopyTo(target);
            }

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(
                    temporary,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                    | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
                    | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            }

            try
            {
                // Writing elsewhere and moving means a half-written file is never run.
                File.Move(temporary, path, overwrite: true);
            }
            catch (IOException) when (IsIntact(path, source.Length))
            {
                // Another copy of the app unpacked it first and is already running it.
            }
        }
        finally
        {
            File.Delete(temporary);
        }

        return path;
    }

    private static bool IsIntact(string path, long expectedLength)
    {
        var file = new FileInfo(path);
        return file.Exists && file.Length == expectedLength;
    }
}
