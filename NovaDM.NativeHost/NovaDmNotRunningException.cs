namespace NovaDM.NativeHost;

/// <summary>
/// The desktop app is not reachable and could not be started. Distinct from a timeout, because the user can
/// act on it: open NovaDM and the next click works.
/// </summary>
internal sealed class NovaDmNotRunningException : Exception
{
    public NovaDmNotRunningException(string message, string detail)
        : base(message + " (" + detail + ")")
    {
        Detail = detail;
    }

    public string Detail { get; }
}