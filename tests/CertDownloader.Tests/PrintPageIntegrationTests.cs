using System.Text;
using System.Text.RegularExpressions;
using CertDownloader.Providers.Microsoft;
using Microsoft.Playwright;

namespace CertDownloader.Tests;

/// <summary>
/// Integration checks for the PrintPage strategy against a local HTML fixture in headless Chromium.
/// Each test returns early (passes vacuously) when Playwright browsers are not installed.
/// </summary>
public class PrintPageIntegrationTests
{
    private const string CanvasSelector = "[data-test-id=\"credential-hero\"]";

    // Mimics the detail page: header, navigation and skills around a 600x400 certificate canvas.
    private const string Html =
        "<!doctype html><html><head><title>Fixture</title><style>" +
        "body{margin:24px} main{display:grid;grid-template-columns:300px 1fr;padding:40px}" +
        "#hero{width:600px;height:400px;background:#123;color:#fff}" +
        "</style></head><body>" +
        "<header style=\"height:300px\">Profile header</header>" +
        "<main><nav>Navigation</nav><div><h1>Title</h1>" +
        "<section id=\"hero\" data-test-id=\"credential-hero\">Certificate of Completion</section>" +
        "<div style=\"height:2000px\">Skills measured</div></div></main>" +
        "<footer>Footer</footer></body></html>";

    /// <summary>**Validates: Requirements 2.2**</summary>
    [Fact]
    public async Task PrintCertificateCanvas_WritesOneA4LandscapePage()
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

        var dir = Path.Combine(Path.GetTempPath(), "certdl-print-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var htmlPath = Path.Combine(dir, "fixture.html");
        var pdfPath = Path.Combine(dir, "out.pdf");
        try
        {
            await File.WriteAllTextAsync(htmlPath, Html);
            await using (browser)
            {
                var page = await browser.NewPageAsync();
                await page.GotoAsync(new Uri(htmlPath).AbsoluteUri,
                    new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 30_000 });
                await MicrosoftProvider.PrintCertificateCanvasToPdfAsync(
                    page, CanvasSelector, new SelectorDiagnostics(dir, "test"), pdfPath, 30_000);
            }

            var bytes = await File.ReadAllBytesAsync(pdfPath);
            Assert.NotEmpty(bytes);
            var text = Encoding.Latin1.GetString(bytes);
            Assert.StartsWith("%PDF-", text);

            // One A4 landscape page (841.89 x 595.28 pt).
            Assert.Single(Regex.Matches(text, @"/Type\s*/Page\b"));
            var mediaBox = Regex.Match(text, @"/MediaBox\s*\[\s*0\s+0\s+([\d.]+)\s+([\d.]+)\s*\]");
            Assert.True(mediaBox.Success, "PDF has no MediaBox.");
            // Chromium rounds A4 to whole CSS px, so allow about 1.5 pt of slack.
            Assert.InRange(double.Parse(mediaBox.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), 840.5, 844);
            Assert.InRange(double.Parse(mediaBox.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture), 594, 597);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>A page without the canvas fails with a selector error instead of printing the whole page.</summary>
    [Fact]
    public async Task PrintCertificateCanvas_MissingCanvas_ThrowsSelectorNotFound()
    {
        using var playwright = await Playwright.CreateAsync();
        IBrowser browser;
        try
        {
            browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true });
        }
        catch (PlaywrightException)
        {
            return;
        }

        var dir = Path.Combine(Path.GetTempPath(), "certdl-print-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            await using (browser)
            {
                var page = await browser.NewPageAsync();
                await page.SetContentAsync("<html><body><p>No certificate here</p></body></html>");
                var ex = await Assert.ThrowsAsync<SelectorNotFoundException>(() =>
                    MicrosoftProvider.PrintCertificateCanvasToPdfAsync(
                        page, CanvasSelector, new SelectorDiagnostics(dir, "test"),
                        Path.Combine(dir, "out.pdf"), 2_000));
                Assert.Equal(MicrosoftSelectors.Names.CertificateCanvas, ex.SelectorName);
                Assert.False(File.Exists(Path.Combine(dir, "out.pdf")));
            }
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }
}
