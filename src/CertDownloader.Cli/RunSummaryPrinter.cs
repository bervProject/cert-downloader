using CertDownloader.Core;
namespace CertDownloader.Cli;

public static class RunSummaryPrinter
{
    public static string LoginRequiredMessage(string providerName) =>
        $"Login required. Run `login {providerName}` first.";

    public static void Print(RunSummary summary, string providerName, TextWriter output)
    {
        if (summary.NeedsLogin)
        {
            output.WriteLine(LoginRequiredMessage(providerName));
            return;
        }
        output.WriteLine($"Downloaded: {summary.Downloaded}, skipped: {summary.Skipped}, failed: {summary.Failed.Count}");
        foreach (var f in summary.Failed)
            output.WriteLine($"  FAILED {f.CertificationId}: {f.Reason}");
    }
}
