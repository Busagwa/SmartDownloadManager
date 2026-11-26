using System.IO.Pipes;
using System.IO;

namespace NovaDM.IPC;

/// <summary>
/// Hosts the desktop IPC pipe. Each connection is served on its own task, so one client that connects
/// and then stalls or dies cannot block anyone else: previously a browser host killed mid-frame left
/// the single accept loop blocked in ReadFrameAsync and every later request timed out until the app
/// was restarted. A per-request timeout bounds stalled clients, and concurrency is capped so a local
/// process cannot exhaust handles.
/// </summary>
public sealed class NamedPipeServer : IAsyncDisposable
{
    /// <summary>How long a connected client may take to deliver a complete request frame.</summary>
    private static readonly TimeSpan ClientRequestTimeout = TimeSpan.FromSeconds(15);

    /// <summary>Upper bound on concurrently served clients.</summary>
    private const int MaximumConcurrentClients = 8;

    private readonly Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask<ReadOnlyMemory<byte>>> _handler;
    private readonly SemaphoreSlim _inFlight = new(MaximumConcurrentClients, MaximumConcurrentClients);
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
        _serverTask = RunAsync(_runCancellation.Token);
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
            try
            {
                await _inFlight.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            NamedPipeServerStream? pipe = null;
            try
            {
                PipeSecuritySettings settings = PipeSecurity.CreateCurrentUserSettings();
                pipe = new NamedPipeServerStream(
                    PipeNames.PipeName,
                    PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    settings.TransmissionMode,
                    settings.Options,
                    0,
                    0);

                await pipe.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);

                if (Volatile.Read(ref _stopping) != 0) break;

                // Hand ownership of the pipe and the semaphore slot to the client task.
                NamedPipeServerStream accepted = pipe;
                pipe = null;
                _ = ServeClientAsync(accepted, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (IsClientFailure(ex))
            {
                // Ordinary connection churn: drop it and keep accepting.
            }
            finally
            {
                if (pipe is not null)
                {
                    try { await pipe.DisposeAsync().ConfigureAwait(false); } catch (Exception) { }
                    _inFlight.Release();
                }
            }
        }
    }

    private async Task ServeClientAsync(NamedPipeServerStream pipe, CancellationToken cancellationToken)
    {
        try
        {
            using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            requestTimeout.CancelAfter(ClientRequestTimeout);

            byte[] request = await PipeFrameCodec.ReadFrameAsync(pipe, requestTimeout.Token).ConfigureAwait(false);
            ReadOnlyMemory<byte> response = await _handler(request, cancellationToken).ConfigureAwait(false);
            await PipeFrameCodec.WriteFrameAsync(pipe, response, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsClientFailure(ex))
        {
            // Client stalled, disconnected, sent garbage, or vanished before the reply was written.
        }
        finally
        {
            _inFlight.Release();
            try { await pipe.DisposeAsync().ConfigureAwait(false); } catch (Exception) { }
        }
    }

    private static bool IsClientFailure(Exception exception) => exception switch
    {
        IOException => true,                      // broken pipe, client gone, write failed, EndOfStream
        InvalidDataException => true,             // frame size or content invalid
        OperationCanceledException => true,       // request timeout, or shutdown
        ObjectDisposedException => true,          // client disposed the handle
        UnauthorizedAccessException => true,      // connection not permitted
        InvalidOperationException => true,        // pipe not connected
        _ => false
    };
}
