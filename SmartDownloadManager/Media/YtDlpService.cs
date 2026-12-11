using NovaDM.Helpers;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Controls;

namespace NovaDM.Media;

public sealed class YtDlpService
{
    private const string ProgressTemplate =
        "download:NOVADM|%(progress.status)s|%(progress.downloaded_bytes)s|%(progress.total_bytes)s|" +
        "%(progress.total_bytes_estimate)s|%(progress.speed)s|%(progress.eta)s|" +
        "%(progress.fragment_index)s|%(progress.fragment_count)s";

    private const string PostProcessTemplate =
        "postprocess:NOVADM_PP|%(progress.status)s|%(progress.postprocessor)s";

    private static readonly Regex FormatCountRegex =
        new(@"Downloading \d+ format\(s\):\s*(\S+)", RegexOptions.Compiled);

    private static readonly Regex DestinationRegex =
        new(@"^\[download\] Destination:\s*(.+)$", RegexOptions.Compiled);

    private static readonly Regex MergerRegex =
        new("^\\[Merger\\] Merging formats into \"(.+)\"$", RegexOptions.Compiled);

    private static readonly Regex AlreadyRegex =
        new(@"^\[download\] (.+) has already been downloaded", RegexOptions.Compiled);

    // ------------------------------------------------------------------ tool info
    public async Task<string> GetVersionAsync(CancellationToken ct = default)
    {
        var result = await ProcessRunner.RunCaptureAsync(ToolLocator.YtDlpPath, new[] { "--version" }, ct);
        return result.StdOut.Trim();
    }

    /// <summary>Runs "yt-dlp -U" (self-update of the standalone exe). Returns the tool's own message.</summary>
    public async Task<string> UpdateAsync(CancellationToken ct = default)
    {
        var result = await ProcessRunner.RunCaptureAsync(ToolLocator.YtDlpPath, new[] { "-U" }, ct);
        string text = (result.StdOut + result.StdErr).Trim();
        if (result.ExitCode != 0) throw new MediaToolException(string.IsNullOrEmpty(text) ? "yt-dlp update failed." : text);
        return text;
    }

    // ------------------------------------------------------------------ probe
    /// <summary>
    /// Probe results are reused briefly. Measuring the real thing showed the payload is small (8-150 KB) but
    /// the round trip takes 8-13 s, so re-opening the same link paid that cost again for an answer that had
    /// not changed. Ten minutes is long enough to cover "pick a quality, change my mind, come back".
    /// </summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (MediaInfo Info, DateTime At)> ProbeCache = new();
    private static readonly TimeSpan ProbeCacheLifetime = TimeSpan.FromMinutes(10);

    /// <summary>Reads title, duration, thumbnail and every available format without downloading anything.</summary>
    public async Task<MediaInfo> ProbeAsync(string url, MediaNetworkOptions? network = null, CancellationToken ct = default)
    {
        string cacheKey = url + "|" + (network?.CookiesFromBrowser ?? "") + "|" + (network?.UserAgent ?? "");
        if (ProbeCache.TryGetValue(cacheKey, out var cached) && DateTime.UtcNow - cached.At < ProbeCacheLifetime)
            return cached.Info;

        var args = new List<string>
        {
            "--ignore-config", "--no-warnings", "--no-colors",
            "-J", "--no-playlist", "--flat-playlist",
            "--socket-timeout", "20"
        };
        AddNetworkArgs(args, network, url);
        args.Add(url);

        var result = await ProcessRunner.RunCaptureAsync(ToolLocator.YtDlpPath, args, ct);

        // A damaged exe reports "Could not load PyInstaller's embedded PKG archive" and fails every probe.
        // The packaged copy is intact, so restore it and try once more before bothering the user.
        if (result.ExitCode != 0 && ToolRepair.LooksLikeDamagedExecutable(result.ExitCode, result.StdOut, result.StdErr))
        {
            MediaToolLog.WriteFailure("yt-dlp", "probe-damaged", result.ExitCode, result.StdErr);
            if (ToolRepair.TryRestoreFromPackage("yt-dlp.exe"))
            {
                result = await ProcessRunner.RunCaptureAsync(ToolLocator.YtDlpPath, args, ct);
            }
        }

        if (result.ExitCode != 0)
        {
            MediaToolLog.WriteFailure("yt-dlp", "probe", result.ExitCode, result.StdErr);
            string reason = DescribeProbeFailure(result.ExitCode, result.StdErr);
            if (ToolRepair.LooksLikeDamagedExecutable(result.ExitCode, result.StdOut, result.StdErr))
            {
                reason = "The video tool (yt-dlp) is damaged and could not be repaired automatically. " +
                         "Open Settings and click \"Update video tools\", or delete " +
                         Path.Combine(AppPaths.DataDirectory, "Tools", "yt-dlp.exe") + " and reopen NovaDM.";
            }
            throw new MediaToolException(reason);
        }

        try
        {
            using var doc = JsonDocument.Parse(result.StdOut);
            MediaInfo info = ParseInfo(url, doc.RootElement);
            ProbeCache[cacheKey] = (info, DateTime.UtcNow);
            return info;
        }
        catch (JsonException ex)
        {
            throw new MediaToolException("yt-dlp returned unreadable metadata: " + ex.Message);
        }
    }

    /// <summary>Drops cached probe results, e.g. after the tools were updated.</summary>
    public static void ClearProbeCache() => ProbeCache.Clear();

    /// <summary>Parses a saved yt-dlp dump. Used by --selftest-playlist so the rules are testable offline.</summary>
    internal static MediaInfo ParseForTest(string url, string json)
    {
        using var document = JsonDocument.Parse(json);
        return ParseInfo(url, document.RootElement);
    }

    /// <summary>
    /// Resolves one flat-playlist entry to an absolute page URL.
    /// `webpage_url` is authoritative; `url` is absolute on most sites but a bare id on YouTube flat dumps, so
    /// it is only accepted when it parses as http(s). Anything else yields "" and the entry is reported skipped.
    /// </summary>
    internal static string ResolveEntryUrl(JsonElement entry)
    {
        foreach (string field in new[] { "webpage_url", "url", "original_url" })
        {
            string? candidate = Str(entry, field);
            if (!string.IsNullOrWhiteSpace(candidate) &&
                Uri.TryCreate(candidate, UriKind.Absolute, out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                return uri.AbsoluteUri;
            }
        }
        return "";
    }

    private static MediaInfo ParseInfo(string url, JsonElement root)
    {
        string type = Str(root, "_type") ?? "video";
        if (type is "playlist" or "multi_video")
        {
            int count = root.TryGetProperty("entries", out var entries) && entries.ValueKind == JsonValueKind.Array
                ? entries.GetArrayLength()
                : 0;
            var playlistEntries = new List<MediaPlaylistEntry>();
            int skipped = 0;
            if (root.TryGetProperty("entries", out var entryList) && entryList.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in entryList.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) { skipped++; continue; }

                    string entryUrl = ResolveEntryUrl(item);
                    if (entryUrl.Length == 0) { skipped++; continue; }

                    playlistEntries.Add(new MediaPlaylistEntry
                    {
                        Id = Str(item, "id") ?? "",
                        Title = Str(item, "title") ?? Str(item, "id") ?? "untitled",
                        Url = entryUrl,
                        Duration = Num(item, "duration") is > 0 and double entrySeconds
                            ? TimeSpan.FromSeconds(entrySeconds)
                            : null
                    });
                }
            }

            return new MediaInfo
            {
                SourceUrl = url,
                Id = Str(root, "id") ?? "",
                Title = Str(root, "title") ?? "Playlist",
                Uploader = Str(root, "uploader") ?? Str(root, "channel"),
                Extractor = Str(root, "extractor_key") ?? Str(root, "extractor"),
                IsPlaylist = true,
                PlaylistEntryCount = count,
                PlaylistEntries = playlistEntries,
                PlaylistSkippedCount = skipped
            };
        }

        var formats = new List<MediaFormat>();
        if (root.TryGetProperty("formats", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in list.EnumerateArray())
            {
                string? protocol = Str(f, "protocol");
                string? ext = Str(f, "ext");
                if (ext is "mhtml" || protocol == "mhtml") continue; // storyboards, not media

                formats.Add(new MediaFormat
                {
                    FormatId = Str(f, "format_id") ?? "",
                    Extension = ext ?? "",
                    Width = Int(f, "width"),
                    Height = Int(f, "height"),
                    Fps = Num(f, "fps"),
                    VideoCodec = Str(f, "vcodec"),
                    AudioCodec = Str(f, "acodec"),
                    BitrateKbps = Num(f, "tbr"),
                    FileSize = Long(f, "filesize") ?? Long(f, "filesize_approx"),
                    Protocol = protocol,
                    Note = Str(f, "format_note")
                });
            }
        }

        double? seconds = Num(root, "duration");
        return new MediaInfo
        {
            SourceUrl = url,
            Id = Str(root, "id") ?? "",
            Title = Str(root, "title") ?? "video",
            Uploader = Str(root, "uploader") ?? Str(root, "channel"),
            Extractor = Str(root, "extractor_key") ?? Str(root, "extractor"),
            ThumbnailUrl = Str(root, "thumbnail"),
            Duration = seconds is > 0 ? TimeSpan.FromSeconds(seconds.Value) : null,
            IsLive = root.TryGetProperty("is_live", out var live) && live.ValueKind == JsonValueKind.True,
            Formats = formats
        };
    }

    // ------------------------------------------------------------------ download
    public async Task<MediaDownloadResult> DownloadAsync(
        MediaDownloadRequest request,
        IProgress<MediaProgress>? progress = null,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(request.OutputDirectory);
        var args = BuildDownloadArguments(request);

        // Parser state (stdout and stderr callbacks can run on different threads)
        var gate = new object();
        int streamCount = 1;
        int streamsFinished = 0;
        long finishedBytes = 0;
        string? printedPath = null;
        string? sniffedPath = null;
        string? lastError = null;
        var stderrTail = new Queue<string>(40);
        long lastReport = 0;

        void Report(MediaProgress p, bool force)
        {
            long now = Environment.TickCount64;
            if (!force && now - lastReport < 200) return;
            lastReport = now;
            progress?.Report(p);
        }

        void OnStdOut(string line)
        {
            lock (gate)
            {
                if (line.StartsWith("NOVADM|", StringComparison.Ordinal))
                {
                    var f = line.Split('|');
                    if (f.Length < 9) return;

                    string status = f[1];
                    double downloaded = D(f[2]) ?? 0;
                    double? total = D(f[3]) ?? D(f[4]);
                    double speed = D(f[5]) ?? 0;
                    double? eta = D(f[6]);
                    double? fragIndex = D(f[7]);
                    double? fragCount = D(f[8]);

                    double fraction;
                    if (status == "finished") fraction = 1;
                    else if (total is > 0) fraction = Math.Min(1, downloaded / total.Value);
                    else if (fragCount is > 0 && fragIndex.HasValue) fraction = Math.Min(1, fragIndex.Value / fragCount.Value);
                    else fraction = 0;

                    double overall = Math.Min(0.99, (streamsFinished + fraction) / streamCount);
                    long totalKnown = total is > 0 ? finishedBytes + (long)total.Value : -1;

                    if (status == "finished")
                    {
                        streamsFinished++;
                        finishedBytes += (long)downloaded;
                    }

                    Report(new MediaProgress(
                        MediaStage.Downloading,
                        overall * 100,
                        finishedBytes + (status == "finished" ? 0 : (long)downloaded),
                        totalKnown,
                        (long)speed,
                        eta is >= 0 ? TimeSpan.FromSeconds(Math.Min(8_640_000, eta.Value)) : null),
                        force: status == "finished");
                    return;
                }

                if (line.StartsWith("NOVADM_PP|", StringComparison.Ordinal))
                {
                    var f = line.Split('|');
                    if (f.Length < 3 || f[1] != "started") return;
                    string pp = f[2];
                    bool merging = pp.Contains("Merger", StringComparison.OrdinalIgnoreCase) ||
                                   pp.Contains("Remux", StringComparison.OrdinalIgnoreCase);
                    Report(new MediaProgress(
                        merging ? MediaStage.Merging : MediaStage.PostProcessing,
                        99, finishedBytes, -1, 0, null, pp), force: true);
                    return;
                }

                if (line.StartsWith("NOVADM_FILE|", StringComparison.Ordinal))
                {
                    printedPath = line["NOVADM_FILE|".Length..].Trim();
                    return;
                }

                var count = FormatCountRegex.Match(line);
                if (count.Success)
                {
                    streamCount = Math.Max(1, count.Groups[1].Value.Split('+').Length);
                    return;
                }

                var merged = MergerRegex.Match(line);
                if (merged.Success) { sniffedPath = merged.Groups[1].Value; return; }

                var dest = DestinationRegex.Match(line);
                if (dest.Success) { sniffedPath ??= dest.Groups[1].Value; return; }

                var already = AlreadyRegex.Match(line);
                if (already.Success) sniffedPath = already.Groups[1].Value;
            }
        }

        void OnStdErr(string line)
        {
            lock (gate)
            {
                if (line.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase))
                    lastError = line["ERROR:".Length..].Trim();

                // Keep a bounded tail so a failure with no "ERROR:" prefix is still diagnosable.
                stderrTail.Enqueue(line);
                while (stderrTail.Count > 40) stderrTail.Dequeue();
            }
        }

        progress?.Report(new MediaProgress(MediaStage.Starting, 0, 0, -1, 0, null, "Starting yt-dlp"));

        int exitCode = await ProcessRunner.RunAsync(ToolLocator.YtDlpPath, args, OnStdOut, OnStdErr, ct);
        if (exitCode != 0)
        {
            string tail;
            lock (gate) tail = string.Join(Environment.NewLine, stderrTail);
            MediaToolLog.WriteFailure("yt-dlp", "download", exitCode, tail);
            throw new MediaToolException(lastError ?? DescribeProbeFailure(exitCode, tail));
        }

        string? path = printedPath ?? sniffedPath;
        if (string.IsNullOrWhiteSpace(path))
            throw new MediaToolException("Download finished but the output file could not be located.");
        if (!Path.IsPathRooted(path)) path = Path.GetFullPath(Path.Combine(request.OutputDirectory, path));
        if (!File.Exists(path))
            throw new MediaToolException("Download finished but the output file is missing: " + path);

        long size = new FileInfo(path).Length;
        progress?.Report(new MediaProgress(MediaStage.Completed, 100, size, size, 0, TimeSpan.Zero));
        return new MediaDownloadResult(path, size);
    }

    // ------------------------------------------------------------------ argument building
    private static List<string> BuildDownloadArguments(MediaDownloadRequest r)
    {
        var args = new List<string>
        {
            "--ignore-config", "--no-colors", "--newline", "--progress", "--encoding", "utf-8",
            "--windows-filenames",
            r.AllowPlaylist ? "--yes-playlist" : "--no-playlist",
            "--progress-template", ProgressTemplate,
            "--progress-template", PostProcessTemplate,
            "--print", "after_move:NOVADM_FILE|%(filepath)s",
            "--concurrent-fragments", Math.Clamp(r.ConcurrentFragments, 1, 16).ToString(CultureInfo.InvariantCulture),
            "--retries", "10",
            "--fragment-retries", "10",
            "--socket-timeout", "20",
            "-P", r.OutputDirectory,
            "-o", string.IsNullOrWhiteSpace(r.FileNameWithoutExtension)
                ? "%(title).180B.%(ext)s"
                : r.FileNameWithoutExtension.Replace("%", "%%") + ".%(ext)s"
        };

        string? ffmpegDir = ToolLocator.FfmpegDirectory;
        bool canMergeStreams = ffmpegDir is not null;
        if (ffmpegDir is not null)
        {
            args.Add("--ffmpeg-location");
            args.Add(ffmpegDir);
        }

        if (r.SpeedLimitBytesPerSecond > 0)
        {
            args.Add("--limit-rate");
            args.Add(r.SpeedLimitBytesPerSecond.ToString(CultureInfo.InvariantCulture));
        }

        if (r.AudioOnly)
        {
            args.AddRange(new[] { "-f", "bestaudio/best", "-x", "--audio-format", r.AudioFormat, "--audio-quality", "0" });
        }
        else
        {
            string selector = !string.IsNullOrWhiteSpace(r.FormatSelector)
                ? r.FormatSelector
                : canMergeStreams
                    ? r.MaxHeight is int h
                        ? $"bv*[height<={h}]+ba/b[height<={h}]/b"
                        : "bv*+ba/b"
                    : r.MaxHeight is int combinedHeight
                        ? $"b[height<={combinedHeight}]/b"
                        : "b";
            args.Add("-f");
            args.Add(selector);
            if (canMergeStreams)
                args.AddRange(new[] { "--merge-output-format", r.MergeContainer });
        }

        AddNetworkArgs(args, r.Network, r.Url);
        args.Add(r.Url);
        return args;
    }

    /// <summary>Test seam: the network arguments yt-dlp would receive for a URL.</summary>
    internal static IReadOnlyList<string> NetworkArgsForTest(string url, MediaNetworkOptions? net = null)
    {
        var args = new List<string>();
        AddNetworkArgs(args, net, url);
        return args;
    }

    private static void AddNetworkArgs(List<string> args, MediaNetworkOptions? net, string url)
    {
        // A sign-in the user already gave for this host, so a password-protected media site works the same way
        // a password-protected file download does. Session-only, exactly like the engine path.
        if (Uri.TryCreate(url, UriKind.Absolute, out var hostUri) &&
            NovaDM.Engine.SessionCredentials.TryGet(hostUri.Host, out var credential))
        {
            args.Add("--username"); args.Add(credential.UserName);
            args.Add("--password"); args.Add(credential.Password);
        }

        // Same route as the engine: when a proxy is configured, yt-dlp must use it too or video downloads
        // would silently bypass the user's network policy.
        var proxy = NovaDM.Engine.ProxyRuntime.Current;
        if (proxy.IsUsable)
        {
            string proxyUrl = proxy.ToToolUrl();
            if (proxyUrl.Length > 0) { args.Add("--proxy"); args.Add(proxyUrl); }
        }

        if (net is null) return;
        if (!string.IsNullOrWhiteSpace(net.Referer)) { args.Add("--referer"); args.Add(net.Referer); }
        if (!string.IsNullOrWhiteSpace(net.UserAgent)) { args.Add("--user-agent"); args.Add(net.UserAgent); }
        if (!string.IsNullOrWhiteSpace(net.Cookie)) { args.Add("--add-header"); args.Add("Cookie:" + net.Cookie); }
        if (!string.IsNullOrWhiteSpace(net.CookiesFromBrowser)) { args.Add("--cookies-from-browser"); args.Add(net.CookiesFromBrowser); }
    }

    // ------------------------------------------------------------------ small parsing helpers
    private static string? LastError(string stderr)
    {
        string? last = null;
        foreach (var line in stderr.Split('\n'))
        {
            string t = line.Trim();
            if (t.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase)) last = t["ERROR:".Length..].Trim();
        }
        return last;
    }

    /// <summary>
    /// Turns a failed probe into something a user can act on. yt-dlp does not always prefix its reason
    /// with "ERROR:" - a Python traceback or a bare exception does not - and the previous fallback
    /// ("yt-dlp could not read this link.") hid every one of those cases.
    /// </summary>
    private static string DescribeProbeFailure(int exitCode, string stderr)
    {
        string? known = LastError(stderr);
        if (!string.IsNullOrWhiteSpace(known)) return known;

        string? lastNonEmpty = null;
        foreach (var line in stderr.Split('\n'))
        {
            string t = line.Trim();
            if (t.Length > 0) lastNonEmpty = t;
        }

        const string hint = "The full output is in %LOCALAPPDATA%\\NovaDM\\logs\\media-tools.log.";

        if (string.IsNullOrWhiteSpace(lastNonEmpty))
            return $"yt-dlp failed without a message (exit code {exitCode}). {hint}";

        if (lastNonEmpty.Length > 300) lastNonEmpty = lastNonEmpty[..300] + "...";
        return $"yt-dlp failed (exit code {exitCode}): {lastNonEmpty} {hint}";
    }

    private static double? D(string s) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private static double? Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetDouble(out var v) ? v : null;

    private static int? Int(JsonElement e, string name) => Num(e, name) is double d ? (int)d : null;

    private static long? Long(JsonElement e, string name) => Num(e, name) is double d ? (long)d : null;
}