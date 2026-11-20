using System;
using System.Collections.Generic;
using System.Text;

using System.Diagnostics;

namespace NovaDM.Engine;

/// <summary>Shared token-bucket throttle. BytesPerSecond = 0 means unlimited. Can be changed live.</summary>
public sealed class RateLimiter
{
    private readonly object _lock = new();
    private long _bytesPerSecond;
    private double _available;
    private long _lastTimestamp = Stopwatch.GetTimestamp();

    public long BytesPerSecond
    {
        get => Interlocked.Read(ref _bytesPerSecond);
        set
        {
            Interlocked.Exchange(ref _bytesPerSecond, Math.Max(0, value));
            lock (_lock)
            {
                _available = 0;
                _lastTimestamp = Stopwatch.GetTimestamp();
            }
        }
    }

    public ValueTask ThrottleAsync(int bytes, CancellationToken ct)
    {
        long limit = BytesPerSecond;
        if (limit <= 0) return ValueTask.CompletedTask;

        TimeSpan delay;
        lock (_lock)
        {
            long now = Stopwatch.GetTimestamp();
            double elapsed = (now - _lastTimestamp) / (double)Stopwatch.Frequency;
            _lastTimestamp = now;
            _available = Math.Min(_available + elapsed * limit, limit); // burst of at most 1 second
            _available -= bytes;
            if (_available >= 0) return ValueTask.CompletedTask;
            delay = TimeSpan.FromSeconds(-_available / limit);
        }
        return new ValueTask(Task.Delay(delay, ct));
    }
}