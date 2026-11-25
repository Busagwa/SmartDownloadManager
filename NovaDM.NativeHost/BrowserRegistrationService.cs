using System.Text;

namespace NovaDM.NativeHost;

/// <summary>The outcome of one <c>--register</c> attempt.</summary>
public sealed record RegistrationOutcome(
    BrowserTarget Browser,
    bool Success,
    string ManifestPath,
    string HostKeyPath,
    string? Error)
{
    public string BrowserName => BrowserTargets.ToCliName(Browser);
}

/// <summary>
/// Writes generated manifests and per-user registry entries, and reports what a browser would
/// currently see. All file and registry work is idempotent: running a command twice is safe.
/// </summary>
public sealed class BrowserRegistrationService
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly BrowserIntegrationOptions _options;

    public BrowserRegistrationService(BrowserIntegrationOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public BrowserIntegrationOptions Options => _options;

    /// <summary>Writes the manifest for one browser, points the registry at it, then reads both back.</summary>
    public RegistrationOutcome Register(BrowserTarget target)
    {
        string manifestPath = NativeHostManifestBuilder.GetManifestPath(_options, target);
        string hostKeyPath = BrowserRegistry.GetHostKeyPath(target, _options.HostName, _options.RegistryRootOverride);

        try
        {
            // BuildText validates the host executable and every extension identity before anything is written.
            string manifestText = NativeHostManifestBuilder.BuildText(_options, target);

            Directory.CreateDirectory(_options.NormalizedOutputDirectory);
            WriteFileAtomically(manifestPath, manifestText);

            BrowserRegistry.SetManifestPointer(target, _options.HostName, manifestPath, _options.RegistryRootOverride);

            // Read both back: a registration that cannot be read is not a registration.
            string? pointer = BrowserRegistry.GetManifestPointer(target, _options.HostName, _options.RegistryRootOverride);
            if (pointer is null || !PathsEqual(pointer, manifestPath))
            {
                return new RegistrationOutcome(target, false, manifestPath, hostKeyPath,
                    $"The registry value did not read back as expected (found: {pointer ?? "<none>"}).");
            }

            ParsedNativeHostManifest written = NativeHostManifestBuilder.ReadManifest(manifestPath);
            if (!string.Equals(written.Name, _options.HostName, StringComparison.Ordinal))
            {
                return new RegistrationOutcome(target, false, manifestPath, hostKeyPath,
                    $"The manifest name read back as '{written.Name}' instead of '{_options.HostName}'.");
            }

            return new RegistrationOutcome(target, true, manifestPath, hostKeyPath, null);
        }
        catch (Exception ex) when (ex is NativeHostManifestException or BrowserRegistryException
                                      or IOException or UnauthorizedAccessException)
        {
            return new RegistrationOutcome(target, false, manifestPath, hostKeyPath, ex.Message);
        }
    }

    /// <summary>Removes the registry key and, unless asked to keep them, the generated manifest.</summary>
    public bool Unregister(BrowserTarget target, bool keepManifest)
    {
        bool removed = BrowserRegistry.DeleteHostKey(target, _options.HostName, _options.RegistryRootOverride);

        if (!keepManifest)
        {
            string manifestPath = NativeHostManifestBuilder.GetManifestPath(_options, target);
            try
            {
                if (File.Exists(manifestPath)) File.Delete(manifestPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The registry key is already gone, which is what the browser reads. Report and continue.
                throw new BrowserRegistryException($"The manifest could not be deleted: {manifestPath}", ex);
            }
        }

        return removed;
    }

    /// <summary>Reports exactly what the browser would see, by reading the same keys the browser reads.</summary>
    public BrowserRegistrationStatus Evaluate(BrowserTarget target)
    {
        string hostKeyPath = BrowserRegistry.GetHostKeyPath(target, _options.HostName, _options.RegistryRootOverride);
        string expectedManifestPath = NativeHostManifestBuilder.GetManifestPath(_options, target);
        IReadOnlyList<string> expectedIdentities;

        try
        {
            expectedIdentities = NativeHostManifestBuilder.GetExpectedIdentities(_options, target);
        }
        catch (NativeHostManifestException ex)
        {
            return new BrowserRegistrationStatus(target, RegistrationState.ManifestInvalid, hostKeyPath,
                null, null, Array.Empty<string>(), ex.Message);
        }

        string? pointer = BrowserRegistry.GetManifestPointer(target, _options.HostName, _options.RegistryRootOverride);
        if (pointer is null)
        {
            return new BrowserRegistrationStatus(target, RegistrationState.NotRegistered, hostKeyPath,
                expectedManifestPath, null, expectedIdentities,
                "No registry key for this host. The browser will report the native messaging host as not found.");
        }

        string manifestPath = pointer;
        if (!File.Exists(manifestPath))
        {
            return new BrowserRegistrationStatus(target, RegistrationState.ManifestMissing, hostKeyPath,
                manifestPath, null, expectedIdentities,
                $"The registry points at a manifest that does not exist: {manifestPath}");
        }

        ParsedNativeHostManifest manifest;
        try
        {
            manifest = NativeHostManifestBuilder.ReadManifest(manifestPath);
        }
        catch (NativeHostManifestException ex)
        {
            return new BrowserRegistrationStatus(target, RegistrationState.ManifestInvalid, hostKeyPath,
                manifestPath, null, expectedIdentities, ex.Message);
        }

        if (string.IsNullOrWhiteSpace(manifest.Path))
        {
            return new BrowserRegistrationStatus(target, RegistrationState.ManifestInvalid, hostKeyPath,
                manifestPath, null, expectedIdentities, "The manifest does not declare a host path.");
        }

        if (!Path.IsPathRooted(manifest.Path) || !File.Exists(manifest.Path))
        {
            return new BrowserRegistrationStatus(target, RegistrationState.HostPathMissing, hostKeyPath,
                manifestPath, manifest.Path, expectedIdentities,
                $"The manifest names a host executable that does not exist: {manifest.Path}");
        }

        IReadOnlyList<string> declared = BrowserTargets.IsChromium(target)
            ? manifest.AllowedOrigins
            : manifest.AllowedExtensions;

        if (!declared.SequenceEqual(expectedIdentities, StringComparer.Ordinal))
        {
            return new BrowserRegistrationStatus(target, RegistrationState.Stale, hostKeyPath,
                manifestPath, manifest.Path, declared,
                $"The manifest declares [{string.Join(", ", declared)}] but this build expects [{string.Join(", ", expectedIdentities)}].");
        }

        if (!string.Equals(manifest.Type, BrowserIntegrationDefaults.TransportType, StringComparison.Ordinal))
        {
            return new BrowserRegistrationStatus(target, RegistrationState.Stale, hostKeyPath,
                manifestPath, manifest.Path, declared,
                $"The manifest transport type is '{manifest.Type}' instead of '{BrowserIntegrationDefaults.TransportType}'.");
        }

        // Compare against what this build would generate now, so a host moved to a new path or a
        // renamed host is reported as drift rather than as healthy.
        string? expectedText = TryBuildExpectedText(target, out string? buildError);
        if (expectedText is null)
        {
            return new BrowserRegistrationStatus(target, RegistrationState.Stale, hostKeyPath,
                manifestPath, manifest.Path, declared,
                $"The manifest cannot be compared with this build: {buildError}");
        }

        string actualText = File.ReadAllText(manifestPath, Encoding.UTF8);
        if (!string.Equals(NormalizeNewLines(actualText), expectedText, StringComparison.Ordinal))
        {
            return new BrowserRegistrationStatus(target, RegistrationState.Stale, hostKeyPath,
                manifestPath, manifest.Path, declared,
                "The manifest on disk differs from what this build would generate.");
        }

        return new BrowserRegistrationStatus(target, RegistrationState.Registered, hostKeyPath,
            manifestPath, manifest.Path, declared, null);
    }

    private string? TryBuildExpectedText(BrowserTarget target, out string? error)
    {
        try
        {
            error = null;
            return NativeHostManifestBuilder.BuildText(_options, target);
        }
        catch (NativeHostManifestException ex)
        {
            error = ex.Message;
            return null;
        }
    }

    private static void WriteFileAtomically(string path, string content)
    {
        string directory = Path.GetDirectoryName(path)
            ?? throw new NativeHostManifestException($"The manifest path has no directory: {path}");
        Directory.CreateDirectory(directory);

        string temporaryPath = Path.Combine(directory, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(temporaryPath, content, Utf8NoBom);
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
            catch (IOException)
            {
                // A leftover temporary file must never mask a successful registration.
            }
        }
    }

    private static string NormalizeNewLines(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\r", "\n", StringComparison.Ordinal);

    private static bool PathsEqual(string left, string right) =>
        string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);
}
