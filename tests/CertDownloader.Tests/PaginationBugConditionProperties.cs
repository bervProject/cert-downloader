using CertDownloader.Providers.Microsoft;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

/// <summary>
/// Bug condition exploration for certification list pagination.
/// Property 1: All pages are collected.
/// It failed on the unfixed loop (only page 1 returned, no error) and now drives PagedListCollector.
/// UnfixedLoop is kept only for the preservation tests.
/// </summary>
public class PaginationBugConditionProperties
{
    /// <summary>Fake page source: only the next control works; numbered buttons never match.</summary>
    internal sealed class NextOnlyPageSource(IReadOnlyList<IReadOnlyList<RawCertificationCard>> pages)
    {
        private int _index;

        public IReadOnlyList<RawCertificationCard> ReadCurrentPage() => pages[_index];

        /// <summary>Numbered button lookup (selectors.PageButton(n)): never matches.</summary>
        public int NumberedButtonCount(int pageNumber) => 0;

        public bool NextControlEnabled => _index < pages.Count - 1;

        public void ClickNext() => _index++;
    }

    /// <summary>Adapts <see cref="NextOnlyPageSource"/> to the collector's page source: only the next control advances.</summary>
    internal sealed class NextOnlyCertificationPageSource(NextOnlyPageSource inner) : ICertificationPageSource
    {
        public Task<IReadOnlyList<RawCertificationCard>> ReadCurrentPageAsync(CancellationToken ct) =>
            Task.FromResult(inner.ReadCurrentPage());

        public Task<MorePages> HasMorePagesAsync(CancellationToken ct) =>
            Task.FromResult(inner.NextControlEnabled ? MorePages.Yes : MorePages.No);

        public Task<bool> AdvanceAsync(CancellationToken ct)
        {
            if (!inner.NextControlEnabled) return Task.FromResult(false);
            inner.ClickNext();
            return Task.FromResult(true);
        }
    }

    /// <summary>
    /// The current loop logic from MicrosoftProvider.ListAsync, extracted unchanged except that browser
    /// calls are replaced by the fake source. Does not use the next control (the unfixed code has none).
    /// </summary>
    internal static IReadOnlyList<RawCertificationCard> UnfixedLoop(NextOnlyPageSource source, int maxPages, Uri pageUri, CancellationToken ct = default)
    {
        var rawCards = new List<RawCertificationCard>();
        for (var pageNumber = 1; pageNumber <= maxPages; pageNumber++)
        {
            ct.ThrowIfCancellationRequested();
            rawCards.AddRange(source.ReadCurrentPage());

            if (source.NumberedButtonCount(pageNumber + 1) == 0)
                break;

            source.ClickNext(); // original: next.First.ClickAsync(...)
        }
        return rawCards;
    }

    private static IReadOnlyList<IReadOnlyList<RawCertificationCard>> BuildPages(int pageCount, int cardsPerPage)
    {
        var pages = new List<IReadOnlyList<RawCertificationCard>>();
        for (var p = 1; p <= pageCount; p++)
        {
            var cards = new List<RawCertificationCard>();
            for (var c = 1; c <= cardsPerPage; c++)
                cards.Add(new RawCertificationCard($"/credentials/cert-p{p}-c{c}", $"Cert {p}-{c}", null));
            pages.Add(cards);
        }
        return pages;
    }

    /// <summary>**Validates: Requirements 1.1, 1.2, 1.3, 2.1, 2.3**</summary>
    [Property(MaxTest = 100)]
    public async Task<bool> AllPagesAreCollected_WhenOnlyNextControlWorks(byte pageSeed, byte cardSeed)
    {
        var pageCount = 2 + pageSeed % 9;     // 2..10 pages
        var cardsPerPage = 1 + cardSeed % 8;  // 1..8 cards
        var pageUri = new Uri("https://learn.microsoft.com/en-us/users/me/credentials");
        var pages = BuildPages(pageCount, cardsPerPage);
        var source = new NextOnlyCertificationPageSource(new NextOnlyPageSource(pages));

        var result = await PagedListCollector.CollectAsync(source, pageUri, maxPages: 200, CancellationToken.None);

        return result.Count == pageCount * cardsPerPage;
    }
}
