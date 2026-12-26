using CertDownloader.Core;
using CertDownloader.Providers.Microsoft;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

public class PagedListCollectorProgressTests
{
    private sealed class ListPageSource(IReadOnlyList<int> cardsPerPage) : ICertificationPageSource
    {
        private int _index;

        public Task<IReadOnlyList<RawCertificationCard>> ReadCurrentPageAsync(CancellationToken ct)
        {
            var page = _index + 1;
            IReadOnlyList<RawCertificationCard> cards = Enumerable.Range(1, cardsPerPage[_index])
                .Select(c => new RawCertificationCard($"/credentials/cert-p{page}-c{c}", $"Cert {page}-{c}", null))
                .ToList();
            return Task.FromResult(cards);
        }

        public Task<MorePages> HasMorePagesAsync(CancellationToken ct) =>
            Task.FromResult(_index < cardsPerPage.Count - 1 ? MorePages.Yes : MorePages.No);

        public Task<bool> AdvanceAsync(CancellationToken ct)
        {
            _index++;
            return Task.FromResult(true);
        }
    }

    private sealed class RecordingProgress : IProgress<ProgressUpdate>
    {
        public List<ProgressUpdate> Updates { get; } = [];

        public void Report(ProgressUpdate value) => Updates.Add(value);
    }

    // Feature: progress-percentage-indicators, Property 1: List updates are one per page with cumulative counts
    /// <summary>**Validates: Requirements 1.2**</summary>
    [Property(MaxTest = 100)]
    public async Task<bool> ListUpdates_AreOnePerPage_WithCumulativeCounts(byte[] cardSeeds)
    {
        var cardsPerPage = (cardSeeds.Length == 0 ? [(byte)1] : cardSeeds.Take(12))
            .Select(b => b % 6)
            .ToList();
        var progress = new RecordingProgress();
        var pageUri = new Uri("https://learn.microsoft.com/en-us/users/me/credentials");

        await PagedListCollector.CollectAsync(
            new ListPageSource(cardsPerPage), pageUri, maxPages: 200, CancellationToken.None, progress);

        if (progress.Updates.Count != cardsPerPage.Count) return false;

        var cumulative = 0;
        for (var i = 0; i < cardsPerPage.Count; i++)
        {
            cumulative += cardsPerPage[i];
            var u = progress.Updates[i];
            if (u.Phase != ProgressPhase.List
                || u.Completed != i + 1
                || u.Message is null
                || !u.Message.StartsWith($"{cumulative} ", StringComparison.Ordinal))
                return false;
        }

        return true;
    }
}
