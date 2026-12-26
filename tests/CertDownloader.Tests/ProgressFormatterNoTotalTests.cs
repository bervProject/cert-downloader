using CertDownloader.Cli;
using CertDownloader.Core;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
namespace CertDownloader.Tests;

public class ProgressFormatterNoTotalTests
{
    // Totals that are unusable: null, zero or negative.
    private static Gen<int?> UnusableTotals() =>
        Gen.OneOf(
            Gen.Constant<int?>(null),
            Gen.Choose(int.MinValue, 0).Select(t => (int?)t));

    private static Gen<ProgressUpdate> Updates() =>
        Gen.Zip(
            Gen.Zip(
                Gen.Elements(ProgressPhase.List, ProgressPhase.Download),
                Gen.Choose(-1000, 1_000_000)),
            Gen.Zip(UnusableTotals(), Messages()))
            .Select(t => new ProgressUpdate(t.Item1.Item1, t.Item1.Item2, t.Item2.Item1, t.Item2.Item2));

    // Messages must not contain '%' themselves, since the property is about the formatter's own output.
    private static Gen<string?> Messages() =>
        Gen.Elements<string?>(null, "", "12 certifications", "AZ-900: Azure Fundamentals", "Title with spaces");

    // Feature: progress-percentage-indicators, Property 7: No percentage without a usable total
    // **Validates: Requirements 2.2, 2.4**
    [Property(MaxTest = 100)]
    public Property Format_HasNoPercentSign_WhenTotalIsMissingOrNotPositive() =>
        Prop.ForAll(Updates().ToArbitrary(), update =>
        {
            var line = ProgressFormatter.Format(update);
            return line is not null && !line.Contains('%');
        });
}
