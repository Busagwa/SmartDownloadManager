namespace NovaDM.NativeHost;

/// <summary>
/// Fixed identities and locations for the NovaDM native messaging host.
/// Changing any constant here changes what <c>--register</c> writes and what <c>--verify</c> accepts.
/// </summary>
public static class BrowserIntegrationDefaults
{
    /// <summary>The native messaging host name. Chromium stores it as the registry key name; Firefox requires it to equal the manifest "name".</summary>
    public const string HostName = "com.novadm.nativehost";

    public const string Description = "NovaDM native messaging host";

    /// <summary>The only value Chromium and Firefox accept for a stdio host.</summary>
    public const string TransportType = "stdio";

    /// <summary>
    /// The pinned Chromium extension ID.
    /// Derivation: SHA-256 of the DER SubjectPublicKeyInfo of the public key in
    /// BrowserExtension/Chromium/manifest.json ("key"); take the first 16 bytes and map each
    /// nibble to 'a' + nibble (0 -> 'a', 15 -> 'p').
    /// The manifest "key" is the source of truth: if that key is rotated, this constant must be
    /// re-derived or Chromium will reject the host with "Specified native messaging host not found".
    /// </summary>
    public const string ChromiumExtensionId = "aabmcjpnkjpibbpdfkagnojbjjhiklcc";

    /// <summary>The gecko id declared in BrowserExtension/Firefox/manifest.json.</summary>
    public const string FirefoxExtensionId = "novadm@example.com";

    /// <summary>Browsers registered by default. Opera is supported but opt-in because it is rarely installed.</summary>
    public static IReadOnlyList<BrowserTarget> DefaultTargets { get; } = new[]
    {
        BrowserTarget.Chrome,
        BrowserTarget.Edge,
        BrowserTarget.Firefox
    };

    /// <summary>Where generated manifests and the published host live. Both are per-user and need no elevation.</summary>
    public static string DefaultOutputDirectory =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NovaDM",
            "NativeHost");

    public static string ManifestFileName(BrowserTarget target) =>
        HostName + "." + BrowserTargets.ToCliName(target) + ".json";
}
