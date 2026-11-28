namespace NovaDM.NativeHost.Cli;

/// <summary>Shared plumbing for the management commands.</summary>
internal static class ManagementRunner
{
    public const string HostExecutableName = "NovaDM.NativeHost.exe";

    public const string HelpText = """
        NovaDM native messaging host

        Usage:
          NovaDM.NativeHost.exe [--register | --unregister | --status | --verify] [options]

        With no command the host speaks the browser native messaging protocol on stdin/stdout.
        Browsers launch it that way; running it by hand will just wait for input.

        Commands:
          --register     Generate manifests and write per-user (HKCU) registration.
          --unregister   Remove the registration and the generated manifests.
          --status       Show what each browser would currently find.
          --verify       Prove the registration and the host protocol are correct.
                         Exits 4 when any check fails.

        Options:
          --browsers <list>    chrome,edge,opera,firefox (default: chrome,edge,firefox)
          --extension-id <id>  Override the Chromium extension id (32 characters, a-p)
          --firefox-id <id>    Override the Firefox gecko id
          --host-exe <path>    Override the host executable that manifests point at
          --output <dir>       Override the manifest output directory (default: the host executable's folder)
          --registry-root <k>  Testing only: redirect registration under this HKCU subkey
          --json               Machine-readable output
          --quiet              Suppress informational output
          --skip-handshake     --verify: skip the stdio handshake
          --keep-manifests     --unregister: keep the generated manifests

        Exit codes:
          0  success
          2  usage error
          3  precondition failed (host not published, extension id invalid)
          4  registration or verification failed
          5  unexpected error

        Publish the host before registering it:
          dotnet publish NovaDM.NativeHost/NovaDM.NativeHost.csproj -c Release -r win-x64 ^
            --self-contained true -p:PublishSingleFile=false ^
            -o "%LOCALAPPDATA%\NovaDM\NativeHost"
        """;

    public static async Task<int> RunAsync(HostInvocation invocation)
    {
        var reporter = new ConsoleReporter(invocation.Options.Json, invocation.Options.Quiet);

        try
        {
            switch (invocation.Command)
            {
                case HostCommand.Register:
                    return RegisterCommand.Execute(invocation.Options, reporter);

                case HostCommand.Unregister:
                    return UnregisterCommand.Execute(invocation.Options, reporter);

                case HostCommand.Status:
                    return StatusCommand.Execute(invocation.Options, reporter);

                case HostCommand.Verify:
                    return await VerifyCommand.ExecuteAsync(invocation.Options, reporter).ConfigureAwait(false);

                case HostCommand.Help:
                    Console.Out.WriteLine(HelpText);
                    return ExitCodes.Success;

                default:
                    reporter.Error(invocation.Error ?? "The command line could not be understood.");
                    reporter.Error(string.Empty);
                    Console.Error.WriteLine(HelpText);
                    return ExitCodes.Usage;
            }
        }
        catch (Exception ex)
        {
            reporter.Error("Unexpected error: " + ex);
            return ExitCodes.UnexpectedError;
        }
    }

    /// <summary>
    /// Locates the host executable that manifests should point at. Never falls back to a path that
    /// would register something else (for example the dotnet host when running from a .dll).
    /// </summary>
    public static bool TryResolveHostExecutable(string? explicitPath, out string hostPath, out string? error)
    {
        error = null;
        hostPath = string.Empty;

        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            string candidate = Path.GetFullPath(explicitPath.Trim());
            if (!File.Exists(candidate))
            {
                error = $"The host executable does not exist: {candidate}";
                return false;
            }

            if (!string.Equals(Path.GetFileName(candidate), HostExecutableName, StringComparison.OrdinalIgnoreCase))
            {
                error = $"'{candidate}' is not {HostExecutableName}. Pass the published host executable, not the dotnet host.";
                return false;
            }

            hostPath = candidate;
            return true;
        }

        string? processPath = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(processPath) &&
            string.Equals(Path.GetFileName(processPath), HostExecutableName, StringComparison.OrdinalIgnoreCase))
        {
            hostPath = Path.GetFullPath(processPath);
            return true;
        }

        string beside = Path.Combine(AppContext.BaseDirectory, HostExecutableName);
        if (File.Exists(beside))
        {
            hostPath = Path.GetFullPath(beside);
            return true;
        }

        error = $"The host executable could not be located. Publish {HostExecutableName} first, " +
                "or pass --host-exe <path>. See --help.";
        return false;
    }

    public static BrowserIntegrationOptions BuildIntegrationOptions(HostOptions options, string hostPath)
    {
        // Every origin the host accepts: the pinned side-load id, the store ids from the per-user
        // file (Edge and Chrome assign their own because store packages cannot carry "key"), and an
        // explicit --extension-id override. De-duplicated so a file that repeats the default is harmless.
        var chromiumOrigins = new List<string> { BrowserIntegrationDefaults.ChromiumExtensionId };
        chromiumOrigins.AddRange(BrowserIntegrationDefaults.LoadExtraChromiumOrigins());
        if (!string.IsNullOrWhiteSpace(options.ChromiumExtensionId))
            chromiumOrigins.Add(options.ChromiumExtensionId.Trim());

        var distinctOrigins = chromiumOrigins
            .Where(origin => !string.IsNullOrWhiteSpace(origin))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return new BrowserIntegrationOptions
        {
            HostExecutablePath = hostPath,
            OutputDirectory = string.IsNullOrWhiteSpace(options.OutputDirectory)
                ? DefaultOutputDirectoryFor(hostPath)
                : Path.GetFullPath(options.OutputDirectory.Trim()),
            ChromiumOrigins = distinctOrigins,
            FirefoxExtensions = new[]
            {
                string.IsNullOrWhiteSpace(options.FirefoxExtensionId)
                    ? BrowserIntegrationDefaults.FirefoxExtensionId
                    : options.FirefoxExtensionId.Trim()
            },
            RegistryRootOverride = string.IsNullOrWhiteSpace(options.RegistryRootOverride)
                ? null
                : options.RegistryRootOverride.Trim()
        };
    }

    /// <summary>
    /// Manifests live next to the host executable by default. That makes a bare <c>--verify</c> work
    /// both for a development publish and for the installed layout, where the host sits in
    /// <c>{app}\NativeHost</c> and the manifests are written beside it.
    /// </summary>
    private static string DefaultOutputDirectoryFor(string hostPath)
    {
        string? directory = Path.GetDirectoryName(Path.GetFullPath(hostPath));
        return string.IsNullOrEmpty(directory)
            ? BrowserIntegrationDefaults.DefaultOutputDirectory
            : directory;
    }
}
