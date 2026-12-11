using NovaDM.Helpers;
using NovaDM.Media;
using NovaDM.Models;
using NovaDM.Services;
using NovaDM.Views;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Wpf.Ui.Controls;
using static System.Windows.Forms.VisualStyles.VisualStyleElement.ListView;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxResult = System.Windows.MessageBoxResult;

namespace NovaDM;

public partial class MainWindow : FluentWindow
{
    private readonly DownloadCoordinator _coordinator;
    private readonly TrayService _tray;
    private readonly LinkPromptService _prompts;

    private readonly ICollectionView _view;
    private readonly DispatcherTimer _statusTimer;
    private string _category = "All";
    private bool _exiting;
    private bool _trayHintShown;
    private bool _addDialogOpen;

    public MainWindow(DownloadCoordinator coordinator)
    {
        InitializeComponent();

        // Version and packaging, so a user can tell at a glance whether the update landed.
        VersionText.Text = BuildVersionText();
        VersionText.ToolTip = "Click to copy the version";
        _coordinator = coordinator;
        Icon = IconFactory.Create(64);

        DownloadsGrid.ItemsSource = coordinator.Downloads;
        _view = CollectionViewSource.GetDefaultView(coordinator.Downloads);
        _view.Filter = FilterItem;

        _tray = new TrayService();
        _tray.ShowRequested += (_, _) => ShowFromTray();
        _tray.AddUrlRequested += async (_, _) => { ShowFromTray(); await ShowAddDialogAsync(); };
        _tray.PauseAllRequested += (_, _) => _coordinator.PauseAll();
        _tray.ExitRequested += async (_, _) => await ExitAsync();

        _prompts = new LinkPromptService(coordinator, OpenOptionsAsync, _tray.ShowBalloon)
        {
            Enabled = coordinator.MonitorClipboard
        };
        _tray.SetMonitorChecked(coordinator.MonitorClipboard);
        _tray.MonitorClipboardChanged += async (_, on) =>
        {
            _coordinator.MonitorClipboard = on;
            _prompts.Enabled = on;
            try { await _coordinator.SetSettingAsync("monitor_clipboard", on ? "1" : "0"); } catch { }
        };
        coordinator.DownloadFinished += OnDownloadFinished;

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _statusTimer.Tick += (_, _) => UpdateStatus();
        _statusTimer.Start();

        Closing += OnClosing;
        StateChanged += OnStateChanged;

        UpdateThemeButton();
        CategoryList.SelectedIndex = 0;
        UpdateStatus();
    }

    // ------------------------------------------------------------ public hooks (tray now, clipboard popup in 3B)
    public async Task ShowAddDialogAsync(string? initialUrl = null)
    {
        if (_addDialogOpen) return;
        _addDialogOpen = true;

        try
        {
            await ShowAddDialogCoreAsync(initialUrl);
        }
        finally
        {
            _addDialogOpen = false;
        }
    }

    public async Task ActivateFromIpcAsync()
    {
        if (!Dispatcher.CheckAccess())
        {
            await Dispatcher.InvokeAsync(ShowFromTray);
            return;
        }

        ShowFromTray();
    }

    public async Task ShowAddDialogFromIpcAsync(string url)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);

        if (!Dispatcher.CheckAccess())
        {
            await Dispatcher.InvokeAsync(() => ShowAddDialogFromIpcAsync(url)).Task.Unwrap();
            return;
        }

        ShowFromTray();
        await ShowAddDialogAsync(url);
    }

    /// <summary>
    /// Entry point for the browser extension's in-page button. Shows the floating "download this
    /// video" prompt for the reported page and returns immediately: never opens a modal dialog and
    /// never blocks the IPC pipe on a yt-dlp probe.
    /// </summary>
    public void ShowPromptFromIpc(string url, string? referer, string? cookie, string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(url)) return;

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => ShowPromptFromIpc(url, referer, cookie, userAgent)));
            return;
        }

        _ = RunPromptAsync(url, referer, cookie, userAgent);
    }

    private async Task RunPromptAsync(string url, string? referer, string? cookie, string? userAgent)
    {
        try
        {
            await _prompts.PromptAsync(url, referer, cookie, userAgent, force: true);
        }
        catch (Exception ex)
        {
            _tray.ShowBalloon("Could not read the link", ex.Message);
        }
    }

    /// <summary>
    /// Starts a browser download right away, with no dialog and no prompt.
    ///
    /// This is the "the user clicked a download button" path: the browser cancelled its own copy, so
    /// stopping to ask a second time would just be in the way. Media URLs still get a yt-dlp probe so
    /// an .m3u8 becomes a proper video download instead of a playlist file, but the answer never
    /// waits on the user.
    /// </summary>
    public void ShowPromptFromBrowser(string url, string? referer, string? cookie, string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(url)) return;

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => ShowPromptFromBrowser(url, referer, cookie, userAgent)));
            return;
        }

        _ = StartBrowserDownloadAsync(url, referer, cookie, userAgent);
    }

    private async Task StartBrowserDownloadAsync(string url, string? referer, string? cookie, string? userAgent)
    {
        try
        {
            UrlKind kind = UrlClassifier.Classify(url);
            MediaInfo? info = null;

            if (kind is UrlKind.MediaPage or UrlKind.MediaStream)
            {
                using var probeTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                try
                {
                    info = await _coordinator.YtDlp.ProbeAsync(
                        url,
                        new MediaNetworkOptions { Referer = referer, Cookie = cookie, UserAgent = userAgent },
                        probeTimeout.Token);
                }
                catch (Exception)
                {
                    // No probe answer means "treat it as a file"; the HTTP engine still handles a
                    // direct .mp4/.mkv and many stream URLs fail closed anyway.
                    info = null;
                }
            }

            var result = new AddDownloadResult(
                info is not null,
                info?.SourceUrl ?? url,
                _coordinator.DefaultDirectory,
                _coordinator.DefaultSegments,
                StartNow: true,
                info,
                MaxHeight: null,
                AudioOnly: false,
                AudioFormat: "mp3")
            {
                Referer = referer,
                Cookie = cookie,
                UserAgent = userAgent
            };

            await _coordinator.AddAsync(result);
            _view.Refresh();
            _ = ActivateFromIpcAsync();
            _tray.ShowBalloon("Download started", info?.Title ?? BrowserFileName(url));
        }
        catch (Exception ex)
        {
            _tray.ShowBalloon("Could not start the download", ex.Message);
        }
    }

    private static string BrowserFileName(string url)
    {
        try
        {
            string name = Uri.UnescapeDataString(Path.GetFileName(new Uri(url).AbsolutePath));
            return string.IsNullOrWhiteSpace(name) ? new Uri(url).Host : name;
        }
        catch (Exception)
        {
            return url;
        }
    }

    private async Task ShowAddDialogCoreAsync(string? initialUrl)
    {
        var dialog = new AddDownloadWindow(_coordinator.YtDlp, _coordinator.DefaultDirectory,
                _coordinator.DefaultSegments, initialUrl)
            { Owner = this };

        if (dialog.ShowDialog() != true || dialog.Result is not { } result) return;

        try
        {
            await _coordinator.AddAsync(result);
            _view.Refresh();
        }
        catch (NovaDM.Engine.AuthenticationRequiredException auth)
        {
            // The site wants a sign-in. Ask once, keep the credentials in memory for this session, and retry.
            if (!NovaDM.Views.CredentialsPrompt.TryAsk(this, auth.Host, out string userName, out string password))
                return;

            NovaDM.Engine.SessionCredentials.Set(auth.Host, userName, password);
            try
            {
                await _coordinator.AddAsync(result);
                _view.Refresh();
            }
            catch (Exception retry)
            {
                System.Windows.MessageBox.Show(this, retry.Message, "Could not add the download",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, ex.Message, "Could not add the download",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static string BuildVersionText()
    {
        var assembly = typeof(MainWindow).Assembly;
        string version = System.Reflection.CustomAttributeExtensions
            .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(assembly)?.InformationalVersion
            ?? assembly.GetName().Version?.ToString(3)
            ?? "unknown";

        // Drop any "+<commit>" build metadata: it is noise in a label.
        int plus = version.IndexOf('+');
        if (plus > 0) version = version[..plus];

        string source = NovaDM.Services.PackagedProvisioning.IsPackaged ? "Microsoft Store" : "Standalone";
        return $"Version {version}  ·  {source}";
    }

    private void VersionText_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        try { System.Windows.Clipboard.SetText(BuildVersionText()); } catch (Exception) { /* clipboard can be busy */ }
    }

    public void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }
    private async Task OpenOptionsAsync(string url)
    {
        ShowFromTray();
        await ShowAddDialogAsync(url);
    }
    public async Task ExitAsync()
    {
        if (_exiting) return;
        _exiting = true;
        _statusTimer.Stop();
        Hide();
        try { await _coordinator.ShutdownAsync(); } catch { }
        _prompts.Dispose();
        _tray.Dispose();
        if (Application.Current is App app) await app.ShutdownIpcAsync();
        Application.Current.Shutdown();
    }

    // ------------------------------------------------------------ window behaviour
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_exiting) return;
        e.Cancel = true;

        if (_coordinator.CloseToTray)
        {
            Hide();
            if (!_trayHintShown)
            {
                _trayHintShown = true;
                _tray.ShowBalloon("NovaDM is still running", "Downloads continue in the background. Use the tray icon to open or exit.");
            }
        }
        else
        {
            _ = ExitAsync();
        }
    }

    private void OnStateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized && _coordinator.CloseToTray) Hide();
    }

    private void OnDownloadFinished(object? sender, DownloadItem item)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _view.Refresh();
            if (item.Status == DownloadStatus.Completed)
            {
                AppLog.Info($"Completed {Safe(item.FileName)} ({item.TotalBytes} bytes)");
            }
            else
            {
                AppLog.Warn($"Failed {Safe(item.FileName)}: {item.ErrorMessage} ({AppLog.SafeUrl(item.Url)})");
            }

            if (!_coordinator.NotifyOnComplete || (IsVisible && IsActive)) return;

            if (item.Status == DownloadStatus.Completed) _tray.ShowBalloon("Download complete", item.FileName);
            else _tray.ShowBalloon("Download failed", $"{item.FileName}: {item.ErrorMessage}");
        });
    }

    private static string Safe(string? value) => string.IsNullOrWhiteSpace(value) ? "(unnamed)" : value;

    private void UpdateStatus()
    {
        var items = _coordinator.Downloads;
        int active = items.Count(i => i.IsActive);
        long speed = items.Where(i => i.IsActive).Sum(i => i.Speed);

        CountText.Text = $"{items.Count} downloads   •   {active} active";
        SpeedText.Text = speed > 0 ? "↓ " + ByteFormat.Speed(speed) : "Idle";
        EmptyText.Visibility = _view.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        _tray.SetTooltip(active > 0 ? $"NovaDM: {active} active, {ByteFormat.Speed(speed)}" : "NovaDM");
    }

    // ------------------------------------------------------------ filtering
    private bool FilterItem(object obj)
    {
        if (obj is not DownloadItem d) return false;
        if (_category != "All" && d.Category.ToString() != _category) return false;

        string query = SearchBox?.Text?.Trim() ?? "";
        if (query.Length == 0) return true;
        return d.FileName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               d.Url.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private void CategoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _category = (CategoryList.SelectedItem as FrameworkElement)?.Tag as string ?? "All";
        _view?.Refresh();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => _view?.Refresh();

    // ------------------------------------------------------------ toolbar
    private async void Add_Click(object sender, RoutedEventArgs e) => await ShowAddDialogAsync();

    private List<DownloadItem> Selected() => DownloadsGrid.SelectedItems.OfType<DownloadItem>().ToList();

    private void Resume_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in Selected().Where(i => i.CanResume)) _coordinator.Resume(item);
    }

    private void Pause_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in Selected().Where(i => i.IsActive || i.Status == DownloadStatus.Queued))
            _coordinator.Pause(item);
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in Selected().Where(i => i.IsActive || i.Status == DownloadStatus.Queued))
            _coordinator.Stop(item);
    }

    private void Priority_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.MenuItem { Tag: string tag } || !int.TryParse(tag, out int priority))
            return;

        foreach (var selected in DownloadsGrid.SelectedItems.Cast<NovaDM.Models.DownloadItem>().ToList())
            _coordinator.SetPriority(selected, priority);

        _view.Refresh();
    }

    private void Schedule_Click(object sender, RoutedEventArgs e)
    {
        var selected = DownloadsGrid.SelectedItems.Cast<NovaDM.Models.DownloadItem>().ToList();
        if (selected.Count == 0) return;

        if (!NovaDM.Views.SchedulePrompt.TryAsk(this, DateTimeOffset.Now.AddMinutes(5), out var when)) return;

        foreach (var item in selected) _coordinator.Schedule(item, when);
        _view.Refresh();
    }

    private async void Delete_Click(object sender, RoutedEventArgs e) => await DeleteSelectedAsync();

    private async Task DeleteSelectedAsync()
    {
        var items = Selected();
        if (items.Count == 0) return;

        var answer = System.Windows.MessageBox.Show(this,
            $"Remove {items.Count} download(s)?\n\nYes: remove from the list and delete the files.\nNo: remove from the list only.",
            "Delete downloads", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Cancel) return;

        foreach (var item in items)
        {
            try { await _coordinator.DeleteAsync(item, deleteFile: answer == MessageBoxResult.Yes); }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(this, ex.Message, "Could not delete " + item.FileName,
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        new SettingsWindow(_coordinator) { Owner = this }.ShowDialog();
        _prompts.Enabled = _coordinator.MonitorClipboard;
        _tray.SetMonitorChecked(_coordinator.MonitorClipboard);
    }

    /// <summary>
    /// Loading the extension is the one step a browser forces on us (Chrome 137+ refuses
    /// --load-extension, and no browser has a scriptable "load unpacked"). This window removes the
    /// guesswork from it instead of leaving the user to find a folder called BrowserExtension.
    /// </summary>
    private void BrowserExtension_Click(object sender, RoutedEventArgs e)
    {
        new BrowserExtensionWindow { Owner = this }.ShowDialog();
    }

    private async void Theme_Click(object sender, RoutedEventArgs e)
    {
        bool dark = !ThemeService.IsDark;
        ThemeService.Apply(dark);
        _coordinator.DarkTheme = dark;
        UpdateThemeButton();
        try { await _coordinator.SetSettingAsync("theme", dark ? "dark" : "light"); } catch { }
    }

    private void UpdateThemeButton()
    {
        bool dark = ThemeService.IsDark;
        MoonIcon.Visibility = dark ? Visibility.Visible : Visibility.Collapsed; // shows what you get when you click
        SunIcon.Visibility = dark ? Visibility.Collapsed : Visibility.Visible;
    }

    // ------------------------------------------------------------ grid interaction
    private void DownloadsGrid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(DownloadsGrid, source) is DataGridRow row && !row.IsSelected)
        {
            DownloadsGrid.SelectedItems.Clear();
            row.IsSelected = true;
        }
    }

    private void DownloadsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(DownloadsGrid, source) is DataGridRow)
            OpenFile_Click(sender, e);
    }

    private async void DownloadsGrid_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete) await DeleteSelectedAsync();
    }

    private void OpenFile_Click(object sender, RoutedEventArgs e)
    {
        if (Selected().FirstOrDefault() is not { } item) return;
        if (item.Status != DownloadStatus.Completed || !File.Exists(item.FullPath)) return;
        try { Process.Start(new ProcessStartInfo(item.FullPath) { UseShellExecute = true }); } catch { }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (Selected().FirstOrDefault() is not { } item) return;
        try
        {
            if (File.Exists(item.FullPath)) Process.Start("explorer.exe", $"/select,\"{item.FullPath}\"");
            else if (Directory.Exists(item.SaveDirectory)) Process.Start("explorer.exe", $"\"{item.SaveDirectory}\"");
        }
        catch { }
    }

    private void CopyLink_Click(object sender, RoutedEventArgs e)
    {
        if (Selected().FirstOrDefault() is not { } item) return;
        _prompts.IgnoreOnce(item.Url);
        try { Clipboard.SetText(item.Url); } catch { }
    }
}
