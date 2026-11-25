namespace NovaDM.NativeHost.Cli;

/// <summary>
/// <c>--unregister</c>: remove the per-user registry keys (and, by default, the generated manifests).
/// Idempotent: unregistering an absent registration reports success.
/// </summary>
internal static class UnregisterCommand
{
    public static int Execute(HostOptions options, ConsoleReporter reporter)
    {
        if (!ManagementRunner.TryResolveHostExecutable(options.HostExecutablePath, out string hostPath, out string? hostError))
        {
            // Unregistering must work even when the host binary is gone; fall back to the default
            // manifest folder so the files can still be cleaned up.
            reporter.Detail(hostError!);
            hostPath = Path.Combine(BrowserIntegrationDefaults.DefaultOutputDirectory, ManagementRunner.HostExecutableName);
        }

        BrowserIntegrationOptions integration = ManagementRunner.BuildIntegrationOptions(options, hostPath);
        var service = new BrowserRegistrationService(integration);

        reporter.Line("NovaDM native messaging host unregistration");
        reporter.Blank();

        var results = new List<object>();
        int failures = 0;

        foreach (BrowserTarget target in options.Browsers)
        {
            string browserName = BrowserTargets.ToCliName(target);
            string hostKeyPath = BrowserRegistry.GetHostKeyPath(target, integration.HostName, integration.RegistryRootOverride);

            try
            {
                bool removed = service.Unregister(target, options.KeepManifests);

                if (removed) reporter.Line($"[ok]   {browserName} registration removed");
                else reporter.Line($"[ok]   {browserName} was not registered");

                reporter.Detail($"registry HKCU\\{hostKeyPath}");

                results.Add(new
                {
                    browser = browserName,
                    removed,
                    hostKeyPath = "HKCU\\" + hostKeyPath
                });
            }
            catch (BrowserRegistryException ex)
            {
                failures++;
                reporter.Line($"[fail] {browserName}");
                reporter.Error($"Could not unregister {browserName}: {ex.Message}");

                results.Add(new
                {
                    browser = browserName,
                    removed = false,
                    hostKeyPath = "HKCU\\" + hostKeyPath,
                    error = ex.Message
                });
            }
        }

        reporter.Blank();
        reporter.Line(failures == 0
            ? "Unregistration complete."
            : $"{failures} of {options.Browsers.Count} browser unregistrations failed.");

        reporter.Json(new
        {
            command = "unregister",
            failures,
            browsers = results
        });

        return failures == 0 ? ExitCodes.Success : ExitCodes.VerificationFailed;
    }
}
