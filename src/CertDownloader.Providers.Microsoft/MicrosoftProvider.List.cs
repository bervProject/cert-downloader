using CertDownloader.Core;
using Microsoft.Playwright;

namespace CertDownloader.Providers.Microsoft;

public sealed partial class MicrosoftProvider
{
    private const int MaxPages = 200;

    /// <summary>One detail link plus its card context, as read in the page.</summary>
    private sealed class CardDto
    {
        public string? Href { get; set; }
        public string? Title { get; set; }
        public string? DateText { get; set; }
        public string? DateAttribute { get; set; }
    }

    // For every detail link, finds the smallest ancestor that holds no other detail link and has an
    // element matching the title selector (CSS), then reads title and optional date from it.
    // HEURISTIC: the card markup was not observed. Selectors that are not valid CSS yield no value.
    private const string ReadCardsScript = @"(links, [titleSel, dateSel]) => {
        const q = (root, sel) => { if (!sel) return null; try { return root.querySelector(sel); } catch { return null; } };
        return links.map(a => {
            const result = { href: a.getAttribute('href'), title: null, dateText: null, dateAttribute: null };
            let node = a.parentElement;
            while (node && node !== document.body) {
                if (links.some(o => o !== a && node.contains(o))) break;
                const t = q(node, titleSel);
                if (t) {
                    result.title = t.textContent;
                    const d = q(node, dateSel);
                    if (d) { result.dateText = d.textContent; result.dateAttribute = d.getAttribute('datetime'); }
                    break;
                }
                node = node.parentElement;
            }
            return result;
        });
    }";

    /// <summary>
    /// Opens the credentials page, switches to the Certifications tab, follows "View all", then reads
    /// every "View certification details" link on each page until there is no next page button.
    /// </summary>
    public Task<IReadOnlyList<Certification>> ListAsync(CancellationToken ct) => ListAsync(null, ct);

    /// <summary>Same as <see cref="ListAsync(CancellationToken)"/>, reporting one update per page read.</summary>
    public async Task<IReadOnlyList<Certification>> ListAsync(IProgress<ProgressUpdate>? progress, CancellationToken ct)
    {
        var selectors = new MicrosoftSelectors(_config.GetProvider(Name));
        var diagnostics = new SelectorDiagnostics(_config.OutputDirectory, Name);
        var timeoutMs = _config.NavigationTimeoutSeconds * 1000f;

        await using var session = await _browserFactory.OpenAsync(Name, headed: false, ct).ConfigureAwait(false);
        var page = await session.Context.NewPageAsync().ConfigureAwait(false);

        await page.GotoAsync(CredentialsUrl, new PageGotoOptions
        {
            WaitUntil = WaitUntilState.DOMContentLoaded,
            Timeout = timeoutMs,
        }).ConfigureAwait(false);

        ct.ThrowIfCancellationRequested();

        var tab = await diagnostics.RequireAsync(page,
            MicrosoftSelectors.Names.CertificationsTab, selectors.CertificationsTab, timeoutMs).ConfigureAwait(false);
        await tab.ClickAsync(new LocatorClickOptions { Timeout = timeoutMs }).ConfigureAwait(false);

        var viewAll = await diagnostics.RequireAsync(page,
            MicrosoftSelectors.Names.CertificationsViewAll, selectors.CertificationsViewAll, timeoutMs)
            .ConfigureAwait(false);
        await viewAll.ClickAsync(new LocatorClickOptions { Timeout = timeoutMs }).ConfigureAwait(false);
        await SettleAsync(page).ConfigureAwait(false);

        await diagnostics.RequireAsync(page,
            MicrosoftSelectors.Names.DetailLink, selectors.DetailLink, timeoutMs).ConfigureAwait(false);

        var source = new PlaywrightPageSource(page, selectors, timeoutMs);
        return await PagedListCollector.CollectAsync(source, new Uri(page.Url), MaxPages, ct, progress)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Reads and advances the live certification list. Prefers the next control, falls back to the numbered
    /// page button.
    /// </summary>
    private sealed class PlaywrightPageSource(IPage page, MicrosoftSelectors selectors, float timeoutMs)
        : ICertificationPageSource
    {
        private int _pageNumber = 1;
        private string? _firstHref;

        public async Task<IReadOnlyList<RawCertificationCard>> ReadCurrentPageAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var cards = await ReadCardsAsync(page, selectors).ConfigureAwait(false);
            _firstHref = cards.FirstOrDefault()?.Href;
            return cards.Select(c => new RawCertificationCard(c.Href, c.Title, c.DateText, c.DateAttribute)).ToList();
        }

        public async Task<MorePages> HasMorePagesAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return await FindControlAsync().ConfigureAwait(false) is null ? MorePages.No : MorePages.Yes;
        }

        public async Task<bool> AdvanceAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var control = await FindControlAsync().ConfigureAwait(false);
            if (control is null)
                return false;

            await control.ClickAsync(new LocatorClickOptions { Timeout = timeoutMs }).ConfigureAwait(false);
            _pageNumber++;
            await WaitForPageChangeAsync(page, selectors, _firstHref, _pageNumber, timeoutMs, ct)
                .ConfigureAwait(false);
            return true;
        }

        /// <summary>
        /// Returns the highest page number that has a numbered page button, or null when no such button exists.
        /// Probes the configured page button selector for each page number up to <see cref="MaxPages"/>.
        /// </summary>
        public async Task<int?> GetTotalPagesAsync(CancellationToken ct)
        {
            int? highest = null;
            for (var n = 1; n <= MaxPages; n++)
            {
                ct.ThrowIfCancellationRequested();
                if (await page.Locator(selectors.PageButton(n)).CountAsync().ConfigureAwait(false) > 0)
                    highest = n;
            }

            return highest;
        }

        private async Task<ILocator?> FindControlAsync()
        {
            var next = page.Locator(selectors.PaginationNext);
            if (await next.CountAsync().ConfigureAwait(false) > 0 && !await IsDisabledAsync(next.First).ConfigureAwait(false))
                return next.First;

            var numbered = page.Locator(selectors.PageButton(_pageNumber + 1));
            if (await numbered.CountAsync().ConfigureAwait(false) > 0)
                return numbered.First;

            return null;
        }

        private static async Task<bool> IsDisabledAsync(ILocator control)
        {
            var ariaDisabled = await control.GetAttributeAsync("aria-disabled").ConfigureAwait(false);
            if (string.Equals(ariaDisabled, "true", StringComparison.OrdinalIgnoreCase))
                return true;
            return await control.GetAttributeAsync("disabled").ConfigureAwait(false) is not null;
        }
    }

    private static async Task<List<CardDto>> ReadCardsAsync(IPage page, MicrosoftSelectors selectors)
    {
        var links = page.Locator(selectors.DetailLink);
        var cards = await links.EvaluateAllAsync<List<CardDto>>(
            ReadCardsScript, new[] { selectors.Title, selectors.Date }).ConfigureAwait(false);
        return cards ?? [];
    }

    /// <summary>Waits until the first detail link differs from the previous page's first link.</summary>
    private static async Task WaitForPageChangeAsync(
        IPage page, MicrosoftSelectors selectors, string? previousFirstHref, int pageNumber,
        float timeoutMs, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        var links = page.Locator(selectors.DetailLink);
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (await links.CountAsync().ConfigureAwait(false) > 0)
            {
                var first = await links.First.GetAttributeAsync("href").ConfigureAwait(false);
                if (first != previousFirstHref)
                    return;
            }
            await Task.Delay(250, ct).ConfigureAwait(false);
        }

        throw new TransientProviderException(
            $"Page {pageNumber} of the certification list did not load new certifications in time.");
    }

    /// <summary>Gives a navigation or client-side render after a click a short chance to finish.</summary>
    private static async Task SettleAsync(IPage page)
    {
        try
        {
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle, new PageWaitForLoadStateOptions
            {
                Timeout = 5000,
            }).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // Pages with long-lived connections never go idle; continue and rely on explicit waits.
        }
    }
}
