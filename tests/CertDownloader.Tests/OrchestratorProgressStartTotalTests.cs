using System.Text;
using CertDownloader.Core;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

public sealed record StartTotalInput(IReadOnlyList<Certification> Certs);

public static class StartTotalGenerators
{
    public static Arbitrary<StartTotalInput> Inputs() =>
        (from n in Gen.Choose(0, 10)
         select new StartTotalInput(
             Enumerable.Range(0, n).Select(i => new Certification("id-" + i, "Title " + i, null, null)).ToList()))
        .ToArbitrary();
}

public class OrchestratorProgressStartTotalTests
{
    private sealed class StartTotalFakeProvider(IReadOnlyList<Certification> certs) : ICertificationProvider
    {
        public string Name => "fake";
        public Task<bool> IsAuthenticatedAsync(CancellationToken ct) => Task.FromResult(true);
        public Task LoginInteractiveAsync(CancellationToken ct) => Task.CompletedTask;
        public Task<IReadOnlyList<Certification>> ListAsync(CancellationToken ct) => Task.FromResult(certs);

        public async Task<DownloadedEvidence> DownloadAsync(
            Certification cert, string targetPdfPath, CancellationToken ct)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(targetPdfPath))!);
            await File.WriteAllBytesAsync(targetPdfPath, Encoding.ASCII.GetBytes("%PDF-1.4\n" + cert.Id), ct);
            return new DownloadedEvidence(targetPdfPath, null);
        }
    }

    // Synchronous receiver so ordering is deterministic (Progress<T> posts asynchronously).
    private sealed class StartTotalRecorder : IProgress<ProgressUpdate>
    {
        public List<ProgressUpdate> Updates { get; } = new();
        public void Report(ProgressUpdate value) => Updates.Add(value);
    }

    // Feature: progress-percentage-indicators, Property 2: Download phase starts with the listed total
    // **Validates: Requirements 1.5**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(StartTotalGenerators) })]
    public bool FirstDownloadUpdateHasZeroCompletedAndListedTotal(StartTotalInput input)
    {
        var dir = Path.Combine(Path.GetTempPath(), "certdl-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var recorder = new StartTotalRecorder();
            var orchestrator = new DownloadOrchestrator(new ManifestStore(), static (_, _) => Task.CompletedTask);

            orchestrator
                .RunAsync(new StartTotalFakeProvider(input.Certs),
                    new RunOptions(dir, Force: false, MaxAttempts: 1), CancellationToken.None, recorder)
                .GetAwaiter().GetResult();

            var first = recorder.Updates.FirstOrDefault(u => u.Phase == ProgressPhase.Download);
            return first is not null
                && first.Completed == 0
                && first.Total == input.Certs.Count;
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
