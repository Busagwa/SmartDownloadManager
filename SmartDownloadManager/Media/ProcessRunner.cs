using System.Diagnostics;
using System.IO;
using System.Text;

namespace NovaDM.Media;

public sealed record CapturedOutput(int ExitCode, string StdOut, string StdErr);

public static class ProcessRunner
{
    /// <summary>Runs a process and streams stdout/stderr line by line. Cancelling kills the whole process tree.</summary>
    public static async Task<int> RunAsync(
        string exePath,
        IEnumerable<string> arguments,
        Action<string>? onStdOutLine,
        Action<string>? onStdErrLine,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo(exePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in arguments) psi.ArgumentList.Add(argument);
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["PYTHONUTF8"] = "1";

        ct.ThrowIfCancellationRequested();
        using var process = new Process { StartInfo = psi };
        process.Start();
        process.StandardInput.Close();

        using var registration = ct.Register(() => Kill(process));

        Task outTask = PumpAsync(process.StandardOutput, onStdOutLine);
        Task errTask = PumpAsync(process.StandardError, onStdErrLine);

        await process.WaitForExitAsync(CancellationToken.None);
        await Task.WhenAll(outTask, errTask);

        ct.ThrowIfCancellationRequested();
        return process.ExitCode;
    }

    /// <summary>Runs a process to completion and returns everything it wrote.</summary>
    public static async Task<CapturedOutput> RunCaptureAsync(string exePath, IEnumerable<string> arguments, CancellationToken ct)
    {
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        int code = await RunAsync(exePath, arguments,
            line => { lock (stdout) stdout.AppendLine(line); },
            line => { lock (stderr) stderr.AppendLine(line); },
            ct);
        return new CapturedOutput(code, stdout.ToString(), stderr.ToString());
    }

    private static async Task PumpAsync(StreamReader reader, Action<string>? handler)
    {
        string? line;
        while ((line = await reader.ReadLineAsync()) is not null)
        {
            if (handler is null || line.Length == 0) continue;
            try { handler(line); } catch { /* a handler bug must never stop the pipe being drained */ }
        }
    }

    private static void Kill(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch { /* already gone */ }
    }
}