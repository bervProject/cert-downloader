using CertDownloader.Core;
using CertDownloader.Sync;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

public enum RemoteShape { Absent, Identical, DiffName, DiffLink, DiffAchievedDate, DiffExpiration, DiffAll }

public sealed record PlannerScenario(
    string Provider,
    ManifestEntry[] Entries,
    RemoteShape[] Shapes,
    int OrphanCount,
    bool Reverse);

public static class SyncPlannerGenerators
{
    private static readonly DateTimeOffset Baseline = new(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);

    // Entries always carry a link and both dates, so every Diff shape is a real difference.
    private static Gen<ManifestEntry> EntryGen() =>
        Gen.Elements("t1", "t2", "AZ-900").SelectMany(title =>
        Gen.Elements("https://x/1", "https://x/2").SelectMany(link =>
        Gen.Choose(0, 3000).Select(d =>
            new ManifestEntry("id", title, "p/a.pdf", "aa", link, Baseline,
                new DateOnly(2020, 1, 1).AddDays(d), new DateOnly(2030, 1, 1).AddDays(d)))));

    public static Arbitrary<PlannerScenario> ScenarioArb() =>
        Gen.Choose(0, 8).SelectMany(n =>
        Gen.Elements("microsoft", "aws").SelectMany(provider =>
        Gen.Choose(0, 3).SelectMany(orphans =>
        Gen.Elements(true, false).SelectMany(reverse =>
        Gen.Elements(Enum.GetValues<RemoteShape>()).ArrayOf(n).SelectMany(shapes =>
        EntryGen().ArrayOf(n).Select(arr =>
            new PlannerScenario(provider,
                arr.Select((e, i) => e with { CertificationId = $"cert-{i}", SourceCertificationId = $"CRED{i:X4}" }).ToArray(),
                shapes, orphans, reverse)))))))
        .ToArbitrary();

    public static RemoteRecord? BuildRemote(string provider, ManifestEntry e, RemoteShape shape, int i)
    {
        var same = FakeCertificationStore.Matching(SyncKey.For(provider, e), e, $"obj{i}");
        return shape switch
        {
            RemoteShape.Absent => null,
            RemoteShape.Identical => same,
            RemoteShape.DiffName => same with { Name = e.Title + "!" },
            RemoteShape.DiffLink => same with { Link = e.ShareLink + "!" },
            RemoteShape.DiffAchievedDate => same with { AchievedDate = e.StartDate!.Value.AddDays(1) },
            RemoteShape.DiffExpiration => same with { Expiration = null },
            _ => same with { Name = null, Link = null, AchievedDate = null, Expiration = null },
        };
    }
}

public class SyncPlannerClassificationProperties
{
    // Feature: supabase-migration, Property 8: Plan classifies every entry correctly
    // **Validates: Requirements 6.1, 6.3**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(SyncPlannerGenerators) })]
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
            remote.Add(new RemoteRecord($"orphan{o}", SyncKey.For(s.Provider, $"orphan-{o}"), "t", null));
        }

        if (s.Reverse) remote.Reverse();

        var plan = SyncPlanner.Plan(s.Provider, s.Entries, remote);
        if (plan.Actions.Count != s.Entries.Length) return false;

        for (var i = 0; i < s.Entries.Length; i++)
        {
            var key = SyncKey.For(s.Provider, s.Entries[i]);
            var action = plan.Actions.Single(a => a.SyncKey == key);
            var ok = s.Shapes[i] switch
            {
                RemoteShape.Absent => action is CreateAction c && c.Entry == s.Entries[i],
                RemoteShape.Identical => action is UnchangedAction,
                _ => action is UpdateAction u && u.Id == $"obj{i}" && u.Entry == s.Entries[i],
            };
            if (!ok) return false;
        }

        var createKeys = plan.Actions.OfType<CreateAction>().Select(a => a.SyncKey).ToList();
        return plan.Actions.All(a => !a.SyncKey.Contains("orphan-"))
            && createKeys.Count == createKeys.Distinct().Count();
    }

    // A manifest without link or dates never forces an update; the stored values are kept.
    [Property(MaxTest = 100)]
    public bool MissingManifestValuesAreNotDifferences(bool remoteHasLink, bool remoteHasDates)
    {
        var entry = new ManifestEntry("cert-1", "t", "p.pdf", "aa", null, DateTimeOffset.UnixEpoch,
            SourceCertificationId: "ABC");
        var remote = new RemoteRecord("obj1", "Azure:ABC", "t",
            remoteHasLink ? "https://x/1" : null,
            remoteHasDates ? new DateOnly(2022, 8, 20) : null,
            remoteHasDates ? new DateOnly(2025, 8, 20) : null);
        return SyncPlanner.Plan("microsoft", [entry], [remote]).Actions.Single() is UnchangedAction;
    }
}
