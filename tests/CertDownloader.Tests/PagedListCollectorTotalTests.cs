using CertDownloader.Core;
using CertDownloader.Providers.Microsoft;
using Xunit;

namespace CertDownloader.Tests;

/// <summary>Example tests: list progress updates with and without a known total page count (Requirements 1.3, 1.4).</summary>
public class PagedListCollectorTotalTests
{
    private static readonly Uri PageUri = new("https://learn.microsoft.com/en-us/users/me/credentials");

    private sealed class FakePageSource(int pageCount) : ICertificationPageSource
    {
        private int _index;

        public Task<IReadOnlyList<RawCertificationCard>> ReadCurrentPageAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<RawCertificationCard>>(
                [new RawCertificationCard($"/credentials/cert-{_index}", $"Cert {_index}", null)]);

        public Task<MorePages> HasMorePagesAsync(CancellationToken ct) =>
            Task.FromResult(_index < pageCount - 1 ? MorePages.Yes : MorePages.No);

        public Task<bool> AdvanceAsync(CancellationToken ct)
        {
            _index++;
            return Task.FromResult(true);
        }
    }

    /// <summary>Same as the fake source, but exposes a total page count.</summary>
    private sealed class TotalPageSource(int pageCount, int? total) : ICertificationPageSource
    {
        private readonly FakePageSource _inner = new(pageCount);

        public Task<IReadOnlyList<RawCertificationCard>> ReadCurrentPageAsync(CancellationToken ct) =>
            _inner.ReadCurrentPageAsync(ct);

        public Task<MorePages> HasMorePagesAsync(CancellationToken ct) => _inner.HasMorePagesAsync(ct);

        public Task<bool> AdvanceAsync(CancellationToken ct) => _inner.AdvanceAsync(ct);

        public Task<int?> GetTotalPagesAsync(CancellationToken ct) => Task.FromResult(total);
    }

    private sealed class CollectingProgress : IProgress<ProgressUpdate>
    {
        public List<ProgressUpdate> Updates { get; } = [];
        public void Report(ProgressUpdate value) => Updates.Add(value);
    }

    [Fact]
    public async Task TotalPresent_EveryListUpdateCarriesTheTotal()
    {
        var progress = new CollectingProgress();

        await PagedListCollector.CollectAsync(
            new TotalPageSource(pageCount: 3, total: 3), PageUri, maxPages: 200, CancellationToken.None, progress);

        Assert.Equal(3, progress.Updates.Count);
        Assert.All(progress.Updates, u =>
        {
            Assert.Equal(ProgressPhase.List, u.Phase);
            Assert.Equal(3, u.Total);
        });
        Assert.Equal([1, 2, 3], progress.Updates.Select(u => u.Completed));
    }

    [Fact]
    public async Task TotalAbsent_DefaultSourceYieldsUpdatesWithoutTotal()
    {
        var progress = new CollectingProgress();

        await PagedListCollector.CollectAsync(
            new FakePageSource(pageCount: 3), PageUri, maxPages: 200, CancellationToken.None, progress);

        Assert.Equal(3, progress.Updates.Count);
        Assert.All(progress.Updates, u => Assert.Null(u.Total));
    }

    [Fact]
    public async Task TotalAbsent_SourceReturningNullYieldsUpdatesWithoutTotal()
    {
        var progress = new CollectingProgress();

        await PagedListCollector.CollectAsync(
            new TotalPageSource(pageCount: 2, total: null), PageUri, maxPages: 200, CancellationToken.None, progress);

        Assert.Equal(2, progress.Updates.Count);
        Assert.All(progress.Updates, u => Assert.Null(u.Total));
    }
}
