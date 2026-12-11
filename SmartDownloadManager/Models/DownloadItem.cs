using System.IO;
using System;
using System.Collections.Generic;
using System.Text;

using NovaDM.Helpers;

namespace NovaDM.Models;

public sealed class DownloadItem : ObservableBase
{
    private string _fileName = "";
    private long _totalBytes = -1;
    private long _downloadedBytes;
    private DownloadStatus _status = DownloadStatus.Paused;
    private long _speed;
    private TimeSpan? _timeLeft;
    private string? _errorMessage;
    private List<DownloadSegment> _segments = new();

    // ---- Persisted, plain properties ----
    public long Id { get; set; }
    public string Url { get; set; } = "";
    public string SaveDirectory { get; set; } = "";
    public bool SupportsRanges { get; set; }
    public int MaxSegments { get; set; } = 8;

    /// <summary>0 = Low, 1 = Normal, 2 = High. Orders the queue; never preempts a running download.</summary>
    public int Priority { get; set; } = 1;

    /// <summary>UTC start time from the schedule, or null when the item is not scheduled.</summary>
    public DateTime? ScheduledAt { get; set; }
    public string? ETag { get; set; }
    public string? LastModified { get; set; }
    public string? Referer { get; set; }
    public string? Cookie { get; set; }
    public string? UserAgent { get; set; }
    public DateTime DateAdded { get; set; } = DateTime.UtcNow;
    public DateTime? DateCompleted { get; set; }

    // ---- Observable properties ----
    public string FileName
    {
        get => _fileName;
        set
        {
            if (SetField(ref _fileName, value))
            {
                OnPropertyChanged(nameof(FullPath));
                OnPropertyChanged(nameof(Category));
            }
        }
    }

    public long TotalBytes
    {
        get => _totalBytes;
        set
        {
            if (SetField(ref _totalBytes, value))
            {
                OnPropertyChanged(nameof(ProgressPercent));
                OnPropertyChanged(nameof(SizeText));
            }
        }
    }

    public long DownloadedBytes
    {
        get => _downloadedBytes;
        set
        {
            if (SetField(ref _downloadedBytes, value))
                OnPropertyChanged(nameof(ProgressPercent));
        }
    }

    public DownloadStatus Status
    {
        get => _status;
        set
        {
            if (SetField(ref _status, value))
            {
                OnPropertyChanged(nameof(IsActive));
                OnPropertyChanged(nameof(CanResume));
                OnPropertyChanged(nameof(ProgressPercent));
            }
        }
    }

    public long Speed
    {
        get => _speed;
        set { if (SetField(ref _speed, value)) OnPropertyChanged(nameof(SpeedText)); }
    }

    public TimeSpan? TimeLeft
    {
        get => _timeLeft;
        set { if (SetField(ref _timeLeft, value)) OnPropertyChanged(nameof(TimeLeftText)); }
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        set => SetField(ref _errorMessage, value);
    }

    public List<DownloadSegment> Segments
    {
        get => _segments;
        set => SetField(ref _segments, value);
    }

    // ---- Computed ----
    public string FullPath => Path.Combine(SaveDirectory, FileName);
    public string TempDirectory => FullPath + ".novadm";
    public FileCategory Category => FileCategoryHelper.FromFileName(FileName);

    private double _mediaPercent = -1;

    /// <summary>Overall percent reported by yt-dlp/FFmpeg jobs. -1 means this is not a media job.</summary>
    public double MediaPercent
    {
        get => _mediaPercent;
        set { if (SetField(ref _mediaPercent, value)) OnPropertyChanged(nameof(ProgressPercent)); }
    }

    public double ProgressPercent =>
        Status == DownloadStatus.Completed ? 100
        : _mediaPercent >= 0 ? Math.Min(100.0, _mediaPercent)
        : _totalBytes > 0 ? Math.Min(100.0, _downloadedBytes * 100.0 / _totalBytes)
        : 0;

    public bool IsActive => Status is DownloadStatus.Connecting or DownloadStatus.Downloading or DownloadStatus.Merging;
    public bool CanResume => Status is DownloadStatus.Paused or DownloadStatus.Stopped or DownloadStatus.Error;

    public string SizeText => ByteFormat.Size(TotalBytes);
    public string SpeedText => ByteFormat.Speed(Speed);
    public string TimeLeftText => ByteFormat.Duration(TimeLeft);
}