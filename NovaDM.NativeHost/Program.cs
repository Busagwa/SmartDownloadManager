using System.Buffers.Binary;
using System.Text.Json;

namespace NovaDM.NativeHost;

internal static class Program
{
    public static async Task<int> Main()
    {
        try
        {
            await RunAsync(Console.OpenStandardInput(), Console.OpenStandardOutput(), CancellationToken.None);
            return 0;
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
        catch (InvalidDataException ex)
        {
            await Console.Error.WriteLineAsync(ex.Message);
            return 2;
        }
        catch (IOException ex)
        {
            await Console.Error.WriteLineAsync(ex.Message);
            return 3;
        }
    }

    private static async Task RunAsync(Stream input, Stream output, CancellationToken cancellationToken)
    {
        var bridge = new NovaDmBridge();
        while (true)
        {
            byte[]? frame = await ReadFrameAsync(input, cancellationToken);
            if (frame is null) return;

            NativeMessageResponse response = await CreateResponseAsync(bridge, frame, cancellationToken);
            await WriteFrameAsync(output, response, cancellationToken);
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

            return await bridge.HandleAsync(request, cancellationToken);
        }
        catch (JsonException ex)
        {
            return NativeMessageResponse.Failed(
                request?.RequestId ?? Guid.NewGuid(),
                "invalid_json",
                ex.Message);
        }
        catch (InvalidDataException ex)
        {
            return NativeMessageResponse.Failed(
                request?.RequestId ?? Guid.NewGuid(),
                "invalid_request",
                ex.Message);
        }
        catch (TimeoutException)
        {
            return NativeMessageResponse.Failed(
                request?.RequestId ?? Guid.NewGuid(),
                "desktop_timeout",
                "NovaDM did not respond within the allowed time.");
        }
        catch (IOException)
        {
            return NativeMessageResponse.Failed(
                request?.RequestId ?? Guid.NewGuid(),
                "desktop_unavailable",
                "NovaDM is not available.");
        }
        catch (Exception)
        {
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
        byte[] header = new byte[sizeof(int)];
        int firstByte = await input.ReadAsync(header.AsMemory(0, 1), cancellationToken);
        if (firstByte == 0) return null;

        await ReadExactlyAsync(input, header.AsMemory(1), cancellationToken);
        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length <= 0 || length > NativeMessageProtocol.MaximumMessageBytes)
            throw new InvalidDataException("The native messaging frame size is invalid.");

        byte[] payload = new byte[length];
        await ReadExactlyAsync(input, payload, cancellationToken);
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

        byte[] header = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
        await output.WriteAsync(header, cancellationToken);
        await output.WriteAsync(payload, cancellationToken);
        await output.FlushAsync(cancellationToken);
    }

    private static async ValueTask ReadExactlyAsync(
        Stream input,
        Memory<byte> buffer,
        CancellationToken cancellationToken)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int read = await input.ReadAsync(buffer[offset..], cancellationToken);
            if (read == 0)
                throw new EndOfStreamException("The native messaging stream ended before the complete frame was received.");
            offset += read;
        }
    }
}
