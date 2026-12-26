using CertDownloader.Core.Configuration;
using CertDownloader.Providers.Microsoft;
using FsCheck.Xunit;
using Xunit;

namespace CertDownloader.Tests;

/// <summary>
/// Preservation tests for certification list pagination (observed on unfixed code).
/// Property 3: a single page with no pagination is returned unchanged.
/// </summary>
public class PaginationPreservationProperties
{
    private static readonly Uri PageUri = new("https://learn.microsoft.com/en-us/users/me/credentials");

    private static IReadOnlyList<RawCertificationCard> SinglePage(int count, int idOffset = 0) =>
        Enumerable.Range(1, count)
            .Select(i => new RawCertificationCard($"/credentials/cert-{(i + idOffset)}", $"Cert {i}", null))
            .ToList();

    /// <summary>**Validates: Requirements 3.1, 3.3**</summary>
    [Property(MaxTest = 100)]
    public bool SinglePage_IsReturnedAsParseCards(byte countSeed, byte dupSeed, bool addBlank)
    {
        var count = countSeed % 21; // 0..20
        var cards = SinglePage(count).ToList();
        if (count > 0 && dupSeed % 2 == 0) cards.Add(cards[dupSeed % count]); // duplicate id
        if (addBlank) cards.Add(new RawCertificationCard(null, null, null)); // unidentifiable card

        var source = new PaginationBugConditionProperties.NextOnlyPageSource([cards]);
        var raw = PaginationBugConditionProperties.UnfixedLoop(source, maxPages: 200, PageUri);

        var expected = MicrosoftListParser.ParseCards(cards, PageUri);
        var actual = MicrosoftListParser.ParseCards(raw, PageUri);
        return actual.SequenceEqual(expected) && actual.Count == count;
    }

    [Fact]
    public void CardWithNoTitleAndNoLink_IsSkipped()
    {
        var result = MicrosoftListParser.ParseCards(
            [new RawCertificationCard(null, "  ", null), new RawCertificationCard("/credentials/a", "A", null)], PageUri);
        Assert.Single(result);
        Assert.Equal("a", result[0].Id);
    }

    [Fact]
    public void PageButton_SubstitutesPageNumberInDefault()
    {
        var selectors = new MicrosoftSelectors();
        Assert.Equal("role=button[name=\"Page 2 of\"]", selectors.PageButton(2));
        Assert.Equal("role=button[name=\"Page {page} of\"]", selectors.PaginationPageButton);
    }

    [Fact]
    public void Override_ReplacesDefault_AndPageButtonUsesIt()
    {
        var config = new ProviderConfiguration();
        config.Selectors[MicrosoftSelectors.Names.PaginationPageButton] = "a[aria-label=\"Go to {page}\"]";
        config.Selectors[MicrosoftSelectors.Names.DetailLink] = "a.detail";

        var selectors = new MicrosoftSelectors(config);

        Assert.Equal("a[aria-label=\"Go to 2\"]", selectors.PageButton(2));
        Assert.Equal("a.detail", selectors.DetailLink);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void BlankOverride_IsIgnored(string blank)
    {
        var defaults = new MicrosoftSelectors();
        var config = new ProviderConfiguration();
        config.Selectors[MicrosoftSelectors.Names.PaginationPageButton] = blank;
        config.Selectors[MicrosoftSelectors.Names.DetailLink] = blank;

        var selectors = new MicrosoftSelectors(config);

        Assert.Equal(defaults.PaginationPageButton, selectors.PaginationPageButton);
        Assert.Equal(defaults.DetailLink, selectors.DetailLink);
    }

    [Fact]
    public void CancelledToken_StopsLoopBeforeReadingPage()
    {
        var source = new PaginationBugConditionProperties.NextOnlyPageSource([SinglePage(3)]);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            PaginationBugConditionProperties.UnfixedLoop(source, 200, PageUri, cts.Token));
    }

    [Fact]
    public void UnknownSelectorName_StillThrows()
    {
        Assert.Throws<KeyNotFoundException>(() => new MicrosoftSelectors().Get("doesNotExist"));
    }
}
