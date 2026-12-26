using System.CommandLine;
using CertDownloader.Core;

namespace CertDownloader.Cli.Commands;

public static class DownloadCommand
{
    public static Command Create(CliServices services)
    {
        var provider = new Argument<string>("provider") { Description = "Provider name, for example microsoft." };
        var output = new Option<string?>("--output") { Description = "Output directory (overrides configuration)." };
        var force = new Option<bool>("--force") { Description = "Download again even if already in the manifest." };
        var headed = new Option<bool>("--headed") { Description = "Show the browser window (troubleshooting)." };
        var noProgress = new Option<bool>("--no-progress") { Description = "Do not show progress on standard error." };
        var command = new Command("download", "List and download certification evidence.")
        {
            provider, output, force, headed, noProgress,
        };
        command.SetAction((parseResult, ct) => CommandHelpers.RunAsync(async () =>
        {
            var p = CommandHelpers.TryGetProvider(services, parseResult.GetValue(provider)!);
            if (p is null) return ExitCodes.ConfigError;
            if (parseResult.GetValue(headed)) services.Config.Headless = false;
            var outputDir = parseResult.GetValue(output);
            if (string.IsNullOrWhiteSpace(outputDir)) outputDir = services.Config.OutputDirectory;
            var options = new RunOptions(outputDir, parseResult.GetValue(force), services.Config.MaxAttempts);
            RunSummary summary;
            using (var reporter = CommandHelpers.CreateReporter(
                       parseResult.GetValue(noProgress), Console.Error, !Console.IsErrorRedirected))
            {
                summary = await services.Orchestrator.RunAsync(p, options, ct, reporter);
            }
            RunSummaryPrinter.Print(summary, p.Name, Console.Out);
            return ExitCodes.ForSummary(summary);
        }));
        return command;
    }
}
