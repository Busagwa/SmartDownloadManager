using System.Net;

namespace NovaDM.Engine;

/// <summary>
/// Proxy configuration for every outbound request.
///
/// The password is deliberately **not** persisted: it lives in memory for the session. That avoids inventing a
/// storage-encryption scheme for the settings table and means a copied downloads.db cannot leak a credential.
/// See docs/design/proxy-auth.md.
/// </summary>
public sealed class ProxyOptions
{
    public bool Enabled { get; init; }
    public string Url { get; init; } = "";
    public string? Username { get; init; }

    /// <summary>Session-only. Never written to the database.</summary>
    public string? Password { get; set; }

    public bool IsUsable => Enabled && TryGetUri(out _);

    public bool HasCredentials => !string.IsNullOrWhiteSpace(Username);

    public bool TryGetUri(out Uri uri)
    {
        uri = null!;
        if (string.IsNullOrWhiteSpace(Url)) return false;
        if (!Uri.TryCreate(Url.Trim(), UriKind.Absolute, out var parsed)) return false;
        if (parsed.Scheme is not ("http" or "https" or "socks5" or "socks4" or "socks4a")) return false;
        uri = parsed;
        return true;
    }

    /// <summary>
    /// The proxy URL with credentials embedded, for tools that only accept one string (yt-dlp --proxy).
    /// Percent-encoding matters: a password containing '@' or ':' would otherwise corrupt the URL.
    /// </summary>
    public string ToToolUrl()
    {
        if (!TryGetUri(out var uri)) return "";
        if (!HasCredentials) return uri.ToString();

        var builder = new UriBuilder(uri)
        {
            UserName = Uri.EscapeDataString(Username!),
            Password = Uri.EscapeDataString(Password ?? "")
        };
        return builder.Uri.ToString();
    }

    public IWebProxy? ToWebProxy()
    {
        if (!TryGetUri(out var uri)) return null;

        var proxy = new WebProxy(uri)
        {
            // Loopback must never be proxied: the app talks to its own IPC and to local test servers.
            BypassProxyOnLocal = true
        };

        if (HasCredentials)
            proxy.Credentials = new NetworkCredential(Username, Password ?? "");

        return proxy;
    }
}

/// <summary>
/// The proxy currently in effect, readable by the media layer so yt-dlp uses the same route as the engine
/// without the engine having to reach into Media.
/// </summary>
public static class ProxyRuntime
{
    private static ProxyOptions _current = new();

    public static ProxyOptions Current
    {
        get => _current;
        set
        {
            _current = value ?? new ProxyOptions();
            Changed?.Invoke(null, EventArgs.Empty);
        }
    }

    /// <summary>Raised when the proxy changes, so long-lived clients can rebuild.</summary>
    public static event EventHandler? Changed;
}
