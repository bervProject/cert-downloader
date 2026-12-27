using CertDownloader.Providers.Microsoft;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

public sealed record StartDatePair(DateOnly? FromPage, DateOnly? EarnedOn);

public static class StartDatePairGenerators
{
    private static Gen<DateOnly?> OptionalDate =>
        Gen.OneOf(
            Gen.Constant<DateOnly?>(null),
            Gen.Choose(0, 36524).Select(o => (DateOnly?)new DateOnly(2000, 1, 1).AddDays(o)));

    public static Arbitrary<StartDatePair> StartDatePairArb() =>
        OptionalDate.SelectMany(p => OptionalDate.Select(e => new StartDatePair(p, e))).ToArbitrary();
}

public class MicrosoftResolveStartDateProperties
{
    // Feature: certification-validity-dates, Property 5: Start date resolution prefers the page value
    // **Validates: Requirements 2.4, 2.5**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(StartDatePairGenerators) })]
    public bool ResolveStartDate_PrefersPageValueThenEarnedOn(StartDatePair p)
    {
        var result = MicrosoftProvider.ResolveStartDate(p.FromPage, p.EarnedOn);
        var expected = p.FromPage.HasValue ? p.FromPage : p.EarnedOn;
        return result == expected && (result is not null || (p.FromPage is null && p.EarnedOn is null));
    }
}
