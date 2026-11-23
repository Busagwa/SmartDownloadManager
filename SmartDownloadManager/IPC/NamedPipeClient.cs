using System.IO.Pipes;

namespace NovaDM.IPC;

public sealed class NamedPipeClient
{
    public async ValueTask<byte[]> SendAsync(
        ReadOnlyMemory<byte> request,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        if (timeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(timeout));
        if (request.Length == 0 || request.Length > PipeNames.MaximumMessageBytes)
            throw new ArgumentException("The IPC request size is invalid.", nameof(request));

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        CancellationToken token = timeoutCts.Token;

        await using var pipe = new NamedPipeClientStream(
            ".",
            PipeNames.PipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous);

        await pipe.ConnectAsync((int)Math.Min(timeout.TotalMilliseconds, int.MaxValue), token)
            .ConfigureAwait(false);
        await PipeFrameCodec.WriteFrameAsync(pipe, request, token).ConfigureAwait(false);
        return await PipeFrameCodec.ReadFrameAsync(pipe, token).ConfigureAwait(false);
    }
}
