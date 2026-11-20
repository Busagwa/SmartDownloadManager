using NovaDM.Data;
using NovaDM.Models;
using System.Buffers;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;

namespace NovaDM.Engine;

/// <summary>
/// Runs one download: probe, plan segments, download with an adaptive worker pool, merge, finish.
/// If the server limits connections per IP, the pool shrinks and surviving workers finish the remaining segments.
/// </summary>
internal sealed class DownloadJob
{
    private const int MinSegmentSize = 512 * 1024;
    private const int BufferSize = 64 * 1024;
    private const int MaxRetries = 6;
    private static readonly TimeSpan HeaderTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan WorkerStartStagger = TimeSpan.FromMilliseconds(150);

    private readonly DownloadItem _item;
    private readonly HttpClient _http;
    private readonly DownloadRepository _repo;
    private readonly RateLimiter _limiter;

    // Worker pool state (guarded by _poolLock)
    private readonly object _poolLock = new();
    private readonly Queue<DownloadSegment> _queue = new();
    private readonly Dictionary<int, int> _failures = new();
    private int _allowed;   // current concurrency ceiling
    private int _active;    // live workers

    private long _lastBytes;
    private long _lastTimestamp;
    private double _smoothedSpeed;

    /// <summary>Status the item gets when cancelled (Paused, Stopped or Queued). Set before cancelling.</summary>
    public DownloadStatus CancelStatus { get; set; } = DownloadStatus.Paused;

    public DownloadJob(DownloadItem item, HttpClient http, DownloadRepository repo, RateLimiter limiter)
    {
        _item = item;
        _http = http;
        _repo = repo;
        _limiter = limiter;
    }

    // ------------------------------------------------------------------ errors / helpers
    /// <summary>The server is overloaded or limiting connections (HTTP 429 / 503).</summary>
    private sealed class ServerBusyException : Exception
    {
        public HttpStatusCode StatusCode { get; }
        public TimeSpan? RetryAfter { get; }

        public ServerBusyException(HttpStatusCode statusCode, TimeSpan? retryAfter)
            : base($"Server is busy or limiting connections ({(int)statusCode} {statusCode}).")
        {
            StatusCode = statusCode;
            RetryAfter = retryAfter;
        }
    }

    private enum FailureKind { Fatal, Transient, LimitSuspected }

    private readonly record struct FailureDecision(bool Fatal, bool Retire, TimeSpan Delay);

    // ------------------------------------------------------------------ main flow
    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            _item.ErrorMessage = null;
            _item.Status = DownloadStatus.Connecting;
            await PrepareAsync(ct);

            _item.Status = DownloadStatus.Downloading;
            await _repo.SaveAsync(_item, CancellationToken.None); // persist the segment plan before any data flows

            await DownloadSegmentsAsync(ct);

            _item.Status = DownloadStatus.Merging;
            await MergeAsync(ct);

            FinishSuccess();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _item.Status = CancelStatus;
        }
        catch (Exception ex)
        {
            _item.ErrorMessage = ex.Message;
            _item.Status = DownloadStatus.Error;
        }
        finally
        {
            _item.Speed = 0;
            _item.TimeLeft = null;
            try { await _repo.SaveAsync(_item, CancellationToken.None); } catch { /* best effort */ }
        }
    }

    // ------------------------------------------------------------------ prepare
    private async Task<ProbeResult> ProbeWithRetryAsync(CancellationToken ct)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return await HttpProber.ProbeAsync(_http, _item, ct);
            }
            catch (Exception ex) when (attempt < 5 && !ct.IsCancellationRequested && IsProbeRetryable(ex))
            {
                await Task.Delay(TimeSpan.FromSeconds(2 * attempt), ct);
            }
        }
    }

    private static bool IsProbeRetryable(Exception ex) => ex switch
    {
        DownloadHttpException h => h.IsTransient,
        HttpRequestException => true,
        TimeoutException => true,
        IOException => true,
        _ => false
    };

    private async Task PrepareAsync(CancellationToken ct)
    {
        var probe = await ProbeWithRetryAsync(ct);

        bool hasState = _item.Segments.Count > 0;
        bool remoteChanged = hasState && (
            probe.TotalBytes != _item.TotalBytes ||
            probe.SupportsRanges != _item.SupportsRanges ||
            (!string.IsNullOrEmpty(_item.ETag) && !string.IsNullOrEmpty(probe.ETag) && _item.ETag != probe.ETag));

        if (remoteChanged || (hasState && !probe.SupportsRanges))
            ResetSegments(); // file changed or cannot be resumed: start over

        _item.TotalBytes = probe.TotalBytes;
        _item.SupportsRanges = probe.SupportsRanges;
        _item.ETag = probe.ETag;
        _item.LastModified = probe.LastModified;

        Directory.CreateDirectory(_item.SaveDirectory);
        Directory.CreateDirectory(_item.TempDirectory);

        if (_item.Segments.Count == 0)
            _item.Segments = PlanSegments();

        foreach (var seg in _item.Segments)
        {
            seg.TempPath = Path.Combine(_item.TempDirectory, $"{seg.Index:D2}.part");
            long onDisk = File.Exists(seg.TempPath) ? new FileInfo(seg.TempPath).Length : 0;
            long resume = Math.Min(onDisk, seg.DownloadedBytes); // never trust bytes the database did not confirm
            if (seg.EndByte >= 0) resume = Math.Min(resume, seg.Length);
            seg.SetDownloaded(resume);
        }
        _item.DownloadedBytes = _item.Segments.Sum(s => s.DownloadedBytes);
    }

    private List<DownloadSegment> PlanSegments()
    {
        long total = _item.TotalBytes;
        int maxSegments = Math.Clamp(_item.MaxSegments, 1, 16);
        int count = 1;
        if (_item.SupportsRanges && total > 0)
            count = (int)Math.Clamp(total / MinSegmentSize, 1L, (long)maxSegments);

        var list = new List<DownloadSegment>(count);
        if (total > 0)
        {
            long size = total / count;
            for (int i = 0; i < count; i++)
            {
                long start = i * size;
                long end = i == count - 1 ? total - 1 : start + size - 1;
                list.Add(new DownloadSegment { Index = i, StartByte = start, EndByte = end });
            }
        }
        else
        {
            list.Add(new DownloadSegment { Index = 0, StartByte = 0, EndByte = -1 });
        }
        return list;
    }

    private void ResetSegments()
    {
        try { if (Directory.Exists(_item.TempDirectory)) Directory.Delete(_item.TempDirectory, true); } catch { }
        _item.Segments = new List<DownloadSegment>();
        _item.DownloadedBytes = 0;
    }

    // ------------------------------------------------------------------ download (adaptive worker pool)
    private async Task DownloadSegmentsAsync(CancellationToken ct)
    {
        var pending = _item.Segments.Where(s => !s.IsComplete).OrderBy(s => s.Index).ToList();
        _lastBytes = _item.Segments.Sum(s => s.DownloadedBytes);
        _lastTimestamp = Stopwatch.GetTimestamp();
        _smoothedSpeed = 0;

        if (pending.Count == 0) return;

        int initialWorkers;
        lock (_poolLock)
        {
            _queue.Clear();
            _failures.Clear();
            foreach (var seg in pending) _queue.Enqueue(seg);

            // MaxSegments may already have been lowered by a previous run that hit a connection limit.
            initialWorkers = Math.Clamp(Math.Min(_item.MaxSegments, pending.Count), 1, 16);
            _allowed = initialWorkers;
            _active = initialWorkers;
        }

        using var work = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var monitor = MonitorAsync(work.Token);
        var workers = new List<Task>(initialWorkers);
        for (int slot = 0; slot < initialWorkers; slot++)
            workers.Add(WorkerAsync(slot, work.Token));

        try
        {
            while (workers.Count > 0)
            {
                var finished = await Task.WhenAny(workers);
                workers.Remove(finished);
                await finished; // rethrows the first fatal failure
            }

            if (_item.Segments.Any(s => !s.IsComplete))
                throw new IOException("Some segments did not finish. Resume to download again.");
        }
        catch
        {
            work.Cancel();
            try { await Task.WhenAll(workers); } catch { }
            throw;
        }
        finally
        {
            work.Cancel();
            await monitor;
            PublishProgress();
        }
    }

    private async Task WorkerAsync(int slot, CancellationToken ct)
    {
        bool exited = false;
        try
        {
            if (slot > 0) await Task.Delay(WorkerStartStagger * slot, ct);

            while (true)
            {
                ct.ThrowIfCancellationRequested();

                DownloadSegment seg;
                lock (_poolLock)
                {
                    // Retire when the ceiling dropped below the number of live workers, or when nothing is left to do.
                    // Invariant: _active > _allowed implies _allowed >= 1, so at least one other worker survives.
                    if (_active > _allowed || _queue.Count == 0)
                    {
                        _active--;
                        exited = true;
                        return;
                    }
                    seg = _queue.Dequeue();
                }

                long before = seg.DownloadedBytes;
                try
                {
                    await StreamSegmentAsync(seg, ct);
                    lock (_poolLock) _failures.Remove(seg.Index);
                }
                catch (Exception ex)
                {
                    ct.ThrowIfCancellationRequested();

                    var decision = RegisterFailure(seg, ex, before);
                    if (decision.Fatal) throw Describe(ex);

                    if (!decision.Retire)
                        await Task.Delay(decision.Delay, ct);
                    // If this worker retires, the loop top removes it and the surviving workers pick the segment up.
                }
            }
        }
        finally
        {
            if (!exited)
            {
                lock (_poolLock) _active--;
            }
        }
    }

    /// <summary>Classifies a failed attempt, requeues the segment and shrinks the pool when a limit is suspected.</summary>
    private FailureDecision RegisterFailure(DownloadSegment seg, Exception ex, long bytesBefore)
    {
        bool progressed = seg.DownloadedBytes > bytesBefore;
        var kind = Classify(ex, noProgress: !progressed, out var retryAfter);
        if (kind == FailureKind.Fatal) return new FailureDecision(true, false, TimeSpan.Zero);

        lock (_poolLock)
        {
            _failures.TryGetValue(seg.Index, out int failures);
            if (progressed) failures = 0;

            TimeSpan delay;
            if (kind == FailureKind.LimitSuspected && _active > 1)
            {
                // Server limits connections: take one connection away. This does not use up the retry budget.
                _allowed = Math.Max(1, Math.Min(_allowed, _active) - 1);
                _item.MaxSegments = Math.Min(_item.MaxSegments, _allowed); // remember for resume
                delay = retryAfter ?? TimeSpan.FromSeconds(1.5);
            }
            else
            {
                failures++;
                if (failures > MaxRetries) return new FailureDecision(true, false, TimeSpan.Zero);
                delay = retryAfter ?? TimeSpan.FromSeconds(Math.Min(20, 1 << Math.Min(failures, 5)));
            }

            _failures[seg.Index] = failures;
            _queue.Enqueue(seg);
            return new FailureDecision(false, _active > _allowed, delay);
        }
    }

    private static FailureKind Classify(Exception ex, bool noProgress, out TimeSpan? retryAfter)
    {
        retryAfter = null;
        switch (ex)
        {
            case ServerBusyException busy:
                retryAfter = busy.RetryAfter;
                return FailureKind.LimitSuspected;
            case DownloadHttpException http:
                return http.IsTransient ? FailureKind.Transient : FailureKind.Fatal;
            case HttpRequestException req when req.StatusCode is null:
                return noProgress ? FailureKind.LimitSuspected : FailureKind.Transient;
            case HttpRequestException req:
                return (int)req.StatusCode!.Value is 408 or 429 or >= 500 ? FailureKind.Transient : FailureKind.Fatal;
            case IOException io when IsDiskFull(io):
                return FailureKind.Fatal;
            case IOException or SocketException:
                return noProgress ? FailureKind.LimitSuspected : FailureKind.Transient;
            case TimeoutException:
                return FailureKind.Transient;
            case OperationCanceledException:
                return noProgress ? FailureKind.LimitSuspected : FailureKind.Transient;
            default:
                return FailureKind.Fatal;
        }
    }

    private static bool IsDiskFull(IOException ex) => (ex.HResult & 0xFFFF) is 112 or 39;

    private static Exception Describe(Exception ex) => ex switch
    {
        OperationCanceledException => new TimeoutException("The connection stalled and could not be recovered."),
        _ => ex
    };

    private static TimeSpan? ParseRetryAfter(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        if (header is null) return null;

        TimeSpan delay;
        if (header.Delta.HasValue) delay = header.Delta.Value;
        else if (header.Date.HasValue) delay = header.Date.Value - DateTimeOffset.UtcNow;
        else return null;

        return TimeSpan.FromSeconds(Math.Clamp(delay.TotalSeconds, 1, 60));
    }

    private async Task StreamSegmentAsync(DownloadSegment seg, CancellationToken ct)
    {
        bool ranged = _item.SupportsRanges && _item.TotalBytes > 0;
        bool knownLength = seg.EndByte >= 0;

        if (!ranged && seg.DownloadedBytes > 0)
            seg.SetDownloaded(0); // server cannot resume: restart this stream

        long offset = seg.DownloadedBytes;
        long position = seg.StartByte + offset;
        if (knownLength && position > seg.EndByte) return;

        using var io = CancellationTokenSource.CreateLinkedTokenSource(ct);
        io.CancelAfter(HeaderTimeout); // a server that holds the connection without answering is detected here

        using var request = HttpRequestFactory.Create(
            _item,
            ranged ? position : null,
            ranged && knownLength ? seg.EndByte : null,
            useIfRange: true);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, io.Token);

        if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
            throw new ServerBusyException(response.StatusCode, ParseRetryAfter(response));

        if (ranged)
        {
            if (response.StatusCode != HttpStatusCode.PartialContent)
                throw new DownloadHttpException(response.StatusCode,
                    response.StatusCode == HttpStatusCode.OK ? "The remote file changed while downloading." : null);
            if (response.Content.Headers.ContentRange?.From != position)
                throw new IOException("The server returned an unexpected byte range.");
        }
        else if (!response.IsSuccessStatusCode)
        {
            throw new DownloadHttpException(response.StatusCode);
        }

        io.CancelAfter(StallTimeout);
        await using var network = await response.Content.ReadAsStreamAsync(io.Token);
        await using var file = new FileStream(seg.TempPath, FileMode.OpenOrCreate, FileAccess.Write,
            FileShare.Read, 0, FileOptions.Asynchronous);
        file.SetLength(offset);
        file.Seek(0, SeekOrigin.End);

        byte[] buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            long remaining = knownLength ? seg.Length - offset : long.MaxValue;
            while (remaining > 0)
            {
                io.CancelAfter(StallTimeout); // resets the stall timer before every read
                int want = (int)Math.Min(buffer.Length, remaining);
                int read = await network.ReadAsync(buffer.AsMemory(0, want), io.Token);
                if (read == 0) break;

                await file.WriteAsync(buffer.AsMemory(0, read), ct);
                seg.AddBytes(read);
                remaining -= read;

                await _limiter.ThrottleAsync(read, ct);
            }
            io.CancelAfter(Timeout.InfiniteTimeSpan);
            await file.FlushAsync(ct);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        if (knownLength)
        {
            if (seg.DownloadedBytes < seg.Length)
                throw new IOException("The connection closed before the segment finished.");
        }
        else
        {
            // Unknown length: the stream ended, so now we know the real size.
            seg.EndByte = seg.StartByte + seg.DownloadedBytes - 1;
            _item.TotalBytes = seg.DownloadedBytes;
        }
    }

    // ------------------------------------------------------------------ progress
    private async Task MonitorAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
        int tick = 0;
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                PublishProgress();
                if (++tick % 4 == 0) // checkpoint to SQLite every ~2 seconds
                {
                    try { await _repo.SaveAsync(_item, CancellationToken.None); } catch { }
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    private void PublishProgress()
    {
        long total = 0;
        foreach (var seg in _item.Segments)
        {
            total += seg.DownloadedBytes;
            seg.RaiseProgressChanged();
        }

        long now = Stopwatch.GetTimestamp();
        double dt = (now - _lastTimestamp) / (double)Stopwatch.Frequency;
        if (dt > 0.001)
        {
            double instant = Math.Max(0, (total - _lastBytes) / dt);
            _smoothedSpeed = _smoothedSpeed <= 0 ? instant : _smoothedSpeed * 0.7 + instant * 0.3;
            _lastBytes = total;
            _lastTimestamp = now;
        }

        _item.DownloadedBytes = total;
        _item.Speed = (long)_smoothedSpeed;
        _item.TimeLeft = _smoothedSpeed > 1 && _item.TotalBytes > 0
            ? TimeSpan.FromSeconds(Math.Min(8_640_000, Math.Max(0, (_item.TotalBytes - total) / _smoothedSpeed)))
            : null;
    }

    // ------------------------------------------------------------------ merge / finish
    private async Task MergeAsync(CancellationToken ct)
    {
        var segments = _item.Segments.OrderBy(s => s.Index).ToList();
        string finalPath = _item.FullPath;
        long expected = segments.Sum(s => s.DownloadedBytes);

        if (_item.TotalBytes > 0 && expected != _item.TotalBytes)
        {
            ResetSegments();
            throw new IOException("Downloaded size does not match the expected size. Resume to download again.");
        }

        if (segments.Count == 1)
        {
            File.Move(segments[0].TempPath, finalPath, overwrite: true);
            return;
        }

        string mergePath = finalPath + ".merge";
        try
        {
            await using (var output = new FileStream(mergePath, FileMode.Create, FileAccess.Write, FileShare.None,
                             0, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                foreach (var seg in segments)
                {
                    await using var input = new FileStream(seg.TempPath, FileMode.Open, FileAccess.Read, FileShare.Read,
                        0, FileOptions.Asynchronous | FileOptions.SequentialScan);
                    await input.CopyToAsync(output, 1 << 20, ct);
                }
                await output.FlushAsync(ct);
            }

            if (new FileInfo(mergePath).Length != expected)
            {
                ResetSegments();
                throw new IOException("Merged file size is wrong. Resume to download again.");
            }
            File.Move(mergePath, finalPath, overwrite: true);
        }
        catch
        {
            try { File.Delete(mergePath); } catch { }
            throw;
        }
    }

    private void FinishSuccess()
    {
        try { if (Directory.Exists(_item.TempDirectory)) Directory.Delete(_item.TempDirectory, true); } catch { }
        long size = new FileInfo(_item.FullPath).Length;
        _item.TotalBytes = size;
        _item.DownloadedBytes = size;
        _item.Segments = new List<DownloadSegment>();
        _item.DateCompleted = DateTime.UtcNow;
        _item.Status = DownloadStatus.Completed;
    }
}