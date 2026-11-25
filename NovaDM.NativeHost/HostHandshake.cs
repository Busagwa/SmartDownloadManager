using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace NovaDM.NativeHost;

/// <summary>The result of launching the host in stdio mode and exchanging one Hello frame.</summary>
public sealed record HostHandshakeResult(bool Success, string Detail)
{
    public static HostHandshakeResult Failed(string detail) => new(false, detail);
    public static HostHandshakeResult Passed(string detail) => new(true, detail);
}

/// <summary>
/// Drives the published host exactly the way a browser does — spawn the process, write a
/// length-prefixed JSON frame to stdin, read a length-prefixed JSON frame from stdout — so
/// <c>--verify</c> can prove the executable launches and answers the protocol rather than only
/// proving that a file exists.
/// </summary>
public static class HostHandshake
{
    private const int LengthPrefixBytes = 4;
    private const int ProtocolVersion = 1;
    private const int MaximumFrameBytes = 1024 * 1024;

    public static async Task<HostHandshakeResult> RunAsync(
        string hostExecutablePath,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(hostExecutablePath))
            return HostHandshakeResult.Failed("No host executable path was supplied.");
        if (!File.Exists(hostExecutablePath))
            return HostHandshakeResult.Failed($"The host executable does not exist: {hostExecutablePath}");

        var startInfo = new ProcessStartInfo(hostExecutablePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);
        CancellationToken token = timeoutSource.Token;

        using var process = new Process { StartInfo = startInfo };

        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            return HostHandshakeResult.Failed($"The host executable could not be started: {ex.Message}");
        }

        try
        {
            // Drain stderr so a chatty host can never block on a full pipe.
            Task<string> errorTask = process.StandardError.ReadToEndAsync(CancellationToken.None);

            Guid requestId = Guid.NewGuid();
            byte[] requestFrame = JsonSerializer.SerializeToUtf8Bytes(new
            {
                protocolVersion = ProtocolVersion,
                requestId,
                messageType = "Hello",
                payload = new { }
            });

            Stream input = process.StandardInput.BaseStream;
            Stream output = process.StandardOutput.BaseStream;

            await WriteFrameAsync(input, requestFrame, token).ConfigureAwait(false);
            await input.FlushAsync(token).ConfigureAwait(false);

            byte[] responseFrame = await ReadFrameAsync(output, token).ConfigureAwait(false);

            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(responseFrame);
            }
            catch (JsonException ex)
            {
                return HostHandshakeResult.Failed($"The host replied with invalid JSON: {ex.Message}");
            }

            using (document)
            {
                JsonElement root = document.RootElement;

                if (!root.TryGetProperty("success", out JsonElement successElement) ||
                    successElement.ValueKind != JsonValueKind.True)
                {
                    string detail = root.TryGetProperty("errorMessage", out JsonElement message) && message.ValueKind == JsonValueKind.String
                        ? message.GetString() ?? "unknown error"
                        : "the Hello request was not accepted";
                    return HostHandshakeResult.Failed($"The host answered Hello with a failure: {detail}");
                }

                if (root.TryGetProperty("requestId", out JsonElement idElement) &&
                    idElement.ValueKind == JsonValueKind.String &&
                    Guid.TryParse(idElement.GetString(), out Guid echoed) &&
                    echoed != requestId)
                {
                    return HostHandshakeResult.Failed(
                        $"The host replied with request id {echoed} instead of {requestId}.");
                }
            }

            // Closing stdin is the documented shutdown signal; the host must exit on its own.
            process.StandardInput.Close();

            using var exitTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            exitTimeout.CancelAfter(TimeSpan.FromSeconds(5));
            try
            {
                await process.WaitForExitAsync(exitTimeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return HostHandshakeResult.Failed("The host did not exit after its standard input was closed.");
            }

            string errorText = string.Empty;
            try
            {
                errorText = (await errorTask.WaitAsync(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false)).Trim();
            }
            catch (TimeoutException)
            {
                // Diagnostics only.
            }

            if (process.ExitCode != 0)
            {
                string suffix = string.IsNullOrEmpty(errorText) ? string.Empty : $" ({errorText})";
                return HostHandshakeResult.Failed($"The host exited with code {process.ExitCode}.{suffix}");
            }

            return HostHandshakeResult.Passed("Hello accepted, request id echoed, clean exit after stdin closed.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return HostHandshakeResult.Failed($"The host did not answer within {timeout.TotalSeconds:0.#} seconds.");
        }
        catch (EndOfStreamException)
        {
            return HostHandshakeResult.Failed("The host closed its output before sending a reply.");
        }
        catch (IOException ex)
        {
            return HostHandshakeResult.Failed($"The host pipe failed: {ex.Message}");
        }
        finally
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit(2000);
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
            {
                // The process already exited.
            }
        }
    }

    private static async Task WriteFrameAsync(Stream stream, ReadOnlyMemory<byte> payload, CancellationToken token)
    {
        if (payload.Length == 0 || payload.Length > MaximumFrameBytes)
            throw new InvalidDataException("The handshake request size is invalid.");

        byte[] header = new byte[LengthPrefixBytes];
        BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
        await stream.WriteAsync(header, token).ConfigureAwait(false);
        await stream.WriteAsync(payload, token).ConfigureAwait(false);
    }

    private static async Task<byte[]> ReadFrameAsync(Stream stream, CancellationToken token)
    {
        byte[] header = new byte[LengthPrefixBytes];
        await ReadExactlyAsync(stream, header, token).ConfigureAwait(false);

        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length <= 0 || length > MaximumFrameBytes)
            throw new InvalidDataException($"The host replied with an invalid frame length ({length}).");

        byte[] payload = new byte[length];
        await ReadExactlyAsync(stream, payload, token).ConfigureAwait(false);
        return payload;
    }

    private static async Task ReadExactlyAsync(Stream stream, Memory<byte> buffer, CancellationToken token)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer[offset..], token).ConfigureAwait(false);
            if (read == 0)
                throw new EndOfStreamException("The host stream ended before the frame was complete.");
            offset += read;
        }
    }
}
