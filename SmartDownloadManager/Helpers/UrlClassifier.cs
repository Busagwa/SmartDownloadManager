using System.IO;
namespace NovaDM.Helpers;

public enum UrlKind { Invalid, DirectFile, MediaStream, MediaPage, Unknown }

public static class UrlClassifier
{
    private static readonly HashSet<string> DirectExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".rar", ".7z", ".tar", ".gz", ".bz2", ".xz", ".iso", ".img", ".bin", ".dat",
        ".exe", ".msi", ".msix", ".dmg", ".apk",
        ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt", ".csv", ".epub",
        ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".flv", ".webm", ".m4v", ".mpg", ".mpeg", ".3gp",
        ".mp3", ".flac", ".wav", ".aac", ".ogg", ".m4a", ".wma", ".opus"
    };

    private static readonly string[] MediaHosts =
    {
        "youtube.com", "youtu.be", "vimeo.com", "dailymotion.com", "twitch.tv", "tiktok.com",
        "instagram.com", "facebook.com", "fb.watch", "twitter.com", "x.com", "reddit.com",
        "bilibili.com", "soundcloud.com", "streamable.com", "rumble.com"
    };

    public static UrlKind Classify(string? text)
    {
        if (!Uri.TryCreate(text?.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return UrlKind.Invalid;

        string extension = Path.GetExtension(uri.AbsolutePath);
        if (extension.Equals(".m3u8", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".mpd", StringComparison.OrdinalIgnoreCase))
            return UrlKind.MediaStream;

        string host = uri.Host.ToLowerInvariant();
        foreach (var mediaHost in MediaHosts)
            if (host == mediaHost || host.EndsWith("." + mediaHost, StringComparison.Ordinal))
                return UrlKind.MediaPage;

        return DirectExtensions.Contains(extension) ? UrlKind.DirectFile : UrlKind.Unknown;
    }
}