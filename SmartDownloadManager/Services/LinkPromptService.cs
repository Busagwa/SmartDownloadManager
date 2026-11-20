using System.Globalization;
using NovaDM.Converters;
using NovaDM.Helpers;
using NovaDM.Media;
using NovaDM.Views;
using System.IO;
namespace NovaDM.Services;

/// <summary>
/// Turns detected links into the floating popup. Fed by the clipboard monitor now,
/// and by the browser extension in Phase 4 through <see cref="PromptAsync"/> with force = true.
/// Use on the UI thread.
/// </summary>
public sealed class LinkPromptService : IDisposable
{
    private static readonly TimeSpan RepeatWindow = TimeSpan.FromSeconds(90);

    private readonly DownloadCoordinator _coordinator;
    private readonly Func<string, Task> _openOptions;
    private readonly Action<string, string> _notify;
    private readonly ClipboardMonitor _monitor = new();
    private readonly Dictionary<string, DateTime> _recent = new(StringComparer.OrdinalIgnoreCase);
    private readonly FileGlyphConverter _glyphs = new();

    private FloatingPopupWindow? _popup;
    private CancellationTokenSource? _probeCts;
    private string? _ignoreOnce;

    public LinkPromptService(DownloadCoordinator coordinator, Func<string, Task> openOptions, Action<string, string> notify)
    {
        _coordinator = coordinator;
        _openOptions = openOptions;
        _notify = notify;
        _monitor.TextCopied += OnClipboardText;
    }

    /// <summary>Turns clipboard watching on or off.</summary>
    public bool Enabled
    {
        get => _monitor.IsRunning;
        set
        {
            if (value) _monitor.Start();
            else _monitor.Stop();
        }
    }

    /// <summary>Call right before the app puts one of its own links on the clipboard.</summary>
    public void IgnoreOnce(string url) => _ignoreOnce = url;

    public void Dispose()
    {
        _monitor.TextCopied -= OnClipboardText;
        _monitor.Dispose();
        _probeCts?.Cancel();
        _popup?.CloseAnimated();
    }

    // ------------------------------------------------------------ clipboard path
    private void OnClipboardText(string text)
    {
        string? url = ExtractUrl(text);
        if (url is null) return;

        if (_ignoreOnce is not null && string.Equals(_ignoreOnce, url, StringComparison.OrdinalIgnoreCase))
        {
            _ignoreOnce = null;
            return;
        }
        _ = PromptAsync(url);
    }

    private static string? ExtractUrl(string text)
    {
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.Length > 2048 || line.Any(char.IsWhiteSpace)) return null;
            return UrlClassifier.Classify(line) == UrlKind.Invalid ? null : line;
        }
        return null;
    }

    // ------------------------------------------------------------ main entry point
    /// <param name="force">True for links the user explicitly sent (browser extension): skips filters and duplicate checks.</param>
    public async Task PromptAsync(string url, string? referer = null, string? cookie = null, string? userAgent = null, bool force = false)
    {
        var kind = UrlClassifier.Classify(url);
        if (kind == UrlKind.Invalid) return;
        if (!force)
        {
            if (kind == UrlKind.Unknown) return;
            if (WasShownRecently(url) || AlreadyInList(url)) return;
        }
        _recent[url] = DateTime.UtcNow;

        _probeCts?.Cancel();
        var cts = _probeCts = new CancellationTokenSource();

        MediaInfo? info = null;
        if (kind is UrlKind.MediaPage or UrlKind.MediaStream)
        {
            try
            {
                var network = new MediaNetworkOptions { Referer = referer, Cookie = cookie, UserAgent = userAgent };
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                info = await _coordinator.YtDlp.ProbeAsync(url, network, timeout.Token);
            }
            catch
            {
                info = null;
            }

            if (cts.IsCancellationRequested) return;

            if (info is null or { IsPlaylist: true } or { Formats.Count: 0 })
            {
                // Not a downloadable video. Stay silent for clipboard links, open the dialog for explicit requests.
                if (force) await _openOptions(url);
                return;
            }
        }

        ShowPopup(url, kind, info, referer, cookie, userAgent);
    }

    // ------------------------------------------------------------ popup
    private void ShowPopup(string url, UrlKind kind, MediaInfo? info, string? referer, string? cookie, string? userAgent)
    {
        _popup?.CloseAnimated();

        string host = new Uri(url).Host;
        FloatingPopupWindow popup;
        if (info is not null)
        {
            string meta = string.Join("  •  ",
                new[] { info.Uploader ?? host, FormatDuration(info.Duration) }.Where(s => !string.IsNullOrWhiteSpace(s)));
            popup = new FloatingPopupWindow("Download this video", info.Title, meta, "\uE714");
        }
        else
        {
            string name = Uri.UnescapeDataString(Path.GetFileName(new Uri(url).AbsolutePath));
            if (string.IsNullOrWhiteSpace(name)) name = host;
            var category = FileCategoryHelper.FromFileName(name);
            string glyph = _glyphs.Convert(category, typeof(string), null, CultureInfo.InvariantCulture) as string ?? "\uE7C3";
            popup = new FloatingPopupWindow(
                category == FileCategory.Video ? "Download this video" : "Download this file", name, host, glyph);
        }

        popup.DownloadClicked += async (_, _) =>
        {
            popup.SetBusy("Adding...");
            try
            {
                var result = new AddDownloadResult(
                    info is not null, info?.SourceUrl ?? url,
                    _coordinator.DefaultDirectory, _coordinator.DefaultSegments,
                    StartNow: true, info, MaxHeight: null, AudioOnly: false, AudioFormat: "mp3")
                {
                    Referer = referer,
                    Cookie = cookie,
                    UserAgent = userAgent
                };
                await _coordinator.AddAsync(result);
                popup.ShowSuccess("Added to downloads");
            }
            catch (Exception ex)
            {
                popup.ShowError(ex.Message);
                _notify("Could not add the download", ex.Message);
            }
        };

        popup.OptionsClicked += async (_, _) =>
        {
            popup.CloseAnimated();
            await _openOptions(url);
        };

        popup.Closed += (_, _) =>
        {
            if (ReferenceEquals(_popup, popup)) _popup = null;
        };

        _popup = popup;
        popup.Show();
    }

    // ------------------------------------------------------------ helpers
    private bool WasShownRecently(string url)
    {
        var now = DateTime.UtcNow;
        foreach (var key in _recent.Where(kv => now - kv.Value > TimeSpan.FromMinutes(10)).Select(kv => kv.Key).ToList())
            _recent.Remove(key);
        return _recent.TryGetValue(url, out var shown) && now - shown < RepeatWindow;
    }

    private bool AlreadyInList(string url)
    {
        string normalized = Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.AbsoluteUri : url;
        return _coordinator.Downloads.Any(d =>
            string.Equals(d.Url, url, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(d.Url, normalized, StringComparison.OrdinalIgnoreCase));
    }

    private static string? FormatDuration(TimeSpan? duration) =>
        duration is null ? null
        : duration.Value.TotalHours >= 1 ? duration.Value.ToString(@"h\:mm\:ss")
        : duration.Value.ToString(@"m\:ss");
}