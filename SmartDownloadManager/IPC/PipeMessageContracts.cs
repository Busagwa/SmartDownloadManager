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
    PromptUrl,

    /// <summary>
    /// Start a download immediately, with no dialog and no prompt. Used when the user clicked a real
    /// download button in the browser: they already said "down my file", so asking again is noise.
    /// The reply is sent before the transfer begins.
    /// </summary>
    Download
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

/// <summary>A URL the browser wants downloaded right now, with the page context that authorizes it.</summary>
public sealed class DownloadUrlPayload
{
    public string Url { get; init; } = "";
    public string? Referer { get; init; }
    public string? UserAgent { get; init; }
    public string? Cookie { get; init; }
}
