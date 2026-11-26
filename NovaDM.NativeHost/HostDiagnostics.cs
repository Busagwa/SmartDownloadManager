namespace NovaDM.NativeHost;

/// <summary>
/// Failure-only file diagnostics for the stdio host.
///
/// A native messaging host launched by a browser has nowhere to report an unexpected failure: stdout
/// carries protocol frames only, and the browser discards the host's stderr. Environment variables are
/// not a reliable switch either, because Chrome sanitizes the environment it passes to the host
/// (verified: a variable set in the launching shell is not visible inside a Chrome-launched host).
///
/// Therefore failures are appended to %LOCALAPPDATA%\NovaDM\logs\nativehost.log. Only failures are
/// written, never successful traffic and never request payload values, and the file is capped so it
/// cannot grow without bound. Set NOVADM_HOST_LOG to redirect the file when the host is run by hand.
/// </summary>
internal static class HostDiagnostics
{
    internal const string LogPathVariable = "NOVADM_HOST_LOG";

    private const long MaximumLogBytes = 256 * 1024;

    private static readonly object Gate = new();

    public static void Record(string stage, Exception exception)
    {
        try
        {
            string path = ResolveLogPath();
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            string line = string.Join('\t',
                DateTimeOffset.Now.ToString("O"),
                Environment.ProcessId.ToString(),
                stage,
                exception.GetType().FullName ?? exception.GetType().Name,
                Sanitize(exception.Message),
                Sanitize(exception.StackTrace ?? string.Empty));

            lock (Gate)
            {
                TruncateIfOversized(path);
                File.AppendAllText(path, line + Environment.NewLine);
            }
        }
        catch (Exception)
        {
            // Diagnostics must never change behaviour or mask the real failure.
        }
    }

    private static string ResolveLogPath()
    {
        string? overridePath = Environment.GetEnvironmentVariable(LogPathVariable);
        if (!string.IsNullOrWhiteSpace(overridePath)) return overridePath;

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NovaDM",
            "logs",
            "nativehost.log");
    }

    private static void TruncateIfOversized(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (info.Exists && info.Length > MaximumLogBytes) info.Delete();
        }
        catch (IOException)
        {
            // Another host instance is writing; appending is still fine.
        }
    }

    private static string Sanitize(string value) =>
        value.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ')
             .Replace("Cookie:", "Cookie:<redacted>", StringComparison.OrdinalIgnoreCase)
             .Replace("Authorization:", "Authorization:<redacted>", StringComparison.OrdinalIgnoreCase);
}
