using System.Text.Json;
using CertDownloader.Core;
using CertDownloader.Providers.Microsoft;

namespace CertDownloader.Tests;

/// <summary>
/// Parsing tests for <see cref="MicrosoftListParser"/>. The fixture is partly synthetic (see the note in
/// Fixtures/microsoft-cards.synthetic.json): URL shapes come from a Playwright recording, titles and dates do not.
/// Validates: Requirements 3.1, 3.3
/// </summary>
public class MicrosoftListParserTests
{
    private static readonly Uri PageUri = new("https://learn.microsoft.com/en-us/users/berviantoleo/credentials");

    private sealed record FixtureCard(string? Href, string? Title, string? DateText, string? DateAttribute);

    private sealed record Fixture(string PageUrl, List<FixtureCard> Cards);

    private static (Uri Page, List<RawCertificationCard> Cards) LoadFixture()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "microsoft-cards.synthetic.json");
        var fixture = JsonSerializer.Deserialize<Fixture>(
            File.ReadAllText(path),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        return (new Uri(fixture.PageUrl),
            fixture.Cards.Select(c => new RawCertificationCard(c.Href, c.Title, c.DateText, c.DateAttribute)).ToList());
    }

    [Fact]
    public void ParseCards_FixtureDropsEmptyCardsAndDuplicates()
    {
        var (page, cards) = LoadFixture();

        var result = MicrosoftListParser.ParseCards(cards, page);

        Assert.Equal(
            ["azure-ai-engineer", "azure-fundamentals", "power-platform-fundamentals", "data-fundamentals"],
            result.Select(c => c.Id).ToArray());
        Assert.Equal(result.Count, result.Select(c => c.Id).Distinct().Count());
    }

    [Fact]
    public void ParseCards_FixtureFirstOccurrenceWinsOnDuplicate()
    {
        var (page, cards) = LoadFixture();

        var first = MicrosoftListParser.ParseCards(cards, page).Single(c => c.Id == "azure-ai-engineer");

        Assert.Equal("Microsoft Certified: Azure AI Engineer Associate", first.Title);
        Assert.Equal("https://learn.microsoft.com/en-us/users/berviantoleo/credentials/certification/azure-ai-engineer?tab=credentials-tab", first.DetailUrl);
    }

    [Fact]
    public void ParseCards_FixtureResolvesRelativeUrlsAndDates()
    {
        var (page, cards) = LoadFixture();

        var result = MicrosoftListParser.ParseCards(cards, page).ToDictionary(c => c.Id);

        Assert.Equal("https://learn.microsoft.com/en-us/users/berviantoleo/credentials/certification/azure-fundamentals",
            result["azure-fundamentals"].DetailUrl);
        Assert.Equal(new DateOnly(2023, 3, 5), result["azure-ai-engineer"].EarnedOn);
        Assert.Equal(new DateOnly(2022, 1, 12), result["azure-fundamentals"].EarnedOn);
        Assert.Null(result["power-platform-fundamentals"].EarnedOn);
        Assert.Null(result["data-fundamentals"].EarnedOn);
        Assert.Null(result["data-fundamentals"].DetailUrl); // javascript: href is rejected
    }

    [Theory]
    [InlineData("https://learn.microsoft.com/en-us/credentials/certifications/az-900/", "az-900")]
    [InlineData("https://learn.microsoft.com/en-us/users/berviantoleo/credentials/certification/azure-ai-engineer?tab=credentials-tab", "azure-ai-engineer")]
    [InlineData("https://learn.microsoft.com/de-de/credentials/certifications/AZ-900?tab=x#y", "az-900")]
    [InlineData("https://learn.microsoft.com/en-us/credentials/certifications/my%20cert", "my cert")]
    [InlineData("https://learn.microsoft.com/en-us/credentials", null)]
    [InlineData("https://learn.microsoft.com/", null)]
    [InlineData("not a url", null)]
    [InlineData(null, null)]
    public void DeriveId_UsesLastPathSegment(string? url, string? expected)
    {
        Assert.Equal(expected, MicrosoftListParser.DeriveId(url));
    }

    [Fact]
    public void ParseCard_WithoutLink_FallsBackToTitleSlug()
    {
        var cert = MicrosoftListParser.ParseCard(new RawCertificationCard(null, "  Azure  AI: Fundamentals! ", null), PageUri);

        Assert.NotNull(cert);
        Assert.Equal("azure-ai-fundamentals", cert.Id);
        Assert.Equal("Azure AI: Fundamentals!", cert.Title);
        Assert.Null(cert.DetailUrl);
    }

    [Fact]
    public void ParseCard_WithLinkOnly_UsesIdAsTitle()
    {
        var cert = MicrosoftListParser.ParseCard(new RawCertificationCard("/x/y/az-104", null, null), PageUri);

        Assert.NotNull(cert);
        Assert.Equal("az-104", cert.Id);
        Assert.Equal("az-104", cert.Title);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "  ")]
    [InlineData("   ", null)]
    [InlineData("javascript:void(0)", "")]
    public void ParseCard_WithNothingIdentifying_ReturnsNull(string? href, string? title)
    {
        Assert.Null(MicrosoftListParser.ParseCard(new RawCertificationCard(href, title, "March 5, 2023"), PageUri));
    }

    [Theory]
    [InlineData("March 5, 2023", 2023, 3, 5)]
    [InlineData("Mar 5, 2023", 2023, 3, 5)]
    [InlineData("5 March 2023", 2023, 3, 5)]
    [InlineData("3/5/2023", 2023, 3, 5)]
    [InlineData("2023-03-05", 2023, 3, 5)]
    [InlineData("2023-03-05T23:30:00Z", 2023, 3, 5)]
    [InlineData("Earned on: March 5, 2023", 2023, 3, 5)]
    [InlineData("  Issued:   Dec 31, 2021 ", 2021, 12, 31)]
    [InlineData("Earned on: June 9, 2024", 2024, 6, 9)]
    [InlineData("Expires on: June 10, 2027 at 6:59 AM (UTC +07:00)", 2027, 6, 10)]
    [InlineData("June 10, 2027 at 6:59 AM", 2027, 6, 10)]
    [InlineData("June 10, 2027 (UTC +07:00)", 2027, 6, 10)]
    public void ParseDate_AcceptsCommonFormats(string text, int y, int m, int d)
    {
        Assert.Equal(new DateOnly(y, m, d), MicrosoftListParser.ParseDate(text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("soon")]
    [InlineData("Earned on:")]
    public void ParseDate_ReturnsNullForBlankOrUnrecognized(string? text)
    {
        Assert.Null(MicrosoftListParser.ParseDate(text));
    }

    [Theory]
    [InlineData("https://learn.microsoft.com/id-id/credentials/certifications/azure-ai-engineer/?tab=x", "https://learn.microsoft.com/en-us/credentials/certifications/azure-ai-engineer/?tab=x")]
    [InlineData("https://learn.microsoft.com/en-us/credentials/certifications/az-104/", "https://learn.microsoft.com/en-us/credentials/certifications/az-104/")]
    [InlineData("https://learn.microsoft.com/credentials/certifications/az-104/", "https://learn.microsoft.com/credentials/certifications/az-104/")]
    public void ToEnglishUrl_RewritesLocaleSegment(string url, string expected)
    {
        Assert.Equal(expected, MicrosoftListParser.ToEnglishUrl(url));
        Assert.Equal(MicrosoftListParser.DeriveId(url), MicrosoftListParser.DeriveId(expected));
    }

    [Fact]
    public void ParseCard_EarnedDateFeedsStartDateFallback()
    {
        var cert = MicrosoftListParser.ParseCard(
            new RawCertificationCard("/en-us/credentials/certifications/az-104/", "AZ", "Earned on: June 9, 2024"), PageUri);
        Assert.Equal(new DateOnly(2024, 6, 9), MicrosoftProvider.ResolveStartDate(null, cert!.EarnedOn));
    }

    [Fact]
    public void ParseCard_PrefersDateAttributeOverText()
    {
        var cert = MicrosoftListParser.ParseCard(
            new RawCertificationCard("/c/az-900", "AZ-900", "January 1, 2000", "2024-02-29"), PageUri);

        Assert.Equal(new DateOnly(2024, 2, 29), cert!.EarnedOn);
    }

    [Fact]
    public void ParseCard_FallsBackToTextWhenAttributeUnparseable()
    {
        var cert = MicrosoftListParser.ParseCard(
            new RawCertificationCard("/c/az-900", "AZ-900", "January 1, 2000", "garbage"), PageUri);

        Assert.Equal(new DateOnly(2000, 1, 1), cert!.EarnedOn);
    }

    [Theory]
    [InlineData("/en-us/credentials/x", "https://learn.microsoft.com/en-us/credentials/x")]
    [InlineData("x/y", "https://learn.microsoft.com/en-us/users/berviantoleo/x/y")]
    [InlineData("//example.com/a", "https://example.com/a")]
    [InlineData("http://example.com/a", "http://example.com/a")]
    [InlineData("  /a  ", "https://learn.microsoft.com/a")]
    [InlineData("javascript:void(0)", null)]
    [InlineData("mailto:a@b.c", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ResolveUrl_ResolvesRelativeAndRejectsNonHttp(string? href, string? expected)
    {
        Assert.Equal(expected, MicrosoftListParser.ResolveUrl(href, PageUri));
    }

    [Fact]
    public void ParseCards_DedupesAcrossLocalesAndKeepsOrder()
    {
        var cards = new[]
        {
            new RawCertificationCard("/en-us/c/b", "B", null),
            new RawCertificationCard("/en-us/c/a", "A", null),
            new RawCertificationCard("/fr-fr/c/B", "B again", null),
        };

        var result = MicrosoftListParser.ParseCards(cards, PageUri);

        Assert.Equal(["b", "a"], result.Select(c => c.Id).ToArray());
        Assert.Equal("B", result[0].Title);
    }

    [Fact]
    public void Selectors_PageButtonSubstitutesPageNumber_AndUnobservedDefaultsAreEmpty()
    {
        var selectors = new MicrosoftSelectors();

        Assert.Equal("role=button[name=\"Page 2 of\"]", selectors.PageButton(2));
        Assert.Equal("", selectors.CertificateDownload);
        Assert.Equal("", selectors.ShareLinkField);
    }

    [Fact]
    public void Selectors_ConfigOverridesReplaceDefaults()
    {
        var config = new CertDownloader.Core.Configuration.ProviderConfiguration();
        config.Selectors[MicrosoftSelectors.Names.CertificateDownload] = "role=button[name=\"Download\"]";

        Assert.Equal("role=button[name=\"Download\"]", new MicrosoftSelectors(config).CertificateDownload);
    }
}