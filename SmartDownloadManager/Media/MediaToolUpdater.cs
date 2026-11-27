using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

namespace NovaDM.Media;

/// <summary>
/// Keeps yt-dlp current, because it is the tool that actually breaks over time: every YouTube or
/// Instagram change needs a new extractor, and a stale yt-dlp is the most common reason a media
/// downloader "stopped working".
///
/// The update is verified before it is trusted: the release ships SHA2-256SUMS, so the downloaded
/// binary must match the published hash or it is thrown away and the working copy is left alone.
/// </summary>
public sealed class MediaToolUpdater
{
    private const string ReleaseApi = "https://api.github.com/repos/yt-dlp/yt-dlp/releases/latest";
    private const string UserAgent = "NovaDM-Updater";

    private static readonly HttpClient Http = CreateClient();

    public sealed record ToolUpdateResult(bool Updated, string? FromVersion, string? ToVersion, string Message);

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    /// <summary>The version the local binary reports, or null when yt-dlp is missing.</summary>
    public static async Task<string?> GetLocalVersionAsync(CancellationToken cancellationToken)
    {
        string? path = ToolLocator.Find("yt-dlp.exe");
        if (path is null) return null;

        try
        {
            var startInfo = new System.Diagnostics.ProcessStartInfo(path)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            startInfo.ArgumentList.Add("--version");

            using var process = System.Diagnostics.Process.Start(startInfo);
            if (process is null) return null;

            string output = await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return process.ExitCode == 0 ? output.Trim() : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public async Task<ToolUpdateResult> UpdateYtDlpAsync(
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        string? installed = ToolLocator.Find("yt-dlp.exe");
        if (installed is null)
            return new ToolUpdateResult(false, null, null, "yt-dlp.exe was not found next to the application.");

        string? currentVersion = await GetLocalVersionAsync(cancellationToken).ConfigureAwait(false);

        progress?.Report("Asking GitHub for the latest yt-dlp...");
        JsonElement release;
        try
        {
            using JsonDocument document = await Http
                .GetFromJsonAsync<JsonDocument>(ReleaseApi, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new InvalidOperationException("Empty release response.");

            release = document.RootElement.Clone();
        }
        catch (Exception ex)
        {
            return new ToolUpdateResult(false, currentVersion, null, "Could not reach GitHub: " + ex.Message);
        }

        string tag = release.TryGetProperty("tag_name", out JsonElement tagElement)
            ? tagElement.GetString() ?? ""
            : "";

        if (string.IsNullOrWhiteSpace(tag))
            return new ToolUpdateResult(false, currentVersion, null, "The GitHub release had no version tag.");

        if (string.Equals(tag, currentVersion, StringComparison.OrdinalIgnoreCase))
            return new ToolUpdateResult(false, currentVersion, currentVersion, $"yt-dlp is already up to date ({tag}).");

        string? downloadUrl = null;
        string? sumsUrl = null;
        if (release.TryGetProperty("assets", out JsonElement assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement asset in assets.EnumerateArray())
            {
                string name = asset.TryGetProperty("name", out JsonElement nameElement) ? nameElement.GetString() ?? "" : "";
                string url = asset.TryGetProperty("browser_download_url", out JsonElement urlElement) ? urlElement.GetString() ?? "" : "";
                if (name.Equals("yt-dlp.exe", StringComparison.OrdinalIgnoreCase)) downloadUrl = url;
                if (name.Equals("SHA2-256SUMS", StringComparison.OrdinalIgnoreCase)) sumsUrl = url;
            }
        }

        if (downloadUrl is null)
            return new ToolUpdateResult(false, currentVersion, null, "The release does not contain yt-dlp.exe.");

        if (sumsUrl is null)
            return new ToolUpdateResult(false, currentVersion, null, "The release does not contain SHA2-256SUMS, so the download cannot be verified.");

        // Hash first: an unverified binary is never written over a working one.
        progress?.Report("Verifying the published checksum...");
        string? expectedHash = null;
        try
        {
            string sums = await Http.GetStringAsync(sumsUrl, cancellationToken).ConfigureAwait(false);
            foreach (string line in sums.Split('\n'))
            {
                if (!line.Contains("yt-dlp.exe", StringComparison.OrdinalIgnoreCase)) continue;
                string hash = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
                if (hash.Length == 64) { expectedHash = hash; break; }
            }
        }
        catch (Exception ex)
        {
            return new ToolUpdateResult(false, currentVersion, null, "Could not read SHA2-256SUMS: " + ex.Message);
        }

        if (expectedHash is null)
            return new ToolUpdateResult(false, currentVersion, null, "yt-dlp.exe is not listed in SHA2-256SUMS.");

        string temporary = Path.Combine(Path.GetTempPath(), $"novadm-ytdlp-{Guid.NewGuid():N}.exe");
        try
        {
            progress?.Report($"Downloading yt-dlp {tag}...");
            await using (var source = await Http.GetStreamAsync(downloadUrl, cancellationToken).ConfigureAwait(false))
            await using (var destination = File.Create(temporary))
            {
                await source.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
            }

            progress?.Report("Checking the checksum...");
            string actualHash;
            await using (var stream = File.OpenRead(temporary))
            {
                actualHash = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
            }

            if (!actualHash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
                return new ToolUpdateResult(false, currentVersion, null,
                    "The downloaded file did not match the published checksum, so nothing was replaced.");

            // Replace in place: the installed folder is per-user and writable, and it is the copy
            // ToolLocator prefers.
            File.Move(temporary, installed, overwrite: true);
            temporary = "";

            progress?.Report("Checking the new version...");
            string? newVersion = await GetLocalVersionAsync(cancellationToken).ConfigureAwait(false);
            return new ToolUpdateResult(
                true,
                currentVersion,
                newVersion ?? tag,
                $"yt-dlp updated: {currentVersion ?? "unknown"} -> {newVersion ?? tag}.");
        }
        catch (UnauthorizedAccessException)
        {
            return new ToolUpdateResult(false, currentVersion, null,
                "The application folder is read-only, so yt-dlp could not be replaced. Reinstall NovaDM for this user.");
        }
        catch (Exception ex)
        {
            return new ToolUpdateResult(false, currentVersion, null, "Update failed: " + ex.Message);
        }
        finally
        {
            try { if (!string.IsNullOrEmpty(temporary) && File.Exists(temporary)) File.Delete(temporary); }
            catch (Exception) { /* a leftover temp file is harmless */ }
        }
    }
}
