using Microsoft.Win32;

namespace NovaDM.NativeHost;

/// <summary>Raised when the per-user registry could not be read or written.</summary>
public sealed class BrowserRegistryException : Exception
{
    public BrowserRegistryException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>
/// Per-user (HKCU) native messaging registration. No elevation and no machine-wide writes.
/// Each browser looks for <c>HKCU\&lt;browser path&gt;\&lt;host name&gt;</c> with the default value set to
/// the absolute path of the host manifest.
/// </summary>
public static class BrowserRegistry
{
    private const string ChromeRoot = @"Software\Google\Chrome\NativeMessagingHosts";
    private const string EdgeRoot = @"Software\Microsoft\Edge\NativeMessagingHosts";
    private const string OperaRoot = @"Software\Opera Software\Opera Stable\NativeMessagingHosts";
    // Brave is Chromium but reads its own registry tree, not Chrome's.
    private const string BraveRoot = @"Software\BraveSoftware\Brave-Browser\NativeMessagingHosts";
    private const string FirefoxRoot = @"Software\Mozilla\NativeMessagingHosts";

    /// <summary>The registry path a browser reads, without the host name.</summary>
    public static string GetBrowserRootKeyPath(BrowserTarget target, string? rootOverride = null)
    {
        string relative = target switch
        {
            BrowserTarget.Chrome => ChromeRoot,
            BrowserTarget.Edge => EdgeRoot,
            BrowserTarget.Opera => OperaRoot,
            BrowserTarget.Brave => BraveRoot,
            BrowserTarget.Firefox => FirefoxRoot,
            _ => throw new ArgumentOutOfRangeException(nameof(target), target, "Unknown browser target.")
        };

        return string.IsNullOrWhiteSpace(rootOverride)
            ? relative
            : rootOverride.Trim().TrimEnd('\\') + "\\" + BrowserTargets.ToCliName(target);
    }

    /// <summary>The registry path a browser reads for this host.</summary>
    public static string GetHostKeyPath(BrowserTarget target, string hostName, string? rootOverride = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hostName);
        return GetBrowserRootKeyPath(target, rootOverride) + "\\" + hostName;
    }

    /// <summary>Points the browser at the manifest. Creates the key when missing.</summary>
    public static void SetManifestPointer(BrowserTarget target, string hostName, string manifestPath, string? rootOverride = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(manifestPath);
        string keyPath = GetHostKeyPath(target, hostName, rootOverride);
        string value = Path.GetFullPath(manifestPath);

        try
        {
            using RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            using RegistryKey key = baseKey.CreateSubKey(keyPath, writable: true)
                ?? throw new BrowserRegistryException(
                    $"The registry key could not be created: HKCU\\{keyPath}", new InvalidOperationException("CreateSubKey returned null."));

            key.SetValue(string.Empty, value, RegistryValueKind.String);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            throw new BrowserRegistryException($"The registry key could not be written: HKCU\\{keyPath}", ex);
        }
    }

    /// <summary>Reads the manifest path the browser would use, or null when the key or value is absent.</summary>
    public static string? GetManifestPointer(BrowserTarget target, string hostName, string? rootOverride = null)
    {
        string keyPath = GetHostKeyPath(target, hostName, rootOverride);

        try
        {
            using RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            using RegistryKey? key = baseKey.OpenSubKey(keyPath, writable: false);
            if (key is null) return null;

            return key.GetValue(string.Empty) as string;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            throw new BrowserRegistryException($"The registry key could not be read: HKCU\\{keyPath}", ex);
        }
    }

    /// <summary>True when the host key exists at all.</summary>
    public static bool HostKeyExists(BrowserTarget target, string hostName, string? rootOverride = null)
    {
        string keyPath = GetHostKeyPath(target, hostName, rootOverride);

        try
        {
            using RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            using RegistryKey? key = baseKey.OpenSubKey(keyPath, writable: false);
            return key is not null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            throw new BrowserRegistryException($"The registry key could not be read: HKCU\\{keyPath}", ex);
        }
    }

    /// <summary>Removes the host key. Returns false when it was already absent.</summary>
    public static bool DeleteHostKey(BrowserTarget target, string hostName, string? rootOverride = null)
    {
        string keyPath = GetHostKeyPath(target, hostName, rootOverride);

        try
        {
            using RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            using RegistryKey? parent = baseKey.OpenSubKey(GetBrowserRootKeyPath(target, rootOverride), writable: true);
            if (parent is null) return false;

            using RegistryKey? existing = parent.OpenSubKey(hostName, writable: false);
            if (existing is null) return false;
            existing.Dispose();

            parent.DeleteSubKeyTree(hostName, throwOnMissingSubKey: false);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            throw new BrowserRegistryException($"The registry key could not be removed: HKCU\\{keyPath}", ex);
        }
    }
}
