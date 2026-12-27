using CertDownloader.Core;
using CertDownloader.Sync;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

public enum RemoteShape { Absent, Identical, SubMillisecondDrift, DiffTitle, DiffPath, DiffSha, DiffShare, DiffDate, DiffAll }

public sealed record PlannerScenario(
    string Provider,
    ManifestEntry[] Entries,
    RemoteShape[] Shapes,
    int OrphanCount,
    bool Reverse);

public static class SyncPlannerGenerators
{
    private static readonly DateTimeOffset Baseline = new(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static Gen<ManifestEntry> EntryGen(int index) =>
        Gen.Elements("t1", "t2", "AZ-900").SelectMany(title =>
        Gen.Elements("p/a.pdf", "p/b.pdf").SelectMany(path =>
        Gen.Elements("aa", "bb").SelectMany(sha =>
        Gen.Elements<string?>(null, "https://x/1", "https://x/2").SelectMany(link =>
        Gen.Choose(0, 5000).Select(ms =>
            new ManifestEntry($"cert-{index}", title, path, sha, link,
                Baseline.AddMilliseconds(ms).AddTicks(ms % 7)))))));

    public static Arbitrary<PlannerScenario> ScenarioArb() =>
        Gen.Choose(0, 8).SelectMany(n =>
        Gen.Elements("microsoft", "aws").SelectMany(provider =>
        Gen.Choose(0, 3).SelectMany(orphans =>
        Gen.Elements(true, false).SelectMany(reverse =>
        Gen.Elements(Enum.GetValues<RemoteShape>()).ArrayOf(n).SelectMany(shapes =>
        EntryGen(0).ArrayOf(n).Select(arr =>
            new PlannerScenario(provider,
                arr.Select((e, i) => e with { CertificationId = $"cert-{i}" }).ToArray(),
                shapes, orphans, reverse)))))))
        .ToArbitrary();
    public static RemoteRecord? BuildRemote(string provider, ManifestEntry e, RemoteShape shape, int i)
    {
        var key = SyncKey.For(provider, e.CertificationId);
        var id = $"obj{i}";
        return shape switch
        {
            RemoteShape.Absent => null,
            RemoteShape.Identical => new(id, key, e.Title, e.RelativePdfPath, e.Sha256, e.ShareLink, e.DownloadedAt),
            RemoteShape.SubMillisecondDrift => new(id, key, e.Title, e.RelativePdfPath, e.Sha256, e.ShareLink,
                e.DownloadedAt.UtcDateTime.AddTicks(-(e.DownloadedAt.UtcDateTime.Ticks % TimeSpan.TicksPerMillisecond))),
            RemoteShape.DiffTitle => new(id, key, e.Title + "!", e.RelativePdfPath, e.Sha256, e.ShareLink, e.DownloadedAt),
            RemoteShape.DiffPath => new(id, key, e.Title, e.RelativePdfPath + "!", e.Sha256, e.ShareLink, e.DownloadedAt),
            RemoteShape.DiffSha => new(id, key, e.Title, e.RelativePdfPath, e.Sha256 + "!", e.ShareLink, e.DownloadedAt),
            RemoteShape.DiffShare => new(id, key, e.Title, e.RelativePdfPath, e.Sha256,
                e.ShareLink is null ? "https://other" : null, e.DownloadedAt),
            RemoteShape.DiffDate => new(id, key, e.Title, e.RelativePdfPath, e.Sha256, e.ShareLink,
                e.DownloadedAt.AddMilliseconds(1)),
            _ => new(id, key, e.Title + "!", e.RelativePdfPath + "!", e.Sha256 + "!", e.ShareLink + "!",
                e.DownloadedAt.AddSeconds(1)),
        };
    }
}

public class SyncPlannerClassificationProperties
{
    // Feature: back4app-manifest-sync, Property 1: Plan classifies every entry correctly
    // **Validates: Requirements 3.2, 3.3, 3.4, 3.5, 3.6, 3.8, 6.2**
    [Property(MaxTest = 200, Arbitrary = new[] { typeof(SyncPlannerGenerators) })]
    public bool Plan_ClassifiesEveryEntryCorrectly(PlannerScenario s)
    {
        var remote = new List<RemoteRecord>();
        for (var i = 0; i < s.Entries.Length; i++)
        {
            var r = SyncPlannerGenerators.BuildRemote(s.Provider, s.Entries[i], s.Shapes[i], i);
            if (r is not null) remote.Add(r);
        }
        for (var o = 0; o < s.OrphanCount; o++)
        {
            remote.Add(new RemoteRecord($"orphan{o}", SyncKey.For(s.Provider, $"orphan-{o}"),
                "t", "p", "h", null, DateTimeOffset.UnixEpoch));
        }
        if (s.Reverse) remote.Reverse();

        var plan = SyncPlanner.Plan(s.Provider, s.Entries, remote);

        if (plan.Actions.Count != s.Entries.Length) return false;

        for (var i = 0; i < s.Entries.Length; i++)
        {
            var key = SyncKey.For(s.Provider, s.Entries[i].CertificationId);
            var action = plan.Actions.Single(a => a.SyncKey == key);
            var ok = s.Shapes[i] switch
            {
                RemoteShape.Absent => action is CreateAction c && c.Entry == s.Entries[i],
                RemoteShape.Identical or RemoteShape.SubMillisecondDrift => action is UnchangedAction,
                _ => action is UpdateAction u && u.ObjectId == $"obj{i}" && u.Entry == s.Entries[i],
            };
            if (!ok) return false;
        }

        // No actions for orphans, and no duplicate Create keys.
        var createKeys = plan.Actions.OfType<CreateAction>().Select(a => a.SyncKey).ToList();
        return plan.Actions.All(a => !a.SyncKey.Contains("orphan-"))
            && createKeys.Count == createKeys.Distinct().Count();
    }
}
