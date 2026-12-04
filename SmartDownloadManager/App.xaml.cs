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
    private Task? _shutdownTask;

    public DownloadCoordinator Coordinator { get; } = new();

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Headless diagnostics run before any window or coordinator exists, then the process exits.
        if (Services.SelfTest.TryHandle(e.Args, out int selfTestExit))
        {
            Shutdown(selfTestExit);
            return;
        }

        // Capture anything that would otherwise vanish: a tester can attach novadm.log and we see the
        // exception instead of "it did not work".
        AppLog.Info($"NovaDM {typeof(App).Assembly.GetName().Version} starting on {Environment.OSVersion.VersionString}");
        DispatcherUnhandledException += (_, args) =>
        {
            AppLog.Error("Unhandled dispatcher exception", args.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            AppLog.Error("Unhandled application exception", args.ExceptionObject as Exception);
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLog.Error("Unobserved task exception", args.Exception);
        };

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

            // MSIX: move the host, tools and extension to stable per-user paths and register the host
            // from there. No-op for the Inno Setup install and for development runs.
            await Services.PackagedProvisioning.EnsureAsync();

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
                },
                promptUrlAsync: (payload, cancellationToken) =>
                {
                    // Deliberately not awaited: the floating prompt runs a yt-dlp probe that can take
                    // seconds, and the pipe reply must come back immediately.
                    cancellationToken.ThrowIfCancellationRequested();
                    window.ShowPromptFromIpc(payload.Url, payload.Referer, payload.Cookie, payload.UserAgent);
                    return ValueTask.CompletedTask;
                },
                downloadUrlAsync: (payload, cancellationToken) =>
                {
                    // Same rule: acknowledge now, transfer afterwards. The user clicked a download
                    // button in the browser, so there is nothing left to ask them.
                    cancellationToken.ThrowIfCancellationRequested();
                    window.ShowPromptFromBrowser(payload.Url, payload.Referer, payload.Cookie, payload.UserAgent);
                    return ValueTask.CompletedTask;
                });
            var dispatcher = new PipeRequestDispatcher(bridge);
            _pipeServer = new NamedPipeServer(dispatcher.DispatchAsync);
            await _pipeServer.StartAsync();
            _ready = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.ToString(), "NovaDM failed to start", MessageBoxButton.OK, MessageBoxImage.Error);
            await ShutdownIpcAsync();
            Shutdown();
        }
    }

    protected override async void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        try { await Coordinator.ShutdownAsync(); } catch { }
        await ShutdownIpcAsync();
    }

    public Task ShutdownIpcAsync()
    {
        return _shutdownTask ??= ShutdownIpcCoreAsync();
    }

    private async Task ShutdownIpcCoreAsync()
    {
        _ready = false;
        if (_pipeServer is not null)
        {
            try { await _pipeServer.DisposeAsync().ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            finally { _pipeServer = null; }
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
                if (response.RequestId != request.RequestId)
                    throw new InvalidDataException("The primary instance returned a mismatched IPC response.");
                if (!response.Success)
                    throw new InvalidOperationException(response.ErrorMessage ?? "The primary instance rejected the request.");
                return;
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException or InvalidDataException)
            {
                lastError = ex;
                await Task.Delay(TimeSpan.FromMilliseconds(100));
            }
        }

        throw new InvalidOperationException("The running NovaDM instance could not be contacted.", lastError);
    }
}