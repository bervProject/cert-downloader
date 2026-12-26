using System.CommandLine;
using CertDownloader.Core;

namespace CertDownloader.Cli.Commands;

public static class LoginCommand
{
    public static Command Create(CliServices services)
    {
        var provider = new Argument<string>("provider") { Description = "Provider name, for example microsoft." };
        var command = new Command("login", "Open a headed browser so you can sign in.") { provider };
        command.SetAction((parseResult, ct) => CommandHelpers.RunAsync(async () =>
        {
            var p = CommandHelpers.TryGetProvider(services, parseResult.GetValue(provider)!);
            if (p is null) return ExitCodes.ConfigError;
            await p.LoginInteractiveAsync(ct);
            Console.WriteLine($"Session saved for '{p.Name}'.");
            return ExitCodes.Success;
        }));
        return command;
    }
}
