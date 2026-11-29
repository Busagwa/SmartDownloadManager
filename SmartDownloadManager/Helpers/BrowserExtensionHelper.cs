using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace NovaDM.Helpers;

/// <summary>
/// Helps a user point their browser at the extension that is already installed on disk, and reports
/// whether the native messaging host is registered. The installer cannot load an extension into a
/// browser (Chrome 137+ removed --load-extension, and no browser exposes a scriptable "load unpacked"),
/// so the least we can do is remove every guess from that one manual step.
/// </summary>
public static class BrowserExtensionHelper
{
    public const string ChromiumFolderName = "Chromium";
    public const string FirefoxFolderName = "Firefox";

    /// <summary>
    /// The folder holding <c>Chromium\</c> and <c>Firefox\</c>, or null when it is not next to the app.
    /// Handles the installed layout (<c>{app}\BrowserExtension</c>) and the development layout, where
    /// the app runs from <c>bin\Debug\net10.0-windows</c> several levels under the repository root.
    /// </summary>
    public static string? FindExtensionRoot()
    {
        var candidates = new List<string>();

        // A packaged install copies the extension to a stable per-user folder; prefer that, because the
        // package path changes with every Store update and is painful to type into "Load unpacked".
        string stable = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NovaDM",
            "BrowserExtension");
        candidates.Add(stable);

        string baseDirectory = AppContext.BaseDirectory;
        candidates.Add(Path.Combine(baseDirectory, "BrowserExtension"));

        var directory = new DirectoryInfo(baseDirectory);
        for (int level = 0; level < 6 && directory?.Parent is not null; level++)
        {
            directory = directory.Parent;
            candidates.Add(Path.Combine(directory.FullName, "BrowserExtension"));
        }

        foreach (string candidate in candidates)
        {
            if (Directory.Exists(Path.Combine(candidate, ChromiumFolderName))) return candidate;
        }

        return null;
    }

    public static string? GetChromiumPath() => Combine(ChromiumFolderName);

    public static string? GetFirefoxPath() => Combine(FirefoxFolderName);

    private static string? Combine(string folderName)
    {
        string? root = FindExtensionRoot();
        if (root is null) return null;

        string path = Path.Combine(root, folderName);
        return Directory.Exists(path) ? path : null;
    }

    /// <summary>Opens the folder in Explorer. Never throws.</summary>
    public static void OpenFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return;

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception)
        {
            // Explorer being unavailable is not worth interrupting the user for.
        }
    }

    public sealed record BrowserRegistration(string Browser, string State);

    /// <summary>
    /// Runs the installed native host with <c>--status --json</c> and returns what each browser would
    /// find. Returns an empty list when the host is not installed (development runs).
    /// </summary>
    public static async Task<IReadOnlyList<BrowserRegistration>> ReadRegistrationAsync(CancellationToken cancellationToken)
    {
        string hostPath = Path.Combine(AppContext.BaseDirectory, "NativeHost", "NovaDM.NativeHost.exe");
        if (!File.Exists(hostPath)) return Array.Empty<BrowserRegistration>();

        var startInfo = new ProcessStartInfo(hostPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        startInfo.ArgumentList.Add("--status");
        startInfo.ArgumentList.Add("--json");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null) return Array.Empty<BrowserRegistration>();

            string json = await process.StandardOutput.ReadToEndAsync(timeout.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);

            if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(json)) return Array.Empty<BrowserRegistration>();

            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("browsers", out JsonElement browsers) ||
                browsers.ValueKind != JsonValueKind.Array)
            {
                return Array.Empty<BrowserRegistration>();
            }

            var results = new List<BrowserRegistration>();
            foreach (JsonElement entry in browsers.EnumerateArray())
            {
                string? browser = entry.TryGetProperty("browser", out JsonElement b) ? b.GetString() : null;
                string? state = entry.TryGetProperty("state", out JsonElement s) ? s.GetString() : null;
                if (!string.IsNullOrWhiteSpace(browser))
                    results.Add(new BrowserRegistration(browser!, state ?? "Unknown"));
            }

            return results;
        }
        catch (Exception)
        {
            return Array.Empty<BrowserRegistration>();
        }
    }
}
