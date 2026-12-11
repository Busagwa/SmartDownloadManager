using System.IO;
using System.Text;

namespace NovaDM.Media;

/// <summary>
/// Writes the failure output of an external media tool to %LOCALAPPDATA%\NovaDM\logs\media-tools.log
/// so a user (or a friend testing a build) can send back something actionable.
///
/// The generic "yt-dlp could not read this link." message is useless: yt-dlp can fail for a dozen
/// reasons (bot check, age gate, geo block, a Python traceback) and the only place it says which is
/// stderr, which a GUI has nowhere to show. Command-line arguments are deliberately NOT logged,
/// because they can carry a Cookie header or a signed URL.
/// </summary>
internal static class MediaToolLog
{
    private const string LogFileName = "media-tools.log";
    private const long MaximumLogBytes = 512 * 1024;

    private static readonly object Gate = new();

    public static void WriteFailure(string tool, string stage, int exitCode, string stderr)
    {
        try
        {
            string directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NovaDM",
                "logs");
            Directory.CreateDirectory(directory);

            string path = Path.Combine(directory, LogFileName);
            var builder = new StringBuilder();
            builder.AppendLine($"=== {DateTimeOffset.Now:O}  {tool}  {stage}  exit={exitCode} ===");
            builder.AppendLine(Redact(stderr.Length > 20000 ? stderr[..20000] + "\n... (truncated)" : stderr));
            builder.AppendLine();

            lock (Gate)
            {
                try
                {
                    var info = new FileInfo(path);
                    if (info.Exists && info.Length > MaximumLogBytes) info.Delete();
                }
                catch (IOException)
                {
                    // Another process is writing; appending is still useful.
                }

                File.AppendAllText(path, builder.ToString());
            }
        }
        catch (Exception)
        {
            // Diagnostics must never break a download.
        }
    }

    /// <summary>Informational line, used by the tool-repair path.</summary>
    public static void Write(string stage, string message)
    {
        try
        {
            string directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NovaDM",
                "logs");
            Directory.CreateDirectory(directory);

            lock (Gate)
            {
                File.AppendAllText(
                    Path.Combine(directory, LogFileName),
                    $"=== {DateTimeOffset.Now:O}  {stage} ==={Environment.NewLine}{message}{Environment.NewLine}{Environment.NewLine}");
            }
        }
        catch (Exception)
        {
            // Diagnostics must never break a download.
        }
    }
    private static string Redact(string text) =>
        text.Replace("Cookie:", "Cookie:<redacted>", StringComparison.OrdinalIgnoreCase)
            .Replace("Authorization:", "Authorization:<redacted>", StringComparison.OrdinalIgnoreCase);
}
