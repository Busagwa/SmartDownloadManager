using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using NovaDM.Helpers;

namespace NovaDM.Services;

/// <summary>
/// Prepares a packaged (MSIX) install so browser integration and tool updates keep working.
///
/// Two problems only exist when NovaDM runs from an MSIX package:
///
/// 1. The package is installed under C:\Program Files\WindowsApps\&lt;name&gt;_&lt;version&gt;_&lt;arch&gt;
///    and that folder changes on every update. A native-messaging manifest pointing into it would break
///    on the first Store update, so the host is copied to %LOCALAPPDATA%\NovaDM\NativeHost (a stable
///    path) and registered from there.
///
/// 2. The package folder is read-only, so yt-dlp could never be replaced by "Update video tools". The
///    tools are copied to %LOCALAPPDATA%\NovaDM\Tools, which ToolLocator prefers.
///
/// The browser extension folder is copied for the same reason: "Load unpacked" needs a path that does
/// not change, and the packaged path is both versioned and awkward to type.
/// </summary>
public static class PackagedProvisioning
{
    private const int AppModelErrorNoPackage = 15700;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref int packageFullNameLength, System.Text.StringBuilder? packageFullName);

    public static bool IsPackaged
    {
        get
        {
            try
            {
                int length = 0;
                int result = GetCurrentPackageFullName(ref length, null);
                return result != AppModelErrorNoPackage;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    private static string DataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NovaDM");

    private static string MarkerPath => Path.Combine(DataDirectory, "provisioned.txt");

    /// <summary>
    /// Runs once per packaged install (and again when the app version changes). Never throws: a failure
    /// here must not stop NovaDM from starting - the user simply gets a browser integration that does
    /// not connect, and the in-app window explains how to register.
    /// </summary>
    public static async Task EnsureAsync(CancellationToken cancellationToken = default)
    {
        if (!IsPackaged) return;

        string stamp = typeof(PackagedProvisioning).Assembly.GetName().Version?.ToString() ?? "0";
        try
        {
            if (File.Exists(MarkerPath) && File.ReadAllText(MarkerPath).Trim() == stamp) return;
        }
        catch (Exception)
        {
            // A missing or unreadable marker just means "provision again".
        }

        try
        {
            Directory.CreateDirectory(DataDirectory);

            bool hostFresh = CopyDirectory(Path.Combine(AppContext.BaseDirectory, "NativeHost"), Path.Combine(DataDirectory, "NativeHost"), skipExisting: false);
            CopyDirectory(Path.Combine(AppContext.BaseDirectory, "Tools"), Path.Combine(DataDirectory, "Tools"), skipExisting: true);
            CopyDirectory(Path.Combine(AppContext.BaseDirectory, "BrowserExtension"), Path.Combine(DataDirectory, "BrowserExtension"), skipExisting: false);

            string hostExe = Path.Combine(DataDirectory, "NativeHost", "NovaDM.NativeHost.exe");
            if (!File.Exists(hostExe))
            {
                // Nothing to register means provisioning did not achieve its purpose: do not write the
                // marker, so the next launch tries again instead of silently believing it is done.
                AppLog.Error("Packaged provisioning: the native host is missing from %LOCALAPPDATA%\\NovaDM\\NativeHost; not registering.");
                return;
            }

            if (File.Exists(hostExe))
            {
                var startInfo = new ProcessStartInfo(hostExe)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                startInfo.ArgumentList.Add("--register");
                startInfo.ArgumentList.Add("--host-exe");
                startInfo.ArgumentList.Add(hostExe);
                startInfo.ArgumentList.Add("--output");
                startInfo.ArgumentList.Add(Path.GetDirectoryName(hostExe)!);
                startInfo.ArgumentList.Add("--quiet");

                using Process? process = Process.Start(startInfo);
                if (process is not null)
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    timeout.CancelAfter(TimeSpan.FromSeconds(30));
                    await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                    AppLog.Info($"Packaged provisioning: native host registered from {hostExe} (exit {process.ExitCode}).");
                }
            }

            WriteLaunchHint();

            if (!hostFresh)
            {
                // The previous host could not be replaced (a browser had it loaded). Registering the old one
                // still works, but the marker is left unwritten so the next launch retries: otherwise a
                // locked host would stay stale forever.
                AppLog.Info("Packaged provisioning: the native host could not be refreshed; it will be retried on the next launch.");
                return;
            }

            File.WriteAllText(MarkerPath, stamp);
            AppLog.Info($"Packaged provisioning completed for {stamp}.");
        }
        catch (Exception ex)
        {
            AppLog.Error("Packaged provisioning failed", ex);
        }
    }

    /// <summary>
    /// Records how to start this build, so the native host can launch the app when a browser asks for
    /// something while it is closed. A packaged app cannot be started by path, so the AUMID is written for
    /// MSIX and the executable path for anything else.
    /// </summary>
    private static void WriteLaunchHint()
    {
        try
        {
            string hintPath = Path.Combine(DataDirectory, "launch.txt");
            string? aumid = TryGetPackagedAumid();
            string hint = aumid is not null
                ? "aumid:" + aumid
                : "exe:" + Path.Combine(AppContext.BaseDirectory, "NovaDM.exe");

            File.WriteAllText(hintPath, hint + Environment.NewLine);
            AppLog.Info($"Packaged provisioning: launch hint written ({hint}).");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Packaged provisioning: could not write the launch hint", ex);
        }
    }

    /// <summary>
    /// Derives "&lt;PackageFamilyName&gt;!NovaDM" from the package full name, which is
    /// "&lt;Name&gt;_&lt;Version&gt;_&lt;Arch&gt;__&lt;PublisherId&gt;".
    /// </summary>
    private static string? TryGetPackagedAumid()
    {
        try
        {
            int length = 0;
            if (GetCurrentPackageFullName(ref length, null) == AppModelErrorNoPackage) return null;

            var buffer = new System.Text.StringBuilder(length);
            if (GetCurrentPackageFullName(ref length, buffer) != 0) return null;

            string[] parts = buffer.ToString().Split("__", StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2) return null;

            int underscore = parts[0].IndexOf('_');
            if (underscore <= 0) return null;

            return $"{parts[0].Substring(0, underscore)}_{parts[1]}!NovaDM";
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Returns false when a file could not be refreshed, so the caller can retry next launch.</summary>
    private static bool CopyDirectory(string source, string destination, bool skipExisting)
    {
        if (!Directory.Exists(source)) return true;

        Directory.CreateDirectory(destination);
        foreach (string directory in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(directory.Replace(source, destination));
        }

        bool allCopied = true;
        foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            string target = file.Replace(source, destination);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);

            // A browser keeps the native host loaded while it runs, so on an update the previous copy is
            // locked. That must not abort provisioning: the old copy is already on disk and is about to be
            // registered anyway. Skipping identical files and tolerating locked ones is what makes
            // "update while Chrome is open" survive.
            try
            {
                if (File.Exists(target))
                {
                    var existing = new FileInfo(target);
                    var incoming = new FileInfo(file);
                    if (skipExisting || (existing.Length == incoming.Length && existing.LastWriteTimeUtc >= incoming.LastWriteTimeUtc))
                    {
                        continue;
                    }
                }

                File.Copy(file, target, overwrite: true);
            }
            catch (IOException ex)
            {
                AppLog.Info($"Packaged provisioning: could not refresh {Path.GetFileName(target)} ({ex.Message}); keeping the existing copy.");
                allCopied = false;
            }
            catch (UnauthorizedAccessException ex)
            {
                AppLog.Info($"Packaged provisioning: no write access to {Path.GetFileName(target)} ({ex.Message}); keeping the existing copy.");
                allCopied = false;
            }
        }

        return allCopied;
    }
}
