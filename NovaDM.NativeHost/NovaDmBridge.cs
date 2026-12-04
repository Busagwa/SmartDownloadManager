using System.Text.Json;
using NovaDM.IPC;

namespace NovaDM.NativeHost;

internal sealed class NovaDmBridge
{
    private static readonly TimeSpan PipeTimeout = TimeSpan.FromSeconds(2);

    /// <summary>How long to wait for a freshly started app to open its IPC pipe.</summary>
    private static readonly TimeSpan AppStartTimeout = TimeSpan.FromSeconds(14);

    public async Task<NativeMessageResponse> HandleAsync(
        NativeMessageRequest request,
        CancellationToken cancellationToken)
    {
        NativeMessageValidation.ValidateRequest(request);

        if (request.MessageType == NativeMessageType.Hello)
        {
            JsonElement helloPayload = JsonSerializer.SerializeToElement(
                new { protocolVersion = NativeMessageProtocol.CurrentVersion },
                NativeMessageProtocol.JsonOptions);
            return NativeMessageResponse.Succeeded(request.RequestId, helloPayload);
        }

        PipeRequest pipeRequest = CreatePipeRequest(request);
        byte[] serializedRequest = PipeMessageSerializer.SerializeRequest(pipeRequest);

        byte[] responseBytes;
        try
        {
            responseBytes = await new NamedPipeClient().SendAsync(serializedRequest, PipeTimeout, cancellationToken);
        }
        catch (TimeoutException)
        {
            // Nothing is listening: almost always "the app is closed". Start it and wait for the pipe
            // instead of returning an error code the user cannot act on.
            if (!ApplicationLauncher.TryStart(out string detail))
                throw new NovaDmNotRunningException("NovaDM is not running and could not be started.", detail);

            responseBytes = await SendWithStartupRetryAsync(serializedRequest, cancellationToken);
        }
        PipeResponse pipeResponse = PipeMessageSerializer.DeserializeResponse(responseBytes);

        if (pipeResponse.RequestId != pipeRequest.RequestId)
            throw new InvalidDataException("The NovaDM response ID did not match the request.");

        JsonElement? payload = pipeResponse.Payload is null
            ? null
            : JsonSerializer.SerializeToElement(pipeResponse.Payload, NativeMessageProtocol.JsonOptions);

        return pipeResponse.Success
            ? NativeMessageResponse.Succeeded(request.RequestId, payload)
            : NativeMessageResponse.Failed(
                request.RequestId,
                pipeResponse.ErrorCode ?? "request_failed",
                pipeResponse.ErrorMessage ?? "NovaDM could not complete the request.");
    }

    /// <summary>
    /// Sends the request repeatedly while the app boots. A cold start has to load WPF, open SQLite and start
    /// the pipe server, so the first attempts legitimately fail.
    /// </summary>
    private static async Task<byte[]> SendWithStartupRetryAsync(byte[] request, CancellationToken cancellationToken)
    {
        DateTime deadline = DateTime.UtcNow + AppStartTimeout;
        TimeSpan lastWait = TimeSpan.FromMilliseconds(400);

        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(lastWait, cancellationToken).ConfigureAwait(false);
            try
            {
                return await new NamedPipeClient().SendAsync(request, PipeTimeout, cancellationToken);
            }
            catch (TimeoutException)
            {
                lastWait = TimeSpan.FromMilliseconds(Math.Min(1500, lastWait.TotalMilliseconds * 1.6));
            }
        }

        throw new NovaDmNotRunningException(
            "NovaDM was started but did not become ready in time.",
            $"waited {AppStartTimeout.TotalSeconds:0} s for the IPC pipe");
    }

    private static PipeRequest CreatePipeRequest(NativeMessageRequest request)
    {
        return request.MessageType switch
        {
            NativeMessageType.Health => new PipeRequest
            {
                MessageType = PipeMessageType.Health,
                Payload = new HealthPayload()
            },
            NativeMessageType.Activate => new PipeRequest
            {
                MessageType = PipeMessageType.Activate,
                Payload = new ActivatePayload()
            },
            NativeMessageType.AddUrl => new PipeRequest
            {
                MessageType = PipeMessageType.AddUrl,
                Payload = DeserializeAddUrlPayload(request.Payload)
            },
            NativeMessageType.Prompt => new PipeRequest
            {
                MessageType = PipeMessageType.PromptUrl,
                Payload = DeserializePromptPayload(request.Payload)
            },
            NativeMessageType.Download => new PipeRequest
            {
                MessageType = PipeMessageType.Download,
                Payload = DeserializeDownloadPayload(request.Payload)
            },
            _ => throw new InvalidDataException("The native messaging type is not supported.")
        };
    }

    private static PromptUrlPayload DeserializePromptPayload(JsonElement? payload)
    {
        if (payload is not JsonElement element || element.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("The Prompt payload is required.");

        return element.Deserialize<NativePromptPayload>(NativeMessageProtocol.JsonOptions) is { } nativePayload
            ? new PromptUrlPayload
            {
                Url = nativePayload.Url,
                Referer = nativePayload.Referer,
                UserAgent = nativePayload.UserAgent,
                Cookie = nativePayload.Cookie
            }
            : throw new InvalidDataException("The Prompt payload is invalid.");
    }

    private static DownloadUrlPayload DeserializeDownloadPayload(JsonElement? payload)
    {
        if (payload is not JsonElement element || element.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("The Download payload is required.");

        return element.Deserialize<NativePromptPayload>(NativeMessageProtocol.JsonOptions) is { } nativePayload
            ? new DownloadUrlPayload
            {
                Url = nativePayload.Url,
                Referer = nativePayload.Referer,
                UserAgent = nativePayload.UserAgent,
                Cookie = nativePayload.Cookie
            }
            : throw new InvalidDataException("The Download payload is invalid.");
    }

    private static AddUrlPayload DeserializeAddUrlPayload(JsonElement? payload)    {
        if (payload is not JsonElement element || element.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("The AddUrl payload is required.");

        return element.Deserialize<NativeAddUrlPayload>(NativeMessageProtocol.JsonOptions) is { } nativePayload
            ? new AddUrlPayload
            {
                Url = nativePayload.Url,
                StartImmediately = nativePayload.StartImmediately
            }
            : throw new InvalidDataException("The AddUrl payload is invalid.");
    }
}
