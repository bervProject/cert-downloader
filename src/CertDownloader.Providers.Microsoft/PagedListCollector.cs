using CertDownloader.Core;

namespace CertDownloader.Providers.Microsoft;

/// <summary>Whether the list has a page after the current one.</summary>
public enum MorePages
{
    No,
    Yes,
}

/// <summary>Reads one page of the certification list at a time and moves to the next page.</summary>
public interface ICertificationPageSource
{
    /// <summary>Reads the cards on the page currently shown.</summary>
    Task<IReadOnlyList<RawCertificationCard>> ReadCurrentPageAsync(CancellationToken ct);

    /// <summary>Reports whether a page follows the current one.</summary>
    Task<MorePages> HasMorePagesAsync(CancellationToken ct);

    /// <summary>Moves to the next page. Returns true when the page changed, false when it could not advance.</summary>
    Task<bool> AdvanceAsync(CancellationToken ct);

    /// <summary>Returns the total page count when the pagination control exposes it, otherwise null.</summary>
    Task<int?> GetTotalPagesAsync(CancellationToken ct) => Task.FromResult<int?>(null);
}

/// <summary>
/// Raised when the list reports more pages but the loop cannot reach them. Not a
/// <see cref="TransientProviderException"/>, so the orchestrator does not retry it.
/// </summary>
public sealed class PaginationException(string message) : Exception(message);

/// <summary>Collects every page of the certification list from an <see cref="ICertificationPageSource"/>.</summary>
public static class PagedListCollector
{
    private const string SelectorHint =
        "Check the 'paginationNext' and 'paginationPageButton' selectors under providers.microsoft.selectors "
        + "(use the explore command to find the control's accessible name).";

    /// <summary>
    /// Reads pages in order until the source reports no further page. Throws <see cref="PaginationException"/>
    /// when more pages exist but advancing fails, or when more than <paramref name="maxPages"/> pages are read.
    /// </summary>
    public static async Task<IReadOnlyList<Certification>> CollectAsync(
        ICertificationPageSource source, Uri pageUri, int maxPages, CancellationToken ct,
        IProgress<ProgressUpdate>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(pageUri);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPages, 1);

        var rawCards = new List<RawCertificationCard>();
        int? totalPages = null;
        for (var pageNumber = 1; ; pageNumber++)
        {
            ct.ThrowIfCancellationRequested();

            rawCards.AddRange(await source.ReadCurrentPageAsync(ct).ConfigureAwait(false));

            if (progress is not null)
            {
                if (pageNumber == 1)
                {
                    try
                    {
                        totalPages = await source.GetTotalPagesAsync(ct).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        totalPages = null;
                    }
                }

                try
                {
                    progress.Report(new ProgressUpdate(
                        ProgressPhase.List, pageNumber, totalPages, $"{rawCards.Count} certifications"));
                }
                catch
                {
                    // A faulty progress receiver must never fail the listing.
                }
            }

            if (await source.HasMorePagesAsync(ct).ConfigureAwait(false) == MorePages.No)
                break;

            if (pageNumber >= maxPages)
                throw new PaginationException(
                    $"The certification list still has more pages after {maxPages} pages; stopping. {SelectorHint}");

            ct.ThrowIfCancellationRequested();

            if (!await source.AdvanceAsync(ct).ConfigureAwait(false))
                throw new PaginationException(
                    $"The certification list has more pages after page {pageNumber}, but the next page could not be "
                    + $"opened, so the list would be incomplete. {SelectorHint}");
        }

        return MicrosoftListParser.ParseCards(rawCards, pageUri);
    }
}
