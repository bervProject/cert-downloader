using System.Text;
using CertDownloader.Core;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

// Outcome per certification: 0 = downloaded, 1 = skipped (already in manifest), 2 = failed.
public sealed record CountInput(IReadOnlyList<int> Outcomes);

public static class CountGenerators
{
    public static Arbitrary<CountInput> Inputs() =>
        (from n in Gen.Choose(0, 10)
         from outcomes in Gen.Choose(0, 2).ArrayOf(n)
         select new CountInput(outcomes))
        .ToArbitrary();
}

public class OrchestratorProgressCountTests
{
    private sealed class CountFakeProvider(IReadOnlyList<Certification> certs, ISet<string> failing) : ICertificationProvider
    {
        public string Name => "fake";
        public Task<bool> IsAuthenticatedAsync(CancellationToken ct) => Task.FromResult(true);
        public Task LoginInteractiveAsync(CancellationToken ct) => Task.CompletedTask;
        public Task<IReadOnlyList<Certification>> ListAsync(CancellationToken ct) => Task.FromResult(certs);

        public async Task<DownloadedEvidence> DownloadAsync(
            Certification cert, string targetPdfPath, CancellationToken ct)
        {
            if (failing.Contains(cert.Id))
            {
                throw new InvalidDataException("boom");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(targetPdfPath))!);
            await File.WriteAllBytesAsync(targetPdfPath, Encoding.ASCII.GetBytes("%PDF-1.4\n" + cert.Id), ct);
            return new DownloadedEvidence(targetPdfPath, null);
        }
    }

    // Synchronous receiver so ordering is deterministic (Progress<T> posts asynchronously).
    private sealed class CountRecorder : IProgress<ProgressUpdate>
    {
        public List<ProgressUpdate> Updates { get; } = new();
        public void Report(ProgressUpdate value) => Updates.Add(value);
    }

    // Feature: progress-percentage-indicators, Property 3: Completed count increases by one per certification
    // **Validates: Requirements 1.6**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(CountGenerators) })]
    public bool CompletedCountIncreasesByOnePerCertification(CountInput input)
    {
        var dir = Path.Combine(Path.GetTempPath(), "certdl-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var certs = input.Outcomes
                .Select((_, i) => new Certification("id-" + i, "Title " + i, null, null))
                .ToList();
            var failing = input.Outcomes
                .Select((o, i) => (o, i)).Where(x => x.o == 2).Select(x => "id-" + x.i).ToHashSet();

            var skippedEntries = input.Outcomes
                .Select((o, i) => (o, i)).Where(x => x.o == 1)
                .Select(x => new ManifestEntry(
                    "id-" + x.i, "Title " + x.i, "fake/id-" + x.i + ".pdf", "00", null, DateTimeOffset.UtcNow))
                .ToList();
            var store = new ManifestStore();
            if (skippedEntries.Count > 0)
            {
                var manifestPath = Path.Combine(dir, FileNameSanitizer.Sanitize("fake"), "manifest.json");
                store.Save(manifestPath, new Manifest("fake", skippedEntries));
            }

            var recorder = new CountRecorder();
            var orchestrator = new DownloadOrchestrator(store, static (_, _) => Task.CompletedTask);

            orchestrator
                .RunAsync(new CountFakeProvider(certs, failing),
                    new RunOptions(dir, Force: false, MaxAttempts: 1), CancellationToken.None, recorder)
                .GetAwaiter().GetResult();

            var counts = recorder.Updates
                .Where(u => u.Phase == ProgressPhase.Download)
                .Select(u => u.Completed)
                .ToList();

            var n = certs.Count;
            var nonDecreasing = counts.Zip(counts.Skip(1), (a, b) => b >= a).All(x => x);
            var distinct = counts.Distinct().ToList();
            return nonDecreasing
                && counts.Count > 0
                && counts[^1] == n
                && distinct.SequenceEqual(Enumerable.Range(0, n + 1));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
