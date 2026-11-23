namespace NovaDM.IPC;

public enum PipeMessageType
{
    Activate,
    Health,
    AddUrl
}

public sealed class PipeRequest
{
    public int ProtocolVersion { get; init; } = PipeNames.ProtocolVersion;
    public Guid RequestId { get; init; } = Guid.NewGuid();
    public PipeMessageType MessageType { get; init; }
    public object? Payload { get; init; }
}

public sealed class PipeResponse
{
    public int ProtocolVersion { get; init; } = PipeNames.ProtocolVersion;
    public Guid RequestId { get; init; }
    public bool Success { get; init; }
    public string? ErrorCode { get; init; }
    public string? ErrorMessage { get; init; }
    public object? Payload { get; init; }

    public static PipeResponse Succeeded(Guid requestId, object? payload = null) => new()
    {
        RequestId = requestId,
        Success = true,
        Payload = payload
    };

    public static PipeResponse Failed(Guid requestId, string errorCode, string errorMessage) => new()
    {
        RequestId = requestId,
        Success = false,
        ErrorCode = errorCode,
        ErrorMessage = errorMessage
    };
}

public sealed class ActivatePayload
{
}

public sealed class HealthPayload
{
}

public sealed class HealthResponsePayload
{
    public bool Ready { get; init; }
}

public sealed class AddUrlPayload
{
    public string Url { get; init; } = "";
    public bool StartImmediately { get; init; } = true;
}
