namespace NovaDM.NativeHost.Cli;

/// <summary>
/// <c>--register</c>: generate the manifest for each browser, point the per-user registry at it,
/// then read both back to prove the registration took effect.
/// </summary>
internal static class RegisterCommand
{
    public static int Execute(HostOptions options, ConsoleReporter reporter)
    {
        if (!ManagementRunner.TryResolveHostExecutable(options.HostExecutablePath, out string hostPath, out string? hostError))
        {
            reporter.Error(hostError!);
            return ExitCodes.PreconditionFailed;
        }

        BrowserIntegrationOptions integration;
        try
        {
            integration = ManagementRunner.BuildIntegrationOptions(options, hostPath);

            // Validate every identity before writing anything, so a bad id fails once and cleanly.
            foreach (BrowserTarget target in options.Browsers)
                NativeHostManifestBuilder.BuildText(integration, target);
        }
        catch (NativeHostManifestException ex)
        {
            reporter.Error(ex.Message);
            return ExitCodes.PreconditionFailed;
        }

        var service = new BrowserRegistrationService(integration);

        reporter.Line("NovaDM native messaging host registration");
        reporter.Line($"  host executable : {integration.NormalizedHostPath}");
        reporter.Line($"  manifest folder : {integration.NormalizedOutputDirectory}");
        reporter.Blank();

        var results = new List<object>();
        int failures = 0;

        foreach (BrowserTarget target in options.Browsers)
        {
            RegistrationOutcome outcome = service.Register(target);
            BrowserRegistrationStatus status = service.Evaluate(target);
            bool ok = outcome.Success && status.IsRegistered;

            if (ok)
            {
                reporter.Line($"[ok]   {status.BrowserName}");
                reporter.Detail($"manifest {outcome.ManifestPath}");
                reporter.Detail($"registry HKCU\\{outcome.HostKeyPath}");
            }
            else
            {
                failures++;
                reporter.Line($"[fail] {target.ToString().ToLowerInvariant()}");
                reporter.Detail(outcome.Error ?? status.Detail ?? "Registration failed.");
                reporter.Error($"Could not register {status.BrowserName}: {outcome.Error ?? status.Detail}");
            }

            results.Add(new
            {
                browser = status.BrowserName,
                state = status.State.ToString(),
                success = ok,
                manifestPath = outcome.ManifestPath,
                hostKeyPath = "HKCU\\" + outcome.HostKeyPath,
                hostExecutable = status.HostExecutablePath,
                identities = status.Identities,
                error = ok ? null : outcome.Error ?? status.Detail
            });
        }

        reporter.Blank();
        if (failures == 0)
        {
            reporter.Line("Registration complete. Restart the browser so it re-reads the registry, then run --verify.");
        }
        else
        {
            reporter.Line($"{failures} of {options.Browsers.Count} browser registrations failed.");
        }

        reporter.Json(new
        {
            command = "register",
            hostExecutable = integration.NormalizedHostPath,
            outputDirectory = integration.NormalizedOutputDirectory,
            failures,
            browsers = results
        });

        return failures == 0 ? ExitCodes.Success : ExitCodes.VerificationFailed;
    }
}
