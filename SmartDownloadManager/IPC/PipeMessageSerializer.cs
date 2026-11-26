using System.Text;
using System.Text.Json;

namespace NovaDM.IPC;

public static class PipeMessageSerializer
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };

    /// <summary>
    /// The options every payload must be deserialized with. Payload classes are deserialized from a
    /// <see cref="System.Text.Json.JsonElement"/> on the receiving side, and using the default options
    /// there silently drops every camelCase property (the wire format is Web/camelCase), which leaves
    /// payload objects with their initializer values.
    /// </summary>
    internal static JsonSerializerOptions SerializerOptions => Options;

    public static byte[] SerializeRequest(PipeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Serialize(request);
    }

    public static byte[] SerializeResponse(PipeResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        return Serialize(response);
    }

    public static PipeRequest DeserializeRequest(ReadOnlySpan<byte> utf8Json)
    {
        var request = Deserialize<PipeRequest>(utf8Json);
        ValidateRequest(request);
        return request;
    }

    public static PipeResponse DeserializeResponse(ReadOnlySpan<byte> utf8Json)
    {
        var response = Deserialize<PipeResponse>(utf8Json);
        ValidateResponse(response);
        return response;
    }

    public static string SerializeRequestToJson(PipeRequest request) =>
        Encoding.UTF8.GetString(SerializeRequest(request));

    private static byte[] Serialize<T>(T value)
    {
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(value, Options);
        if (data.Length > PipeNames.MaximumMessageBytes)
            throw new System.IO.InvalidDataException("The IPC message exceeds the maximum size.");
        return data;
    }

    private static T Deserialize<T>(ReadOnlySpan<byte> utf8Json)
    {
        if (utf8Json.Length == 0)
            throw new System.IO.InvalidDataException("The IPC message is empty.");
        if (utf8Json.Length > PipeNames.MaximumMessageBytes)
            throw new System.IO.InvalidDataException("The IPC message exceeds the maximum size.");

        try
        {
            return JsonSerializer.Deserialize<T>(utf8Json, Options)
                ?? throw new System.IO.InvalidDataException("The IPC message payload is empty.");
        }
        catch (JsonException ex)
        {
            throw new System.IO.InvalidDataException("The IPC message is not valid JSON.", ex);
        }
    }

    private static void ValidateRequest(PipeRequest request)
    {
        if (request.ProtocolVersion != PipeNames.ProtocolVersion)
            throw new System.IO.InvalidDataException("The IPC protocol version is not supported.");
        if (request.RequestId == Guid.Empty)
            throw new System.IO.InvalidDataException("The IPC request ID is required.");
        if (!Enum.IsDefined(request.MessageType))
            throw new System.IO.InvalidDataException("The IPC message type is not supported.");

        if (request.MessageType == PipeMessageType.AddUrl && request.Payload is null)
            throw new System.IO.InvalidDataException("The AddUrl payload is required.");
        if (request.MessageType == PipeMessageType.PromptUrl && request.Payload is null)
            throw new System.IO.InvalidDataException("The PromptUrl payload is required.");
    }

    private static void ValidateResponse(PipeResponse response)
    {
        if (response.ProtocolVersion != PipeNames.ProtocolVersion)
            throw new System.IO.InvalidDataException("The IPC protocol version is not supported.");
        if (response.RequestId == Guid.Empty)
            throw new System.IO.InvalidDataException("The IPC response ID is required.");
        if (response.Success && response.ErrorCode is not null)
            throw new System.IO.InvalidDataException("A successful IPC response cannot contain an error code.");
        if (!response.Success && string.IsNullOrWhiteSpace(response.ErrorCode))
            throw new System.IO.InvalidDataException("A failed IPC response must contain an error code.");
    }
}
