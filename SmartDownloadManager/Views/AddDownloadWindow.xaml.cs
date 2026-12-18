using NovaDM.Helpers;
using NovaDM.Media;
using NovaDM.Services;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Wpf.Ui.Controls;

namespace NovaDM.Views;

public sealed record QualityOption(string Label, int? MaxHeight, bool AudioOnly, string AudioFormat);

public partial class AddDownloadWindow : FluentWindow
{
    private static readonly int[] SegmentChoices = { 1, 2, 4, 8, 16 };

    private readonly YtDlpService _ytdlp;
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private CancellationTokenSource? _cts;
    private MediaInfo? _info;
    private readonly List<(MediaPlaylistEntry Entry, CheckBox Box)> _picks = new();
    private const int PlaylistDefaultPick = 10;
    private const int PlaylistCeiling = 100;
    private bool _isMedia;
    private string _analyzedUrl = "";

    public AddDownloadResult? Result { get; private set; }

    public AddDownloadWindow(YtDlpService ytdlp, string defaultDirectory, int defaultSegments, string? initialUrl = null)
    {
        InitializeComponent();
        _ytdlp = ytdlp;

        FolderBox.Text = defaultDirectory;
        SegmentsBox.ItemsSource = SegmentChoices;
        SegmentsBox.SelectedItem = SegmentChoices.Contains(defaultSegments) ? defaultSegments : 8;

        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            _ = AnalyzeAsync();
        };

        if (!string.IsNullOrWhiteSpace(initialUrl)) UrlBox.Text = initialUrl.Trim(); // triggers auto-analysis
    }

    protected override void OnClosed(EventArgs e)
    {
        _debounce.Stop();
        _cts?.Cancel();
        base.OnClosed(e);
    }

    // ------------------------------------------------------------ url handling
    private void UrlBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _debounce.Stop();
        _cts?.Cancel();
        ResetResult();
        SetBusy(false);

        if (UrlBox.Text.Trim().Length == 0) { SetStatus(""); return; }
        if (UrlClassifier.Classify(UrlBox.Text) != UrlKind.Invalid) _debounce.Start();
        else SetStatus("Enter a valid http:// or https:// link.");
    }

    private void UrlBox_KeyDown(object sender,System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        _ = AnalyzeAsync();
    }

    private void Analyze_Click(object sender, RoutedEventArgs e) => _ = AnalyzeAsync();

    private async Task AnalyzeAsync()
    {
        _debounce.Stop();
        string url = UrlBox.Text.Trim();
        var kind = UrlClassifier.Classify(url);
        if (kind == UrlKind.Invalid)
        {
            SetStatus("Enter a valid http:// or https:// link.", error: true);
            return;
        }

        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        ResetResult();
        SetBusy(true);

        try
        {
            if (kind == UrlKind.DirectFile)
            {
                ShowDirect(url, "Regular file download.");
                return;
            }

            SetStatus("Checking the link for video and audio streams...");
            MediaInfo? info = null;
            string? error = null;
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(45));
                info = await _ytdlp.ProbeAsync(url, null, timeout.Token);
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested) { return; }
            catch (OperationCanceledException) { error = "Timed out while reading the link."; }
            catch (Exception ex) { error = ex.Message; }

            if (cts.IsCancellationRequested) return;

            if (info is { IsPlaylist: true })
            {
                // A playlist with usable entries goes to the picker (ShowMedia shows the selection panel for it).
                if (info.PlaylistEntries.Count > 0)
                {
                    ShowMedia(url, info);
                    return;
                }

                SetStatus(info.PlaylistEntryCount > 0
                    ? $"This playlist has {info.PlaylistEntryCount} entries, but none with a usable link."
                    : "This playlist has no downloadable entries.", error: true);
                return;
            }
            if (info is { Formats.Count: > 0 })
            {
                ShowMedia(url, info);
                return;
            }
            if (kind == UrlKind.Unknown)
            {
                ShowDirect(url, "No video found. It will be downloaded as a regular file.");
                return;
            }
            SetStatus(error ?? "No downloadable media was found at this link.", error: true);
        }
        finally
        {
            if (ReferenceEquals(_cts, cts)) SetBusy(false);
        }
    }

    // ------------------------------------------------------------ result panels
    private void ShowDirect(string url, string message)
    {
        PlaylistCard.Visibility = Visibility.Collapsed;
        _picks.Clear();
        PlaylistList.Children.Clear();
        _isMedia = false;
        _info = null;
        _analyzedUrl = url;
        MediaCard.Visibility = Visibility.Collapsed;
        SegmentsPanel.Visibility = Visibility.Visible;
        SetStatus(message);
        SetButtons(true);
    }

    private void ShowMedia(string url, MediaInfo info)
    {
        _isMedia = true;
        _info = info;
        _analyzedUrl = url;

        MediaTitle.Text = info.Title;
        MediaMeta.Text = string.Join("  •  ",
            new[] { info.Uploader, FormatDuration(info.Duration), info.IsLive ? "LIVE" : null }
                .Where(s => !string.IsNullOrWhiteSpace(s)));

        var options = new List<QualityOption> { new("Best available", null, false, "") };
        foreach (int height in info.AvailableHeights)
        {
            long size = EstimateBytes(info, height);
            options.Add(new QualityOption(size > 0 ? $"{height}p   (~{ByteFormat.Size(size)})" : $"{height}p",
                height, false, ""));
        }
        options.Add(new QualityOption("Audio only (MP3)", null, true, "mp3"));
        options.Add(new QualityOption("Audio only (M4A)", null, true, "m4a"));
        QualityBox.ItemsSource = options;
        QualityBox.SelectedIndex = 0;

        Thumb.Source = null;
        if (Uri.TryCreate(info.ThumbnailUrl, UriKind.Absolute, out var thumbUri))
        {
            try { Thumb.Source = new BitmapImage(thumbUri); } catch { /* formats WPF cannot decode (webp) just stay blank */ }
        }

        MediaCard.Visibility = Visibility.Visible;
        SegmentsPanel.Visibility = Visibility.Collapsed;

        if (info.IsPlaylist && info.PlaylistEntries.Count > 0)
        {
            MediaCard.Visibility = Visibility.Collapsed;   // a playlist has no single-video quality to pick
            ShowPlaylist(info);
            SetStatus($"This link contains {info.PlaylistEntryCount} video(s); {info.PlaylistEntries.Count} can be queued.");
            return;
        }

        PlaylistCard.Visibility = Visibility.Collapsed;
        SetStatus($"Found {info.Formats.Count} formats" + (string.IsNullOrEmpty(info.Extractor) ? "." : $" ({info.Extractor})."));
        SetButtons(true);
    }

    /// <summary>
    /// Fills the selection list. Defaults to the first ten: the common case is "the next few episodes", and
    /// nobody should be able to queue a 500-video channel with one click.
    /// </summary>
    private void ShowPlaylist(MediaInfo info)
    {
        _picks.Clear();
        PlaylistList.Children.Clear();

        int index = 0;
        foreach (var entry in info.PlaylistEntries)
        {
            var box = new CheckBox
            {
                IsChecked = index < PlaylistDefaultPick,
                Margin = new Thickness(0, 2, 0, 2),
                Content = FormatPlaylistLabel(entry, index + 1)
            };
            box.Checked += (_, _) => UpdatePlaylistCount();
            box.Unchecked += (_, _) => UpdatePlaylistCount();

            PlaylistList.Children.Add(box);
            _picks.Add((entry, box));
            index++;
        }

        PlaylistSummary.Text = info.PlaylistSkippedCount > 0
            ? $"{info.Title} - {info.PlaylistEntries.Count} of {info.PlaylistEntryCount} entries can be queued ({info.PlaylistSkippedCount} had no usable link)."
            : $"{info.Title} - {info.PlaylistEntryCount} entries.";

        PlaylistCard.Visibility = Visibility.Visible;
        UpdatePlaylistCount();
    }

    private static string FormatPlaylistLabel(MediaPlaylistEntry entry, int number)
    {
        string duration = entry.Duration is { } d ? "  " + FormatDuration(d) : "";
        return $"{number}. {entry.Title}{duration}";
    }

    private void UpdatePlaylistCount()
    {
        int selected = _picks.Count(p => p.Box.IsChecked == true);

        if (selected > PlaylistCeiling)
        {
            PlaylistCount.Text = $"{selected} selected - queue at most {PlaylistCeiling} at a time.";
            NowButton.IsEnabled = false;
            LaterButton.IsEnabled = false;
            return;
        }

        PlaylistCount.Text = $"{selected} of {_picks.Count} selected";
        NowButton.IsEnabled = selected > 0;
        LaterButton.IsEnabled = selected > 0;
        NowButton.Content = selected > 0 ? $"Download now ({selected})" : "Download now";
    }

    private void PlaylistAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var pick in _picks) pick.Box.IsChecked = true;
        UpdatePlaylistCount();
    }

    private void PlaylistNone_Click(object sender, RoutedEventArgs e)
    {
        foreach (var pick in _picks) pick.Box.IsChecked = false;
        UpdatePlaylistCount();
    }

    private void PlaylistFirstTen_Click(object sender, RoutedEventArgs e)
    {
        for (int i = 0; i < _picks.Count; i++) _picks[i].Box.IsChecked = i < PlaylistDefaultPick;
        UpdatePlaylistCount();
    }

    private static long EstimateBytes(MediaInfo info, int height)
    {
        long video = 0, audio = 0;
        foreach (var f in info.Formats)
        {
            if (f.FileSize is not > 0) continue;
            if (f.HasVideo && f.Height == height) video = Math.Max(video, f.FileSize.Value);
            else if (f.HasAudio && !f.HasVideo) audio = Math.Max(audio, f.FileSize.Value);
        }
        return video > 0 ? video + audio : 0;
    }

    private static string? FormatDuration(TimeSpan? duration) =>
        duration is null ? null
        : duration.Value.TotalHours >= 1 ? duration.Value.ToString(@"h\:mm\:ss")
        : duration.Value.ToString(@"m\:ss");

    // ------------------------------------------------------------ buttons
    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Choose the download folder",
            InitialDirectory = Directory.Exists(FolderBox.Text) ? FolderBox.Text : null
        };
        if (dialog.ShowDialog(this) == true) FolderBox.Text = dialog.FolderName;
    }

    private void Now_Click(object sender, RoutedEventArgs e) => Accept(startNow: true);

    private void Later_Click(object sender, RoutedEventArgs e) => Accept(startNow: false);

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Accept(bool startNow)
    {
        string folder = FolderBox.Text.Trim();
        try
        {
            if (folder.Length == 0) throw new InvalidOperationException("Choose a download folder.");
            Directory.CreateDirectory(folder);
        }
        catch (Exception ex)
        {
            SetStatus("Cannot use that folder: " + ex.Message, error: true);
            return;
        }

        int segmentCount = SegmentsBox.SelectedItem is int segments ? segments : 8;

        // Playlist: hand back the selected entries as a batch. Nothing is probed here; each item is queued
        // paused and probes when it starts.
        if (PlaylistCard.Visibility == Visibility.Visible && _picks.Count > 0)
        {
            var chosen = _picks.Where(p => p.Box.IsChecked == true).Select(p => p.Entry).ToList();
            if (chosen.Count == 0)
            {
                SetStatus("Select at least one entry, or use Select all.", error: true);
                return;
            }
            if (chosen.Count > PlaylistCeiling)
            {
                SetStatus($"Queue at most {PlaylistCeiling} entries at a time ({chosen.Count} selected).", error: true);
                return;
            }

            Result = new AddDownloadResult(
                false, _analyzedUrl, folder, segmentCount, startNow, _info, null, false, "mp3")
            {
                Batch = chosen
                    .Select(entry => new NovaDM.Engine.AddDownloadRequest(entry.Url)
                    {
                        SaveDirectory = folder,
                        Segments = segmentCount,
                        FileName = entry.Title
                    })
                    .ToList()
            };
            DialogResult = true;
            return;
        }

        var quality = QualityBox.SelectedItem as QualityOption;
        Result = new AddDownloadResult(
            _isMedia, _analyzedUrl, folder,
            segmentCount,
            startNow, _info,
            quality?.MaxHeight, quality?.AudioOnly ?? false, quality?.AudioFormat ?? "mp3");
        DialogResult = true;
    }

    // ------------------------------------------------------------ small UI helpers
    private void ResetResult()
    {
        _info = null;
        _isMedia = false;
        MediaCard.Visibility = Visibility.Collapsed;
        SegmentsPanel.Visibility = Visibility.Visible;
        SetButtons(false);
    }

    private void SetButtons(bool enabled)
    {
        NowButton.IsEnabled = enabled;
        LaterButton.IsEnabled = enabled;
    }

    private void SetBusy(bool busy)
    {
        Busy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        AnalyzeButton.IsEnabled = !busy;
    }

    private void SetStatus(string text, bool error = false)
    {
        StatusText.Text = text;
        StatusText.Foreground = error
            ? TryFindResource("SystemFillColorCriticalBrush") as Brush ?? Brushes.IndianRed
            : TryFindResource("TextFillColorSecondaryBrush") as Brush ?? Brushes.Gray;
    }
}