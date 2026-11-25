namespace NovaDM.NativeHost;

/// <summary>
/// Everything <c>--register</c>, <c>--status</c> and <c>--verify</c> need to know.
/// Built once from the command line so the builder and the registry writer cannot disagree.
/// </summary>
public sealed record BrowserIntegrationOptions
{
    /// <summary>Absolute path to the published NovaDM.NativeHost.exe.</summary>
    public required string HostExecutablePath { get; init; }

    /// <summary>Directory that holds the generated manifests.</summary>
    public required string OutputDirectory { get; init; }

    public string HostName { get; init; } = BrowserIntegrationDefaults.HostName;

    public string Description { get; init; } = BrowserIntegrationDefaults.Description;

    /// <summary>Chromium extension ids or full origins. Normalised and validated by the builder.</summary>
    public IReadOnlyList<string> ChromiumOrigins { get; init; } = new[] { BrowserIntegrationDefaults.ChromiumExtensionId };

    /// <summary>Firefox gecko ids.</summary>
    public IReadOnlyList<string> FirefoxExtensions { get; init; } = new[] { BrowserIntegrationDefaults.FirefoxExtensionId };

    /// <summary>
    /// Testing hook: when set, all browser registry paths are written under this HKCU subkey instead
    /// of the real browser locations, so a test run never touches a real browser installation.
    /// </summary>
    public string? RegistryRootOverride { get; init; }

    /// <summary>Absolute, normalised path to the host executable.</summary>
    public string NormalizedHostPath => Path.GetFullPath(HostExecutablePath);

    public string NormalizedOutputDirectory => Path.GetFullPath(OutputDirectory);
}
