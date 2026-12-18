using System.IO;
using System.Collections.ObjectModel;
using System.Text.Json;
using NovaDM.Engine;
using NovaDM.Helpers;
using NovaDM.Media;
using NovaDM.Models;
namespace NovaDM.Services;

/// <summary>What the Add dialog hands back. Referer/Cookie/UserAgent are filled by the browser extension in Phase 4.</summary>
public sealed record AddDownloadResult(
    bool IsMedia,
    string Url,
    string SaveDirectory,
    int Segments,
    bool StartNow,
    MediaInfo? Info,
    int? MaxHeight,
    bool AudioOnly,
    string AudioFormat)
{
    public string? Referer { get; init; }
    public string? Cookie { get; init; }
    public string? UserAgent { get; init; }

    /// <summary>Set when the user picked entries from a playlist; each becomes its own paused item.</summary>
    public IReadOnlyList<NovaDM.Engine.AddDownloadRequest>? Batch { get; init; }
}

public sealed class MediaJobSpec
{
    public string Url { get; set; } = "";
    public int? MaxHeight { get; set; }
    public bool AudioOnly { get; set; }
    public string AudioFormat { get; set; } = "mp3";
}

internal sealed class InlineProgress<T> : IProgress<T>
{
    private readonly Action<T> _handler;
    public InlineProgress(Action<T> handler) => _handler = handler;
    public void Report(T value) => _handler(value);
}

/// <summary>Single entry point for the UI: routes items to the HTTP engine or to yt-dlp, owns app settings.</summary>
public sealed class DownloadCoordinator
{
    private sealed class MediaRun
    {
        public CancellationTokenSource Cts { get; } = new();
        public DownloadStatus CancelStatus { get; set; } = DownloadStatus.Paused;
        public TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private readonly DownloadManager _manager = new();
    private readonly object _gate = new();
    private readonly Dictionary<long, MediaJobSpec> _specs = new();
    private readonly List<DownloadItem> _mediaQueue = new();
    private readonly Dictionary<long, int> _mediaAttempts = new();
    private System.Threading.Timer? _mediaPumpTimer;
    private readonly Dictionary<long, MediaRun> _mediaRuns = new();

    public YtDlpService YtDlp { get; } = new();

    public ObservableCollection<DownloadItem> Downloads => _manager.Downloads;

    public string DefaultDirectory { get => _manager.DefaultDirectory; set => _manager.DefaultDirectory = value; }
    public int DefaultSegments { get => _manager.DefaultSegments; set => _manager.DefaultSegments = Math.Clamp(value, 1, 16); }
    /// <summary>Optional folder per file type; empty entries fall back to DefaultDirectory.</summary>
    public Dictionary<NovaDM.Helpers.FileCategory, string> CategoryDirectories => _manager.CategoryDirectories;

    public Task<(int Added, int Skipped)> AddManyAsync(IEnumerable<AddDownloadRequest> requests) => _manager.AddManyAsync(requests);

    /// <summary>Current proxy, and applying a new one (settings window calls this on Save).</summary>
    public ProxyOptions Proxy => _manager.Proxy;
    public void ApplyProxy(ProxyOptions options) => _manager.ApplyProxy(options);

    public void SetPriority(DownloadItem item, int priority) => _manager.SetPriority(item, priority);
    public void Schedule(DownloadItem item, DateTimeOffset when) => _manager.Schedule(item, when);
    public NovaDM.Engine.ScheduleWindow ScheduleWindow
    {
        get => _manager.ScheduleWindow;
        set => _manager.ScheduleWindow = value;
    }

    public Task<int> ExportListAsync(string path) => _manager.ExportListAsync(path);
    public Task<(int Added, int Skipped)> ImportListAsync(string path) => _manager.ImportListAsync(path);

    public int MaxConcurrentDownloads { get => _manager.MaxConcurrentDownloads; set => _manager.MaxConcurrentDownloads = Math.Clamp(value, 1, 16); }
    public long SpeedLimitBytesPerSecond { get => _manager.SpeedLimitBytesPerSecond; set => _manager.SpeedLimitBytesPerSecond = value; }

    public bool DarkTheme { get; set; } = true;
    public bool CloseToTray { get; set; } = true;
    public bool NotifyOnComplete { get; set; } = true;
    public bool MonitorClipboard { get; set; } = true;


    /// <summary>Raised on a worker thread when a download completes or fails.</summary>
    public event EventHandler<DownloadItem>? DownloadFinished;

    // ------------------------------------------------------------ lifecycle
    public async Task InitializeAsync()
    {
        _manager.DownloadFinished += (_, item) => DownloadFinished?.Invoke(this, item);

        // The scheduler pump asks here before starting a due item: media items need StartMedia, not the HTTP job.
        _manager.StartInterceptor = item =>
        {
            if (!_specs.ContainsKey(item.Id)) return false;
            StartMedia(item);
            return true;
        };

        await _manager.InitializeAsync(autoResumeInterrupted: false); // interrupted items come back Paused

        var repo = _manager.Repository;
        foreach (var item in _manager.Downloads.ToList())
        {
            string? json = await repo.GetSettingAsync(SpecKey(item.Id));
            if (string.IsNullOrWhiteSpace(json)) continue;
            try
            {
                var spec = JsonSerializer.Deserialize<MediaJobSpec>(json);
                if (spec is not null) _specs[item.Id] = spec;
            }
            catch (JsonException) { /* ignore a corrupt spec */ }
        }

        DarkTheme = (await repo.GetSettingAsync("theme")) != "light";
        CloseToTray = (await repo.GetSettingAsync("close_to_tray")) != "0";
        NotifyOnComplete = (await repo.GetSettingAsync("notify_complete")) != "0";
        MonitorClipboard = (await repo.GetSettingAsync("monitor_clipboard")) != "0";

        // Waiting media items are retried on a short timer: a slot may free up through an HTTP job finishing,
        // a paused item, or the user raising "Simultaneous downloads".
        _mediaPumpTimer ??= new System.Threading.Timer(_ => { try { PumpMediaQueue(); } catch (Exception) { } },
            null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    public async Task ShutdownAsync()
    {
        _mediaPumpTimer?.Dispose();
        _mediaPumpTimer = null;

        List<MediaRun> runs;
        lock (_gate)
        {
            runs = _mediaRuns.Values.ToList();
            foreach (var run in runs)
            {
                run.CancelStatus = DownloadStatus.Paused;
                run.Cts.Cancel();
            }
        }
        await Task.WhenAll(runs.Select(r => r.Done.Task)).ConfigureAwait(false);
        await _manager.ShutdownAsync().ConfigureAwait(false);
    }

    public async Task SaveSettingsAsync()
    {
        await _manager.SaveSettingsAsync();
        await SetSettingAsync("close_to_tray", CloseToTray ? "1" : "0");
        await SetSettingAsync("notify_complete", NotifyOnComplete ? "1" : "0");
        await SetSettingAsync("monitor_clipboard", MonitorClipboard ? "1" : "0");
    }

    public Task SetSettingAsync(string key, string value) => _manager.Repository.SetSettingAsync(key, value);

    public bool IsMedia(DownloadItem item) => _specs.ContainsKey(item.Id);

    // ------------------------------------------------------------ add
    public async Task AddAsync(AddDownloadResult r)
    {
        // Playlist selection: every pick is a VIDEO, so it must be registered as a media item (with a job spec)
        // exactly like a single video. Inserting it as a plain download would send it to the HTTP engine, which
        // fetches the watch page and rejects it as "not a file".
        if (r.Batch is { Count: > 0 } batch)
        {
            foreach (var pick in batch)
            {
                if (string.IsNullOrWhiteSpace(pick.Url)) continue;

                string directory = string.IsNullOrWhiteSpace(pick.SaveDirectory) ? r.SaveDirectory : pick.SaveDirectory!;

                // Skip anything already queued (including earlier picks of this same batch).
                if (Downloads.Any(i => string.Equals(i.Url, pick.Url, StringComparison.OrdinalIgnoreCase) &&
                                       i.Status != DownloadStatus.Error))
                    continue;

                string title = string.IsNullOrWhiteSpace(pick.FileName) ? "video" : FileNameHelper.Sanitize(pick.FileName);
                string pickName = FileNameHelper.GetUniqueName(
                    directory,
                    title + ".mp4",
                    candidate => Downloads.Any(i => string.Equals(
                        i.FullPath, Path.Combine(directory, candidate), StringComparison.OrdinalIgnoreCase)));

                var pickItem = new DownloadItem
                {
                    Url = pick.Url,
                    SaveDirectory = directory,
                    FileName = pickName,
                    MaxSegments = 1,
                    Status = DownloadStatus.Paused,
                    DateAdded = DateTime.UtcNow
                };
                await _manager.RegisterExternalAsync(pickItem);

                var pickSpec = new MediaJobSpec { Url = pick.Url };
                _specs[pickItem.Id] = pickSpec;
                await SetSettingAsync(SpecKey(pickItem.Id), JsonSerializer.Serialize(pickSpec));

                if (r.StartNow) Resume(pickItem);   // Resume routes through _specs to StartMedia
            }
            return;
        }

        if (!r.IsMedia)
        {
            await _manager.AddAsync(new AddDownloadRequest(r.Url)
            {
                SaveDirectory = r.SaveDirectory,
                Segments = r.Segments,
                StartImmediately = r.StartNow,
                Referer = r.Referer,
                Cookie = r.Cookie,
                UserAgent = r.UserAgent
            });
            return;
        }

        var info = r.Info ?? throw new InvalidOperationException("Media information is missing.");
        string extension = r.AudioOnly ? r.AudioFormat : "mp4";
        string name = FileNameHelper.GetUniqueName(
            r.SaveDirectory,
            FileNameHelper.Sanitize(info.Title) + "." + extension,
            candidate => Downloads.Any(i => string.Equals(
                i.FullPath, Path.Combine(r.SaveDirectory, candidate), StringComparison.OrdinalIgnoreCase)));

        var item = new DownloadItem
        {
            Url = info.SourceUrl,
            SaveDirectory = r.SaveDirectory,
            FileName = name,
            MaxSegments = 1,
            Status = DownloadStatus.Paused,
            Referer = r.Referer,
            Cookie = r.Cookie,
            UserAgent = r.UserAgent,
            DateAdded = DateTime.UtcNow
        };
        await _manager.RegisterExternalAsync(item);

        var spec = new MediaJobSpec
        {
            Url = info.SourceUrl,
            MaxHeight = r.MaxHeight,
            AudioOnly = r.AudioOnly,
            AudioFormat = r.AudioFormat
        };
        _specs[item.Id] = spec;
        await SetSettingAsync(SpecKey(item.Id), JsonSerializer.Serialize(spec));

        if (r.StartNow) Resume(item);
    }

    // ------------------------------------------------------------ commands
    public void Resume(DownloadItem item)
    {
        if (item.Status == DownloadStatus.Completed) return;
        if (_specs.ContainsKey(item.Id))
        {
            lock (_gate) _mediaAttempts.Remove(item.Id);
            StartMedia(item);
        }
        else _manager.Resume(item);
    }

    public void Pause(DownloadItem item) => Interrupt(item, DownloadStatus.Paused);

    public void Stop(DownloadItem item) => Interrupt(item, DownloadStatus.Stopped);

    public void PauseAll()
    {
        _manager.PauseAll();
        lock (_gate)
        {
            foreach (var waiting in _mediaQueue)
            {
                waiting.Status = DownloadStatus.Paused;
            }
            _mediaQueue.Clear();

            foreach (var run in _mediaRuns.Values)
            {
                run.CancelStatus = DownloadStatus.Paused;
                run.Cts.Cancel();
            }
        }
    }

    public async Task DeleteAsync(DownloadItem item, bool deleteFile)
    {
        MediaRun? run;
        lock (_gate)
        {
            _mediaQueue.Remove(item);
            _mediaRuns.TryGetValue(item.Id, out run);
            if (run is not null)
            {
                run.CancelStatus = DownloadStatus.Paused;
                run.Cts.Cancel();
            }
        }
        if (run is not null) await run.Done.Task;

        if (_specs.Remove(item.Id))
            await SetSettingAsync(SpecKey(item.Id), "");

        await _manager.DeleteAsync(item, deleteFile);
    }

    private void Interrupt(DownloadItem item, DownloadStatus status)
    {
        if (_specs.ContainsKey(item.Id))
        {
            lock (_gate)
            {
                if (_mediaRuns.TryGetValue(item.Id, out var run))
                {
                    run.CancelStatus = status;
                    run.Cts.Cancel();
                }
                else if (item.Status != DownloadStatus.Completed)
                {
                    _mediaQueue.Remove(item);
                    item.Status = status;
                }
            }
            return;
        }

        if (status == DownloadStatus.Stopped) _manager.Stop(item);
        else _manager.Pause(item);
    }

    // ------------------------------------------------------------ media jobs
    private static string SpecKey(long id) => "media:" + id;

    private void StartMedia(DownloadItem item)
    {
        if (!_specs.TryGetValue(item.Id, out var spec)) return;

        MediaRun? run = null;
        lock (_gate)
        {
            if (_mediaRuns.ContainsKey(item.Id)) return;

            // "Simultaneous downloads" applies to video jobs too. Before this gate a 100-item playlist could
            // start a yt-dlp process per pick at once - and YouTube answered several of them with 403.
            if (_mediaRuns.Count + _manager.RunningJobCount >= _manager.MaxConcurrentDownloads)
            {
                if (!_mediaQueue.Contains(item)) _mediaQueue.Add(item);
                if (item.Status != DownloadStatus.Queued) item.Status = DownloadStatus.Queued;
                return;
            }

            run = new MediaRun();
            _mediaRuns[item.Id] = run;
        }

        LaunchMedia(item, spec, run);
    }

    private void LaunchMedia(DownloadItem item, MediaJobSpec spec, MediaRun run)
    {
        item.ErrorMessage = null;
        item.Status = DownloadStatus.Connecting;
        _ = Task.Run(() => RunMediaAsync(item, spec, run));
    }

    /// <summary>Starts waiting media items while slots are free. Runs on a short timer and after every finish.</summary>
    private void PumpMediaQueue()
    {
        List<(DownloadItem Item, MediaJobSpec Spec, MediaRun Run)> starts = new();
        lock (_gate)
        {
            while (_mediaQueue.Count > 0 &&
                   _mediaRuns.Count + _manager.RunningJobCount < _manager.MaxConcurrentDownloads)
            {
                var next = _mediaQueue[0];
                _mediaQueue.RemoveAt(0);
                if (next.Status != DownloadStatus.Queued || !_specs.TryGetValue(next.Id, out var nextSpec)) continue;
                if (_mediaRuns.ContainsKey(next.Id)) continue;

                var nextRun = new MediaRun();
                _mediaRuns[next.Id] = nextRun;
                starts.Add((next, nextSpec, nextRun));
            }
        }

        foreach (var start in starts) LaunchMedia(start.Item, start.Spec, start.Run);
    }

    /// <summary>
    /// YouTube answers 403/429 or drops a connection part way through often enough that a failed video is
    /// usually retried by hand. Those are transient; a 404 or an unsupported URL is not.
    /// </summary>
    private static bool IsTransientMediaError(string? message)
    {
        if (string.IsNullOrEmpty(message)) return false;
        return message.Contains("403") || message.Contains("429") || message.Contains("HTTP Error 5")
            || message.Contains("timed out", StringComparison.OrdinalIgnoreCase)
            || message.Contains("Temporary failure", StringComparison.OrdinalIgnoreCase)
            || message.Contains("Connection reset", StringComparison.OrdinalIgnoreCase)
            || message.Contains("Remote end closed", StringComparison.OrdinalIgnoreCase);
    }

    private async Task RunMediaAsync(DownloadItem item, MediaJobSpec spec, MediaRun run)
    {
        string? failure = null;
        try
        {
            var request = new MediaDownloadRequest
            {
                Url = item.Url,
                OutputDirectory = item.SaveDirectory,
                FileNameWithoutExtension = Path.GetFileNameWithoutExtension(item.FileName),
                MaxHeight = spec.MaxHeight,
                AudioOnly = spec.AudioOnly,
                AudioFormat = spec.AudioFormat,
                SpeedLimitBytesPerSecond = _manager.SpeedLimitBytesPerSecond,
                Network = new MediaNetworkOptions
                {
                    Referer = item.Referer,
                    Cookie = item.Cookie,
                    UserAgent = item.UserAgent
                }
            };

            var result = await YtDlp.DownloadAsync(request, new InlineProgress<MediaProgress>(p => ApplyProgress(item, p)), run.Cts.Token);

            item.FileName = Path.GetFileName(result.FilePath);
            item.SaveDirectory = Path.GetDirectoryName(result.FilePath) ?? item.SaveDirectory;
            item.TotalBytes = result.FileSize;
            item.DownloadedBytes = result.FileSize;
            item.MediaPercent = -1;
            item.DateCompleted = DateTime.UtcNow;
            item.Status = DownloadStatus.Completed;
        }
        catch (OperationCanceledException)
        {
            item.Status = run.CancelStatus;
        }
        catch (Exception ex)
        {
            failure = ex.Message;
            item.ErrorMessage = ex.Message;
            item.Status = DownloadStatus.Error;
        }
        finally
        {
            item.Speed = 0;
            item.TimeLeft = null;
            try { await _manager.Repository.SaveAsync(item); } catch { }
            lock (_gate) _mediaRuns.Remove(item.Id);
            run.Cts.Dispose();
            run.Done.TrySetResult();
            try { PumpMediaQueue(); } catch (Exception) { }

            // Automatic retry for a transient failure, twice, with a growing delay. The item shows Error in the
            // meantime; if the user presses Resume themselves the attempt budget is reset.
            if (failure is not null && IsTransientMediaError(failure))
            {
                int attempt;
                lock (_gate)
                {
                    _mediaAttempts.TryGetValue(item.Id, out attempt);
                    attempt++;
                    _mediaAttempts[item.Id] = attempt;
                }

                if (attempt <= 2)
                {
                    int delaySeconds = attempt * 8;
                    _ = Task.Run(async () =>
                    {
                        await Task.Delay(TimeSpan.FromSeconds(delaySeconds)).ConfigureAwait(false);
                        lock (_gate)
                        {
                            if (item.Status != DownloadStatus.Error) return;   // the user already acted
                        }
                        StartMedia(item);
                    });
                }
            }

            if (item.Status is DownloadStatus.Completed or DownloadStatus.Error)
            {
                try { DownloadFinished?.Invoke(this, item); } catch { }
            }
        }
    }

    private static void ApplyProgress(DownloadItem item, MediaProgress p)
    {
        item.Status = p.Stage switch
        {
            MediaStage.Starting => DownloadStatus.Connecting,
            MediaStage.Downloading => DownloadStatus.Downloading,
            MediaStage.Merging or MediaStage.PostProcessing => DownloadStatus.Merging,
            _ => item.Status
        };
        item.MediaPercent = Math.Clamp(p.Percent, 0, 100);
        item.DownloadedBytes = p.DownloadedBytes;
        if (p.TotalBytes > 0) item.TotalBytes = p.TotalBytes;
        item.Speed = p.BytesPerSecond;
        item.TimeLeft = p.Eta;
    }
}