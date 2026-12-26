using System.Text;
using CertDownloader.Core;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

// One flag per certification: true means the certification fails permanently.
public sealed record FailurePlan(bool[] Failing);

public static class FailureIsolationGenerators
{
    public static Arbitrary<FailurePlan> FailurePlanArb() =>
        Gen.Choose(0, 12)
            .SelectMany(n => Gen.Elements(true, false).ArrayOf(n))
            .Select(flags => new FailurePlan(flags))
            .ToArbitrary();
}

public class OrchestratorFailureIsolationProperties
{
    private sealed class FakeProvider : ICertificationProvider
    {
        private readonly IReadOnlyList<Certification> _certs;
        private readonly HashSet<string> _failingIds;

        public FakeProvider(IReadOnlyList<Certification> certs, HashSet<string> failingIds)
        {
            _certs = certs;
            _failingIds = failingIds;
        }

        public string Name => "fake";
        public Task<bool> IsAuthenticatedAsync(CancellationToken ct) => Task.FromResult(true);
        public Task LoginInteractiveAsync(CancellationToken ct) => Task.CompletedTask;
        public Task<IReadOnlyList<Certification>> ListAsync(CancellationToken ct) => Task.FromResult(_certs);

        public async Task<DownloadedEvidence> DownloadAsync(
            Certification cert, string targetPdfPath, CancellationToken ct)
        {
            if (_failingIds.Contains(cert.Id))
            {
                throw new InvalidOperationException("permanent failure for " + cert.Id);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(targetPdfPath)!);
            await File.WriteAllBytesAsync(
                targetPdfPath, Encoding.ASCII.GetBytes("%PDF-1.4 " + cert.Id), ct);
            return new DownloadedEvidence(targetPdfPath, "https://share/" + cert.Id);
        }
    }

    // Feature: cert-downloader, Property 5: Failures are isolated
    // **Validates: Requirements 6.1**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(FailureIsolationGenerators) })]
    public bool PermanentFailures_DoNotAffectOtherCertifications(FailurePlan plan)
    {
        var certs = plan.Failing
            .Select((_, i) => new Certification($"id-{i}", $"Cert {i}", null, null))
            .ToList();
        var failingIds = certs.Where((_, i) => plan.Failing[i]).Select(c => c.Id).ToHashSet();
        var okIds = certs.Select(c => c.Id).Where(id => !failingIds.Contains(id)).ToHashSet();

        var outputDir = Path.Combine(Path.GetTempPath(), "certdl-p5-" + Guid.NewGuid().ToString("N"));
        try
        {
            var orchestrator = new DownloadOrchestrator(
                new ManifestStore(), static (_, _) => Task.CompletedTask);
            var provider = new FakeProvider(certs, failingIds);

            var summary = orchestrator
                .RunAsync(provider, new RunOptions(outputDir, Force: false, MaxAttempts: 3), CancellationToken.None)
                .GetAwaiter().GetResult();

            var manifestPath = Path.Combine(outputDir, "fake", "manifest.json");
            var manifest = new ManifestStore().Load(manifestPath, "fake");
            var recordedIds = manifest.Entries.Select(e => e.CertificationId).ToList();

            var failedIds = summary.Failed.Select(f => f.CertificationId).ToList();

            var filesOk = manifest.Entries.All(e =>
                File.Exists(Path.Combine(outputDir, e.RelativePdfPath.Replace('/', Path.DirectorySeparatorChar))));

            return !summary.NeedsLogin
                && summary.Downloaded == okIds.Count
                && summary.Skipped == 0
                && failedIds.Count == failingIds.Count
                && failedIds.ToHashSet().SetEquals(failingIds)
                && recordedIds.Count == okIds.Count
                && recordedIds.ToHashSet().SetEquals(okIds)
                && !recordedIds.Any(failingIds.Contains)
                && filesOk;
        }
        finally
        {
            try
            {
                if (Directory.Exists(outputDir))
                {
                    Directory.Delete(outputDir, recursive: true);
                }
            }
            catch (IOException)
            {
            }
        }
    }
}
