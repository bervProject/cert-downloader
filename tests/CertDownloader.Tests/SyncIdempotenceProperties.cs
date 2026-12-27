using CertDownloader.Core;
using CertDownloader.Sync;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

public sealed record IdempotenceScenario(
    string Provider,
    ManifestEntry[] Entries,
    int[] RemoteKinds, // per entry: 0 absent, 1 identical, 2 different
    int OrphanCount);

public static class SyncIdempotenceGenerators
{
    private static readonly DateTimeOffset Baseline = new(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static Gen<ManifestEntry> EntryGen() =>
        Gen.Elements("t1", "t2", "AZ-900").SelectMany(title =>
        Gen.Elements("p/a.pdf", "p/b.pdf").SelectMany(path =>
        Gen.Elements("aa", "bb").SelectMany(sha =>
        Gen.Elements<string?>(null, "https://x/1", "https://x/2").SelectMany(link =>
        DateGen().SelectMany(start =>
        DateGen().SelectMany(exp =>
        Gen.Choose(0, 5000).Select(ms =>
            new ManifestEntry("id", title, path, sha, link, Baseline.AddMilliseconds(ms).AddTicks(ms % 7),
                start, exp))))))));

    private static Gen<DateOnly?> DateGen() =>
        Gen.Choose(0, 3000).SelectMany(d =>
        Gen.Elements(true, false).Select(present =>
            present ? (DateOnly?)new DateOnly(2020, 1, 1).AddDays(d) : null));

    public static Arbitrary<IdempotenceScenario> ScenarioArb() =>
        Gen.Choose(0, 120).SelectMany(n =>
        Gen.Elements("microsoft", "aws").SelectMany(provider =>
        Gen.Choose(0, 3).SelectMany(orphans =>
        Gen.Choose(0, 2).ArrayOf(n).SelectMany(kinds =>
        EntryGen().ArrayOf(n).Select(arr =>
            new IdempotenceScenario(provider,
                arr.Select((e, i) => e with { CertificationId = $"cert-{i}" }).ToArray(),
                kinds, orphans))))))
        .ToArbitrary();
}

public class SyncIdempotenceProperties
{
    // Feature: back4app-manifest-sync, Property 7: Sync is idempotent
    // **Validates: Requirements 6.1**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(SyncIdempotenceGenerators) })]
    public bool Sync_RunTwice_SecondRunWritesNothingAndStateUnchanged(IdempotenceScenario s)
    {
        var fake = new FakeBack4AppClient { PageSize = 7 };
        for (var i = 0; i < s.Entries.Length; i++)
        {
            var e = s.Entries[i];
            var key = SyncKey.For(s.Provider, e.CertificationId);
            if (s.RemoteKinds[i] == 1)
            {
                fake.Seed(new RemoteRecord("", key, e.Title, e.RelativePdfPath, e.Sha256, e.ShareLink, e.DownloadedAt,
                    e.StartDate, e.ExpirationDate));
            }
            else if (s.RemoteKinds[i] == 2)
            {
                fake.Seed(new RemoteRecord("", key, e.Title + "!", e.RelativePdfPath, e.Sha256 + "!",
                    e.ShareLink is null ? "https://other" : null, e.DownloadedAt.AddSeconds(1),
                    e.StartDate is null ? new DateOnly(2019, 1, 1) : null,
                    e.ExpirationDate?.AddDays(1)));
            }
        }
        for (var o = 0; o < s.OrphanCount; o++)
        {
            fake.Seed(new RemoteRecord("", SyncKey.For(s.Provider, $"orphan-{o}"), "o", "o.pdf", "00", null, Baseline()));
        }

        var runner = new SyncRunner(fake);
        var first = runner.RunAsync(s.Provider, s.Entries, false, CancellationToken.None).GetAwaiter().GetResult();
        var afterFirst = Snapshot(fake);
        var second = runner.RunAsync(s.Provider, s.Entries, false, CancellationToken.None).GetAwaiter().GetResult();
        var afterSecond = Snapshot(fake);

        return first.Failures.Count == 0
            && second.Created == 0
            && second.Updated == 0
            && second.Unchanged == s.Entries.Length
            && second.Failures.Count == 0
            && afterFirst.SequenceEqual(afterSecond);
    }

    // Feature: certification-validity-dates, Property 11: Sync is idempotent with dates
    // **Validates: Requirements 5.5**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(SyncIdempotenceGenerators) })]
    public bool Sync_WithDates_SecondRunIsNoOpAndRemoteHoldsEntryDates(IdempotenceScenario s)
    {
        var fake = new FakeBack4AppClient { PageSize = 7 };
        for (var i = 0; i < s.Entries.Length; i++)
        {
            var e = s.Entries[i];
            var key = SyncKey.For(s.Provider, e.CertificationId);
            if (s.RemoteKinds[i] == 1)
            {
                fake.Seed(new RemoteRecord("", key, e.Title, e.RelativePdfPath, e.Sha256, e.ShareLink, e.DownloadedAt,
                    e.StartDate, e.ExpirationDate));
            }
            else if (s.RemoteKinds[i] == 2)
            {
                // Remote differs only in dates, so convergence must come from date sync.
                fake.Seed(new RemoteRecord("", key, e.Title, e.RelativePdfPath, e.Sha256, e.ShareLink, e.DownloadedAt,
                    e.StartDate is null ? new DateOnly(2019, 1, 1) : null,
                    e.ExpirationDate is null ? new DateOnly(2031, 1, 1) : e.ExpirationDate.Value.AddDays(1)));
            }
        }

        var runner = new SyncRunner(fake);
        var first = runner.RunAsync(s.Provider, s.Entries, false, CancellationToken.None).GetAwaiter().GetResult();
        var afterFirst = Snapshot(fake);
        var second = runner.RunAsync(s.Provider, s.Entries, false, CancellationToken.None).GetAwaiter().GetResult();
        var afterSecond = Snapshot(fake);

        var datesMatch = s.Entries.All(e =>
        {
            var r = afterFirst.Single(x => x.SyncKey == SyncKey.For(s.Provider, e.CertificationId));
            return r.StartDate == e.StartDate && r.ExpirationDate == e.ExpirationDate;
        });

        return first.Failures.Count == 0
            && datesMatch
            && second.Created == 0
            && second.Updated == 0
            && second.Unchanged == s.Entries.Length
            && second.Failures.Count == 0
            && afterFirst.SequenceEqual(afterSecond);
    }

    private static DateTimeOffset Baseline() => new(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static List<RemoteRecord> Snapshot(FakeBack4AppClient fake) =>
        fake.Records.OrderBy(r => r.ObjectId, StringComparer.Ordinal).ToList();
}
