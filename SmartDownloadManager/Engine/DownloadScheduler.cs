using NovaDM.Models;

namespace NovaDM.Engine;

/// <summary>The daily time range in which new downloads may start. Disabled means "any time".</summary>
public sealed class ScheduleWindow
{
    public bool Enabled { get; init; }
    public TimeSpan Start { get; init; } = TimeSpan.FromHours(2);
    public TimeSpan End { get; init; } = TimeSpan.FromHours(6);

    /// <summary>True when starts are allowed at this local time. Handles a window that crosses midnight.</summary>
    public bool IsOpen(DateTimeOffset localNow)
    {
        if (!Enabled) return true;

        var time = localNow.TimeOfDay;
        if (Start == End) return true;              // a zero-length window is treated as "no restriction"
        if (Start < End) return time >= Start && time < End;
        return time >= Start || time < End;         // e.g. 22:00-02:00
    }
}

/// <summary>
/// Decides which downloads may start, and in what order.
///
/// Pure by design: no timers, no database, no network. That is what makes the policy testable, and the policy is
/// the part users notice when it is wrong. See docs/design/scheduler.md.
/// </summary>
public static class DownloadScheduler
{
    /// <summary>
    /// Items that may take a free slot now, best first: High before Normal before Low, then oldest request first.
    ///
    /// A <see cref="DownloadStatus.Queued"/> item was started by hand, so the user's click wins over both the
    /// schedule and the window. A <see cref="DownloadStatus.Scheduled"/> item needs its time to have arrived and
    /// the window to be open.
    /// </summary>
    public static IReadOnlyList<DownloadItem> ComputeEligible(
        DateTimeOffset nowUtc,
        IEnumerable<DownloadItem> items,
        ScheduleWindow window)
    {
        var eligible = new List<DownloadItem>();

        foreach (var item in items)
        {
            switch (item.Status)
            {
                case DownloadStatus.Queued:
                    eligible.Add(item);
                    break;

                case DownloadStatus.Scheduled:
                    bool due = item.ScheduledAt is not { } at || at.ToUniversalTime() <= nowUtc.UtcDateTime;
                    if (due && window.IsOpen(nowUtc.ToLocalTime())) eligible.Add(item);
                    break;
            }
        }

        return eligible
            .OrderByDescending(i => i.Priority)
            .ThenBy(i => i.DateAdded)
            .ThenBy(i => i.Id)
            .ToList();
    }

    /// <summary>How many more downloads may start right now, given the slot limit.</summary>
    public static int FreeSlots(int maxConcurrent, int running)
        => Math.Max(0, maxConcurrent - running);
}
