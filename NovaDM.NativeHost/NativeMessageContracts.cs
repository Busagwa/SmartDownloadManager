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
    AddUrl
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

        if (request.MessageType == NativeMessageType.AddUrl)
        {
            if (request.Payload is not JsonElement payload || payload.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("The AddUrl payload is required.");

            NativeAddUrlPayload? addUrl = payload.Deserialize<NativeAddUrlPayload>(NativeMessageProtocol.JsonOptions);
            if (addUrl is null || string.IsNullOrWhiteSpace(addUrl.Url))
                throw new InvalidDataException("The AddUrl payload must contain a URL.");
            if (addUrl.Url.Length > NativeMessageProtocol.MaximumUrlLength)
                throw new InvalidDataException("The AddUrl URL exceeds the maximum length.");
            if (!Uri.TryCreate(addUrl.Url, UriKind.Absolute, out Uri? uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                throw new InvalidDataException("The AddUrl URL must be an HTTP or HTTPS URL.");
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
}
