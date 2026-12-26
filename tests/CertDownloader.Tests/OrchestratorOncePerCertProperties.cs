using System.Collections.Concurrent;
using System.Text;
using CertDownloader.Core;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

public sealed record OncePerCertInput(IReadOnlyList<Certification> Certs);

public static class OncePerCertGenerators
{
    private static readonly string[] TitleParts =
        ["a", "B", "c", "0", " ", "-", ".", "/", "\\", ":", "é", "漢", "CON", "😀"];

    private static Gen<string> Title() =>
        Gen.Choose(0, 20).SelectMany(n =>
            Gen.ArrayOf(Gen.Elements(TitleParts), n).Select(p => string.Concat(p)));

    public static Arbitrary<OncePerCertInput> Inputs() =>
        (from n in Gen.Choose(0, 10)
         from titles in Gen.ArrayOf(Title(), n)
         select new OncePerCertInput(
             titles.Select((t, i) => new Certification("id-" + i, t, null, null)).ToList()))
        .ToArbitrary();
}

public class OrchestratorOncePerCertProperties
{
    private sealed class FakeProvider : ICertificationProvider
    {
        private readonly IReadOnlyList<Certification> _certs;
        public ConcurrentDictionary<string, int> Calls { get; } = new();

        public FakeProvider(IReadOnlyList<Certification> certs) => _certs = certs;

        public string Name => "fake";
        public Task<bool> IsAuthenticatedAsync(CancellationToken ct) => Task.FromResult(true);
        public Task LoginInteractiveAsync(CancellationToken ct) => Task.CompletedTask;
        public Task<IReadOnlyList<Certification>> ListAsync(CancellationToken ct) => Task.FromResult(_certs);

        public async Task<DownloadedEvidence> DownloadAsync(
            Certification cert, string targetPdfPath, CancellationToken ct)
        {
            Calls.AddOrUpdate(cert.Id, 1, (_, c) => c + 1);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(targetPdfPath))!);
            await File.WriteAllBytesAsync(targetPdfPath, Encoding.ASCII.GetBytes("%PDF-1.4\n" + cert.Id), ct);
            return new DownloadedEvidence(targetPdfPath, null);
        }
    }

    // Feature: cert-downloader, Property 6: Orchestrator processes each certification once
    // **Validates: Requirements 2.1**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(OncePerCertGenerators) })]
    public bool DownloadAsyncCalledExactlyOncePerCertification(OncePerCertInput input)
    {
        var dir = Path.Combine(Path.GetTempPath(), "certdl-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var provider = new FakeProvider(input.Certs);
            var orchestrator = new DownloadOrchestrator(new ManifestStore(), static (_, _) => Task.CompletedTask);

            var summary = orchestrator
                .RunAsync(provider, new RunOptions(dir, Force: false, MaxAttempts: 1), CancellationToken.None)
                .GetAwaiter().GetResult();

            return !summary.NeedsLogin
                && summary.Failed.Count == 0
                && provider.Calls.Count == input.Certs.Count
                && input.Certs.All(c => provider.Calls.TryGetValue(c.Id, out var n) && n == 1);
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
