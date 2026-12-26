using CertDownloader.Core;
namespace CertDownloader.Cli.Commands;

/// <summary>Shared helpers for command handlers.</summary>
internal static class CommandHelpers
{
    /// <summary>Resolves the provider, or prints the error and returns null.</summary>
    public static ICertificationProvider? TryGetProvider(CliServices services, string name)
    {
        try
        {
            return services.Registry.Get(name);
        }
        catch (UnknownProviderException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return null;
        }
    }

    /// <summary>Creates the progress reporter, or null when <c>--no-progress</c> was supplied.</summary>
    public static ConsoleProgressReporter? CreateReporter(bool noProgress, TextWriter writer, bool interactive) =>
        noProgress ? null : new ConsoleProgressReporter(writer, interactive);

    /// <summary>Runs a handler and maps configuration and unknown-provider errors to exit code 3.</summary>
    public static async Task<int> RunAsync(Func<Task<int>> handler)
    {
        try
        {
            return await handler();
        }
        catch (Exception ex) when (ExitCodes.ForException(ex) is not null)
        {
            Console.Error.WriteLine(ex.Message);
            return ExitCodes.ConfigError;
        }
    }
}
