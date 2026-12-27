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
    [Property(MaxTest = 200)]
    public bool PlannerClassificationAccountsForBothDates(
        byte entryStart, byte entryExpiration, byte remoteStart, byte remoteExpiration, bool diffName, bool diffLink)
    {
        var entry = new ManifestEntry(
            "cert-1", "title", "p/a.pdf", "aa", "https://x/1", Baseline,
            ToDate(entryStart), ToDate(entryExpiration), "CRED1");
        var remote = new RemoteRecord(
            "obj1",
            SyncKey.For("microsoft", entry),
            diffName ? "other" : entry.Title,
            diffLink ? null : entry.ShareLink,
            ToDate(remoteStart),
            ToDate(remoteExpiration));

        var action = Assert.Single(SyncPlanner.Plan("microsoft", [entry], [remote]).Actions);

        var expectSame = !diffName && !diffLink
            && (entry.StartDate is null || entry.StartDate == remote.AchievedDate)
            && (entry.ExpirationDate is null || entry.ExpirationDate == remote.Expiration);
        return expectSame
            ? action is UnchangedAction
            : action is UpdateAction u && u.ObjectId == "obj1" && u.Entry == entry && u.Remote == remote;
    }
}
