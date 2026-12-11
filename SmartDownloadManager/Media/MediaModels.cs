namespace NovaDM.Media;

public sealed class MediaToolException : Exception
{
    public MediaToolException(string message) : base(message) { }
}

public sealed class MediaNetworkOptions
{
    public string? Referer { get; init; }
    public string? Cookie { get; init; }
    public string? UserAgent { get; init; }

    /// <summary>Optional browser name for yt-dlp --cookies-from-browser (chrome, edge, firefox, opera...).</summary>
    public string? CookiesFromBrowser { get; init; }
}

public sealed class MediaFormat
{
    public string FormatId { get; init; } = "";
    public string Extension { get; init; } = "";
    public int? Width { get; init; }
    public int? Height { get; init; }
    public double? Fps { get; init; }
    public string? VideoCodec { get; init; }
    public string? AudioCodec { get; init; }
    public double? BitrateKbps { get; init; }
    public long? FileSize { get; init; }
    public string? Protocol { get; init; }
    public string? Note { get; init; }

    public bool HasVideo => (VideoCodec is { Length: > 0 } v && v != "none") || Height > 0;
    public bool HasAudio => AudioCodec is { Length: > 0 } a && a != "none";

    public string Label
    {
        get
        {
            if (!HasVideo) return $"Audio {Extension} {(BitrateKbps is > 0 ? $"{BitrateKbps:0} kbps" : "")}".Trim();
            string fps = Fps is > 30 ? $"{Fps:0}" : "";
            return $"{Height}p{fps} {Extension}".Trim();
        }
    }
}

/// <summary>One item of a playlist or channel, from yt-dlp's flat dump.</summary>
public sealed class MediaPlaylistEntry
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    /// <summary>Absolute page URL, or "" when the entry only had a bare id (that entry is skipped).</summary>
    public string Url { get; init; } = "";
    public TimeSpan? Duration { get; init; }
    public bool HasUrl => Url.Length > 0;
}

public sealed class MediaInfo
{
    public string SourceUrl { get; init; } = "";
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string? Uploader { get; init; }
    public string? Extractor { get; init; }
    public string? ThumbnailUrl { get; init; }
    public TimeSpan? Duration { get; init; }
    public bool IsLive { get; init; }
    public bool IsPlaylist { get; init; }
    public int PlaylistEntryCount { get; init; }
    /// <summary>Entries of a playlist, already filtered to those with a usable absolute URL.</summary>
    public IReadOnlyList<MediaPlaylistEntry> PlaylistEntries { get; init; } = Array.Empty<MediaPlaylistEntry>();
    /// <summary>How many entries were dropped because no absolute URL could be built.</summary>
    public int PlaylistSkippedCount { get; init; }
    public IReadOnlyList<MediaFormat> Formats { get; init; } = Array.Empty<MediaFormat>();

    /// <summary>Distinct video heights, highest first (for the resolution picker).</summary>
    public IReadOnlyList<int> AvailableHeights =>
        Formats.Where(f => f.HasVideo && f.Height is > 0)
               .Select(f => f.Height!.Value)
               .Distinct()
               .OrderByDescending(h => h)
               .ToList();

    public bool HasAudioOnlyFormats => Formats.Any(f => f.HasAudio && !f.HasVideo);
}

public enum MediaStage { Starting, Downloading, Merging, PostProcessing, Completed }

/// <param name="Percent">Overall percent 0-100 across all streams (video + audio count as one job).</param>
/// <param name="TotalBytes">Best effort. -1 when unknown.</param>
public sealed record MediaProgress(
    MediaStage Stage,
    double Percent,
    long DownloadedBytes,
    long TotalBytes,
    long BytesPerSecond,
    TimeSpan? Eta,
    string? Message = null);

public sealed class MediaDownloadRequest
{
    public required string Url { get; init; }
    public required string OutputDirectory { get; init; }

    /// <summary>File name without extension. Null uses the video title.</summary>
    public string? FileNameWithoutExtension { get; init; }

    /// <summary>Highest video height wanted (for example 720). Null = best available.</summary>
    public int? MaxHeight { get; init; }

    /// <summary>Overrides all selection logic with a raw yt-dlp format selector (for example "137+140").</summary>
    public string? FormatSelector { get; init; }

    public bool AudioOnly { get; init; }
    public string AudioFormat { get; init; } = "mp3";
    public string MergeContainer { get; init; } = "mp4";

    public bool AllowPlaylist { get; init; }
    public int ConcurrentFragments { get; init; } = 8;
    public long SpeedLimitBytesPerSecond { get; init; }
    public MediaNetworkOptions Network { get; init; } = new();
}

public sealed record MediaDownloadResult(string FilePath, long FileSize);