using CertDownloader.Providers.Microsoft;
using FsCheck.Xunit;
using Xunit;

namespace CertDownloader.Tests;

/// <summary>Property 2: failure to advance is not silent.</summary>
public class PaginationAdvanceFailureTests
{
    private static readonly Uri PageUri = new("https://learn.microsoft.com/en-us/users/me/credentials");

    /// <summary>Reports more pages on every page but fails to advance at <paramref name="failAt"/> (0-based page index), or never fails when null.</summary>
    private sealed class FailingPageSource(int pageCount, int? failAt) : ICertificationPageSource
    {
        private int _index;

        public Task<IReadOnlyList<RawCertificationCard>> ReadCurrentPageAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<RawCertificationCard>>(
                [new RawCertificationCard($"/credentials/cert-{_index}", $"Cert {_index}", null)]);

        public Task<MorePages> HasMorePagesAsync(CancellationToken ct) =>
            Task.FromResult(_index < pageCount - 1 || _index == failAt ? MorePages.Yes : MorePages.No);

        public Task<bool> AdvanceAsync(CancellationToken ct)
        {
            if (_index == failAt) return Task.FromResult(false);
            _index++;
            return Task.FromResult(true);
        }
    }

    /// <summary>**Validates: Requirements 2.5**</summary>
    [Property(MaxTest = 100)]
    public async Task<bool> FailureToAdvance_ThrowsPaginationExceptionNamingPaginationNext(byte pageSeed, byte failSeed)
    {
        var pageCount = 2 + pageSeed % 9;      // 2..10 pages
        var failAt = failSeed % (pageCount - 1); // a page before the last
        var source = new FailingPageSource(pageCount, failAt);

        try
        {
            await PagedListCollector.CollectAsync(source, PageUri, maxPages: 200, CancellationToken.None);
            return false;
        }
        catch (PaginationException ex)
        {
            return ex.Message.Contains("paginationNext", StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task MaxPagesExceeded_ThrowsPaginationException()
    {
        var source = new FailingPageSource(pageCount: 10, failAt: null);

        var ex = await Assert.ThrowsAsync<PaginationException>(() =>
            PagedListCollector.CollectAsync(source, PageUri, maxPages: 3, CancellationToken.None));

        Assert.Contains("3", ex.Message);
    }

    [Fact]
    public async Task AdvanceFailure_MessageNamesBothSelectors()
    {
        var source = new FailingPageSource(pageCount: 3, failAt: 0);

        var ex = await Assert.ThrowsAsync<PaginationException>(() =>
            PagedListCollector.CollectAsync(source, PageUri, maxPages: 200, CancellationToken.None));

        Assert.Contains("paginationNext", ex.Message);
        Assert.Contains("paginationPageButton", ex.Message);
    }
}
