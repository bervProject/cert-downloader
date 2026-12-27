using CertDownloader.Core.Configuration;
using CertDownloader.Providers.Microsoft;
using Microsoft.Playwright;

namespace CertDownloader.Tests;

/// <summary>
/// Example tests for the validity date selectors and <c>MicrosoftProvider.ReadDateAsync</c>.
/// Page tests return early (pass vacuously) when Chromium is not installed.
/// </summary>
public class MicrosoftValidityDatesExampleTests
{
    private const string Html =
        "<!doctype html><html><body>" +
        "<span id=\"start\">Issued: March 5, 2023</span>" +
        "<span id=\"expires\">Expires on: 2025-04-06</span>" +
        "<span id=\"junk\">no date here</span>" +
        "</body></html>";

    /// <summary>**Validates: Requirements 2.9**</summary>
    [Fact]
    public void Selectors_DefaultToCredentialVerificationItems()
    {
        var selectors = new MicrosoftSelectors();
        Assert.Equal("startDate", MicrosoftSelectors.Names.StartDate);
        Assert.Equal("expirationDate", MicrosoftSelectors.Names.ExpirationDate);
        Assert.Equal("[data-test-id='credential-verification'] li:has-text('Earned on')", selectors.StartDate);
        Assert.Equal("[data-test-id='credential-verification'] li:has-text('Expires on')", selectors.ExpirationDate);
    }

    /// <summary>**Validates: Requirements 2.8**</summary>
    [Fact]
    public void Selectors_ConfigOverridesReplaceDateDefaults()
    {
        var config = new ProviderConfiguration();
        config.Selectors[MicrosoftSelectors.Names.StartDate] = "#start";
        config.Selectors[MicrosoftSelectors.Names.ExpirationDate] = "#expires";

        var selectors = new MicrosoftSelectors(config);

        Assert.Equal("#start", selectors.StartDate);
        Assert.Equal("#expires", selectors.ExpirationDate);
    }

    /// <summary>**Validates: Requirements 2.1, 2.2**</summary>
    [Fact]
    public Task ReadDate_MatchingSelector_ReturnsParsedDate() => WithPageAsync(async page =>
    {
        Assert.Equal(new DateOnly(2023, 3, 5), await MicrosoftProvider.ReadDateAsync(page, "#start", 5000));
        Assert.Equal(new DateOnly(2025, 4, 6), await MicrosoftProvider.ReadDateAsync(page, "#expires", 5000));
    });

    /// <summary>**Validates: Requirements 2.7**</summary>
    [Fact]
    public Task ReadDate_NoMatchingElement_ReturnsNull() => WithPageAsync(async page =>
        Assert.Null(await MicrosoftProvider.ReadDateAsync(page, "#missing", 5000)));

    /// <summary>**Validates: Requirements 2.7**</summary>
    [Fact]
    public Task ReadDate_UnrecognizedText_ReturnsNull() => WithPageAsync(async page =>
        Assert.Null(await MicrosoftProvider.ReadDateAsync(page, "#junk", 5000)));

    /// <summary>**Validates: Requirements 2.7**</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public Task ReadDate_BlankSelector_ReturnsNull(string? selector) => WithPageAsync(async page =>
        Assert.Null(await MicrosoftProvider.ReadDateAsync(page, selector, 5000)));

    /// <summary>**Validates: Requirements 2.7**</summary>
    [Fact]
    public Task ReadDate_ThrowingSelector_ReturnsNull() => WithPageAsync(async page =>
        // A malformed selector makes Playwright throw a PlaywrightException.
        Assert.Null(await MicrosoftProvider.ReadDateAsync(page, "css=[", 5000)));

    private static async Task WithPageAsync(Func<IPage, Task> body)
    {
        using var playwright = await Playwright.CreateAsync();
        IBrowser browser;
        try
        {
            browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true });
        }
        catch (PlaywrightException)
        {
            // Browsers not installed (run `playwright install chromium`); skip gracefully.
            return;
        }

        await using (browser)
        {
            var page = await browser.NewPageAsync();
            await page.SetContentAsync(Html);
            await body(page);
        }
    }
}
