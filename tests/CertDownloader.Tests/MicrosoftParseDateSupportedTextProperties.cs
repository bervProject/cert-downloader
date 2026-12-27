using System.Globalization;
using CertDownloader.Providers.Microsoft;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

public sealed record DateTextCase(DateOnly Date, string Text);

public static class SupportedDateTextGenerators
{
    private static readonly string[] Formats =
        { "yyyy-MM-dd", "MMMM d, yyyy", "MMM d, yyyy", "d MMMM yyyy", "d MMM yyyy", "M/d/yyyy" };

    private static readonly string[] Labels =
        { "", "", "Expires on: ", "Issued: ", "Earned on: ", "Expiration date:  " };

    public static Arbitrary<DateTextCase> DateTextCaseArb() =>
        Gen.Choose(0, 36524).SelectMany(offset =>
            Gen.Elements(Formats).SelectMany(format =>
                Gen.Elements(Labels).Select(label =>
                {
                    var date = new DateOnly(2000, 1, 1).AddDays(offset);
                    // Labels only accompany non-ISO text starting with a letter-free value; ISO with a label also works.
                    var text = label + date.ToString(format, CultureInfo.GetCultureInfo("en-US"));
                    return new DateTextCase(date, text);
                })))
            .ToArbitrary();
}

public class MicrosoftParseDateSupportedTextProperties
{
    // Feature: certification-validity-dates, Property 3: Supported date text parses to the same date
    // **Validates: Requirements 2.3**
    [Property(MaxTest = 200, Arbitrary = new[] { typeof(SupportedDateTextGenerators) })]
    public bool SupportedDateText_ParsesToSameDate(DateTextCase c) =>
        MicrosoftListParser.ParseDate(c.Text) == c.Date;
}
