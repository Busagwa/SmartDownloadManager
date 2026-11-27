using System.Text.Json;
using System.Text.Json.Serialization;

namespace NovaDM.NativeHost;

public static class NativeMessageProtocol
{
    public const int CurrentVersion = 1;
    public const int MaximumMessageBytes = 1 * 1024 * 1024;
    public const int MaximumUrlLength = 8192;
    public const int MaximumTextLength = 4096;

    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() }
    };
}

public enum NativeMessageType
{
    Hello,
    Health,
    Activate,
    AddUrl,

    /// <summary>
    /// Asks the app to show its floating "download this video" prompt for a page or media URL.
    /// Used by the in-page overlay button; answered immediately.
    /// </summary>
    Prompt,

    /// <summary>
    /// Starts a download immediately with no prompt. Used when the user clicked a real download
    /// button and the browser already gave up its own copy.
    /// </summary>
    Download
}

public sealed class NativeMessageRequest
{
    public int ProtocolVersion { get; init; } = NativeMessageProtocol.CurrentVersion;
    public Guid RequestId { get; init; } = Guid.NewGuid();
    public NativeMessageType MessageType { get; init; }
    public JsonElement? Payload { get; init; }
}

public sealed class NativeMessageResponse
{
    public int ProtocolVersion { get; init; } = NativeMessageProtocol.CurrentVersion;
    public Guid RequestId { get; init; }
    public bool Success { get; init; }
    public string? ErrorCode { get; init; }
    public string? ErrorMessage { get; init; }
    public JsonElement? Payload { get; init; }

    public static NativeMessageResponse Succeeded(Guid requestId, JsonElement? payload = null) => new()
    {
        RequestId = requestId,
        Success = true,
        Payload = payload
    };

    public static NativeMessageResponse Failed(Guid requestId, string errorCode, string errorMessage) => new()
    {
        RequestId = requestId,
        Success = false,
        ErrorCode = errorCode,
        ErrorMessage = errorMessage
    };
}

public sealed class NativeAddUrlPayload
{
    public string Url { get; init; } = string.Empty;
    public bool StartImmediately { get; init; } = true;
}

public sealed class NativePromptPayload
{
    public string Url { get; init; } = string.Empty;
    public string? Referer { get; init; }
    public string? UserAgent { get; init; }
    public string? Cookie { get; init; }
}

public sealed class NativeHealthPayload
{
    public bool Ready { get; init; }
}

public static class NativeMessageValidation
{
    public static void ValidateRequest(NativeMessageRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.ProtocolVersion != NativeMessageProtocol.CurrentVersion)
            throw new InvalidDataException("The native messaging protocol version is not supported.");
        if (request.RequestId == Guid.Empty)
            throw new InvalidDataException("The native messaging request ID is required.");
        if (!Enum.IsDefined(request.MessageType))
            throw new InvalidDataException("The native messaging type is not supported.");

        switch (request.MessageType)
        {
            case NativeMessageType.AddUrl:
            {
                NativeAddUrlPayload? addUrl = ReadPayload<NativeAddUrlPayload>(request.Payload, "AddUrl");
                if (addUrl is null || string.IsNullOrWhiteSpace(addUrl.Url))
                    throw new InvalidDataException("The AddUrl payload must contain a URL.");

                EnsureHttpUrl(addUrl.Url, "AddUrl");
                break;
            }

            case NativeMessageType.Prompt:
            {
                NativePromptPayload? prompt = ReadPayload<NativePromptPayload>(request.Payload, "Prompt");
                if (prompt is null || string.IsNullOrWhiteSpace(prompt.Url))
                    throw new InvalidDataException("The Prompt payload must contain a URL.");

                EnsureHttpUrl(prompt.Url, "Prompt");
                EnsureBounded(prompt.Referer, "Prompt referer");
                EnsureBounded(prompt.UserAgent, "Prompt user agent");
                EnsureBounded(prompt.Cookie, "Prompt cookie");
                break;
            }
        }
    }

    public static void ValidateResponse(NativeMessageResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);

        if (response.ProtocolVersion != NativeMessageProtocol.CurrentVersion)
            throw new InvalidDataException("The native messaging protocol version is not supported.");
        if (response.RequestId == Guid.Empty)
            throw new InvalidDataException("The native messaging response ID is required.");
        if (response.Success && response.ErrorCode is not null)
            throw new InvalidDataException("A successful response cannot contain an error code.");
        if (!response.Success && string.IsNullOrWhiteSpace(response.ErrorCode))
            throw new InvalidDataException("A failed response must contain an error code.");
    }

    private static T? ReadPayload<T>(JsonElement? payload, string payloadName) where T : class
    {
        if (payload is not JsonElement element || element.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"The {payloadName} payload is required.");

        try
        {
            return element.Deserialize<T>(NativeMessageProtocol.JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"The {payloadName} payload is invalid.", ex);
        }
    }

    private static void EnsureHttpUrl(string url, string payloadName)
    {
        if (url.Length > NativeMessageProtocol.MaximumUrlLength)
            throw new InvalidDataException($"The {payloadName} URL exceeds the maximum length.");
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new InvalidDataException($"The {payloadName} URL must be an HTTP or HTTPS URL.");
    }

    private static void EnsureBounded(string? value, string fieldName)
    {
        if (value is not null && value.Length > NativeMessageProtocol.MaximumTextLength)
            throw new InvalidDataException($"The {fieldName} exceeds the maximum length.");
    }
}
