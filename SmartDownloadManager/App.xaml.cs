using NovaDM.Services;
using System.Windows;
using Wpf.Ui;

namespace NovaDM;

public partial class App : Application
{
    public DownloadCoordinator Coordinator { get; } = new();

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            await Coordinator.InitializeAsync();
            Services.ThemeService.Apply(Coordinator.DarkTheme);

            var window = new NovaDM.MainWindow(Coordinator); // qualified: Application.MainWindow is also a property name
            MainWindow = window;
            window.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.ToString(), "NovaDM failed to start", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
        }
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        try { Task.Run(() => Coordinator.ShutdownAsync()).GetAwaiter().GetResult(); } catch { }
    }
}