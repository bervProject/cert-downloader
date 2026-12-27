using CertDownloader.Core;
using CertDownloader.Sync;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

public class SyncPlannerDatesClassificationProperties
{
    private static readonly DateTimeOffset Baseline = new(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);

    // Small domain (null or one of 3 dates) so equal and unequal pairs both occur often.
    private static DateOnly? ToDate(byte b) =>
        (b % 4) switch
        {
            0 => null,
            var n => new DateOnly(2024, 1, n),
        };

    // Feature: certification-validity-dates, Property 10: Planner classification accounts for both dates
    // **Validates: Requirements 5.1, 5.2, 5.3, 5.4, 5.6**
    [Property(MaxTest = 200)]
    public bool PlannerClassificationAccountsForBothDates(
        byte entryStart, byte entryExpiration, byte remoteStart, byte remoteExpiration,
        bool diffTitle, bool diffPath, bool diffSha, bool diffShare, bool diffDownloadedAt)
    {
        var entry = new ManifestEntry(
            "cert-1", "title", "p/a.pdf", "aa", "https://x/1", Baseline,
            ToDate(entryStart), ToDate(entryExpiration));
        var remote = new RemoteRecord(
            "obj1",
            SyncKey.For("microsoft", entry.CertificationId),
            diffTitle ? "other" : entry.Title,
            diffPath ? "p/b.pdf" : entry.RelativePdfPath,
            diffSha ? "bb" : entry.Sha256,
            diffShare ? null : entry.ShareLink,
            diffDownloadedAt ? Baseline.AddSeconds(1) : Baseline,
            ToDate(remoteStart),
            ToDate(remoteExpiration));

        var plan = SyncPlanner.Plan("microsoft", [entry], [remote]);

        var action = Assert.Single(plan.Actions);
        var expectSame =
            !diffTitle && !diffPath && !diffSha && !diffShare && !diffDownloadedAt
            && entry.StartDate == remote.StartDate
            && entry.ExpirationDate == remote.ExpirationDate;

        return expectSame
            ? action is UnchangedAction
            : action is UpdateAction u && u.ObjectId == "obj1" && u.Entry == entry;
    }

    // Both sides without dates and otherwise identical: unchanged (Requirement 5.6).
    [Property(MaxTest = 100)]
    public bool EntryAndRemoteWithoutDatesAreUnchanged(bool hasShare)
    {
        var link = hasShare ? "https://x/1" : null;
        var entry = new ManifestEntry("cert-1", "t", "p/a.pdf", "aa", link, Baseline);
        var remote = new RemoteRecord(
            "obj1", SyncKey.For("microsoft", "cert-1"), "t", "p/a.pdf", "aa", link, Baseline);

        var plan = SyncPlanner.Plan("microsoft", [entry], [remote]);

        return plan.Actions.Single() is UnchangedAction;
    }
}
