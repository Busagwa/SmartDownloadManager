namespace NovaDM.NativeHost.Cli;

/// <summary>
/// <c>--status</c>: report what each browser would find right now, by reading the same registry
/// keys and manifest files the browser reads. Informational: always exits 0 unless a check errors.
/// </summary>
internal static class StatusCommand
{
    public static int Execute(HostOptions options, ConsoleReporter reporter)
    {
        if (!ManagementRunner.TryResolveHostExecutable(options.HostExecutablePath, out string hostPath, out string? hostError))
        {
            reporter.Detail(hostError!);
            hostPath = Path.Combine(BrowserIntegrationDefaults.DefaultOutputDirectory, ManagementRunner.HostExecutableName);
        }

        BrowserIntegrationOptions integration = ManagementRunner.BuildIntegrationOptions(options, hostPath);
        var service = new BrowserRegistrationService(integration);

        reporter.Line("NovaDM native messaging host status");
        reporter.Line($"  expected host     : {integration.NormalizedHostPath}");
        reporter.Line($"  expected manifests: {integration.NormalizedOutputDirectory}");
        reporter.Blank();

        var results = new List<object>();

        foreach (BrowserTarget target in options.Browsers)
        {
            string browserName = BrowserTargets.ToCliName(target);
            BrowserRegistrationStatus status;

            try
            {
                status = service.Evaluate(target);
            }
            catch (BrowserRegistryException ex)
            {
                reporter.Line($"[{browserName}] unreadable");
                reporter.Detail(ex.Message);
                results.Add(new
                {
                    browser = browserName,
                    state = "Unreadable",
                    error = ex.Message
                });
                continue;
            }

            reporter.Line($"[{browserName}] {status.State}");
            reporter.Detail($"registry   HKCU\\{status.HostKeyPath}");
            reporter.Detail($"manifest   {status.ManifestPath ?? "<none>"}");
            reporter.Detail($"host       {status.HostExecutablePath ?? "<none>"}");
            reporter.Detail($"identities {string.Join(", ", status.Identities)}");
            if (!string.IsNullOrWhiteSpace(status.Detail)) reporter.Detail(status.Detail);

            results.Add(new
            {
                browser = browserName,
                state = status.State.ToString(),
                registered = status.IsRegistered,
                launchable = status.IsLaunchable,
                hostKeyPath = "HKCU\\" + status.HostKeyPath,
                manifestPath = status.ManifestPath,
                hostExecutable = status.HostExecutablePath,
                identities = status.Identities,
                detail = status.Detail
            });
        }

        reporter.Blank();
        reporter.Line("Run --verify for a pass/fail gate.");
        reporter.Json(new
        {
            command = "status",
            expectedHost = integration.NormalizedHostPath,
            outputDirectory = integration.NormalizedOutputDirectory,
            browsers = results
        });

        return ExitCodes.Success;
    }
}
