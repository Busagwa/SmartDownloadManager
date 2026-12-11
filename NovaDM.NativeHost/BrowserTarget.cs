namespace NovaDM.NativeHost;

/// <summary>The browser products that consume a native messaging host manifest.</summary>
public enum BrowserTarget
{
    Chrome,
    Edge,
    Opera,
    Brave,
    Firefox
}

public static class BrowserTargets
{
    /// <summary>Chrome, Edge, Opera and Brave all use the Chromium manifest shape (allowed_origins).</summary>
    public static bool IsChromium(BrowserTarget target) =>
        target is BrowserTarget.Chrome or BrowserTarget.Edge or BrowserTarget.Opera or BrowserTarget.Brave;

    /// <summary>Stable lower-case name used on the command line and in manifest file names.</summary>
    public static string ToCliName(BrowserTarget target) => target switch
    {
        BrowserTarget.Chrome => "chrome",
        BrowserTarget.Edge => "edge",
        BrowserTarget.Opera => "opera",
        BrowserTarget.Brave => "brave",
        BrowserTarget.Firefox => "firefox",
        _ => throw new ArgumentOutOfRangeException(nameof(target), target, "Unknown browser target.")
    };

    public static bool TryParse(string? value, out BrowserTarget target)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case "chrome": target = BrowserTarget.Chrome; return true;
            case "edge": target = BrowserTarget.Edge; return true;
            case "opera": target = BrowserTarget.Opera; return true;
            case "brave": target = BrowserTarget.Brave; return true;
            case "firefox": target = BrowserTarget.Firefox; return true;
            default: target = default; return false;
        }
    }

    public static IReadOnlyList<BrowserTarget> All { get; } = new[]
    {
        BrowserTarget.Chrome,
        BrowserTarget.Edge,
        BrowserTarget.Opera,
        BrowserTarget.Brave,
        BrowserTarget.Firefox
    };
}
