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

        if (url is null && mediaUrl is null && duplicateUrl is null) return false;

        // Run on the thread pool: blocking the UI thread here would deadlock, because the probe's awaits
        // would try to resume on that same blocked thread.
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
