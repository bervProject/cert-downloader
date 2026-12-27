using System.Text;
using CertDownloader.Core;

namespace CertDownloader.Tests;

public sealed class ManifestValidityDatesExampleTests : IDisposable
{
    private static readonly byte[] PdfBytes = Encoding.ASCII.GetBytes("%PDF-1.7\nexample");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "validity-ex-" + Guid.NewGuid().ToString("N"));

    public ManifestValidityDatesExampleTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private sealed class DatesProvider : ICertificationProvider
    {
        public DateOnly? Start { get; set; }
        public DateOnly? Expiration { get; set; }
        public int Calls { get; private set; }

        public string Name => "fake";
        public Task<bool> IsAuthenticatedAsync(CancellationToken ct) => Task.FromResult(true);
        public Task LoginInteractiveAsync(CancellationToken ct) => Task.CompletedTask;

        public Task<IReadOnlyList<Certification>> ListAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<Certification>>(new[] { new Certification("a", "Title a", null, null) });

        public Task<DownloadedEvidence> DownloadAsync(Certification cert, string targetPdfPath, CancellationToken ct)
        {
            Calls++;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(targetPdfPath))!);
            File.WriteAllBytes(targetPdfPath, PdfBytes);
            return Task.FromResult(new DownloadedEvidence(targetPdfPath, null, Start, Expiration));
        }
    }

    private string ManifestPath => Path.Combine(_root, "fake", "manifest.json");

    private Manifest LoadManifest() => new ManifestStore().Load(ManifestPath, "fake");

    private static DownloadOrchestrator NewOrchestrator() =>
        new(new ManifestStore(), static (_, _) => Task.CompletedTask);

    [Fact]
    public void Legacy_manifest_without_date_fields_loads_with_null_dates()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ManifestPath)!);
        File.WriteAllText(ManifestPath, """
            {
              "Provider": "fake",
              "Entries": [
                {
                  "CertificationId": "a",
                  "Title": "Title a",
                  "RelativePdfPath": "fake/a/a.pdf",
                  "Sha256": "abc",
                  "ShareLink": null,
                  "DownloadedAt": "2026-12-26T12:48:35.8923917+00:00"
                }
              ]
            }
            """);

        var entry = Assert.Single(LoadManifest().Entries);

        Assert.Equal("a", entry.CertificationId);
        Assert.Null(entry.StartDate);
        Assert.Null(entry.ExpirationDate);
    }

    [Fact]
    public async Task Without_force_existing_entry_keeps_its_dates()
    {
        var provider = new DatesProvider { Start = new DateOnly(2023, 3, 5), Expiration = new DateOnly(2024, 3, 5) };
        var orch = NewOrchestrator();
        var options = new RunOptions(_root, false, 3);

        await orch.RunAsync(provider, options, CancellationToken.None);
        var before = Assert.Single(LoadManifest().Entries);

        provider.Start = new DateOnly(2030, 1, 1);
        provider.Expiration = null;
        var summary = await orch.RunAsync(provider, options, CancellationToken.None);

        Assert.Equal(1, summary.Skipped);
        Assert.Equal(1, provider.Calls);
        var after = Assert.Single(LoadManifest().Entries);
        Assert.Equal(before, after);
        Assert.Equal(new DateOnly(2023, 3, 5), after.StartDate);
        Assert.Equal(new DateOnly(2024, 3, 5), after.ExpirationDate);
    }

    [Fact]
    public async Task Force_replaces_dates_with_values_read_in_that_run()
    {
        var provider = new DatesProvider { Start = new DateOnly(2023, 3, 5), Expiration = new DateOnly(2024, 3, 5) };
        var orch = NewOrchestrator();

        await orch.RunAsync(provider, new RunOptions(_root, false, 3), CancellationToken.None);

        provider.Start = new DateOnly(2025, 6, 7);
        provider.Expiration = null;
        var summary = await orch.RunAsync(provider, new RunOptions(_root, true, 3), CancellationToken.None);

        Assert.Equal(1, summary.Downloaded);
        var entry = Assert.Single(LoadManifest().Entries);
        Assert.Equal(new DateOnly(2025, 6, 7), entry.StartDate);
        Assert.Null(entry.ExpirationDate);
    }
}
