using System.Text;
using CertDownloader.Core;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

public enum NoEffectOutcome { Download, Skip, Fail }

public sealed record NoEffectInput(IReadOnlyList<(Certification Cert, NoEffectOutcome Outcome)> Items);

public static class NoEffectGenerators
{
    public static Arbitrary<NoEffectInput> Inputs() =>
        (from outcomes in Gen.Elements(NoEffectOutcome.Download, NoEffectOutcome.Skip, NoEffectOutcome.Fail)
             .ArrayOf()
         select new NoEffectInput(
             outcomes.Take(10)
                 .Select((o, i) => (new Certification("id-" + i, "Title " + i, null, null), o))
                 .ToList()))
        .ToArbitrary();
}

public class OrchestratorProgressNoEffectTests
{
    // Succeeds for ids in succeedIds and throws a non-transient error for all others.
    private sealed class NoEffectFakeProvider(
        IReadOnlyList<Certification> certs, ISet<string> succeedIds) : ICertificationProvider
    {
        public string Name => "fake";
        public Task<bool> IsAuthenticatedAsync(CancellationToken ct) => Task.FromResult(true);
        public Task LoginInteractiveAsync(CancellationToken ct) => Task.CompletedTask;
        public Task<IReadOnlyList<Certification>> ListAsync(CancellationToken ct) => Task.FromResult(certs);

        public async Task<DownloadedEvidence> DownloadAsync(
            Certification cert, string targetPdfPath, CancellationToken ct)
        {
            if (!succeedIds.Contains(cert.Id))
            {
                throw new InvalidOperationException("boom " + cert.Id);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(targetPdfPath))!);
            await File.WriteAllBytesAsync(targetPdfPath, Encoding.ASCII.GetBytes("%PDF-1.4\n" + cert.Id), ct);
            return new DownloadedEvidence(targetPdfPath, null);
        }
    }

    private sealed class NoEffectRecorder : IProgress<ProgressUpdate>
    {
        public int Count { get; private set; }
        public void Report(ProgressUpdate value) => Count++;
    }

    private sealed class NoEffectThrowingReceiver : IProgress<ProgressUpdate>
    {
        public void Report(ProgressUpdate value) => throw new InvalidOperationException("receiver failure");
    }

    private static RunSummary Run(NoEffectInput input, IProgress<ProgressUpdate>? progress)
    {
        var dir = Path.Combine(Path.GetTempPath(), "certdl-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var certs = input.Items.Select(i => i.Cert).ToList();
            var options = new RunOptions(dir, Force: false, MaxAttempts: 1);
            var orchestrator = new DownloadOrchestrator(new ManifestStore(), static (_, _) => Task.CompletedTask);

            // Pre-populate the manifest so Skip items are skipped; the rest fail in this setup run.
            var skipIds = input.Items.Where(i => i.Outcome == NoEffectOutcome.Skip)
                .Select(i => i.Cert.Id).ToHashSet();
            orchestrator.RunAsync(new NoEffectFakeProvider(certs, skipIds), options, CancellationToken.None)
                .GetAwaiter().GetResult();

            var runIds = input.Items.Where(i => i.Outcome == NoEffectOutcome.Download)
                .Select(i => i.Cert.Id).ToHashSet();
            return orchestrator
                .RunAsync(new NoEffectFakeProvider(certs, runIds), options, CancellationToken.None, progress)
                .GetAwaiter().GetResult();
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    private static bool Same(RunSummary a, RunSummary b) =>
        a.Downloaded == b.Downloaded
        && a.Skipped == b.Skipped
        && a.NeedsLogin == b.NeedsLogin
        && a.Failed.Select(f => (f.CertificationId, f.Reason))
            .SequenceEqual(b.Failed.Select(f => (f.CertificationId, f.Reason)));

    // Feature: progress-percentage-indicators, Property 5: Progress receiver does not change results
    // **Validates: Requirements 1.8, 4.5**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(NoEffectGenerators) })]
    public bool SummaryIsSameWithAbsentNormalOrThrowingReceiver(NoEffectInput input)
    {
        var absent = Run(input, null);
        var recorder = new NoEffectRecorder();
        var normal = Run(input, recorder);
        var throwing = Run(input, new NoEffectThrowingReceiver());

        return Same(absent, normal) && Same(absent, throwing) && recorder.Count > 0;
    }
}
