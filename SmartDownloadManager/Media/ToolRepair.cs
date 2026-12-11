using NovaDM.Helpers;
using System.IO;

namespace NovaDM.Media;

/// <summary>
/// Detects and repairs a damaged copy of a bundled tool.
///
/// Reported by a user as: "yt-dlp failed (exit code -1): [PYI-16152:ERROR] Could not load PyInstaller's
/// embedded PKG archive from the executable (C:\...\NovaDM\Tools\yt-dlp.exe)". That is what a truncated or
/// modified exe looks like - an interrupted copy, a disk problem, or antivirus rewriting the file.
///
/// The per-user copy takes priority over the packaged one (it has to, so "Update video tools" can replace
/// it in an MSIX install), so a damaged user copy shadows a perfectly good package copy and every video
/// download fails. The repair is to put the package copy back.
/// </summary>
public static class ToolRepair
{
    /// <summary>Smallest plausible size for each tool. A truncated file or an HTML error page is far smaller.</summary>
    private static long MinimumBytes(string exeName) => exeName.ToLowerInvariant() switch
    {
        "yt-dlp.exe" => 1_000_000,
        "ffmpeg.exe" => 5_000_000,
        _ => 1024
    };

    /// <summary>True when a file exists and is at least plausibly a real tool binary.</summary>
    public static bool IsPlausible(string path, string exeName)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists && info.Length >= MinimumBytes(exeName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Copies the packaged copy of a tool over the per-user copy. Returns false when there is nothing to
    /// restore from, or the copy failed - the caller keeps its original error in that case.
    /// </summary>
    public static bool TryRestoreFromPackage(string exeName, string? packageDirectory = null, string? userDirectory = null)
    {
        string source = Path.Combine(packageDirectory ?? Path.Combine(AppContext.BaseDirectory, "Tools"), exeName);
        string destination = Path.Combine(userDirectory ?? Path.Combine(AppPaths.DataDirectory, "Tools"), exeName);

        try
        {
            if (!File.Exists(source)) return false;
            if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase)) return false;
            if (!IsPlausible(source, exeName)) return false;

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);

            // Copy beside the target and move into place, so a crash mid-copy cannot leave a half-written tool
            // that looks authoritative.
            string temporary = destination + ".repair";
            File.Copy(source, temporary, overwrite: true);
            File.Move(temporary, destination, overwrite: true);
            MediaToolLog.Write("repair", $"restored {exeName} from the packaged copy");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MediaToolLog.Write("repair", $"could not restore {exeName}: {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// True when the failure output is the "the exe itself is broken" family - the cases where restoring the
    /// packaged copy can help. A network error or an unsupported site is not this.
    /// </summary>
    public static bool LooksLikeDamagedExecutable(int exitCode, string? stdout, string? stderr)
    {
        string text = ((stdout ?? "") + "\n" + (stderr ?? "")).ToLowerInvariant();
        if (text.Contains("pyinstaller") || text.Contains("embedded pkg") || text.Contains("archive"))
        {
            // "Could not load PyInstaller's embedded PKG archive"
            return text.Contains("pyi-") || text.Contains("embedded pkg");
        }
        return exitCode == -1;
    }
}
