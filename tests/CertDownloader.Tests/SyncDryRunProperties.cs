using CertDownloader.Core;
using CertDownloader.Sync;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

public sealed record DryRunScenario(string Provider, ManifestEntry[] Entries, int[] Shapes);

public static class SyncDryRunGenerators
{
    private static readonly DateTimeOffset Baseline = new(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);

    // Shape: 0 absent remote, 1 identical, 2 differing title.
    public static Arbitrary<DryRunScenario> ScenarioArb() =>
        Gen.Choose(0, 10).SelectMany(n =>
        Gen.Elements("microsoft", "aws").SelectMany(provider =>
        Gen.Choose(0, 2).ArrayOf(n).SelectMany(shapes =>
        Gen.Elements<string?>(null, "https://x/1").ArrayOf(n).SelectMany(links =>
        Gen.Choose(0, 5000).ArrayOf(n).Select(ms =>
            new DryRunScenario(provider,
                Enumerable.Range(0, n).Select(i => new ManifestEntry(
                    $"cert-{i}", $"title-{i}", $"p/{i}.pdf", $"sha{i}", links[i],
                    Baseline.AddMilliseconds(ms[i]))).ToArray(),
                shapes))))))
        .ToArbitrary();
}

public class SyncDryRunProperties
{
    // Feature: back4app-manifest-sync, Property 6: Dry run performs no writes
    // **Validates: Requirements 4.7, 4.8**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(SyncDryRunGenerators) })]
    public bool DryRun_IssuesNoWrites_AndReportsPlanCounts(DryRunScenario s)
    {
        var fake = new FakeBack4AppClient();
        var expectedCreate = 0;
        var expectedUpdate = 0;
        var expectedUnchanged = 0;

        for (var i = 0; i < s.Entries.Length; i++)
        {
            var e = s.Entries[i];
            var key = SyncKey.For(s.Provider, e.CertificationId);
            switch (s.Shapes[i])
            {
                case 0:
                    expectedCreate++;
                    break;
                case 1:
                    fake.Seed(new RemoteRecord("", key, e.Title, e.RelativePdfPath, e.Sha256, e.ShareLink, e.DownloadedAt));
                    expectedUnchanged++;
                    break;
                default:
                    fake.Seed(new RemoteRecord("", key, e.Title + "!", e.RelativePdfPath, e.Sha256, e.ShareLink, e.DownloadedAt));
                    expectedUpdate++;
                    break;
            }
        }

        var before = fake.Records.OrderBy(r => r.ObjectId, StringComparer.Ordinal).ToList();

        var report = new SyncRunner(fake)
            .RunAsync(s.Provider, s.Entries, dryRun: true, CancellationToken.None)
            .GetAwaiter().GetResult();

        var after = fake.Records.OrderBy(r => r.ObjectId, StringComparer.Ordinal).ToList();

        return fake.BatchCalls == 0
            && fake.WriteAttempts == 0
            && fake.WriteCount == 0
            && before.SequenceEqual(after)
            && report.Created == expectedCreate
            && report.Updated == expectedUpdate
            && report.Unchanged == expectedUnchanged
            && report.Failures.Count == 0;
    }
}
