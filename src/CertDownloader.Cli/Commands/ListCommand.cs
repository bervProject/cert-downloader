using System.CommandLine;

namespace CertDownloader.Cli.Commands;

public static class ListCommand
{
    public static Command Create(CliServices services)
    {
        var provider = new Argument<string>("provider") { Description = "Provider name, for example microsoft." };
        var headed = new Option<bool>("--headed") { Description = "Show the browser window (troubleshooting)." };
        var noProgress = new Option<bool>("--no-progress") { Description = "Do not show progress on standard error." };
        var command = new Command("list", "List certifications without downloading.") { provider, headed, noProgress };
        command.SetAction((parseResult, ct) => CommandHelpers.RunAsync(async () =>
        {
            var p = CommandHelpers.TryGetProvider(services, parseResult.GetValue(provider)!);
            if (p is null) return ExitCodes.ConfigError;
            if (parseResult.GetValue(headed)) services.Config.Headless = false;
            if (!await p.IsAuthenticatedAsync(ct))
            {
                Console.Error.WriteLine(RunSummaryPrinter.LoginRequiredMessage(p.Name));
                return ExitCodes.LoginRequired;
            }
            IReadOnlyList<CertDownloader.Core.Certification> certs;
            using (var reporter = CommandHelpers.CreateReporter(
                       parseResult.GetValue(noProgress), Console.Error, !Console.IsErrorRedirected))
            {
                certs = await p.ListAsync(reporter, ct);
            }
            foreach (var cert in certs)
                Console.WriteLine($"{cert.Id}\t{cert.EarnedOn?.ToString("yyyy-MM-dd") ?? "-"}\t{cert.Title}");
            Console.WriteLine($"{certs.Count} certification(s).");
            return ExitCodes.Success;
        }));
        return command;
    }
}
