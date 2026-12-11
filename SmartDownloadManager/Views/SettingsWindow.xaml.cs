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

        // Cap the height to the usable screen: on a 1280x800 laptop at 150% the old fixed height pushed the
        // Save/Cancel row below the taskbar with no way to reach it.
        MaxHeight = Math.Max(MinHeight, SystemParameters.WorkArea.Height - 40);
        _coordinator = coordinator;

        FolderBox.Text = coordinator.DefaultDirectory;
        ProxyEnabledBox.IsChecked = coordinator.Proxy.Enabled;
        ProxyUrlBox.Text = coordinator.Proxy.Url;
        ProxyUserBox.Text = coordinator.Proxy.Username ?? "";
        ScheduleEnabledBox.IsChecked = coordinator.ScheduleWindow.Enabled;
        WindowStartBox.Text = coordinator.ScheduleWindow.Start.ToString(@"hh\:mm");
        WindowEndBox.Text = coordinator.ScheduleWindow.End.ToString(@"hh\:mm");

        // The Store listing must stay free of commerce (see docs/store/donations.md): the support link is only
        // shown for the standalone build, where it is a project link rather than a Store transaction.
        bool packaged = Services.PackagedProvisioning.IsPackaged;
        SupportLink.Visibility = packaged ? Visibility.Collapsed : Visibility.Visible;
        SupportNote.Visibility = packaged ? Visibility.Collapsed : Visibility.Visible;
        VideoFolderBox.Text = GetTyped(coordinator, NovaDM.Helpers.FileCategory.Video);
        MusicFolderBox.Text = GetTyped(coordinator, NovaDM.Helpers.FileCategory.Music);
        DocumentsFolderBox.Text = GetTyped(coordinator, NovaDM.Helpers.FileCategory.Documents);
        CompressedFolderBox.Text = GetTyped(coordinator, NovaDM.Helpers.FileCategory.Compressed);
        ProgramsFolderBox.Text = GetTyped(coordinator, NovaDM.Helpers.FileCategory.Programs);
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

    private static string GetTyped(DownloadCoordinator coordinator, NovaDM.Helpers.FileCategory category)
        => coordinator.CategoryDirectories.TryGetValue(category, out string? value) ? value : "";

    private void SetTyped(DownloadCoordinator coordinator, NovaDM.Helpers.FileCategory category, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) coordinator.CategoryDirectories.Remove(category);
        else coordinator.CategoryDirectories[category] = value.Trim();
    }

    /// <summary>Browse for one of the per-type folders; the button's Tag names the category.</summary>
    private void BrowseTyped_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string name } ||
            !Enum.TryParse<NovaDM.Helpers.FileCategory>(name, out var category)) return;

        var box = category switch
        {
            NovaDM.Helpers.FileCategory.Video => VideoFolderBox,
            NovaDM.Helpers.FileCategory.Music => MusicFolderBox,
            NovaDM.Helpers.FileCategory.Documents => DocumentsFolderBox,
            NovaDM.Helpers.FileCategory.Compressed => CompressedFolderBox,
            NovaDM.Helpers.FileCategory.Programs => ProgramsFolderBox,
            _ => null
        };
        if (box is null) return;

        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Choose a folder for " + name,
            InitialDirectory = Directory.Exists(box.Text) ? box.Text : null
        };
        if (dialog.ShowDialog(this) == true) box.Text = dialog.FolderName;
    }

    private async void ExportList_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export download list",
            Filter = "NovaDM list (*.json)|*.json",
            FileName = "novadm-downloads.json"
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            int count = await _coordinator.ExportListAsync(dialog.FileName);
            ListStatus.Text = $"Exported {count} item(s).";
        }
        catch (Exception ex)
        {
            ListStatus.Text = "Export failed: " + ex.Message;
        }
    }

    private async void ImportList_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Import download list",
            Filter = "NovaDM list (*.json)|*.json",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            (int added, int skipped) = await _coordinator.ImportListAsync(dialog.FileName);
            ListStatus.Text = $"Imported {added} item(s), skipped {skipped} already present.";
        }
        catch (Exception ex)
        {
            ListStatus.Text = "Import failed: " + ex.Message;
        }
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

        SetTyped(_coordinator, NovaDM.Helpers.FileCategory.Video, VideoFolderBox.Text);
        SetTyped(_coordinator, NovaDM.Helpers.FileCategory.Music, MusicFolderBox.Text);
        SetTyped(_coordinator, NovaDM.Helpers.FileCategory.Documents, DocumentsFolderBox.Text);
        SetTyped(_coordinator, NovaDM.Helpers.FileCategory.Compressed, CompressedFolderBox.Text);
        SetTyped(_coordinator, NovaDM.Helpers.FileCategory.Programs, ProgramsFolderBox.Text);

        // Proxy: the password is taken from the box into memory and never persisted.
        var proxy = new NovaDM.Engine.ProxyOptions
        {
            Enabled = ProxyEnabledBox.IsChecked == true,
            Url = ProxyUrlBox.Text.Trim(),
            Username = ProxyUserBox.Text.Trim(),
            Password = ProxyPasswordBox.Password
        };

        if (proxy.Enabled && !proxy.IsUsable)
        {
            System.Windows.MessageBox.Show(this, "Enter a proxy address such as http://host:port.", "Settings",
                System.Windows.MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _coordinator.ApplyProxy(proxy);

        if (!TimeSpan.TryParse(WindowStartBox.Text.Trim(), out var windowStart) ||
            !TimeSpan.TryParse(WindowEndBox.Text.Trim(), out var windowEnd))
        {
            System.Windows.MessageBox.Show(this, "Enter the window times as HH:mm, for example 02:00.", "Settings",
                System.Windows.MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _coordinator.ScheduleWindow = new NovaDM.Engine.ScheduleWindow
        {
            Enabled = ScheduleEnabledBox.IsChecked == true,
            Start = windowStart,
            End = windowEnd
        };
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
