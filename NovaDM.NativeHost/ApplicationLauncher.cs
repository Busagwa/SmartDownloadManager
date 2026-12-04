using System.Diagnostics;
using System.IO;

namespace NovaDM.NativeHost;

/// <summary>
/// Starts the NovaDM desktop application when a browser asks for something and nothing is listening on the
/// IPC pipe.
///
/// Why this exists: the native host is launched by the browser on demand, so it is frequently the first
/// thing to run after the PC boots or after the user closed the app. Without this, clicking the download
/// button produced "desktop_timeout" - an error code, not an instruction - and looked like a broken
/// extension.
///
/// Where the app is depends on how it was installed:
///   * MSIX (Microsoft Store): the app cannot be started by path; it needs its Application User Model ID.
///     The first-run provisioning step writes that to %LOCALAPPDATA%\NovaDM\launch.txt.
///   * Inno Setup installer: NovaDM.exe sits one level above the NativeHost folder.
///   * Any other layout: %LOCALAPPDATA%\Programs\NovaDM\NovaDM.exe.
/// </summary>
internal static class ApplicationLauncher
{
    private const string LaunchFileName = "launch.txt";
    private const string ApplicationId = "NovaDM";

    /// <summary>Absolute path of the hint file written by the app's first-run provisioning.</summary>
    private static string HintPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NovaDM",
        LaunchFileName);

    /// <summary>
    /// Attempts to start the app. Returns false when no target could be found or the start failed; the
    /// caller turns that into a clear "NovaDM is not running" response rather than a timeout.
    /// </summary>
    public static bool TryStart(out string detail)
    {
        foreach ((string kind, string value) in Candidates())
        {
            try
            {
                if (kind == "aumid")
                {
                    // A packaged app is started through its AUMID; the path inside WindowsApps is not
                    // executable directly.
                    var startInfo = new ProcessStartInfo("explorer.exe")
                    {
                        Arguments = $"shell:AppsFolder\\{value}",
                        UseShellExecute = true
                    };
                    Process.Start(startInfo);
                    detail = "started packaged app " + value;
                    return true;
                }

                if (!File.Exists(value))
                {
                    continue;
                }

                Process.Start(new ProcessStartInfo(value) { UseShellExecute = true });
                detail = "started " + value;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                detail = $"could not start {value}: {ex.Message}";
            }
        }

        detail = "no launch target found";
        return false;
    }

    private static IEnumerable<(string Kind, string Value)> Candidates()
    {
        // 1. What the app wrote for itself. Explicit beats guessing, and it is the only way to relaunch an
        //    MSIX build.
        string? hinted = ReadHint();
        if (!string.IsNullOrWhiteSpace(hinted))
        {
            if (hinted.StartsWith("aumid:", StringComparison.OrdinalIgnoreCase))
            {
                yield return ("aumid", hinted.Substring("aumid:".Length).Trim());
            }
            else if (hinted.StartsWith("exe:", StringComparison.OrdinalIgnoreCase))
            {
                yield return ("exe", hinted.Substring("exe:".Length).Trim());
            }
            else
            {
                yield return ("exe", hinted.Trim());
            }
        }

        // 2. The layout our own installer produces: <app>\NativeHost\..\NovaDM.exe
        string baseDirectory = AppContext.BaseDirectory;
        yield return ("exe", Path.GetFullPath(Path.Combine(baseDirectory, "..", "NovaDM.exe")));
        yield return ("exe", Path.Combine(baseDirectory, "NovaDM.exe"));

        // 3. A per-user install in the default location.
        yield return ("exe", Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs",
            "NovaDM",
            "NovaDM.exe"));

        // 4. Last resort for a packaged install whose hint file is missing: derive the AUMID from the
        //    package full name of THIS process. The host usually runs unpackaged, so this rarely applies.
        string? derived = DeriveAumidFromEnvironment();
        if (derived is not null)
        {
            yield return ("aumid", derived);
        }
    }

    private static string? ReadHint()
    {
        try
        {
            if (!File.Exists(HintPath)) return null;
            foreach (string line in File.ReadAllLines(HintPath))
            {
                string trimmed = line.Trim();
                if (trimmed.Length > 0) return trimmed;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A missing or unreadable hint just means "fall back to the known layouts".
        }

        return null;
    }

    /// <summary>
    /// Builds "&lt;family&gt;!NovaDM" from a package full name supplied by the app in the hint file's
    /// sibling variable, when the host itself runs inside the package.
    /// </summary>
    private static string? DeriveAumidFromEnvironment()
    {
        string? fullName = Environment.GetEnvironmentVariable("NOVADM_PACKAGE_FULL_NAME");
        if (string.IsNullOrWhiteSpace(fullName)) return null;

        string[] parts = fullName.Split("__", StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2) return null;

        int underscore = parts[0].IndexOf('_');
        if (underscore <= 0) return null;

        string name = parts[0].Substring(0, underscore);
        string publisherId = parts[1];
        return $"{name}_{publisherId}!{ApplicationId}";
    }
}
