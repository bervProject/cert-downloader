using CertDownloader.Providers.Microsoft;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

public static class UnrecognizedDateTextGenerators
{
    private const string Letters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ";

    // Null, empty, whitespace-only, and digit-free text (optionally label-prefixed) never hold a date.
    public static Arbitrary<string?> UnrecognizedTextArb()
    {
        var blank = Gen.Elements(' ', '\t', '\r', '\n', '\u00A0').ArrayOf()
            .Select(chars => (string?)new string(chars));
        var words = Gen.Elements(Letters.ToCharArray().Concat(new[] { ' ', ':', '.', ',', '-', '/' }).ToArray())
            .ArrayOf().Select(chars => (string?)new string(chars));
        var labelled = Gen.Elements("Expires on: ", "Issued: ", "Earned on: ")
            .SelectMany(label => words.Select(w => (string?)(label + w)));
        return Gen.OneOf(Gen.Constant<string?>(null), blank, words, labelled).ToArbitrary();
    }
}

public class MicrosoftParseDateUnrecognizedTextProperties
{
    // Feature: certification-validity-dates, Property 4: Unrecognized date text yields no date
    // **Validates: Requirements 2.6**
    [Property(MaxTest = 200, Arbitrary = new[] { typeof(UnrecognizedDateTextGenerators) })]
    public bool UnrecognizedText_YieldsNullWithoutThrowing(string? text) =>
        MicrosoftListParser.ParseDate(text) is null;
}
