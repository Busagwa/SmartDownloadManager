using System.Buffers.Binary;
using System.Text.Json;

namespace NovaDM.NativeHost;

/// <summary>
/// The stdio native messaging loop: read a length-prefixed JSON request, answer with a
/// length-prefixed JSON response, repeat until the browser closes stdin.
/// Nothing may ever be written to stdout except complete frames.
/// </summary>
internal static class HostLoop
{
    private static readonly int LengthPrefixBytes = sizeof(int);

    public static async Task<int> RunAsync(Stream input, Stream output, CancellationToken cancellationToken)
    {
        try
        {
            await PumpAsync(input, output, cancellationToken).ConfigureAwait(false);
            return 0;
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
        catch (InvalidDataException ex)
        {
            await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 2;
        }
        catch (IOException ex)
        {
            await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 3;
        }
    }

    private static async Task PumpAsync(Stream input, Stream output, CancellationToken cancellationToken)
    {
        var bridge = new NovaDmBridge();
        while (true)
        {
            byte[]? frame = await ReadFrameAsync(input, cancellationToken).ConfigureAwait(false);
            if (frame is null) return;

            NativeMessageResponse response = await CreateResponseAsync(bridge, frame, cancellationToken).ConfigureAwait(false);
            await WriteFrameAsync(output, response, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<NativeMessageResponse> CreateResponseAsync(
        NovaDmBridge bridge,
        ReadOnlyMemory<byte> frame,
        CancellationToken cancellationToken)
    {
        NativeMessageRequest? request = null;
        try
        {
            request = JsonSerializer.Deserialize<NativeMessageRequest>(
                frame.Span,
                NativeMessageProtocol.JsonOptions);
            if (request is null)
                throw new InvalidDataException("The native messaging request is empty.");

            return await bridge.HandleAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException ex)
        {
            HostDiagnostics.Record("invalid_json", ex);
            return NativeMessageResponse.Failed(
                request?.RequestId ?? Guid.NewGuid(),
                "invalid_json",
                ex.Message);
        }
        catch (InvalidDataException ex)
        {
            HostDiagnostics.Record("invalid_request", ex);
            return NativeMessageResponse.Failed(
                request?.RequestId ?? Guid.NewGuid(),
                "invalid_request",
                ex.Message);
        }
        catch (NovaDmNotRunningException ex)
        {
            HostDiagnostics.Record("app_not_running", ex);
            return NativeMessageResponse.Failed(
                request?.RequestId ?? Guid.NewGuid(),
                "app_not_running",
                "NovaDM is not running. Open NovaDM once and try again.");
        }
        catch (TimeoutException ex)
        {
            HostDiagnostics.Record("desktop_timeout", ex);
            return NativeMessageResponse.Failed(
                request?.RequestId ?? Guid.NewGuid(),
                "desktop_timeout",
                "NovaDM did not respond within the allowed time.");
        }
        catch (IOException ex)
        {
            HostDiagnostics.Record("desktop_unavailable", ex);
            return NativeMessageResponse.Failed(
                request?.RequestId ?? Guid.NewGuid(),
                "desktop_unavailable",
                "NovaDM is not available.");
        }
        catch (Exception ex)
        {
            HostDiagnostics.Record("request_failed", ex);
            return NativeMessageResponse.Failed(
                request?.RequestId ?? Guid.NewGuid(),
                "request_failed",
                "NovaDM could not complete the request.");
        }
    }

    private static async ValueTask<byte[]?> ReadFrameAsync(
        Stream input,
        CancellationToken cancellationToken)
    {
        byte[] header = new byte[LengthPrefixBytes];
        int firstByte = await input.ReadAsync(header.AsMemory(0, 1), cancellationToken).ConfigureAwait(false);
        if (firstByte == 0) return null;

        await ReadExactlyAsync(input, header.AsMemory(1), cancellationToken).ConfigureAwait(false);
        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length <= 0 || length > NativeMessageProtocol.MaximumMessageBytes)
            throw new InvalidDataException("The native messaging frame size is invalid.");

        byte[] payload = new byte[length];
        await ReadExactlyAsync(input, payload, cancellationToken).ConfigureAwait(false);
        return payload;
    }

    private static async ValueTask WriteFrameAsync(
        Stream output,
        NativeMessageResponse response,
        CancellationToken cancellationToken)
    {
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(
            response,
            NativeMessageProtocol.JsonOptions);
        if (payload.Length > NativeMessageProtocol.MaximumMessageBytes)
            throw new InvalidDataException("The native messaging response exceeds the maximum size.");

        byte[] header = new byte[LengthPrefixBytes];
        BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
        await output.WriteAsync(header, cancellationToken).ConfigureAwait(false);
        await output.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async ValueTask ReadExactlyAsync(
        Stream input,
        Memory<byte> buffer,
        CancellationToken cancellationToken)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int read = await input.ReadAsync(buffer[offset..], cancellationToken).ConfigureAwait(false);
            if (read == 0)
                throw new EndOfStreamException("The native messaging stream ended before the complete frame was received.");
            offset += read;
        }
    }
}
