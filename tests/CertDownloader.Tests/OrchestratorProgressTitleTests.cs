using System.Text;
using CertDownloader.Cli;
using CertDownloader.Core;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

public sealed record TitleInput(IReadOnlyList<string> Titles);

public static class TitleGenerators
{
    public static Arbitrary<TitleInput> Inputs() =>
        (from n in Gen.Choose(0, 8)
         from titles in Gen.Elements("Azure Fundamentals", "AZ-900", "Data & AI: Engineer (DP-100)", "x", "Café Ünï 証明")
             .Select(s => s)
             .ListOf(n)
         select new TitleInput(titles.Select((t, i) => t + " #" + i).ToList()))
        .ToArbitrary();
}

public class OrchestratorProgressTitleTests
{
    private sealed class TitleFakeProvider(IReadOnlyList<Certification> certs) : ICertificationProvider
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

    private sealed class TitleRecorder : IProgress<ProgressUpdate>
    {
        public List<ProgressUpdate> Updates { get; } = new();
        public void Report(ProgressUpdate value) => Updates.Add(value);
    }

    // Feature: progress-percentage-indicators, Property 4: Title appears in begin-download updates
    // **Validates: Requirements 1.7, 2.6**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(TitleGenerators) })]
    public bool BeginDownloadUpdateAndFormattedLineContainTitle(TitleInput input)
    {
        var certs = input.Titles.Select((t, i) => new Certification("id-" + i, t, null, null)).ToList();
        var dir = Path.Combine(Path.GetTempPath(), "certdl-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var recorder = new TitleRecorder();
            var orchestrator = new DownloadOrchestrator(new ManifestStore(), static (_, _) => Task.CompletedTask);

            orchestrator
                .RunAsync(new TitleFakeProvider(certs),
                    new RunOptions(dir, Force: false, MaxAttempts: 1), CancellationToken.None, recorder)
                .GetAwaiter().GetResult();

            // Titled Download updates come in pairs per certification: begin (Completed = i), then end (i + 1).
            var titled = recorder.Updates
                .Where(u => u.Phase == ProgressPhase.Download && u.Message is not null).ToList();
            if (titled.Count != certs.Count * 2)
            {
                return false;
            }
            for (var i = 0; i < certs.Count; i++)
            {
                var begin = titled[2 * i];
                if (begin.Completed != i
                    || !begin.Message!.Contains(certs[i].Title, StringComparison.Ordinal)
                    || !ProgressFormatter.Format(begin).Contains(certs[i].Title, StringComparison.Ordinal))
                {
                    return false;
                }
            }
            return true;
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
