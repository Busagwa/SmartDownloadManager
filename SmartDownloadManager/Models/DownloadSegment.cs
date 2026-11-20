using System;
using System.Collections.Generic;
using System.Text;

namespace NovaDM.Models;

/// <summary>One byte range of a download. Phase 3 binds the segmented progress bar to a list of these.</summary>
public sealed class DownloadSegment : ObservableBase
{
    private long _downloaded;

    public int Index { get; set; }
    public long StartByte { get; set; }

    /// <summary>Inclusive end offset. -1 means the length is unknown (single-stream download).</summary>
    public long EndByte { get; set; }

    public string TempPath { get; set; } = "";

    public long DownloadedBytes => Interlocked.Read(ref _downloaded);
    public long Length => EndByte < 0 ? -1 : EndByte - StartByte + 1;
    public bool IsComplete => EndByte >= 0 && DownloadedBytes >= Length;
    public double Progress => Length > 0 ? Math.Min(1.0, (double)DownloadedBytes / Length) : 0;

    // Hot path: no notifications here. The job's monitor raises them every 500 ms.
    internal void AddBytes(long count) => Interlocked.Add(ref _downloaded, count);
    internal void SetDownloaded(long value) => Interlocked.Exchange(ref _downloaded, value);

    public void RaiseProgressChanged()
    {
        OnPropertyChanged(nameof(DownloadedBytes));
        OnPropertyChanged(nameof(Progress));
        OnPropertyChanged(nameof(IsComplete));
    }
}
