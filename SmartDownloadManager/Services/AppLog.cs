using System.IO;
using System.Text;

namespace NovaDM.Services;

/// <summary>
/// The application's own diagnostics log, at %LOCALAPPDATA%\NovaDM\logs\novadm.log.
///
/// Written because "it did not work" is not something a tester can report usefully from a GUI: the
/// interesting facts (which URL failed, with what status, which exception, which IPC message) are
/// only in memory. Media-tool failures already had a log; this covers the app itself, IPC and
/// unhandled exceptions, so one file answers most questions.
///
/// Rules: never write cookies, authorization headers, or query strings (they carry signed tokens);
/// keep the file bounded; never let logging break a download.
/// </summary>
public static class AppLog
{
    private const long MaximumBytes = 2 * 1024 * 1024;
    private const string FileName = "novadm.log";

    private static readonly object Gate = new();

    public static string Directory =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NovaDM",
            "logs");

    public static string FilePath => Path.Combine(Directory, FileName);

    public static void Info(string message) => Write("INFO ", message, null);

    public static void Warn(string message, Exception? exception = null) => Write("WARN ", message, exception);

    public static void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    /// <summary>Logs a URL with its query string removed, because those often carry tokens.</summary>
    public static string SafeUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "(none)";

        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)) return "(unparseable)";
        string path = uri.AbsolutePath.Length > 120 ? uri.AbsolutePath[..120] + "..." : uri.AbsolutePath;
        return uri.Scheme + "://" + uri.Host + path + (string.IsNullOrEmpty(uri.Query) ? "" : "?<redacted>");
    }

    private static void Write(string level, string message, Exception? exception)
    {
        try
        {
            var builder = new StringBuilder();
            builder.Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz"));
            builder.Append(' ').Append(level).Append(' ').Append(message);

            if (exception is not null)
            {
                builder.AppendLine();
                builder.Append("    ").Append(exception.GetType().FullName).Append(": ").Append(exception.Message);
                if (!string.IsNullOrWhiteSpace(exception.StackTrace))
                {
                    builder.AppendLine();
                    builder.Append(Redact(exception.StackTrace));
                }
            }

            builder.AppendLine();

            lock (Gate)
            {
                System.IO.Directory.CreateDirectory(Directory);

                var info = new FileInfo(FilePath);
                if (info.Exists && info.Length > MaximumBytes)
                {
                    // One generation of history is enough; overwrite so a stuck writer cannot grow this.
                    File.Move(FilePath, FilePath + ".1", overwrite: true);
                }

                File.AppendAllText(FilePath, builder.ToString());
            }
        }
        catch (Exception)
        {
            // Diagnostics must never surface as an application failure.
        }
    }

    private static string Redact(string text) =>
        text.Replace("Cookie:", "Cookie:<redacted>", StringComparison.OrdinalIgnoreCase)
            .Replace("Authorization:", "Authorization:<redacted>", StringComparison.OrdinalIgnoreCase);
}
