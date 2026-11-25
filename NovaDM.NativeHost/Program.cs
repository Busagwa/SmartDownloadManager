using NovaDM.NativeHost.Cli;

namespace NovaDM.NativeHost;

internal static class Program
{
    /// <summary>
    /// Entry point for two very different modes:
    /// host mode (no management command) speaks the native messaging protocol on stdin/stdout and
    /// must never write anything else to stdout; management mode is an ordinary CLI.
    /// </summary>
    public static async Task<int> Main(string[] args)
    {
        HostInvocation invocation;
        try
        {
            invocation = HostInvocationParser.Parse(args);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("The command line could not be parsed: " + ex.Message);
            return ExitCodes.Usage;
        }

        if (invocation.Command == HostCommand.Host)
        {
            try
            {
                return await HostLoop.RunAsync(
                    Console.OpenStandardInput(),
                    Console.OpenStandardOutput(),
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                try
                {
                    await Console.Error.WriteLineAsync("The native messaging host failed: " + ex.Message).ConfigureAwait(false);
                }
                catch (IOException)
                {
                    // Nothing can be reported if stderr is gone too.
                }

                return ExitCodes.UnexpectedError;
            }
        }

        return await ManagementRunner.RunAsync(invocation).ConfigureAwait(false);
    }
}
