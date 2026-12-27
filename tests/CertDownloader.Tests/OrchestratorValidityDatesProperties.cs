using System.Text;
using CertDownloader.Core;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

public sealed record ValidityDatesInput(DateOnly? EarnedOn, DateOnly? EvidenceStart, DateOnly? EvidenceExpiration);

public static class ValidityDatesGenerators
{
    private static Gen<DateOnly?> OptionalDate() =>
        Gen.Frequency(
            (1, Gen.Constant<DateOnly?>(null)),
            (4, Gen.Choose(0, DateOnly.MaxValue.DayNumber).Select(d => (DateOnly?)DateOnly.FromDayNumber(d))));

    public static Arbitrary<ValidityDatesInput> Inputs() =>
        (from earned in OptionalDate()
         from start in OptionalDate()
         from exp in OptionalDate()
         select new ValidityDatesInput(earned, start, exp))
        .ToArbitrary();
}

public class OrchestratorValidityDatesProperties
{
    private sealed class FakeProvider : ICertificationProvider
    {
        private readonly Certification _cert;
        private readonly ValidityDatesInput _input;

        public FakeProvider(Certification cert, ValidityDatesInput input)
        {
            _cert = cert;
            _input = input;
        }

        public string Name => "fake";
        public Task<bool> IsAuthenticatedAsync(CancellationToken ct) => Task.FromResult(true);
        public Task LoginInteractiveAsync(CancellationToken ct) => Task.CompletedTask;
        public Task<IReadOnlyList<Certification>> ListAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<Certification>>(new[] { _cert });

        public async Task<DownloadedEvidence> DownloadAsync(
            Certification cert, string targetPdfPath, CancellationToken ct)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(targetPdfPath))!);
            await File.WriteAllBytesAsync(targetPdfPath, Encoding.ASCII.GetBytes("%PDF-1.4\n" + cert.Id), ct);
            return new DownloadedEvidence(targetPdfPath, null, _input.EvidenceStart, _input.EvidenceExpiration);
        }
    }

    // Feature: certification-validity-dates, Property 6: Orchestrator stores the reported dates
    // **Validates: Requirements 3.1, 3.2, 3.5**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(ValidityDatesGenerators) })]
    public bool StoresReportedDatesWithEarnedOnFallback(ValidityDatesInput input)
    {
        var dir = Path.Combine(Path.GetTempPath(), "certdl-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var cert = new Certification("id-1", "Title", input.EarnedOn, null);
            var provider = new FakeProvider(cert, input);
            var orchestrator = new DownloadOrchestrator(new ManifestStore(), static (_, _) => Task.CompletedTask);

            var summary = orchestrator
                .RunAsync(provider, new RunOptions(dir, Force: false, MaxAttempts: 1), CancellationToken.None)
                .GetAwaiter().GetResult();

            var manifest = new ManifestStore().Load(Path.Combine(dir, "fake", "manifest.json"), "fake");
            var entry = manifest.Entries.SingleOrDefault(e => e.CertificationId == cert.Id);

            return summary.Downloaded == 1
                && summary.Failed.Count == 0
                && entry is not null
                && entry.StartDate == (input.EvidenceStart ?? input.EarnedOn)
                && entry.ExpirationDate == input.EvidenceExpiration;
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
