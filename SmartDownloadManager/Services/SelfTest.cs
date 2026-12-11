using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using NovaDM.Engine;
using NovaDM.Models;

namespace NovaDM.Services;

/// <summary>
/// Headless diagnostics, so behaviour can be tested without a window, a modal dialog or a browser.
///
/// Why this exists: several engine rules (rejecting a web page instead of saving it, probing a URL's size and
/// range support) could only be checked by clicking through the UI, which is exactly how a broken rule went
/// unnoticed. `--selftest-url` runs the real prober and writes a JSON verdict to
/// %TEMP%\novadm-selftest.json, then exits with a code the caller can assert on:
///
///   0  the probe succeeded (a real file)
///   2  the probe rejected the URL for a reason the user can act on
///   3  the probe failed for an unexpected reason
///
/// Usage: NovaDM.exe --selftest-url https://example.com/
/// </summary>
public static class SelfTest
{
    private const string Switch = "--selftest-url";
    private const string MediaSwitch = "--selftest-media";
    private const string DuplicateSwitch = "--selftest-duplicate";
    private const string FolderSwitch = "--selftest-folders";
    private const string ListSwitch = "--selftest-list";
    private const string RepairSwitch = "--selftest-toolrepair";
    private const string PlaylistSwitch = "--selftest-playlist";

    public static string ResultPath { get; } = Path.Combine(Path.GetTempPath(), "novadm-selftest.json");

    /// <summary>Runs the diagnostics when asked, otherwise returns false and the app starts normally.</summary>
    public static bool TryHandle(string[] args, out int exitCode)
    {
        exitCode = 0;
        string? url = null;

        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].Equals(Switch, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                url = args[i + 1];
                break;
            }
        }

        string? mediaUrl = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].Equals(MediaSwitch, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                mediaUrl = args[i + 1];
                break;
            }
        }

        string? duplicateUrl = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].Equals(DuplicateSwitch, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                duplicateUrl = args[i + 1];
                break;
            }
        }

        bool folders = args.Any(a => a.Equals(FolderSwitch, StringComparison.OrdinalIgnoreCase));
        bool list = args.Any(a => a.Equals(ListSwitch, StringComparison.OrdinalIgnoreCase));
        bool repair = args.Any(a => a.Equals(RepairSwitch, StringComparison.OrdinalIgnoreCase));

        string? playlistFixture = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].Equals(PlaylistSwitch, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                playlistFixture = args[i + 1];
                break;
            }
        }

        if (url is null && mediaUrl is null && duplicateUrl is null && !folders && !list && !repair && playlistFixture is null) return false;

        // Run on the thread pool: blocking the UI thread here would deadlock, because the probe's awaits
        // would try to resume on that same blocked thread.
        if (playlistFixture is not null)
        {
            exitCode = Task.Run(() => RunPlaylistParseCheck(playlistFixture)).GetAwaiter().GetResult();
            return true;
        }

        if (repair)
        {
            exitCode = Task.Run(RunToolRepairCheck).GetAwaiter().GetResult();
            return true;
        }

        if (list)
        {
            exitCode = Task.Run(RunListRoundTripAsync).GetAwaiter().GetResult();
            return true;
        }

        if (folders)
        {
            exitCode = Task.Run(RunFolderRoutingCheckAsync).GetAwaiter().GetResult();
            return true;
        }

        if (duplicateUrl is not null)
        {
            exitCode = Task.Run(() => RunDuplicateCheckAsync(duplicateUrl)).GetAwaiter().GetResult();
            return true;
        }

        exitCode = mediaUrl is not null
            ? Task.Run(() => RunMediaProbeTwiceAsync(mediaUrl)).GetAwaiter().GetResult()
            : Task.Run(() => RunProbeAsync(url!)).GetAwaiter().GetResult();
        return true;
    }

    /// <summary>
    /// Parses a saved flat-playlist dump and asserts the rules from docs/design/playlists.md: webpage_url wins,
    /// an absolute url is accepted, a bare id and a missing url are skipped and counted.
    /// </summary>
    private static int RunPlaylistParseCheck(string fixturePath)
    {
        var result = new Dictionary<string, object?>();
        try
        {
            string json = File.ReadAllText(fixturePath);
            var info = NovaDM.Media.YtDlpService.ParseForTest("https://example.com/playlist", json);

            result["isPlaylist"] = info.IsPlaylist;
            result["declaredCount"] = info.PlaylistEntryCount;
            result["usableEntries"] = info.PlaylistEntries.Count;
            result["skippedEntries"] = info.PlaylistSkippedCount;
            result["titles"] = info.PlaylistEntries.Select(e => e.Title).ToList();
            result["urls"] = info.PlaylistEntries.Select(e => e.Url).ToList();
            result["durations"] = info.PlaylistEntries.Select(e => e.Duration?.TotalSeconds ?? 0).ToList();

            bool ok = info.IsPlaylist
                && info.PlaylistEntries.Count == 2
                && info.PlaylistSkippedCount == 2
                && info.PlaylistEntries[0].Url == "https://www.youtube.com/watch?v=a1"
                && info.PlaylistEntries[1].Url == "https://example.com/v/2"
                && info.PlaylistEntries[0].Duration?.TotalSeconds == 125;

            result["ok"] = ok;
            Write(result);
            return ok ? 0 : 3;
        }
        catch (Exception ex)
        {
            result["ok"] = false;
            result["errorCode"] = ex.GetType().Name;
            result["errorMessage"] = ex.Message;
            Write(result);
            return 3;
        }
    }

    /// <summary>
    /// Proves the damaged-tool repair: a broken file in the user folder must be judged implausible, and must be
    /// replaced by the packaged copy when the repair runs.
    /// </summary>
    private static int RunToolRepairCheck()
    {
        var result = new Dictionary<string, object?>();
        string workDirectory = Path.Combine(Path.GetTempPath(), "novadm-repair-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        string packageDirectory = Path.Combine(workDirectory, "package");
        string userDirectory = Path.Combine(workDirectory, "user");

        try
        {
            Directory.CreateDirectory(packageDirectory);
            Directory.CreateDirectory(userDirectory);

            string good = Path.Combine(packageDirectory, "yt-dlp.exe");
            string broken = Path.Combine(userDirectory, "yt-dlp.exe");

            // A plausible package copy (the size threshold is 1 MB) and a truncated user copy.
            File.WriteAllBytes(good, new byte[1_200_000]);
            File.WriteAllBytes(broken, new byte[4096]);

            bool brokenRejected = !NovaDM.Media.ToolRepair.IsPlausible(broken, "yt-dlp.exe");
            bool goodAccepted = NovaDM.Media.ToolRepair.IsPlausible(good, "yt-dlp.exe");
            bool damagedDetected = NovaDM.Media.ToolRepair.LooksLikeDamagedExecutable(
                -1,
                "",
                "[PYI-16152:ERROR] Could not load PyInstaller's embedded PKG archive from the executable");

            bool repaired = NovaDM.Media.ToolRepair.TryRestoreFromPackage("yt-dlp.exe", packageDirectory, userDirectory);
            long sizeAfter = new FileInfo(broken).Length;

            result["brokenRejected"] = brokenRejected;
            result["goodAccepted"] = goodAccepted;
            result["damagedDetected"] = damagedDetected;
            result["repaired"] = repaired;
            result["bytesAfterRepair"] = sizeAfter;
            result["ok"] = brokenRejected && goodAccepted && damagedDetected && repaired && sizeAfter == 1_200_000;
            Write(result);
            return result["ok"] is true ? 0 : 3;
        }
        catch (Exception ex)
        {
            result["ok"] = false;
            result["errorCode"] = ex.GetType().Name;
            result["errorMessage"] = ex.Message;
            Write(result);
            return 3;
        }
        finally
        {
            try { Directory.Delete(workDirectory, true); } catch { }
        }
    }

    /// <summary>
    /// Proves the backup path end to end: add two items, export, import into an empty database, and confirm
    /// both come back exactly once (a second import of the same file must add nothing).
    /// </summary>
    private static async Task<int> RunListRoundTripAsync()
    {
        var result = new Dictionary<string, object?>();
        string workDirectory = Path.Combine(Path.GetTempPath(), "novadm-list-" + Guid.NewGuid().ToString("N").Substring(0, 8));

        try
        {
            Directory.CreateDirectory(workDirectory);
            string backup = Path.Combine(workDirectory, "list.json");

            var first = new DownloadManager(new NovaDM.Data.DownloadRepository(Path.Combine(workDirectory, "a.db")))
            {
                DefaultDirectory = workDirectory,
                Headless = true
            };
            await first.Repository.InitializeAsync().ConfigureAwait(false);
            await first.Repository.InsertAsync(new DownloadItem { Url = "https://example.com/one.mp4", FileName = "one.mp4", SaveDirectory = workDirectory });
            await first.Repository.InsertAsync(new DownloadItem { Url = "https://example.com/two.zip", FileName = "two.zip", SaveDirectory = workDirectory });
            // Manager keeps its own list; reload so ExportListAsync sees the rows.
            var exporter = new DownloadManager(first.Repository) { DefaultDirectory = workDirectory, Headless = true };
            await exporter.Repository.InitializeAsync().ConfigureAwait(false);
            await exporter.InitializeAsync(autoResumeInterrupted: false).ConfigureAwait(false);
            int exported = await exporter.ExportListAsync(backup).ConfigureAwait(false);

            var second = new DownloadManager(new NovaDM.Data.DownloadRepository(Path.Combine(workDirectory, "b.db")))
            {
                DefaultDirectory = workDirectory,
                Headless = true
            };
            await second.Repository.InitializeAsync().ConfigureAwait(false);
            await second.InitializeAsync(autoResumeInterrupted: false).ConfigureAwait(false);
            (int added, int skipped) = await second.ImportListAsync(backup).ConfigureAwait(false);
            (int addedAgain, int skippedAgain) = await second.ImportListAsync(backup).ConfigureAwait(false);

            result["exported"] = exported;
            result["imported"] = added;
            result["skipped"] = skipped;
            result["secondImportAdded"] = addedAgain;
            result["secondImportSkipped"] = skippedAgain;
            result["ok"] = exported == 2 && added == 2 && addedAgain == 0;
            Write(result);
            return exported == 2 && added == 2 && addedAgain == 0 ? 0 : 3;
        }
        catch (Exception ex)
        {
            result["ok"] = false;
            result["errorCode"] = ex.GetType().Name;
            result["errorMessage"] = ex.Message;
            Write(result);
            return 3;
        }
        finally
        {
            try { Directory.Delete(workDirectory, true); } catch { }
        }
    }

    /// <summary>
    /// Proves that a file is routed by its type: with a Videos folder configured, an .mp4 must go there while
    /// a .zip must stay in the default folder.
    /// </summary>
    private static async Task<int> RunFolderRoutingCheckAsync()
    {
        var result = new Dictionary<string, object?>();
        string workDirectory = Path.Combine(Path.GetTempPath(), "novadm-folders-" + Guid.NewGuid().ToString("N").Substring(0, 8));

        try
        {
            Directory.CreateDirectory(workDirectory);
            string defaultFolder = Path.Combine(workDirectory, "general");
            string videoFolder = Path.Combine(workDirectory, "videos");
            Directory.CreateDirectory(defaultFolder);
            Directory.CreateDirectory(videoFolder);

            var repository = new NovaDM.Data.DownloadRepository(Path.Combine(workDirectory, "selftest.db"));
            await repository.InitializeAsync().ConfigureAwait(false);
            var manager = new DownloadManager(repository) { DefaultDirectory = defaultFolder, Headless = true };
            manager.CategoryDirectories[NovaDM.Helpers.FileCategory.Video] = videoFolder;

            result["defaultFolder"] = defaultFolder;
            result["videoFolder"] = videoFolder;

            var video = await manager.AddAsync(new AddDownloadRequest("https://www.w3schools.com/html/mov_bbb.mp4")).ConfigureAwait(false);
            result["mp4GoesTo"] = video.SaveDirectory;

            var archive = await manager.AddAsync(new AddDownloadRequest("https://github.com/Busagwa/SmartDownloadManager/archive/refs/heads/master.zip")).ConfigureAwait(false);
            result["zipGoesTo"] = archive.SaveDirectory;

            bool videoRouted = string.Equals(video.SaveDirectory, videoFolder, StringComparison.OrdinalIgnoreCase);
            bool archiveStayed = string.Equals(archive.SaveDirectory, defaultFolder, StringComparison.OrdinalIgnoreCase);
            result["ok"] = videoRouted && archiveStayed;
            Write(result);
            return videoRouted && archiveStayed ? 0 : 3;
        }
        catch (Exception ex)
        {
            result["ok"] = false;
            result["errorCode"] = ex.GetType().Name;
            result["errorMessage"] = ex.Message;
            Write(result);
            return 3;
        }
        finally
        {
            try { Directory.Delete(workDirectory, true); } catch { }
        }
    }

    /// <summary>
    /// Adds the same link twice into a throwaway database. The second add must be refused; without that rule
    /// the file is downloaded twice and saved as "name (1).ext".
    /// </summary>
    private static async Task<int> RunDuplicateCheckAsync(string url)
    {
        var result = new Dictionary<string, object?> { ["url"] = url };
        string workDirectory = Path.Combine(Path.GetTempPath(), "novadm-selftest-" + Guid.NewGuid().ToString("N").Substring(0, 8));

        try
        {
            Directory.CreateDirectory(workDirectory);
            var repository = new NovaDM.Data.DownloadRepository(Path.Combine(workDirectory, "selftest.db"));
            await repository.InitializeAsync().ConfigureAwait(false);
            var manager = new DownloadManager(repository) { DefaultDirectory = workDirectory, Headless = true };

            var request = new AddDownloadRequest(url) { StartImmediately = false };
            await manager.AddAsync(request).ConfigureAwait(false);

            result["firstAdd"] = "accepted";
            try
            {
                await manager.AddAsync(request).ConfigureAwait(false);
                result["secondAdd"] = "accepted (WRONG - duplicate allowed)";
                result["duplicateRejected"] = false;
                Write(result);
                return 3;
            }
            catch (DuplicateDownloadException ex)
            {
                result["secondAdd"] = "rejected";
                result["duplicateRejected"] = true;
                result["reason"] = ex.Message;
                Write(result);
                return 0;
            }
        }
        catch (Exception ex)
        {
            result["ok"] = false;
            result["errorCode"] = ex.GetType().Name;
            result["errorMessage"] = ex.Message;
            Write(result);
            return 3;
        }
        finally
        {
            try { Directory.Delete(workDirectory, true); } catch { }
        }
    }

    /// <summary>
    /// Probes the same link twice and reports both timings. The second call must be served from the cache;
    /// this is how the probe-cache change is verified rather than assumed.
    /// </summary>
    private static async Task<int> RunMediaProbeTwiceAsync(string url)
    {
        var result = new Dictionary<string, object?> { ["url"] = url };
        var service = new NovaDM.Media.YtDlpService();

        try
        {
            var first = System.Diagnostics.Stopwatch.StartNew();
            var info = await service.ProbeAsync(url).ConfigureAwait(false);
            first.Stop();

            var second = System.Diagnostics.Stopwatch.StartNew();
            await service.ProbeAsync(url).ConfigureAwait(false);
            second.Stop();

            result["ok"] = true;
            result["title"] = info.Title;
            result["formats"] = info.Formats.Count;
            result["firstMs"] = first.ElapsedMilliseconds;
            result["secondMs"] = second.ElapsedMilliseconds;
            result["cached"] = second.ElapsedMilliseconds * 4 < first.ElapsedMilliseconds;
            Write(result);
            return 0;
        }
        catch (Exception ex)
        {
            result["ok"] = false;
            result["errorCode"] = ex.GetType().Name;
            result["errorMessage"] = ex.Message;
            Write(result);
            return 3;
        }
    }

    private static async Task<int> RunProbeAsync(string url)
    {
        var result = new Dictionary<string, object?> { ["url"] = url };

        try
        {
            using var handler = new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.None,
                ConnectTimeout = TimeSpan.FromSeconds(20),
                AllowAutoRedirect = true
            };
            using var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };

            var item = new DownloadItem { Url = url };
            ProbeResult probe = await HttpProber.ProbeAsync(http, item, CancellationToken.None).ConfigureAwait(false);

            result["ok"] = true;
            result["totalBytes"] = probe.TotalBytes;
            result["supportsRanges"] = probe.SupportsRanges;
            result["fileName"] = probe.FileName;
            Write(result);
            return 0;
        }
        catch (NotAFileException ex)
        {
            result["ok"] = false;
            result["errorCode"] = "not_a_file";
            result["errorMessage"] = ex.Message;
            result["contentType"] = ex.ContentType;
            Write(result);
            return 2;
        }
        catch (DownloadHttpException ex)
        {
            result["ok"] = false;
            result["errorCode"] = "http_status";
            result["errorMessage"] = ex.Message;
            result["status"] = (int)ex.StatusCode;
            Write(result);
            return 2;
        }
        catch (Exception ex)
        {
            result["ok"] = false;
            result["errorCode"] = "unexpected";
            result["errorMessage"] = ex.GetType().Name + ": " + ex.Message;
            Write(result);
            return 3;
        }
    }

    private static void Write(Dictionary<string, object?> result)
    {
        try
        {
            File.WriteAllText(ResultPath, JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nothing useful to do: the caller will report a missing result file.
        }
    }
}
