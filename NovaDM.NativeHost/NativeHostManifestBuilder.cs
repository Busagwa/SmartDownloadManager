using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NovaDM.NativeHost;

/// <summary>Raised when a manifest cannot be generated or an existing one cannot be read.</summary>
public sealed class NativeHostManifestException : Exception
{
    public NativeHostManifestException(string message) : base(message) { }
    public NativeHostManifestException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>The shape of an existing manifest on disk, read back for verification.</summary>
public sealed record ParsedNativeHostManifest(
    string? Name,
    string? Description,
    string? Path,
    string? Type,
    IReadOnlyList<string> AllowedOrigins,
    IReadOnlyList<string> AllowedExtensions)
{
    public string? DeclaredHostPath => Path;
}

/// <summary>
/// The single source of truth for native messaging manifests. Nothing in this solution may write a
/// manifest any other way: hand-edited or pre-escaped JSON is exactly what produced the broken
/// artifacts that Phase 4C had to remove (a placeholder origin and a path escaped twice, so the
/// decoded value contained doubled separators).
/// </summary>
public static class NativeHostManifestBuilder
{
    private static readonly Regex ChromiumExtensionIdPattern =
        new("^[a-p]{32}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex FirefoxExtensionIdPattern =
        new("^[A-Za-z0-9][A-Za-z0-9._@{}()\\-]{0,254}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private const string ChromiumOriginPrefix = "chrome-extension://";

    /// <summary>Manifest file name for one browser target, inside the configured output directory.</summary>
    public static string GetManifestPath(BrowserIntegrationOptions options, BrowserTarget target) =>
        Path.Combine(options.NormalizedOutputDirectory, BrowserIntegrationDefaults.ManifestFileName(target));

    /// <summary>Normalises a raw Chromium extension id or origin to <c>chrome-extension://&lt;id&gt;/</c>.</summary>
    public static string NormalizeChromiumOrigin(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            throw new NativeHostManifestException("A Chromium extension id is required.");

        string value = raw.Trim();
        if (value.StartsWith(ChromiumOriginPrefix, StringComparison.OrdinalIgnoreCase))
            value = value[ChromiumOriginPrefix.Length..];

        value = value.TrimEnd('/');

        if (value.Contains('/') || value.Contains('\\') || value.Contains('*'))
            throw new NativeHostManifestException(
                $"'{raw}' is not a valid Chromium extension id. Wildcards and paths are not allowed.");

        if (!ChromiumExtensionIdPattern.IsMatch(value))
            throw new NativeHostManifestException(
                $"'{raw}' is not a valid Chromium extension id. Expected 32 characters from 'a' to 'p'.");

        return ChromiumOriginPrefix + value + "/";
    }

    /// <summary>Validates a Firefox gecko id. Firefox passes this id to the host as an argument.</summary>
    public static string NormalizeFirefoxExtension(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            throw new NativeHostManifestException("A Firefox extension id is required.");

        string value = raw.Trim();
        if (value.Contains('*'))
            throw new NativeHostManifestException(
                $"'{raw}' is not a valid Firefox extension id. Wildcards would let any extension drive the host.");

        if (!FirefoxExtensionIdPattern.IsMatch(value))
            throw new NativeHostManifestException(
                $"'{raw}' is not a valid Firefox extension id.");

        return value;
    }

    /// <summary>The identities that a manifest for <paramref name="target"/> must declare.</summary>
    public static IReadOnlyList<string> GetExpectedIdentities(BrowserIntegrationOptions options, BrowserTarget target)
    {
        if (BrowserTargets.IsChromium(target))
            return options.ChromiumOrigins.Select(NormalizeChromiumOrigin).ToArray();

        return options.FirefoxExtensions.Select(NormalizeFirefoxExtension).ToArray();
    }

    /// <summary>
    /// Produces the manifest text for one browser target.
    /// The host path is passed to the JSON writer exactly once, so escaping happens in exactly one place.
    /// </summary>
    public static string BuildText(BrowserIntegrationOptions options, BrowserTarget target)
    {
        ArgumentNullException.ThrowIfNull(options);

        string hostPath = ValidateHostExecutable(options);
        string hostName = ValidateHostName(options.HostName);
        string description = string.IsNullOrWhiteSpace(options.Description)
            ? BrowserIntegrationDefaults.Description
            : options.Description.Trim();

        IReadOnlyList<string> identities = GetExpectedIdentities(options, target);
        if (identities.Count == 0)
            throw new NativeHostManifestException("At least one extension identity is required.");

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("name", hostName);
            writer.WriteString("description", description);
            writer.WriteString("path", hostPath);
            writer.WriteString("type", BrowserIntegrationDefaults.TransportType);

            if (BrowserTargets.IsChromium(target))
            {
                writer.WritePropertyName("allowed_origins");
                writer.WriteStartArray();
                foreach (string origin in identities) writer.WriteStringValue(origin);
                writer.WriteEndArray();
            }
            else
            {
                writer.WritePropertyName("allowed_extensions");
                writer.WriteStartArray();
                foreach (string extension in identities) writer.WriteStringValue(extension);
                writer.WriteEndArray();
            }

            writer.WriteEndObject();
        }

        // Byte-stable output: a fixed line ending makes drift detection a plain string comparison
        // and keeps generated files identical across machines.
        string text = Encoding.UTF8.GetString(buffer.ToArray())
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\r", "\n", StringComparison.Ordinal);

        return text + "\n";
    }

    /// <summary>Reads and structurally parses an existing manifest. Throws when the file is missing or not JSON.</summary>
    public static ParsedNativeHostManifest ReadManifest(string manifestPath)
    {
        if (!File.Exists(manifestPath))
            throw new NativeHostManifestException($"The manifest file does not exist: {manifestPath}");

        string text;
        try
        {
            text = File.ReadAllText(manifestPath, Encoding.UTF8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new NativeHostManifestException($"The manifest file could not be read: {manifestPath}", ex);
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text);
        }
        catch (JsonException ex)
        {
            throw new NativeHostManifestException($"The manifest is not valid JSON: {manifestPath}", ex);
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new NativeHostManifestException($"The manifest root must be a JSON object: {manifestPath}");

            return new ParsedNativeHostManifest(
                ReadString(root, "name"),
                ReadString(root, "description"),
                ReadString(root, "path"),
                ReadString(root, "type"),
                ReadStringArray(root, "allowed_origins"),
                ReadStringArray(root, "allowed_extensions"));
        }
    }

    private static string ValidateHostExecutable(BrowserIntegrationOptions options)
    {
        string hostPath = options.NormalizedHostPath;

        if (!Path.IsPathRooted(hostPath))
            throw new NativeHostManifestException($"The host executable path must be absolute: {hostPath}");

        if (Directory.Exists(hostPath))
            throw new NativeHostManifestException($"The host executable path is a directory: {hostPath}");

        if (!File.Exists(hostPath))
            throw new NativeHostManifestException(
                $"The host executable does not exist: {hostPath}. Publish NovaDM.NativeHost first (see --help).");

        return hostPath;
    }

    private static string ValidateHostName(string hostName)
    {
        if (string.IsNullOrWhiteSpace(hostName))
            throw new NativeHostManifestException("The host name is required.");

        if (hostName.Contains('/') || hostName.Contains('\\') || hostName.Contains('*'))
            throw new NativeHostManifestException($"The host name is not valid: {hostName}");

        return hostName.Trim();
    }

    private static string? ReadString(JsonElement root, string propertyName) =>
        root.TryGetProperty(propertyName, out JsonElement element) && element.ValueKind == JsonValueKind.String
            ? element.GetString()
            : null;

    private static IReadOnlyList<string> ReadStringArray(JsonElement root, string propertyName)
    {
        if (!root.TryGetProperty(propertyName, out JsonElement element) || element.ValueKind != JsonValueKind.Array)
            return Array.Empty<string>();

        var values = new List<string>(element.GetArrayLength());
        foreach (JsonElement item in element.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                string? value = item.GetString();
                if (!string.IsNullOrWhiteSpace(value)) values.Add(value);
            }
        }

        return values;
    }
}
