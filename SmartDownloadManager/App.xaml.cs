using NovaDM.IPC;
using NovaDM.Services;
using System.Windows;
using Wpf.Ui;

namespace NovaDM;

public partial class App : Application
{
    private InstanceMutex? _instanceMutex;

    public DownloadCoordinator Coordinator { get; } = new();

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            _instanceMutex = InstanceMutex.Acquire();
            if (!_instanceMutex.IsPrimary)
            {
                _instanceMutex.Dispose();
                _instanceMutex = null;
                Shutdown();
                return;
            }

            await Coordinator.InitializeAsync();
            Services.ThemeService.Apply(Coordinator.DarkTheme);

            var window = new NovaDM.MainWindow(Coordinator); // qualified: Application.MainWindow is also a property name
            MainWindow = window;
            window.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.ToString(), "NovaDM failed to start", MessageBoxButton.OK, MessageBoxImage.Error);
            _instanceMutex?.Dispose();
            _instanceMutex = null;
            Shutdown();
        }
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        try { Task.Run(() => Coordinator.ShutdownAsync()).GetAwaiter().GetResult(); } catch { }
        _instanceMutex?.Dispose();
        _instanceMutex = null;
    }
}