using CertDownloader.Providers.Microsoft;
using Microsoft.Playwright;

namespace CertDownloader.Tests;

/// <summary>
/// Bug condition exploration: after printing the canvas, the share button (outside the canvas) must be visible
/// and print media must not be emulated. Also covers preservation of the no-share-control flow.
/// Each test returns early (passes vacuously) when Chromium is not installed.
/// </summary>
public class ShareLinkAfterPrintTests
{
    private const string CanvasSelector = "[data-test-id=\"credential-hero\"]";

    // The share button lives in the header, a sibling of <main>, so isolation hides it.
    private const string Html =
        "<!doctype html><html><head><title>Fixture</title><style>" +
        "body{margin:24px} #hero{width:600px;height:400px;background:#123;color:#fff}" +
        "@media print{#share{display:none}}" +
        "</style></head><body>" +
        "<header><button id=\"share\" type=\"button\">Share</button></header>" +
        "<main><div><section id=\"hero\" data-test-id=\"credential-hero\">Certificate</section>" +
        "<div style=\"height:2000px\">Skills measured</div></div></main>" +
        "</body></html>";

    // Same canvas, but the page has no share control at all.
    private const string HtmlWithoutShare =
        "<!doctype html><html><head><title>Fixture</title><style>" +
        "body{margin:24px} #hero{width:600px;height:400px;background:#123;color:#fff}" +
        "</style></head><body>" +
        "<header>Header</header>" +
        "<main><div><section id=\"hero\" data-test-id=\"credential-hero\">Certificate</section>" +
        "<div style=\"height:2000px\">Skills measured</div></div></main>" +
        "</body></html>";

    /// <summary>**Validates: Requirements 1.1, 1.2, 2.1**</summary>
    [Fact]
    public async Task ShareButton_IsVisibleAndPrintMediaOff_AfterPrintingCanvas()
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

        var dir = Path.Combine(Path.GetTempPath(), "certdl-share-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var htmlPath = Path.Combine(dir, "fixture.html");
        try
        {
            await File.WriteAllTextAsync(htmlPath, Html);
            await using (browser)
            {
                var page = await browser.NewPageAsync();
                await page.GotoAsync(new Uri(htmlPath).AbsoluteUri,
                    new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 30_000 });
                await MicrosoftProvider.PrintCertificateCanvasToPdfAsync(
                    page, CanvasSelector, new SelectorDiagnostics(dir, "test"), Path.Combine(dir, "out.pdf"), 30_000);

                await MicrosoftProvider.RestorePageAfterPrintAsync(page, 30_000);

                Assert.True(await page.Locator("#share").IsVisibleAsync(),
                    "Share button is hidden after printing the canvas.");
                Assert.False(await page.EvaluateAsync<bool>("() => matchMedia('print').matches"),
                    "Print media is still emulated after printing the canvas.");
            }
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>
    /// Preservation: a page without a share control still yields a null share link and a PDF.
    /// ReadShareLinkAsync is private, so it is invoked by reflection. **Validates: Requirements 3.3**
    /// </summary>
    [Fact]
    public async Task NoShareButton_YieldsNullShareLinkAndPdf()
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

        var dir = Path.Combine(Path.GetTempPath(), "certdl-share-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var htmlPath = Path.Combine(dir, "fixture.html");
        var pdfPath = Path.Combine(dir, "out.pdf");
        try
        {
            await File.WriteAllTextAsync(htmlPath, HtmlWithoutShare);
            await using (browser)
            {
                var context = await browser.NewContextAsync();
                var page = await context.NewPageAsync();
                await page.GotoAsync(new Uri(htmlPath).AbsoluteUri,
                    new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 30_000 });

                var diagnostics = new SelectorDiagnostics(dir, "test");
                await MicrosoftProvider.PrintCertificateCanvasToPdfAsync(
                    page, CanvasSelector, diagnostics, pdfPath, 30_000);
                await MicrosoftProvider.RestorePageAfterPrintAsync(page, 30_000);

                var method = typeof(MicrosoftProvider).GetMethod("ReadShareLinkAsync",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
                Assert.NotNull(method);
                var task = (Task<string?>)method!.Invoke(null,
                    [context, page, new MicrosoftSelectors(), diagnostics, 30_000f])!;
                var link = await task;

                Assert.Null(link);
                Assert.True(File.Exists(pdfPath));
                Assert.StartsWith("%PDF-", System.Text.Encoding.Latin1.GetString(await File.ReadAllBytesAsync(pdfPath)));
            }
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }
}
