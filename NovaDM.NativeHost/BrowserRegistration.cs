using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace NovaDM.NativeHost;

public enum BrowserTarget
{
    Chrome,
    Edge,
    Opera,
    Firefox
}

public sealed record BrowserRegistrationOptions(
    string HostName,
    string HostExecutablePath,
    string ManifestPath,
    IReadOnlyCollection<string> ExtensionIds);

public static class BrowserManifestGenerator
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true
    };

    public static string Generate(BrowserTarget browser, BrowserRegistrationOptions options)
    {
        Validate(options);
        string executablePath = Path.GetFullPath(options.HostExecutablePath);

        object manifest = browser == BrowserTarget.Firefox
            ? new
            {
                name = options.HostName,
                description = "NovaDM native messaging host",
                path = executablePath,
                type = "stdio",
                allowed_extensions = options.ExtensionIds
            }
            : new
            {
                name = options.HostName,
                description = "NovaDM native messaging host",
                path = executablePath,
                type = "stdio",
                allowed_origins = options.ExtensionIds
                    .Select(id => id.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase)
                        ? id
                        : $"chrome-extension://{id}/")
                    .ToArray()
            };

        return JsonSerializer.Serialize(manifest, JsonOptions);
    }

    public static void WriteManifest(BrowserTarget browser, BrowserRegistrationOptions options)
    {
        Validate(options);
        string manifestPath = Path.GetFullPath(options.ManifestPath);
        string? directory = Path.GetDirectoryName(manifestPath);
        if (directory is not null) Directory.CreateDirectory(directory);
        File.WriteAllText(manifestPath, Generate(browser, options));
    }

    private static void Validate(BrowserRegistrationOptions options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(options.HostName);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.HostExecutablePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.ManifestPath);
        ArgumentNullException.ThrowIfNull(options.ExtensionIds);
        if (options.ExtensionIds.Count == 0)
            throw new ArgumentException("At least one extension ID is required.", nameof(options));
        if (options.ExtensionIds.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Extension IDs cannot be empty.", nameof(options));
    }
}

public static class BrowserRegistryRegistration
{
    public static void Register(BrowserTarget browser, BrowserRegistrationOptions options)
    {
        BrowserManifestGenerator.WriteManifest(browser, options);
        using RegistryKey key = OpenHostKey(browser, options.HostName, writable: true);
        key.SetValue(string.Empty, Path.GetFullPath(options.ManifestPath), RegistryValueKind.String);
    }

    public static void Unregister(BrowserTarget browser, string hostName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hostName);
        using RegistryKey? parent = OpenParentKey(browser, writable: true);
        parent?.DeleteSubKeyTree(hostName, throwOnMissingSubKey: false);
    }

    private static RegistryKey OpenHostKey(BrowserTarget browser, string hostName, bool writable)
    {
        RegistryKey parent = OpenParentKey(browser, writable)
            ?? throw new InvalidOperationException("The per-user native messaging registry path could not be opened.");
        return parent.CreateSubKey(hostName, writable)
            ?? throw new InvalidOperationException("The native messaging registry key could not be created.");
    }

    private static RegistryKey? OpenParentKey(BrowserTarget browser, bool writable)
    {
        string path = browser switch
        {
            BrowserTarget.Chrome => @"Software\Google\Chrome\NativeMessagingHosts",
            BrowserTarget.Edge => @"Software\Microsoft\Edge\NativeMessagingHosts",
            BrowserTarget.Opera => @"Software\Opera Software\Opera Stable\NativeMessagingHosts",
            BrowserTarget.Firefox => @"Software\Mozilla\NativeMessagingHosts",
            _ => throw new ArgumentOutOfRangeException(nameof(browser))
        };

        return Registry.CurrentUser.CreateSubKey(path, writable);
    }
}
