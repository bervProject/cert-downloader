using System.Text;
using CertDownloader.Core;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

public sealed record IdempotenceCertList(IReadOnlyList<Certification> Certs);

public static class IdempotenceGenerators
{
    // Small title pool so identical titles occur often; ids are always distinct.
    private static readonly string[] Titles = ["Azure Fundamentals", "Azure Fundamentals", "AZ-900", "a/b:c", "", "  ", "CON"];

    public static Arbitrary<IdempotenceCertList> CertLists()
    {
        var gen = Gen.Choose(0, 8).SelectMany(n =>
            Gen.ArrayOf(Gen.Elements(Titles), n).Select(titles =>
                new IdempotenceCertList(titles
                    .Select((t, i) => new Certification($"id-{i}", t, null, null))
                    .ToList())));
        return gen.ToArbitrary();
    }
}

public class OrchestratorIdempotenceProperties
{
    private sealed class FakeProvider : ICertificationProvider
    {
        private readonly IReadOnlyList<Certification> _certs;
        public int DownloadCalls { get; private set; }

        public FakeProvider(IReadOnlyList<Certification> certs) => _certs = certs;

        public string Name => "fake";
        public Task<bool> IsAuthenticatedAsync(CancellationToken ct) => Task.FromResult(true);
        public Task LoginInteractiveAsync(CancellationToken ct) => Task.CompletedTask;
        public Task<IReadOnlyList<Certification>> ListAsync(CancellationToken ct) => Task.FromResult(_certs);

        public async Task<DownloadedEvidence> DownloadAsync(Certification cert, string targetPdfPath, CancellationToken ct)
        {
            DownloadCalls++;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(targetPdfPath))!);
            await File.WriteAllBytesAsync(targetPdfPath, Encoding.ASCII.GetBytes("%PDF-1.4\n" + cert.Id), ct);
            return new DownloadedEvidence(targetPdfPath, "https://example.test/" + cert.Id);
        }
    }

    // Feature: cert-downloader, Property 4: Re-running is idempotent
    // **Validates: Requirements 5.2**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(IdempotenceGenerators) })]
    public bool RerunningWithoutForceDownloadsNothingAndKeepsManifest(IdempotenceCertList input)
    {
        var outputDir = Path.Combine(Path.GetTempPath(), "certdl-idem-" + Guid.NewGuid().ToString("N"));
        try
        {
            var provider = new FakeProvider(input.Certs);
            var orchestrator = new DownloadOrchestrator(new ManifestStore(), static (_, _) => Task.CompletedTask);
            var options = new RunOptions(outputDir, Force: false, MaxAttempts: 1);
            var manifestPath = Path.Combine(outputDir, "fake", "manifest.json");

            var first = orchestrator.RunAsync(provider, options, CancellationToken.None).GetAwaiter().GetResult();
            var manifestAfterFirst = File.Exists(manifestPath) ? File.ReadAllBytes(manifestPath) : null;
            var callsAfterFirst = provider.DownloadCalls;

            var second = orchestrator.RunAsync(provider, options, CancellationToken.None).GetAwaiter().GetResult();
            var manifestAfterSecond = File.Exists(manifestPath) ? File.ReadAllBytes(manifestPath) : null;

            var n = input.Certs.Count;
            return first.Downloaded == n
                && first.Failed.Count == 0
                && callsAfterFirst == n
                && second.Downloaded == 0
                && second.Skipped == n
                && second.Failed.Count == 0
                && provider.DownloadCalls == n
                && (manifestAfterFirst is null
                    ? manifestAfterSecond is null
                    : manifestAfterSecond is not null && manifestAfterFirst.AsSpan().SequenceEqual(manifestAfterSecond));
        }
        finally
        {
            try { if (Directory.Exists(outputDir)) Directory.Delete(outputDir, true); } catch (IOException) { }
        }
    }
}
