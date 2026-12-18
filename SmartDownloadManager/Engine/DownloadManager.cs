using NovaDM.Data;
using NovaDM.Helpers;
using NovaDM.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Windows;

namespace NovaDM.Engine;

public sealed record AddDownloadRequest(string Url)
{
    public string? SaveDirectory { get; init; }
    public string? FileName { get; init; }
    public string? Referer { get; init; }
    public string? Cookie { get; init; }
    public string? UserAgent { get; init; }
    public int? Segments { get; init; }
    public bool StartImmediately { get; init; } = true;
}

/// <summary>Owns the queue, the shared HttpClient and the speed limiter. Create it on the UI thread.</summary>
public sealed class DownloadManager
{
    private sealed record RunningJob(DownloadJob Job, CancellationTokenSource Cts, Task Task);

    private readonly object _gate = new();
    private readonly List<DownloadItem> _items = new();
    private readonly List<DownloadItem> _queued = new();
    private readonly Dictionary<long, RunningJob> _running = new();
    private readonly DownloadRepository _repo;
    private readonly RateLimiter _limiter = new();
    private HttpClient _http;

    public ObservableCollection<DownloadItem> Downloads { get; } = new();
    public DownloadRepository Repository => _repo;

    /// <summary>Adds an item created outside the HTTP engine (media downloads) to the list and the database.</summary>
    public async Task RegisterExternalAsync(DownloadItem item)
    {
        item.Id = await _repo.InsertAsync(item);
        lock (_gate) _items.Add(item);
        RunOnUi(() => Downloads.Add(item));
    }

    /// <summary>
    /// Set by the headless self-tests. Without it, RunOnUi marshals to the WPF dispatcher, and a caller that
    /// is blocking the UI thread (as a command-line self-test must) would deadlock waiting for itself.
    /// </summary>
    public bool Headless { get; init; }

    /// <summary>
    /// Optional folder per file type. Empty means "use DefaultDirectory". Filled from settings, and used when a
    /// download has no explicit destination, so videos can land in one place and documents in another.
    /// </summary>
    public Dictionary<NovaDM.Helpers.FileCategory, string> CategoryDirectories { get; } = new();

    /// <summary>The folder a file should go to, given its name and the configured overrides.</summary>
    public string ResolveDirectory(string fileName)
    {
        var category = NovaDM.Helpers.FileCategoryHelper.FromFileName(fileName);
        return CategoryDirectories.TryGetValue(category, out string? custom) && !string.IsNullOrWhiteSpace(custom)
            ? custom
            : DefaultDirectory;
    }

    /// <summary>Proxy in effect for every outbound request. Change it through <see cref="ApplyProxy"/>.</summary>
    public ProxyOptions Proxy { get; private set; } = new();

    /// <summary>Replaces the shared client so a proxy change takes effect without a restart.</summary>
    public void ApplyProxy(ProxyOptions options)
    {
        Proxy = options ?? new ProxyOptions();
        var previous = _http;
        _http = CreateHttpClient(Proxy);
        ProxyRuntime.Current = Proxy;
        try { previous.Dispose(); } catch (Exception) { /* in-flight requests keep their handler alive */ }
    }

    private static HttpClient CreateHttpClient(ProxyOptions proxy)
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 20,
            AutomaticDecompression = DecompressionMethods.None,
            UseCookies = false, // cookies come from the browser extension via the Cookie header
            MaxConnectionsPerServer = 64,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(20),
            EnableMultipleHttp2Connections = true
        };

        if (proxy.IsUsable && proxy.ToWebProxy() is { } webProxy)
        {
            handler.Proxy = webProxy;
            handler.UseProxy = true;
        }

        return new HttpClient(handler, disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan,        // stalls are detected per read inside DownloadJob
            DefaultRequestVersion = HttpVersion.Version11 // one real TCP connection per segment
        };
    }

    /// <summary>HTTP jobs currently running. The coordinator adds this to its media runs to enforce the slot limit.</summary>
    public int RunningJobCount { get { lock (_gate) return _running.Count; } }

    /// <summary>Daily window in which scheduled downloads may start. Disabled means "any time".</summary>
    public ScheduleWindow ScheduleWindow { get; set; } = new();

    private Timer? _scheduleTimer;

    /// <summary>
    /// Optional router: return true when the item was started elsewhere (the coordinator's media path). Without
    /// it the pump falls back to the ordinary HTTP queue.
    /// </summary>
    public Func<DownloadItem, bool>? StartInterceptor { get; set; }

    public int MaxConcurrentDownloads { get; set; } = 3;
    public int DefaultSegments { get; set; } = 8;
    public string DefaultDirectory { get; set; } = AppPaths.DefaultDownloadDirectory;

    /// <summary>Global limit in bytes/second shared by all downloads. 0 = unlimited.</summary>
    public long SpeedLimitBytesPerSecond
    {
        get => _limiter.BytesPerSecond;
        set => _limiter.BytesPerSecond = value;
    }

    /// <summary>Raised (on a worker thread) when a download completes or fails.</summary>
    public event EventHandler<DownloadItem>? DownloadFinished;

    public DownloadManager(DownloadRepository? repository = null)
    {
        _repo = repository ?? new DownloadRepository();

        _http = CreateHttpClient(Proxy);
    }

    // ------------------------------------------------------------ lifecycle
    public async Task InitializeAsync(bool autoResumeInterrupted = false)
    {
        await _repo.InitializeAsync();
        await LoadSettingsAsync();

        var items = await _repo.LoadAllAsync();
        foreach (var item in items)
        {
            if (item.Status is DownloadStatus.Connecting or DownloadStatus.Downloading
                or DownloadStatus.Merging or DownloadStatus.Queued)
            {
                item.Status = autoResumeInterrupted ? DownloadStatus.Queued : DownloadStatus.Paused;
            }
            lock (_gate) _items.Add(item);
        }

        RunOnUi(() => { foreach (var item in items) Downloads.Add(item); });

        if (autoResumeInterrupted)
            StartSchedulePump();

        foreach (var item in items.Where(i => i.Status == DownloadStatus.Queued))
                Start(item);
    }

    /// <summary>Cancels all jobs (they are saved as Queued and restored next launch), then frees resources.</summary>
    public async Task ShutdownAsync()
    {
        List<Task> tasks;
        lock (_gate)
        {
            _queued.Clear();
        _scheduleTimer?.Dispose();
        _scheduleTimer = null;
            tasks = _running.Values.Select(r =>
            {
                r.Job.CancelStatus = DownloadStatus.Queued;
                r.Cts.Cancel();
                return r.Task;
            }).ToList();
        }
        await Task.WhenAll(tasks).ConfigureAwait(false);
        await SaveSettingsAsync().ConfigureAwait(false);
        _http.Dispose();
    }

    // ------------------------------------------------------------ commands
    public async Task<DownloadItem> AddAsync(AddDownloadRequest request, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(request.Url?.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new ArgumentException("Only http:// and https:// links are supported.", nameof(request));

        // One link, one entry. Retrying a finished download, or clicking the browser button twice, used to
        // create a second item and a "file (1).ext" copy on disk.
        lock (_gate)
        {
            DownloadItem? existing = _items.FirstOrDefault(i =>
                !string.Equals(i.Status.ToString(), "Error", StringComparison.OrdinalIgnoreCase)
                && string.Equals(i.Url, uri.AbsoluteUri, StringComparison.OrdinalIgnoreCase));

            if (existing is not null)
                throw new DuplicateDownloadException(existing.FileName, existing.Status.ToString(), existing.SaveDirectory);
        }

        var item = new DownloadItem
        {
            Url = uri.AbsoluteUri,
            SaveDirectory = string.IsNullOrWhiteSpace(request.SaveDirectory) ? DefaultDirectory : request.SaveDirectory,
            Referer = request.Referer,
            Cookie = request.Cookie,
            UserAgent = request.UserAgent,
            MaxSegments = Math.Clamp(request.Segments ?? DefaultSegments, 1, 16),
            DateAdded = DateTime.UtcNow,
            Status = DownloadStatus.Connecting
        };

        var probe = await HttpProber.ProbeAsync(_http, item, ct);
        item.TotalBytes = probe.TotalBytes;
        item.SupportsRanges = probe.SupportsRanges;
        item.ETag = probe.ETag;
        item.LastModified = probe.LastModified;

        string name = string.IsNullOrWhiteSpace(request.FileName)
            ? probe.FileName
            : FileNameHelper.Sanitize(request.FileName);

        // Route by type only when the caller did not choose a folder: the browser sends no folder, the Add
        // dialog sends one.
        if (string.IsNullOrWhiteSpace(request.SaveDirectory))
            item.SaveDirectory = ResolveDirectory(name);

        item.FileName = FileNameHelper.GetUniqueName(item.SaveDirectory, name, candidate =>
        {
            string full = Path.Combine(item.SaveDirectory, candidate);
            lock (_gate) return _items.Any(i => string.Equals(i.FullPath, full, StringComparison.OrdinalIgnoreCase));
        });

        item.Status = DownloadStatus.Paused;
        item.Id = await _repo.InsertAsync(item);

        lock (_gate) _items.Add(item);
        RunOnUi(() => Downloads.Add(item));

        if (request.StartImmediately) Start(item);
        return item;
    }

    /// <summary>
    /// Adds many links at once, as paused items and **without probing**. Used by playlist selection: probing a
    /// hundred entries would mean a hundred yt-dlp processes, while `DownloadJob.PrepareAsync` already probes
    /// when each download starts. Duplicates (already in the list, or repeated inside the batch) are skipped.
    /// </summary>
    public async Task<(int Added, int Skipped)> AddManyAsync(IEnumerable<AddDownloadRequest> requests, CancellationToken ct = default)
    {
        int added = 0, skipped = 0;
        var planned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var request in requests)
        {
            ct.ThrowIfCancellationRequested();

            if (!Uri.TryCreate(request.Url?.Trim(), UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                skipped++;
                continue;
            }

            string absolute = uri.AbsoluteUri;

            lock (_gate)
            {
                bool exists = _items.Any(i =>
                    !string.Equals(i.Status.ToString(), "Error", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(i.Url, absolute, StringComparison.OrdinalIgnoreCase));
                if (exists) { skipped++; continue; }
            }

            if (!planned.Add(absolute)) { skipped++; continue; }

            string directory = string.IsNullOrWhiteSpace(request.SaveDirectory) ? DefaultDirectory : request.SaveDirectory;
            string name = string.IsNullOrWhiteSpace(request.FileName)
                ? FileNameHelper.Sanitize(Uri.UnescapeDataString(Path.GetFileName(uri.LocalPath)))
                : FileNameHelper.Sanitize(request.FileName);
            if (string.IsNullOrWhiteSpace(name)) name = "download";

            var item = new DownloadItem
            {
                Url = absolute,
                SaveDirectory = directory,
                Referer = request.Referer,
                Cookie = request.Cookie,
                UserAgent = request.UserAgent,
                MaxSegments = Math.Clamp(request.Segments ?? DefaultSegments, 1, 16),
                DateAdded = DateTime.UtcNow,
                Status = DownloadStatus.Paused
            };

            item.FileName = FileNameHelper.GetUniqueName(directory, name, candidate =>
            {
                string full = Path.Combine(directory, candidate);
                lock (_gate) return _items.Any(i => string.Equals(i.FullPath, full, StringComparison.OrdinalIgnoreCase));
            });

            item.Id = await _repo.InsertAsync(item).ConfigureAwait(false);
            lock (_gate) _items.Add(item);
            RunOnUi(() => Downloads.Add(item));
            added++;
        }

        return (added, skipped);
    }

    /// <summary>Queues the item (also used for Resume).</summary>
    public void Start(DownloadItem item)
    {
        lock (_gate)
        {
            if (item.Status == DownloadStatus.Completed || _running.ContainsKey(item.Id) || _queued.Contains(item))
                return;
            item.Status = DownloadStatus.Queued;
            _queued.Add(item);
        }
        Persist(item);
        ProcessQueue();
    }

    public void Resume(DownloadItem item) => Start(item);

    /// <summary>
    /// Schedules an item for a later time. It shows as Scheduled and is started by the pump when the time
    /// arrives and the window is open; a manual Resume still starts it immediately.
    /// </summary>
    public void Schedule(DownloadItem item, DateTimeOffset when)
    {
        lock (_gate)
        {
            item.ScheduledAt = when.ToUniversalTime().UtcDateTime;
            item.Status = DownloadStatus.Scheduled;
        }
        Persist(item);
    }

    /// <summary>Changes the queue priority (0 Low, 1 Normal, 2 High) and saves it.</summary>
    public void SetPriority(DownloadItem item, int priority)
    {
        item.Priority = Math.Clamp(priority, 0, 2);
        Persist(item);
    }

    /// <summary>Starts whatever is due and allowed. Called on a timer; safe to call at any time.</summary>
    public void PumpSchedule()
    {
        List<DownloadItem> snapshot;
        lock (_gate) snapshot = _items.ToList();

        var now = DateTimeOffset.UtcNow;
        foreach (var item in DownloadScheduler.ComputeEligible(now, snapshot, ScheduleWindow))
        {
            // Only items still waiting for their time are pumped. Anything already Queued was started by hand
            // and is on its way; re-routing it here would start it twice.
            if (item.Status != DownloadStatus.Scheduled) continue;

            // The coordinator installs this so a scheduled video is started through yt-dlp rather than the
            // direct-HTTP engine (which would fetch the watch page and fail with "not a file").
            if (StartInterceptor?.Invoke(item) == true) continue;

            Start(item);
        }
    }

    private void StartSchedulePump()
    {
        _scheduleTimer ??= new Timer(_ => { try { PumpSchedule(); } catch (Exception) { } },
            null, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(5));
    }

    public void Pause(DownloadItem item) => Interrupt(item, DownloadStatus.Paused);

    public void Stop(DownloadItem item) => Interrupt(item, DownloadStatus.Stopped);

    public void PauseAll()
    {
        List<DownloadItem> active;
        lock (_gate) active = _items.Where(i => i.IsActive || i.Status == DownloadStatus.Queued).ToList();
        foreach (var item in active) Pause(item);
    }

    public async Task DeleteAsync(DownloadItem item, bool deleteFile)
    {
        Task? runningTask = null;
        lock (_gate)
        {
            _queued.Remove(item);
            if (_running.TryGetValue(item.Id, out var running))
            {
                running.Job.CancelStatus = DownloadStatus.Paused;
                running.Cts.Cancel();
                runningTask = running.Task;
            }
        }
        if (runningTask is not null) await runningTask;

        await _repo.DeleteAsync(item.Id);

        try { if (Directory.Exists(item.TempDirectory)) Directory.Delete(item.TempDirectory, true); } catch { }
        if (deleteFile)
        {
            try { if (File.Exists(item.FullPath)) File.Delete(item.FullPath); } catch { }
        }

        lock (_gate) _items.Remove(item);
        RunOnUi(() => Downloads.Remove(item));
    }

    // ------------------------------------------------------------ list backup
    /// <summary>Writes the list to JSON so it survives a reinstall or moves to another PC.</summary>
    public async Task<int> ExportListAsync(string path, CancellationToken ct = default)
    {
        List<DownloadItem> items;
        lock (_gate) items = _items.ToList();

        var snapshot = items.Select(i => new
        {
            url = i.Url,
            fileName = i.FileName,
            saveDirectory = i.SaveDirectory,
            totalBytes = i.TotalBytes,
            status = i.Status.ToString(),
            dateAdded = i.DateAdded,
            dateCompleted = i.DateCompleted
        }).ToList();

        string json = System.Text.Json.JsonSerializer.Serialize(snapshot, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(path, json, ct).ConfigureAwait(false);
        return snapshot.Count;
    }

    /// <summary>
    /// Reads a list produced by ExportListAsync and adds the entries that are not already present, paused.
    /// Import never starts anything: the user decides what to download again.
    /// </summary>
    public async Task<(int Added, int Skipped)> ImportListAsync(string path, CancellationToken ct = default)
    {
        string json = await File.ReadAllTextAsync(path, ct).ConfigureAwait(false);
        // Case-insensitive on purpose: the exported file uses the anonymous type's own casing, and a hand-edited
        // backup should not be rejected just because someone wrote "Url" or "url".
        var options = new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var entries = System.Text.Json.JsonSerializer.Deserialize<List<ImportedEntry>>(json, options) ?? new();
        int added = 0, skipped = 0;

        foreach (var entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry.Url)) { skipped++; continue; }

            bool exists;
            lock (_gate)
            {
                exists = _items.Any(i => string.Equals(i.Url, entry.Url, StringComparison.OrdinalIgnoreCase));
            }
            if (exists) { skipped++; continue; }

            var item = new DownloadItem
            {
                Url = entry.Url,
                FileName = string.IsNullOrWhiteSpace(entry.FileName) ? "download" : entry.FileName,
                SaveDirectory = string.IsNullOrWhiteSpace(entry.SaveDirectory) ? DefaultDirectory : entry.SaveDirectory,
                TotalBytes = entry.TotalBytes,
                DateAdded = entry.DateAdded == default ? DateTime.UtcNow : entry.DateAdded,
                MaxSegments = DefaultSegments,
                Status = DownloadStatus.Paused
            };

            item.Id = await _repo.InsertAsync(item).ConfigureAwait(false);
            lock (_gate) _items.Add(item);
            RunOnUi(() => Downloads.Add(item));
            added++;
        }

        return (added, skipped);
    }

    /// <summary>Shape of one exported row. Kept flat so an older or newer file still parses.</summary>
    private sealed class ImportedEntry
    {
        public string Url { get; set; } = "";
        public string? FileName { get; set; }
        public string? SaveDirectory { get; set; }
        public long TotalBytes { get; set; } = -1;
        public DateTime DateAdded { get; set; }
    }

    public async Task SaveSettingsAsync()
    {
        await _repo.SetSettingAsync("speed_limit", SpeedLimitBytesPerSecond.ToString());
        await _repo.SetSettingAsync("max_concurrent", MaxConcurrentDownloads.ToString());
        await _repo.SetSettingAsync("default_segments", DefaultSegments.ToString());
        await _repo.SetSettingAsync("download_dir", DefaultDirectory);
        await _repo.SetSettingAsync("proxy_enabled", Proxy.Enabled ? "1" : "0");
        await _repo.SetSettingAsync("proxy_url", Proxy.Url);
        await _repo.SetSettingAsync("proxy_username", Proxy.Username ?? "");
        await _repo.SetSettingAsync("schedule_enabled", ScheduleWindow.Enabled ? "1" : "0");
        await _repo.SetSettingAsync("schedule_start", ScheduleWindow.Start.ToString(@"hh\:mm"));
        await _repo.SetSettingAsync("schedule_end", ScheduleWindow.End.ToString(@"hh\:mm"));
        foreach (var pair in CategoryDirectories)
            await _repo.SetSettingAsync("dir_" + pair.Key.ToString().ToLowerInvariant(), pair.Value);
    }

    /// <summary>"02:30" -> TimeSpan, falling back when the stored value is missing or malformed.</summary>
    private static TimeSpan ParseClock(string? text, TimeSpan fallback) =>
        TimeSpan.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : fallback;

    // ------------------------------------------------------------ internals
    private async Task LoadSettingsAsync()
    {
        if (long.TryParse(await _repo.GetSettingAsync("speed_limit"), out var limit))
            _limiter.BytesPerSecond = limit;
        if (int.TryParse(await _repo.GetSettingAsync("max_concurrent"), out var concurrent))
            MaxConcurrentDownloads = Math.Clamp(concurrent, 1, 16);
        if (int.TryParse(await _repo.GetSettingAsync("default_segments"), out var segments))
            DefaultSegments = Math.Clamp(segments, 1, 16);
        var dir = await _repo.GetSettingAsync("download_dir");
        if (!string.IsNullOrWhiteSpace(dir)) DefaultDirectory = dir;

        // The password is never stored, so a proxy that needs one asks for it again each session.
        var proxy = new ProxyOptions
        {
            Enabled = (await _repo.GetSettingAsync("proxy_enabled")) == "1",
            Url = (await _repo.GetSettingAsync("proxy_url")) ?? "",
            Username = (await _repo.GetSettingAsync("proxy_username")) ?? ""
        };
        if (proxy.Enabled) ApplyProxy(proxy);

        bool windowEnabled = (await _repo.GetSettingAsync("schedule_enabled")) == "1";
        TimeSpan windowStart = ParseClock(await _repo.GetSettingAsync("schedule_start"), TimeSpan.FromHours(2));
        TimeSpan windowEnd = ParseClock(await _repo.GetSettingAsync("schedule_end"), TimeSpan.FromHours(6));
        ScheduleWindow = new ScheduleWindow { Enabled = windowEnabled, Start = windowStart, End = windowEnd };

        foreach (NovaDM.Helpers.FileCategory category in Enum.GetValues<NovaDM.Helpers.FileCategory>())
        {
            if (category == NovaDM.Helpers.FileCategory.Other) continue;
            string? value = await _repo.GetSettingAsync("dir_" + category.ToString().ToLowerInvariant());
            if (!string.IsNullOrWhiteSpace(value)) CategoryDirectories[category] = value;
        }
    }

    private void Interrupt(DownloadItem item, DownloadStatus finalStatus)
    {
        bool wasQueued;
        lock (_gate)
        {
            if (_running.TryGetValue(item.Id, out var running))
            {
                running.Job.CancelStatus = finalStatus;
                running.Cts.Cancel();
                return;
            }
            wasQueued = _queued.Remove(item);
        }
        if (wasQueued)
        {
            item.Status = finalStatus;
            Persist(item);
        }
    }

    private void ProcessQueue()
    {
        lock (_gate)
        {
            while (_running.Count < MaxConcurrentDownloads && _queued.Count > 0)
            {
                var item = _queued[0];
                _queued.RemoveAt(0);
                StartJob(item);
            }
        }
    }

    private void StartJob(DownloadItem item) // must be called while holding _gate
    {
        var cts = new CancellationTokenSource();
        var job = new DownloadJob(item, _http, _repo, _limiter);

        var task = Task.Run(async () =>
        {
            try
            {
                await job.RunAsync(cts.Token);
            }
            finally
            {
                lock (_gate)
                {
                    _running.Remove(item.Id);
                    cts.Dispose();
                }
                if (item.Status is DownloadStatus.Completed or DownloadStatus.Error)
                {
                    try { DownloadFinished?.Invoke(this, item); } catch { }
                }
                ProcessQueue();
            }
        });

        _running[item.Id] = new RunningJob(job, cts, task);
    }

    private void Persist(DownloadItem item) =>
        _ = Task.Run(async () => { try { await _repo.SaveAsync(item); } catch { } });

    private void RunOnUi(Action action)
    {
        if (Headless) { action(); return; }

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) action();
        else dispatcher.Invoke(action);
    }
}