using NovaDM.IPC;
using NovaDM.Services;
using System.IO;
using System.Windows;
using Wpf.Ui;

namespace NovaDM;

public partial class App : Application
{
    private InstanceMutex? _instanceMutex;
    private NamedPipeServer? _pipeServer;
    private bool _ready;

    public DownloadCoordinator Coordinator { get; } = new();

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            _instanceMutex = InstanceMutex.Acquire();
            if (!_instanceMutex.IsPrimary)
            {
                await HandoffToPrimaryAsync(e.Args);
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

            var bridge = new IpcApplicationBridge(
                activateAsync: cancellationToken =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return new ValueTask(window.ActivateFromIpcAsync());
                },
                isReadyAsync: _ => ValueTask.FromResult(_ready),
                addUrlAsync: (payload, cancellationToken) =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return new ValueTask(window.ShowAddDialogFromIpcAsync(payload.Url));
                });
            var dispatcher = new PipeRequestDispatcher(bridge);
            _pipeServer = new NamedPipeServer(dispatcher.DispatchAsync);
            await _pipeServer.StartAsync();
            _ready = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.ToString(), "NovaDM failed to start", MessageBoxButton.OK, MessageBoxImage.Error);
            if (_pipeServer is not null)
            {
                _ = _pipeServer.DisposeAsync();
                _pipeServer = null;
            }
            _instanceMutex?.Dispose();
            _instanceMutex = null;
            Shutdown();
        }
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        try { Task.Run(() => Coordinator.ShutdownAsync()).GetAwaiter().GetResult(); } catch { }
        _ready = false;
        if (_pipeServer is not null)
        {
            _ = _pipeServer.DisposeAsync();
            _pipeServer = null;
        }
        _instanceMutex?.Dispose();
        _instanceMutex = null;
    }

    private static async Task HandoffToPrimaryAsync(string[] args)
    {
        PipeRequest request = new()
        {
            MessageType = Uri.TryCreate(args.FirstOrDefault(), UriKind.Absolute, out Uri? uri) &&
                          (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                ? PipeMessageType.AddUrl
                : PipeMessageType.Activate,
            Payload = null
        };

        if (request.MessageType == PipeMessageType.AddUrl)
        {
            request = new PipeRequest
            {
                MessageType = PipeMessageType.AddUrl,
                Payload = new AddUrlPayload { Url = args[0], StartImmediately = true }
            };
        }

        byte[] requestBytes = PipeMessageSerializer.SerializeRequest(request);
        var client = new NamedPipeClient();
        Exception? lastError = null;
        for (int attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                byte[] responseBytes = await client.SendAsync(requestBytes, TimeSpan.FromSeconds(2));
                PipeResponse response = PipeMessageSerializer.DeserializeResponse(responseBytes);
                if (!response.Success)
                    throw new InvalidOperationException(response.ErrorMessage ?? "The primary instance rejected the request.");
                return;
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException)
            {
                lastError = ex;
                await Task.Delay(TimeSpan.FromMilliseconds(100));
            }
        }

        throw new InvalidOperationException("The running NovaDM instance could not be contacted.", lastError);
    }
}