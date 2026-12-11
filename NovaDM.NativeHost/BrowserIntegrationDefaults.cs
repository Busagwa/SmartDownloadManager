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
    public const string FirefoxExtensionId = "novadm@users.noreply.github.com";

    /// <summary>
    /// Extra Chromium origins the host should also accept, one per line in a JSON array.
    ///
    /// A store build cannot carry the manifest "key" (Edge rejects the field), so the store assigns
    /// its own extension id and the pinned <see cref="ChromiumExtensionId"/> no longer applies. Those
    /// ids are only known after the first upload, so they live in this per-user file instead of a
    /// compile-time constant: adding one is a data change plus a re-register, not a rebuild.
    /// The installer runs --register, and this file survives reinstalls.
    /// </summary>
    public static string ExtraOriginsFilePath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NovaDM",
            "extension-origins.json");

    /// <summary>
    /// Reads <see cref="ExtraOriginsFilePath"/>. Missing, unreadable or malformed files yield an empty
    /// list: a broken file must never stop the host from registering the ids it does know.
    /// </summary>
    public static IReadOnlyList<string> LoadExtraChromiumOrigins()
    {
        try
        {
            if (!File.Exists(ExtraOriginsFilePath)) return Array.Empty<string>();

            string json = File.ReadAllText(ExtraOriginsFilePath);
            string[]? values = System.Text.Json.JsonSerializer.Deserialize<string[]>(json);
            if (values is null) return Array.Empty<string>();

            return values
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Select(v => v.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch (Exception)
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>
    /// Browsers registered by default. Brave is included because it is Chromium and its users install the Chrome
    /// Web Store build; Opera stays opt-in because it is rarely installed and has its own store.
    /// </summary>
    public static IReadOnlyList<BrowserTarget> DefaultTargets { get; } = new[]
    {
        BrowserTarget.Chrome,
        BrowserTarget.Edge,
        BrowserTarget.Brave,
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
