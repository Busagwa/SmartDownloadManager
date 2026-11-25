namespace NovaDM.NativeHost.Cli;

/// <summary>
/// <c>--verify</c>: the pass/fail gate for the whole native messaging registration.
/// It never trusts the writer: every manifest is re-read from disk and checked structurally, every
/// registry value is read back through the same code path the browser uses, and the published host
/// is launched in stdio mode to prove it answers the protocol.
/// </summary>
internal static class VerifyCommand
{
    private sealed record Check(string Name, bool Passed, string? Detail);

    public static async Task<int> ExecuteAsync(HostOptions options, ConsoleReporter reporter)
    {
        if (!ManagementRunner.TryResolveHostExecutable(options.HostExecutablePath, out string hostPath, out string? hostError))
        {
            reporter.Error(hostError!);
            return ExitCodes.PreconditionFailed;
        }

        BrowserIntegrationOptions integration = ManagementRunner.BuildIntegrationOptions(options, hostPath);
        var service = new BrowserRegistrationService(integration);
        var checks = new List<Check>
        {
            new("host/executable", File.Exists(integration.NormalizedHostPath), integration.NormalizedHostPath)
        };

        foreach (BrowserTarget target in options.Browsers)
            AddBrowserChecks(service, integration, target, checks);

        if (!options.SkipHandshake)
        {
            HostHandshakeResult handshake = await HostHandshake
                .RunAsync(integration.NormalizedHostPath, TimeSpan.FromSeconds(15))
                .ConfigureAwait(false);

            checks.Add(new Check("host/handshake", handshake.Success, handshake.Detail));
        }

        int passed = checks.Count(c => c.Passed);
        int failed = checks.Count - passed;

        reporter.Line("Verifying NovaDM native messaging host");
        reporter.Line($"  host executable : {integration.NormalizedHostPath}");
        reporter.Line($"  manifest folder : {integration.NormalizedOutputDirectory}");
        reporter.Blank();

        foreach (Check check in checks)
        {
            reporter.Line(check.Passed ? $"[PASS] {check.Name}" : $"[FAIL] {check.Name}");
            if (!string.IsNullOrWhiteSpace(check.Detail)) reporter.Detail(check.Detail);
        }

        reporter.Blank();
        reporter.Line($"{passed} passed, {failed} failed.");

        if (failed > 0)
        {
            reporter.Error($"{failed} verification check(s) failed.");
        }

        reporter.Json(new
        {
            command = "verify",
            hostExecutable = integration.NormalizedHostPath,
            outputDirectory = integration.NormalizedOutputDirectory,
            passed,
            failed,
            checks = checks.Select(c => new { name = c.Name, passed = c.Passed, detail = c.Detail })
        });

        return failed == 0 ? ExitCodes.Success : ExitCodes.VerificationFailed;
    }

    private static void AddBrowserChecks(
        BrowserRegistrationService service,
        BrowserIntegrationOptions integration,
        BrowserTarget target,
        List<Check> checks)
    {
        string browserName = BrowserTargets.ToCliName(target);

        BrowserRegistrationStatus status;
        try
        {
            status = service.Evaluate(target);
        }
        catch (BrowserRegistryException ex)
        {
            checks.Add(new Check($"registration/{browserName}", false, ex.Message));
            return;
        }

        checks.Add(new Check($"registration/{browserName}", status.IsRegistered,
            status.IsRegistered ? status.ManifestPath : $"{status.State}: {status.Detail}"));

        string expectedManifestPath = NativeHostManifestBuilder.GetManifestPath(integration, target);
        string manifestPath = status.ManifestPath ?? expectedManifestPath;

        if (!File.Exists(manifestPath))
        {
            checks.Add(new Check($"manifest/{browserName}", false, $"missing: {manifestPath}"));
            return;
        }

        ParsedNativeHostManifest? manifest = null;
        string? parseError = null;
        try
        {
            manifest = NativeHostManifestBuilder.ReadManifest(manifestPath);
        }
        catch (NativeHostManifestException ex)
        {
            parseError = ex.Message;
        }

        if (manifest is null)
        {
            checks.Add(new Check($"manifest/{browserName}", false, parseError));
            return;
        }

        // Schema: every field a browser requires, validated independently of how it was written.
        var problems = new List<string>();
        if (!string.Equals(manifest.Name, integration.HostName, StringComparison.Ordinal))
            problems.Add($"name is '{manifest.Name}' instead of '{integration.HostName}'");
        if (string.IsNullOrWhiteSpace(manifest.Description))
            problems.Add("description is empty");
        if (!string.Equals(manifest.Type, BrowserIntegrationDefaults.TransportType, StringComparison.Ordinal))
            problems.Add($"type is '{manifest.Type}' instead of '{BrowserIntegrationDefaults.TransportType}'");
        if (string.IsNullOrWhiteSpace(manifest.Path))
            problems.Add("path is missing");
        else if (!Path.IsPathRooted(manifest.Path))
            problems.Add($"path is not absolute: {manifest.Path}");
        else if (!File.Exists(manifest.Path))
            problems.Add($"path does not exist: {manifest.Path}");

        checks.Add(new Check($"manifest/{browserName}/schema", problems.Count == 0,
            problems.Count == 0 ? null : string.Join("; ", problems)));

        // The host path must be the one this build publishes, not a stale copy from another folder.
        bool pathMatches = !string.IsNullOrWhiteSpace(manifest.Path) &&
                           PathsEqual(manifest.Path, integration.NormalizedHostPath);
        checks.Add(new Check($"manifest/{browserName}/host-path", pathMatches,
            pathMatches ? null : $"expected {integration.NormalizedHostPath}, found {manifest.Path}"));

        // Exactly one identity list, and it must be the expected one.
        IReadOnlyList<string> expected = NativeHostManifestBuilder.GetExpectedIdentities(integration, target);
        if (BrowserTargets.IsChromium(target))
        {
            bool ok = manifest.AllowedOrigins.SequenceEqual(expected, StringComparer.Ordinal) &&
                      manifest.AllowedExtensions.Count == 0;
            checks.Add(new Check($"manifest/{browserName}/allowed_origins", ok,
                ok ? null : $"expected [{string.Join(", ", expected)}]; found origins [{string.Join(", ", manifest.AllowedOrigins)}] " +
                            $"and extensions [{string.Join(", ", manifest.AllowedExtensions)}]"));
        }
        else
        {
            bool ok = manifest.AllowedExtensions.SequenceEqual(expected, StringComparer.Ordinal) &&
                      manifest.AllowedOrigins.Count == 0;
            checks.Add(new Check($"manifest/{browserName}/allowed_extensions", ok,
                ok ? null : $"expected [{string.Join(", ", expected)}]; found extensions [{string.Join(", ", manifest.AllowedExtensions)}] " +
                            $"and origins [{string.Join(", ", manifest.AllowedOrigins)}]"));
        }

        // The browser reads the registry value, so verify that value, not the path we intended to write.
        string? pointer = BrowserRegistry.GetManifestPointer(target, integration.HostName, integration.RegistryRootOverride);
        bool pointerOk = !string.IsNullOrWhiteSpace(pointer) && PathsEqual(pointer, expectedManifestPath);
        checks.Add(new Check($"registry/{browserName}", pointerOk,
            pointerOk ? "HKCU\\" + status.HostKeyPath : $"points at {pointer ?? "<none>"}, expected {expectedManifestPath}"));
    }

    private static bool PathsEqual(string left, string right)
    {
        try
        {
            return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }
}
