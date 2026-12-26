using CertDownloader.Core;
using Xunit;

namespace CertDownloader.Tests;

public class OrchestratorInitialListUpdateTests
{
    private sealed class EmptyProvider : ICertificationProvider
    {
        public string Name => "fake";
        public Task<bool> IsAuthenticatedAsync(CancellationToken ct) => Task.FromResult(true);
        public Task LoginInteractiveAsync(CancellationToken ct) => Task.CompletedTask;
        public Task<IReadOnlyList<Certification>> ListAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<Certification>>(new List<Certification>());

        public Task<DownloadedEvidence> DownloadAsync(
            Certification cert, string targetPdfPath, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    private sealed class Recorder : IProgress<ProgressUpdate>
    {
        public List<ProgressUpdate> Updates { get; } = new();
        public void Report(ProgressUpdate value) => Updates.Add(value);
    }

    // Validates: Requirements 1.1
    [Fact]
    public async Task FirstUpdateIsListPhaseWithZeroCompletedAndNoTotalOrMessage()
    {
        var dir = Path.Combine(Path.GetTempPath(), "certdl-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var recorder = new Recorder();
            var orchestrator = new DownloadOrchestrator(new ManifestStore(), static (_, _) => Task.CompletedTask);

            await orchestrator.RunAsync(new EmptyProvider(),
                new RunOptions(dir, Force: false, MaxAttempts: 1), CancellationToken.None, recorder);

            Assert.NotEmpty(recorder.Updates);
            Assert.Equal(new ProgressUpdate(ProgressPhase.List, 0, null, null), recorder.Updates[0]);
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
