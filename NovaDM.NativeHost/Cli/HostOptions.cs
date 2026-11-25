namespace NovaDM.NativeHost.Cli;

/// <summary>Process exit codes, kept stable so installers and scripts can branch on them.</summary>
internal static class ExitCodes
{
    public const int Success = 0;
    public const int Usage = 2;
    public const int PreconditionFailed = 3;
    public const int VerificationFailed = 4;
    public const int UnexpectedError = 5;
}

/// <summary>Options shared by every management command.</summary>
internal sealed class HostOptions
{
    public IReadOnlyList<BrowserTarget> Browsers { get; init; } = BrowserIntegrationDefaults.DefaultTargets;

    /// <summary>Overrides the pinned Chromium extension id (useful for a development build).</summary>
    public string? ChromiumExtensionId { get; init; }

    /// <summary>Overrides the Firefox gecko id.</summary>
    public string? FirefoxExtensionId { get; init; }

    /// <summary>Overrides the host executable that manifests point at.</summary>
    public string? HostExecutablePath { get; init; }

    /// <summary>Overrides the directory that holds the generated manifests.</summary>
    public string? OutputDirectory { get; init; }

    /// <summary>Testing hook: redirects every registry path under this HKCU subkey.</summary>
    public string? RegistryRootOverride { get; init; }

    public bool Json { get; init; }

    public bool Quiet { get; init; }

    /// <summary>Skips the stdio handshake in <c>--verify</c>.</summary>
    public bool SkipHandshake { get; init; }

    /// <summary><c>--unregister</c> keeps the generated manifest files.</summary>
    public bool KeepManifests { get; init; }
}
