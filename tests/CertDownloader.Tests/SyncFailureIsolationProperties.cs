using CertDownloader.Core;
using CertDownloader.Sync;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

public sealed record FailureIsolationScenario(
    string Provider,
    ManifestEntry[] Entries,
    bool[] AlreadySynced, // per entry: remote record identical (no write needed)
    bool[] Fails);        // per entry: fake fails writes for this key

public static class SyncFailureIsolationGenerators
{
    private static readonly DateTimeOffset Baseline = new(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static Arbitrary<FailureIsolationScenario> ScenarioArb() =>
        Gen.Choose(0, 120).SelectMany(n =>
        Gen.Elements("microsoft", "aws").SelectMany(provider =>
        Gen.Elements(true, false).ArrayOf(n).SelectMany(synced =>
        Gen.Elements(true, false).ArrayOf(n).SelectMany(fails =>
        Gen.Choose(0, 5000).ArrayOf(n).Select(ms =>
            new FailureIsolationScenario(provider,
                Enumerable.Range(0, n).Select(i => new ManifestEntry(
                    $"cert-{i}", $"title {i}", $"p/{i}.pdf", $"sha{i}",
                    i % 2 == 0 ? null : $"https://x/{i}", Baseline.AddMilliseconds(ms[i]))).ToArray(),
                synced, fails))))))
        .ToArbitrary();
}

public class SyncFailureIsolationProperties
{
    // Feature: back4app-manifest-sync, Property 8: Failures are isolated per entry
    // **Validates: Requirements 5.3, 5.4, 5.5**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(SyncFailureIsolationGenerators) })]
    public bool Sync_FailingSubset_ReportsExactlyFailedKeysAppliesRestAndExitCodeMatches(FailureIsolationScenario s)
    {
        var fake = new FakeBack4AppClient();
        var needsWrite = new List<int>();
        for (var i = 0; i < s.Entries.Length; i++)
        {
            var e = s.Entries[i];
            var key = SyncKey.For(s.Provider, e.CertificationId);
            if (s.AlreadySynced[i])
            {
                fake.Seed(new RemoteRecord("", key, e.Title, e.RelativePdfPath, e.Sha256, e.ShareLink, e.DownloadedAt));
            }
            else
            {
                needsWrite.Add(i);
            }
            if (s.Fails[i])
            {
                fake.FailingSyncKeys.Add(key);
            }
        }

        var expectedFailed = needsWrite.Where(i => s.Fails[i])
            .Select(i => SyncKey.For(s.Provider, s.Entries[i].CertificationId))
            .ToHashSet(StringComparer.Ordinal);
        var expectedApplied = needsWrite.Where(i => !s.Fails[i]).ToList();

        var report = new SyncRunner(fake)
            .RunAsync(s.Provider, s.Entries, false, CancellationToken.None).GetAwaiter().GetResult();

        var reportedFailed = report.Failures.Select(f => f.SyncKey).ToList();
        var failuresExact = reportedFailed.Count == expectedFailed.Count
            && expectedFailed.SetEquals(reportedFailed)
            && report.Failures.All(f => !f.Success);

        var remoteKeys = fake.Records.Select(r => r.SyncKey).ToHashSet(StringComparer.Ordinal);
        var appliedAll = expectedApplied.All(i =>
            remoteKeys.Contains(SyncKey.For(s.Provider, s.Entries[i].CertificationId)));
        var failedNotApplied = expectedFailed.All(k =>
            !s.AlreadySynced[Array.FindIndex(s.Entries, e => SyncKey.For(s.Provider, e.CertificationId) == k)]
            ? !remoteKeys.Contains(k) : true);

        var countsOk = fake.WriteCount == expectedApplied.Count
            && report.Created + report.Updated == expectedApplied.Count;

        var exit = SyncReporter.GetExitCode(report);
        var exitOk = exit == (expectedFailed.Count > 0 ? 1 : 0);

        return failuresExact && appliedAll && failedNotApplied && countsOk && exitOk;
    }
}
