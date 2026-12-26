using Microsoft.Playwright;

namespace CertDownloader.Providers.Microsoft;

/// <summary>A required selector did not match. The message names the selector.</summary>
public sealed class SelectorNotFoundException(
    string selectorName, string selector, string? screenshotPath, string? htmlPath, Exception? inner = null)
    : Exception(BuildMessage(selectorName, selector, screenshotPath, htmlPath), inner)
{
    public string SelectorName { get; } = selectorName;
    public string Selector { get; } = selector;
    public string? ScreenshotPath { get; } = screenshotPath;
    public string? HtmlPath { get; } = htmlPath;

    private static string BuildMessage(string name, string selector, string? shot, string? html)
    {
        var msg = $"Selector '{name}' ({selector}) was not found.";
        if (shot is not null || html is not null)
            msg += $" Diagnostics saved: {string.Join(", ", new[] { shot, html }.Where(p => p is not null))}.";
        return msg;
    }
}

/// <summary>
/// Saves a screenshot and HTML snapshot to <c>&lt;output&gt;/&lt;provider&gt;/_diagnostics/</c> when a
/// selector fails. Never records cookies, tokens, or storage.
/// </summary>
public sealed class SelectorDiagnostics(string outputDirectory, string provider)
{
    public string DiagnosticsDirectory { get; } = Path.Combine(outputDirectory, provider, "_diagnostics");

    /// <summary>Waits for <paramref name="selector"/> to be visible; on failure saves diagnostics and throws.</summary>
    public async Task<ILocator> RequireAsync(
        IPage page, string selectorName, string selector, float? timeoutMs = null)
    {
        var locator = page.Locator(selector).First;
        try
        {
            await locator.WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Visible,
                Timeout = timeoutMs,
            });
            return locator;
        }
        catch (Exception ex) when (ex is TimeoutException or PlaywrightException)
        {
            throw await FailAsync(page, selectorName, selector, ex);
        }
    }

    /// <summary>Saves diagnostics for a failed selector and returns the exception to throw.</summary>
    public async Task<SelectorNotFoundException> FailAsync(
        IPage page, string selectorName, string selector, Exception? inner = null)
    {
        string? shot = null, html = null;
        try
        {
            Directory.CreateDirectory(DiagnosticsDirectory);
            var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss-fff");
            var baseName = $"{stamp}-{Sanitize(selectorName)}";

            var shotPath = Path.Combine(DiagnosticsDirectory, baseName + ".png");
            await page.ScreenshotAsync(new PageScreenshotOptions { Path = shotPath, FullPage = true });
            shot = shotPath;

            var htmlPath = Path.Combine(DiagnosticsDirectory, baseName + ".html");
            await File.WriteAllTextAsync(htmlPath, await page.ContentAsync());
            html = htmlPath;
        }
        catch (Exception)
        {
            // Diagnostics are best effort; still report the selector failure.
        }

        return new SelectorNotFoundException(selectorName, selector, shot, html, inner);
    }

    private static string Sanitize(string name) =>
        new(name.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
}
