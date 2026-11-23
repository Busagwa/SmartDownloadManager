using System.IO.Pipes;
using System.IO;

namespace NovaDM.IPC;

public sealed class NamedPipeServer : IAsyncDisposable
{
    private readonly Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask<ReadOnlyMemory<byte>>> _handler;
    private readonly CancellationTokenSource _stop = new();
    private Task? _serverTask;
    private int _started;

    public NamedPipeServer(
        Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask<ReadOnlyMemory<byte>>> handler)
    {
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
    }

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
            throw new InvalidOperationException("The named-pipe server has already been started.");

        CancellationToken token = CancellationTokenSource
            .CreateLinkedTokenSource(_stop.Token, cancellationToken)
            .Token;
        _serverTask = RunAsync(token);
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        if (_serverTask is not null)
        {
            try { await _serverTask.ConfigureAwait(false); }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        }
        _stop.Dispose();
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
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
