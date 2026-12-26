using CertDownloader.Cli;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
namespace CertDownloader.Tests;

public class ProgressFormatterPercentageTests
{
    // Totals are positive; completed may be negative or exceed the total to exercise clamping.
    private static Gen<(int Completed, int Total)> Inputs() =>
        Gen.Zip(Gen.Choose(-1000, 1_000_000), Gen.Choose(1, 1_000_000));

    // Feature: progress-percentage-indicators, Property 6: Percentage formula and bounds
    // **Validates: Requirements 2.1, 2.3, 2.5**
    [Property(MaxTest = 100)]
    public Property Percentage_MatchesFlooredFormulaWithinBounds() =>
        Prop.ForAll(Inputs().ToArbitrary(), input =>
        {
            var (completed, total) = input;
            var actual = ProgressFormatter.Percentage(completed, total);
            var expected = (int)Math.Clamp(Math.Floor(completed * 100.0 / total), 0, 100);
            return actual is { } p && p >= 0 && p <= 100 && p == expected;
        });

    // Feature: progress-percentage-indicators, Property 6: Percentage formula and bounds
    // **Validates: Requirements 2.3**
    [Property(MaxTest = 100)]
    public Property Percentage_IsHundredWhenCompletedEqualsTotal() =>
        Prop.ForAll(Gen.Choose(1, int.MaxValue).ToArbitrary(), total =>
            ProgressFormatter.Percentage(total, total) == 100);
}
