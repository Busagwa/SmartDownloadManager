namespace NovaDM.NativeHost;

/// <summary>How a browser's native messaging registration currently looks on this machine.</summary>
public enum RegistrationState
{
    /// <summary>No registry key for this host. The browser reports "Specified native messaging host not found".</summary>
    NotRegistered,

    /// <summary>The registry key exists but the manifest file it points at is missing.</summary>
    ManifestMissing,

    /// <summary>The manifest exists but is not valid JSON or is missing required fields.</summary>
    ManifestInvalid,

    /// <summary>The manifest names a host executable that is missing or not absolute.</summary>
    HostPathMissing,

    /// <summary>Registered, but the manifest on disk differs from what this build would generate.</summary>
    Stale,

    /// <summary>Registered, structurally valid, and matches what this build would generate.</summary>
    Registered
}

/// <summary>A point-in-time view of one browser's registration.</summary>
public sealed record BrowserRegistrationStatus(
    BrowserTarget Browser,
    RegistrationState State,
    string HostKeyPath,
    string? ManifestPath,
    string? HostExecutablePath,
    IReadOnlyList<string> Identities,
    string? Detail)
{
    /// <summary>True only for <see cref="RegistrationState.Registered"/>.</summary>
    public bool IsRegistered => State == RegistrationState.Registered;

    /// <summary>True when the browser would find and launch a working host.</summary>
    public bool IsLaunchable =>
        State is RegistrationState.Registered or RegistrationState.Stale;

    public string BrowserName => BrowserTargets.ToCliName(Browser);
}
