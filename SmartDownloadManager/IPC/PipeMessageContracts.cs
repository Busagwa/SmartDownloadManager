namespace NovaDM.IPC;

public enum PipeMessageType
{
    Activate,
    Health,
    AddUrl,

    /// <summary>
    /// Ask the app to show its floating "download this video" prompt for a page the browser reported.
    /// Unlike AddUrl this never opens a modal dialog and returns immediately, so it is safe to call
    /// from a content script on every click.
    /// </summary>
    PromptUrl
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

/// <summary>A page or media URL the browser wants the user to be offered. Browser-supplied context is optional.</summary>
public sealed class PromptUrlPayload
{
    public string Url { get; init; } = "";
    public string? Referer { get; init; }
    public string? UserAgent { get; init; }
    public string? Cookie { get; init; }
}
