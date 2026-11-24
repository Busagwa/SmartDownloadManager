using System.Text.Json;

namespace NovaDM.IPC;

public sealed class PipeRequestDispatcher
{
    private readonly IpcApplicationBridge _bridge;

    public PipeRequestDispatcher(IpcApplicationBridge bridge)
    {
        _bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
    }

    public async ValueTask<ReadOnlyMemory<byte>> DispatchAsync(
        ReadOnlyMemory<byte> requestBytes,
        CancellationToken cancellationToken = default)
    {
        PipeRequest? request = null;
        try
        {
            request = PipeMessageSerializer.DeserializeRequest(requestBytes.Span);
            PipeResponse response = await DispatchRequestAsync(request, cancellationToken).ConfigureAwait(false);
            return PipeMessageSerializer.SerializeResponse(response);
        }
        catch (System.IO.InvalidDataException ex)
        {
            return PipeMessageSerializer.SerializeResponse(
                PipeResponse.Failed(request?.RequestId ?? Guid.Empty, "invalid_request", ex.Message));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return PipeMessageSerializer.SerializeResponse(
                PipeResponse.Failed(request?.RequestId ?? Guid.Empty, "request_failed", "The IPC request could not be completed."));
        }
    }

    private async ValueTask<PipeResponse> DispatchRequestAsync(
        PipeRequest request,
        CancellationToken cancellationToken)
    {
        switch (request.MessageType)
        {
            case PipeMessageType.Activate:
                await _bridge.ActivateAsync(cancellationToken).ConfigureAwait(false);
                return PipeResponse.Succeeded(request.RequestId);

            case PipeMessageType.Health:
                bool ready = await _bridge.IsReadyAsync(cancellationToken).ConfigureAwait(false);
                return PipeResponse.Succeeded(request.RequestId, new HealthResponsePayload { Ready = ready });

            case PipeMessageType.AddUrl:
                AddUrlPayload payload = DeserializeAddUrlPayload(request.Payload);
                await _bridge.AddUrlAsync(payload, cancellationToken).ConfigureAwait(false);
                return PipeResponse.Succeeded(request.RequestId);

            default:
                return PipeResponse.Failed(request.RequestId, "unsupported_message", "The IPC message type is not supported.");
        }
    }

    private static AddUrlPayload DeserializeAddUrlPayload(object? payload)
    {
        if (payload is not JsonElement element || element.ValueKind != JsonValueKind.Object)
            throw new System.IO.InvalidDataException("The AddUrl payload is invalid.");

        AddUrlPayload? result;
        try
        {
            result = element.Deserialize<AddUrlPayload>();
        }
        catch (JsonException ex)
        {
            throw new System.IO.InvalidDataException("The AddUrl payload is invalid.", ex);
        }

        if (result is null || string.IsNullOrWhiteSpace(result.Url))
            throw new System.IO.InvalidDataException("The AddUrl payload must contain a URL.");
        if (result.Url.Length > PipeNames.MaximumUrlLength)
            throw new System.IO.InvalidDataException("The AddUrl URL exceeds the maximum length.");
        if (!Uri.TryCreate(result.Url, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new System.IO.InvalidDataException("The AddUrl URL must be an HTTP or HTTPS URL.");

        return result;
    }
}
