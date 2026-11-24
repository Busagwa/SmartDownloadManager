using System.IO.Pipes;
using System.IO;

namespace NovaDM.IPC;

public sealed class NamedPipeServer : IAsyncDisposable
{
    private readonly Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask<ReadOnlyMemory<byte>>> _handler;
    private readonly CancellationTokenSource _stop = new();
    private CancellationTokenSource? _runCancellation;
    private Task? _serverTask;
    private int _started;
    private int _stopping;
    private Task? _stopTask;
    private readonly object _lifecycleLock = new();

    public NamedPipeServer(
        Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask<ReadOnlyMemory<byte>>> handler)
    {
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
    }

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _stopping) != 0)
            throw new ObjectDisposedException(nameof(NamedPipeServer));

        if (Interlocked.Exchange(ref _started, 1) != 0)
            throw new InvalidOperationException("The named-pipe server has already been started.");

        _runCancellation = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, cancellationToken);
        CancellationToken token = _runCancellation.Token;
        _serverTask = RunAsync(token);
        return Task.CompletedTask;
    }

    public Task StopAsync()
    {
        lock (_lifecycleLock)
        {
            _stopTask ??= StopCoreAsync();
            return _stopTask;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
    }

    private async Task StopCoreAsync()
    {
        Interlocked.Exchange(ref _stopping, 1);
        _stop.Cancel();

        if (_serverTask is not null)
        {
            try { await _serverTask.ConfigureAwait(false); }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        }

        _runCancellation?.Dispose();
        _stop.Dispose();
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested && Volatile.Read(ref _stopping) == 0)
        {
            PipeSecuritySettings settings = PipeSecurity.CreateCurrentUserSettings();
            await using var pipe = new NamedPipeServerStream(
                PipeNames.PipeName,
                PipeDirection.InOut,
                NamedPipeServerStream.MaxAllowedServerInstances,
                settings.TransmissionMode,
                settings.Options,
                0,
                0);

            try
            {
                await pipe.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                if (Volatile.Read(ref _stopping) != 0) break;
                await HandleClientAsync(pipe, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (IOException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (EndOfStreamException)
            {
            }
            catch (InvalidDataException)
            {
            }
        }
    }

    private async Task HandleClientAsync(Stream stream, CancellationToken cancellationToken)
    {
        byte[] request = await PipeFrameCodec.ReadFrameAsync(stream, cancellationToken).ConfigureAwait(false);
        ReadOnlyMemory<byte> response = await _handler(request, cancellationToken).ConfigureAwait(false);
        await PipeFrameCodec.WriteFrameAsync(stream, response, cancellationToken).ConfigureAwait(false);
    }
}
