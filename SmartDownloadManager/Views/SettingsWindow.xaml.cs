using NovaDM.Media;
using NovaDM.Services;
using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using System.Windows.Forms;
using Wpf.Ui.Controls;

namespace NovaDM.Views;

public partial class SettingsWindow : FluentWindow
{
    private static readonly int[] SegmentChoices = { 1, 2, 4, 8, 16 };
    private readonly DownloadCoordinator _coordinator;

    public SettingsWindow(DownloadCoordinator coordinator)
    {
        InitializeComponent();
        _coordinator = coordinator;

        FolderBox.Text = coordinator.DefaultDirectory;
        SegmentsBox.ItemsSource = SegmentChoices;
        SegmentsBox.SelectedItem = SegmentChoices.Contains(coordinator.DefaultSegments) ? coordinator.DefaultSegments : 8;
        ConcurrentBox.ItemsSource = Enumerable.Range(1, 8).ToArray();
        ConcurrentBox.SelectedItem = Math.Clamp(coordinator.MaxConcurrentDownloads, 1, 8);
        LimitBox.Text = (coordinator.SpeedLimitBytesPerSecond / 1024).ToString();
        TrayToggle.IsChecked = coordinator.CloseToTray;
        NotifyToggle.IsChecked = coordinator.NotifyOnComplete;
        MonitorToggle.IsChecked = coordinator.MonitorClipboard;

        Loaded += async (_, _) => await RefreshToolsVersionAsync();
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Choose the default download folder",
            InitialDirectory = Directory.Exists(FolderBox.Text) ? FolderBox.Text : null
        };
        if (dialog.ShowDialog(this) == true) FolderBox.Text = dialog.FolderName;
    }

    private void OpenLogs_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.IO.Directory.CreateDirectory(NovaDM.Services.AppLog.Directory);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{NovaDM.Services.AppLog.Directory}\"")
            {
                UseShellExecute = true
            });
        }
        catch (Exception)
        {
            // Opening Explorer is a convenience; never block the dialog on it.
        }
    }
    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!long.TryParse(LimitBox.Text.Trim(), out long kilobytes) || kilobytes < 0)
        {
            System.Windows.MessageBox.Show(this, "The speed limit must be a number of KB/s (0 for unlimited).",
                "Settings", System.Windows.MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        string folder = FolderBox.Text.Trim();
        try
        {
            if (folder.Length == 0) throw new InvalidOperationException("Choose a download folder.");
            Directory.CreateDirectory(folder);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, ex.Message, "Settings", System.Windows.MessageBoxButton.OK, MessageBoxImage.Error);

            return;
        }

        _coordinator.DefaultDirectory = folder;
        _coordinator.DefaultSegments = SegmentsBox.SelectedItem is int segments ? segments : 8;
        _coordinator.MaxConcurrentDownloads = ConcurrentBox.SelectedItem is int concurrent ? concurrent : 3;
        _coordinator.SpeedLimitBytesPerSecond = kilobytes * 1024;
        _coordinator.CloseToTray = TrayToggle.IsChecked == true;
        _coordinator.NotifyOnComplete = NotifyToggle.IsChecked == true;
        _coordinator.MonitorClipboard = MonitorToggle.IsChecked == true;

        try { await _coordinator.SaveSettingsAsync(); } catch { /* settings still apply for this session */ }
        DialogResult = true;
    }

    private async Task RefreshToolsVersionAsync()
    {
        string? version = await MediaToolUpdater.GetLocalVersionAsync(CancellationToken.None);
        ToolsVersionText.Text = version is null ? "yt-dlp: not found" : $"yt-dlp: {version}";
    }

    private async void UpdateTools_Click(object sender, RoutedEventArgs e)
    {
        ToolsVersionText.Text = "Checking for a newer yt-dlp...";
        var progress = new Progress<string>(message => ToolsVersionText.Text = message);
        MediaToolUpdater.ToolUpdateResult result = await new MediaToolUpdater().UpdateYtDlpAsync(progress);
        ToolsVersionText.Text = result.Message;
    }
}
