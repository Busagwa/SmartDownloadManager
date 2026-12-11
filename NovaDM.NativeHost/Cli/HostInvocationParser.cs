namespace NovaDM.NativeHost.Cli;

internal enum HostCommand
{
    /// <summary>Default: speak the native messaging protocol over stdin/stdout.</summary>
    Host,
    Register,
    Unregister,
    Status,
    Verify,
    Help,
    Invalid
}

/// <summary>A parsed command line.</summary>
internal sealed record HostInvocation(HostCommand Command, HostOptions Options, string? Error)
{
    public static HostInvocation HostMode() => new(HostCommand.Host, new HostOptions(), null);

    public static HostInvocation Failed(string error) => new(HostCommand.Invalid, new HostOptions(), error);
}

/// <summary>
/// Turns <c>args</c> into a command.
/// The critical rule: anything that is not an explicit management command stays in host mode,
/// because Chromium launches the host with the calling origin and <c>--parent-window=&lt;handle&gt;</c>,
/// and Firefox appends the extension id. Parsing those as errors would break the host in normal use.
/// </summary>
internal static class HostInvocationParser
{
    private const string ChromeOriginPrefix = "chrome-extension://";
    private const string FirefoxOriginPrefix = "moz-extension://";
    private const string ParentWindowPrefix = "--parent-window";

    public static HostInvocation Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        if (args.Length == 0) return HostInvocation.HostMode();

        string first = args[0].Trim();

        if (IsHelp(first)) return new HostInvocation(HostCommand.Help, new HostOptions(), null);

        if (TryParseCommand(first, out HostCommand command))
            return ParseOptions(command, args.AsSpan(1));

        // A browser launched us: the origin and --parent-window are expected and must be tolerated.
        if (LooksBrowserSupplied(args)) return HostInvocation.HostMode();

        // A lone Firefox extension id arrives as args[0] and is not option-shaped.
        if (!IsOption(first)) return HostInvocation.HostMode();

        // Option-shaped but unknown: almost certainly a typo, and silently entering host mode would
        // leave the user staring at a process that waits on stdin forever.
        return HostInvocation.Failed($"Unknown option '{first}'. Run with --help to see the available commands.");
    }

    private static HostInvocation ParseOptions(HostCommand command, ReadOnlySpan<string> args)
    {
        var browsers = new List<BrowserTarget>();
        string? chromiumId = null;
        string? firefoxId = null;
        string? hostExecutable = null;
        string? outputDirectory = null;
        string? registryRoot = null;
        bool json = false;
        bool quiet = false;
        bool skipHandshake = false;
        bool keepManifests = false;

        for (int index = 0; index < args.Length; index++)
        {
            string token = args[index];
            if (token.Length == 0) continue;

            if (IsHelp(token)) return new HostInvocation(HostCommand.Help, new HostOptions(), null);

            if (!TryReadOption(args, ref index, out string name, out string? value, out string? error))
                return HostInvocation.Failed(error!);

            switch (name.ToLowerInvariant())
            {
                case "--browsers":
                {
                    if (!TryParseBrowsers(value, browsers, out string? browserError))
                        return HostInvocation.Failed(browserError!);
                    break;
                }

                case "--extension-id":
                    chromiumId = RequireValue(name, value) ?? string.Empty;
                    if (chromiumId.Length == 0) return HostInvocation.Failed($"Option '{name}' requires a value.");
                    break;

                case "--firefox-id":
                    firefoxId = RequireValue(name, value) ?? string.Empty;
                    if (firefoxId.Length == 0) return HostInvocation.Failed($"Option '{name}' requires a value.");
                    break;

                case "--host-exe":
                    hostExecutable = RequireValue(name, value) ?? string.Empty;
                    if (hostExecutable.Length == 0) return HostInvocation.Failed($"Option '{name}' requires a value.");
                    break;

                case "--output":
                    outputDirectory = RequireValue(name, value) ?? string.Empty;
                    if (outputDirectory.Length == 0) return HostInvocation.Failed($"Option '{name}' requires a value.");
                    break;

                case "--registry-root":
                    registryRoot = RequireValue(name, value) ?? string.Empty;
                    if (registryRoot.Length == 0) return HostInvocation.Failed($"Option '{name}' requires a value.");
                    break;

                case "--json":
                    json = true;
                    break;

                case "--quiet":
                    quiet = true;
                    break;

                case "--skip-handshake":
                    skipHandshake = true;
                    break;

                case "--keep-manifests":
                    keepManifests = true;
                    break;

                default:
                    return HostInvocation.Failed($"Unknown option '{name}'. Run with --help to see the available commands.");
            }
        }

        var options = new HostOptions
        {
            Browsers = browsers.Count > 0 ? browsers : BrowserIntegrationDefaults.DefaultTargets,
            ChromiumExtensionId = chromiumId,
            FirefoxExtensionId = firefoxId,
            HostExecutablePath = hostExecutable,
            OutputDirectory = outputDirectory,
            RegistryRootOverride = registryRoot,
            Json = json,
            Quiet = quiet,
            SkipHandshake = skipHandshake,
            KeepManifests = keepManifests
        };

        return new HostInvocation(command, options, null);
    }

    private static bool TryParseBrowsers(string? value, List<BrowserTarget> browsers, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            error = "Option '--browsers' requires a comma-separated list (chrome, edge, opera, brave, firefox).";
            return false;
        }

        foreach (string part in value.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!BrowserTargets.TryParse(part, out BrowserTarget target))
            {
                error = $"'{part}' is not a known browser. Use chrome, edge, opera, brave or firefox.";
                return false;
            }

            if (!browsers.Contains(target)) browsers.Add(target);
        }

        if (browsers.Count == 0)
        {
            error = "Option '--browsers' did not contain any browser names.";
            return false;
        }

        return true;
    }

    private static bool TryReadOption(
        ReadOnlySpan<string> args,
        ref int index,
        out string name,
        out string? value,
        out string? error)
    {
        error = null;
        value = null;

        string token = args[index];
        if (!IsOption(token))
        {
            name = string.Empty;
            error = $"Unexpected argument '{token}'.";
            return false;
        }

        int equals = token.IndexOf('=');
        if (equals > 0)
        {
            name = token[..equals];
            value = token[(equals + 1)..];
            return true;
        }

        name = token;
        if (!RequiresValue(name)) return true;

        if (index + 1 >= args.Length)
        {
            error = $"Option '{name}' requires a value.";
            return false;
        }

        value = args[index + 1];
        index++;
        return true;
    }

    private static bool RequiresValue(string name) => name.ToLowerInvariant() switch
    {
        "--browsers" or "--extension-id" or "--firefox-id" or "--host-exe" or "--output" or "--registry-root" => true,
        _ => false
    };

    private static string? RequireValue(string name, string? value) => value?.Trim();

    private static bool TryParseCommand(string token, out HostCommand command)
    {
        switch (token.ToLowerInvariant())
        {
            case "--register": command = HostCommand.Register; return true;
            case "--unregister": command = HostCommand.Unregister; return true;
            case "--status": command = HostCommand.Status; return true;
            case "--verify": command = HostCommand.Verify; return true;
            default: command = HostCommand.Host; return false;
        }
    }

    private static bool IsHelp(string token) =>
        token is "-h" or "-?" or "/?" || string.Equals(token, "--help", StringComparison.OrdinalIgnoreCase);

    private static bool IsOption(string token) =>
        token.StartsWith("-", StringComparison.Ordinal) || token == "/?";

    private static bool LooksBrowserSupplied(string[] args)
    {
        foreach (string raw in args)
        {
            string token = raw.Trim();
            if (token.StartsWith(ChromeOriginPrefix, StringComparison.OrdinalIgnoreCase)) return true;
            if (token.StartsWith(FirefoxOriginPrefix, StringComparison.OrdinalIgnoreCase)) return true;
            if (token.StartsWith(ParentWindowPrefix, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }
}
