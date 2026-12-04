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
        catch (Exception ex)
        {
            // The reply stays generic (it may reach a web page), but the log gets the detail.
            NovaDM.Services.AppLog.Error(
                $"IPC {request?.MessageType.ToString() ?? "unknown"} failed.",
                ex);

            // These exception types carry a message written for the person, not for a log: the media probe
            // ("yt-dlp could not read this link: ..."), "that link is a web page, not a file", and the HTTP
            // status explanations. Those are safe to pass on - they describe the user's own request and
            // reveal nothing about the machine. Everything else stays generic.
            string reason = ex switch
            {
                NovaDM.Engine.NotAFileException => ex.Message,
                NovaDM.Engine.DownloadHttpException => ex.Message,
                NovaDM.Media.MediaToolException => Trim(ex.Message, 300),
                NovaDM.Engine.DuplicateDownloadException => ex.Message,
                _ => "The IPC request could not be completed."
            };

            return PipeMessageSerializer.SerializeResponse(
                PipeResponse.Failed(request?.RequestId ?? Guid.Empty, "request_failed", reason));
        }
    }

    private static string Trim(string message, int max)
    {
        string single = message.Replace("\r", " ").Replace("\n", " ").Trim();
        return single.Length <= max ? single : single.Substring(0, max) + "...";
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

            case PipeMessageType.PromptUrl:
                PromptUrlPayload prompt = DeserializePromptUrlPayload(request.Payload);
                await _bridge.PromptUrlAsync(prompt, cancellationToken).ConfigureAwait(false);
                return PipeResponse.Succeeded(request.RequestId);

            case PipeMessageType.Download:
                DownloadUrlPayload download = DeserializeDownloadPayload(request.Payload);
                await _bridge.DownloadUrlAsync(download, cancellationToken).ConfigureAwait(false);
                return PipeResponse.Succeeded(request.RequestId);

            default:
                return PipeResponse.Failed(request.RequestId, "unsupported_message", "The IPC message type is not supported.");
        }
    }

    private static AddUrlPayload DeserializeAddUrlPayload(object? payload)    {
        AddUrlPayload? result = DeserializePayload<AddUrlPayload>(payload, "AddUrl");
        if (result is null || string.IsNullOrWhiteSpace(result.Url))
            throw new System.IO.InvalidDataException("The AddUrl payload must contain a URL.");

        EnsureHttpUrl(result.Url, "AddUrl");
        return result;
    }

    private static PromptUrlPayload DeserializePromptUrlPayload(object? payload)
    {
        PromptUrlPayload? result = DeserializePayload<PromptUrlPayload>(payload, "PromptUrl");
        if (result is null || string.IsNullOrWhiteSpace(result.Url))
            throw new System.IO.InvalidDataException("The PromptUrl payload must contain a URL.");

        EnsureHttpUrl(result.Url, "PromptUrl");
        EnsureBounded(result.Referer, PipeNames.MaximumUrlLength, "PromptUrl referer");
        EnsureBounded(result.UserAgent, PipeNames.MaximumHeaderLength, "PromptUrl user agent");
        EnsureBounded(result.Cookie, PipeNames.MaximumHeaderLength, "PromptUrl cookie");

        return result;
    }

    private static DownloadUrlPayload DeserializeDownloadPayload(object? payload)
    {
        DownloadUrlPayload? result = DeserializePayload<DownloadUrlPayload>(payload, "Download");
        if (result is null || string.IsNullOrWhiteSpace(result.Url))
            throw new System.IO.InvalidDataException("The Download payload must contain a URL.");

        EnsureHttpUrl(result.Url, "Download");
        EnsureBounded(result.Referer, PipeNames.MaximumUrlLength, "Download referer");
        EnsureBounded(result.UserAgent, PipeNames.MaximumHeaderLength, "Download user agent");
        EnsureBounded(result.Cookie, PipeNames.MaximumHeaderLength, "Download cookie");

        return result;
    }

    private static T? DeserializePayload<T>(object? payload, string payloadName) where T : class
    {
        if (payload is not JsonElement element || element.ValueKind != JsonValueKind.Object)
            throw new System.IO.InvalidDataException($"The {payloadName} payload is invalid.");

        try
        {
            // Must use the wire options: the payload is camelCase, and the default options are
            // case-sensitive, which would leave every property at its initializer value.
            return element.Deserialize<T>(PipeMessageSerializer.SerializerOptions);
        }
        catch (JsonException ex)
        {
            throw new System.IO.InvalidDataException($"The {payloadName} payload is invalid.", ex);
        }
    }

    private static void EnsureHttpUrl(string url, string payloadName)
    {
        if (url.Length > PipeNames.MaximumUrlLength)
            throw new System.IO.InvalidDataException($"The {payloadName} URL exceeds the maximum length.");
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new System.IO.InvalidDataException($"The {payloadName} URL must be an HTTP or HTTPS URL.");
    }

    private static void EnsureBounded(string? value, int maximumLength, string fieldName)
    {
        if (value is not null && value.Length > maximumLength)
            throw new System.IO.InvalidDataException($"The {fieldName} exceeds the maximum length.");
    }
}
