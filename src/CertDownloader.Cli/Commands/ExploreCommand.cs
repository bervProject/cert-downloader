using System.CommandLine;
using CertDownloader.Core;

namespace CertDownloader.Cli.Commands;

public static class ExploreCommand
{
    public static Command Create(CliServices services)
    {
        var provider = new Argument<string>("provider") { Description = "Provider name, for example microsoft." };
        var command = new Command("explore", "Open the provider page headed with the Playwright inspector to capture selectors.")
        {
            provider,
        };
        command.SetAction((parseResult, ct) => CommandHelpers.RunAsync(async () =>
        {
            var p = CommandHelpers.TryGetProvider(services, parseResult.GetValue(provider)!);
            if (p is null) return ExitCodes.ConfigError;
            if (p is not IExplorableProvider explorable)
            {
                Console.Error.WriteLine($"Provider '{p.Name}' does not support explore.");
                return ExitCodes.ConfigError;
            }
            await explorable.ExploreAsync(ct);
            return ExitCodes.Success;
        }));
        return command;
    }
}
