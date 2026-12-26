using System.Text.RegularExpressions;
using CertDownloader.Cli;
using CertDownloader.Core;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
namespace CertDownloader.Tests;

public class ConsoleProgressReporterThrottleTests
{
    private static readonly Regex PercentBadge = new(@"\[\s*(\d+)%\]", RegexOptions.Compiled);

    // A positive total and a non-decreasing sequence of completed counts in 0..total.
    private static Gen<(int Total, int[] Completed)> Inputs() =>
        Gen.Choose(1, 500).SelectMany(total =>
            Gen.Choose(0, total).ArrayOf().Select(xs =>
            {
                Array.Sort(xs);
                return (total, xs);
            }));

    // Feature: progress-percentage-indicators, Property 8: Non-interactive throttling
    // **Validates: Requirements 3.4**
    [Property(MaxTest = 100)]
    public Property NonInteractive_DownloadLinesRiseByTenPointsExceptFinal() =>
        Prop.ForAll(Inputs().ToArbitrary(), input =>
        {
            var (total, completedSeq) = input;
            var writer = new StringWriter();
            using (var reporter = new ConsoleProgressReporter(writer, interactive: false))
            {
                foreach (var c in completedSeq)
                    reporter.Report(new ProgressUpdate(ProgressPhase.Download, c, total, null));
            }

            var percentages = writer.ToString()
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(l => PercentBadge.Match(l))
                .Select(m => m.Success ? int.Parse(m.Groups[1].Value) : -1)
                .ToList();

            if (percentages.Any(p => p < 0)) return false;

            // Lines at 100% are the finished phase (Completed == Total) and are exempt.
            for (var i = 1; i < percentages.Count; i++)
            {
                if (percentages[i] == 100) continue;
                if (percentages[i] - percentages[i - 1] < 10) return false;
            }
            return true;
        });
}
