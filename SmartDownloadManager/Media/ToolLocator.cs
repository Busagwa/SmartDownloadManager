using NovaDM.Helpers;
using System.IO;

namespace NovaDM.Media;

public static class ToolLocator
{
    public static string? Find(string exeName)
    {
        // The per-user copy is checked FIRST: in an MSIX install the package folder is read-only and
        // version-specific, so "Update video tools" can only replace a copy under %LOCALAPPDATA%.
        string[] candidates =
        {
            Path.Combine(AppPaths.DataDirectory, "Tools", exeName),
            Path.Combine(AppContext.BaseDirectory, "Tools", exeName),
            Path.Combine(AppContext.BaseDirectory, exeName)
        };
        foreach (var candidate in candidates)
        {
            // A truncated file (or an HTML page saved under the tool's name) must not shadow a good copy
            // further down the list: that is exactly how a damaged per-user yt-dlp broke every video download.
            if (ToolRepair.IsPlausible(candidate, exeName)) return candidate;
        }

        string? path = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(path))
        {
            foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    string full = Path.Combine(dir.Trim().Trim('"'), exeName);
                    if (File.Exists(full)) return full;
                }
                catch { /* malformed PATH entry */ }
            }
        }
        return null;
    }

    public static string Require(string exeName) =>
        Find(exeName) ?? throw new FileNotFoundException(
            $"{exeName} was not found. Put it in the Tools folder next to the application (Copy if newer) or add it to PATH.",
            exeName);

    public static string YtDlpPath => Require("yt-dlp.exe");
    public static string FfmpegPath => Require("ffmpeg.exe");
    public static string? FfmpegDirectory => Path.GetDirectoryName(Find("ffmpeg.exe"));
}