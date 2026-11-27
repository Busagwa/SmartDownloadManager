namespace NovaDM.IPC;

public sealed class IpcApplicationBridge
{
    private readonly Func<CancellationToken, ValueTask> _activateAsync;
    private readonly Func<CancellationToken, ValueTask<bool>> _isReadyAsync;
    private readonly Func<AddUrlPayload, CancellationToken, ValueTask> _addUrlAsync;
    private readonly Func<PromptUrlPayload, CancellationToken, ValueTask> _promptUrlAsync;
    private readonly Func<DownloadUrlPayload, CancellationToken, ValueTask> _downloadUrlAsync;

    public IpcApplicationBridge(
        Func<CancellationToken, ValueTask> activateAsync,
        Func<CancellationToken, ValueTask<bool>> isReadyAsync,
        Func<AddUrlPayload, CancellationToken, ValueTask> addUrlAsync,
        Func<PromptUrlPayload, CancellationToken, ValueTask> promptUrlAsync,
        Func<DownloadUrlPayload, CancellationToken, ValueTask> downloadUrlAsync)
    {
        _activateAsync = activateAsync ?? throw new ArgumentNullException(nameof(activateAsync));
        _isReadyAsync = isReadyAsync ?? throw new ArgumentNullException(nameof(isReadyAsync));
        _addUrlAsync = addUrlAsync ?? throw new ArgumentNullException(nameof(addUrlAsync));
        _promptUrlAsync = promptUrlAsync ?? throw new ArgumentNullException(nameof(promptUrlAsync));
        _downloadUrlAsync = downloadUrlAsync ?? throw new ArgumentNullException(nameof(downloadUrlAsync));
    }

    public ValueTask ActivateAsync(CancellationToken cancellationToken) =>
        _activateAsync(cancellationToken);

    public ValueTask<bool> IsReadyAsync(CancellationToken cancellationToken) =>
        _isReadyAsync(cancellationToken);

    public ValueTask AddUrlAsync(AddUrlPayload payload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(payload);
        return _addUrlAsync(payload, cancellationToken);
    }

    /// <summary>
    /// Shows the floating prompt for a browser-reported link. Must return without waiting for the
    /// probe, so the pipe reply stays fast enough for a content-script click.
    /// </summary>
    public ValueTask PromptUrlAsync(PromptUrlPayload payload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(payload);
        return _promptUrlAsync(payload, cancellationToken);
    }

    /// <summary>
    /// Starts a browser download with no dialog and no prompt: the user already clicked a download
    /// button. Must also return immediately - the transfer begins after the reply.
    /// </summary>
    public ValueTask DownloadUrlAsync(DownloadUrlPayload payload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(payload);
        return _downloadUrlAsync(payload, cancellationToken);
    }
}
