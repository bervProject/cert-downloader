using System.Text;
using CertDownloader.Core;

namespace CertDownloader.Tests;

public sealed class OrchestratorExampleTests : IDisposable
{
    private static readonly byte[] PdfBytes = Encoding.ASCII.GetBytes("%PDF-1.7\nexample");
    private static readonly byte[] HtmlBytes = Encoding.ASCII.GetBytes("<html>not a pdf</html>");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "orch-ex-" + Guid.NewGuid().ToString("N"));

    public OrchestratorExampleTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private sealed class ExampleFakeProvider : ICertificationProvider
    {
        public bool Authenticated { get; set; } = true;
        public List<Certification> Certs { get; } = new();
        public Func<Certification, int, byte[]> OnDownload { get; set; } = (_, _) => PdfBytes;
        public Dictionary<string, int> Calls { get; } = new();
        public int ListCalls { get; private set; }

        public string Name => "fake";

        public Task<bool> IsAuthenticatedAsync(CancellationToken ct) => Task.FromResult(Authenticated);

        public Task LoginInteractiveAsync(CancellationToken ct) => Task.CompletedTask;

        public Task<IReadOnlyList<Certification>> ListAsync(CancellationToken ct)
        {
            ListCalls++;
            return Task.FromResult<IReadOnlyList<Certification>>(Certs.ToList());
        }

        public Task<DownloadedEvidence> DownloadAsync(Certification cert, string targetPdfPath, CancellationToken ct)
        {
            Calls[cert.Id] = Calls.GetValueOrDefault(cert.Id) + 1;
            var bytes = OnDownload(cert, Calls[cert.Id]);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(targetPdfPath))!);
            File.WriteAllBytes(targetPdfPath, bytes);
            return Task.FromResult(new DownloadedEvidence(targetPdfPath, "https://share/" + cert.Id + "/" + Calls[cert.Id]));
        }
    }

    private static Certification Cert(string id) => new(id, "Title " + id, null, null);

    private DownloadOrchestrator NewOrchestrator(List<TimeSpan>? delays = null) =>
        new(new ManifestStore(), (d, _) => { delays?.Add(d); return Task.CompletedTask; });

    private RunOptions Options(bool force = false, int maxAttempts = 3) => new(_root, force, maxAttempts);

    private Manifest LoadManifest() =>
        new ManifestStore().Load(Path.Combine(_root, "fake", "manifest.json"), "fake");

    [Fact]
    public async Task Force_redownloads_and_replaces_manifest_entry()
    {
        var provider = new ExampleFakeProvider();
        provider.Certs.Add(Cert("a"));
        var orch = NewOrchestrator();

        var first = await orch.RunAsync(provider, Options(), CancellationToken.None);
        var firstEntry = Assert.Single(LoadManifest().Entries);

        provider.OnDownload = (_, _) => Encoding.ASCII.GetBytes("%PDF-1.7\nchanged content");
        var second = await orch.RunAsync(provider, Options(force: true), CancellationToken.None);

        Assert.Equal(1, first.Downloaded);
        Assert.Equal(1, second.Downloaded);
        Assert.Equal(0, second.Skipped);
        Assert.Equal(2, provider.Calls["a"]);

        var secondEntry = Assert.Single(LoadManifest().Entries);
        Assert.NotEqual(firstEntry.Sha256, secondEntry.Sha256);
        Assert.EndsWith("/2", secondEntry.ShareLink);
    }

    [Fact]
    public async Task Without_force_existing_entry_is_skipped()
    {
        var provider = new ExampleFakeProvider();
        provider.Certs.Add(Cert("a"));
        var orch = NewOrchestrator();

        await orch.RunAsync(provider, Options(), CancellationToken.None);
        var second = await orch.RunAsync(provider, Options(), CancellationToken.None);

        Assert.Equal(1, second.Skipped);
        Assert.Equal(1, provider.Calls["a"]);
    }

    [Fact]
    public async Task Unauthenticated_provider_returns_needs_login_without_downloads()
    {
        var provider = new ExampleFakeProvider { Authenticated = false };
        provider.Certs.Add(Cert("a"));

        var summary = await NewOrchestrator().RunAsync(provider, Options(), CancellationToken.None);

        Assert.True(summary.NeedsLogin);
        Assert.Equal(0, summary.Downloaded);
        Assert.Empty(summary.Failed);
        Assert.Empty(provider.Calls);
        Assert.False(File.Exists(Path.Combine(_root, "fake", "manifest.json")));
    }

    [Fact]
    public async Task Transient_errors_are_retried_with_backoff_until_success()
    {
        var provider = new ExampleFakeProvider();
        provider.Certs.Add(Cert("a"));
        provider.OnDownload = (_, attempt) =>
            attempt < 3 ? throw new TransientProviderException("timeout") : PdfBytes;
        var delays = new List<TimeSpan>();

        var summary = await NewOrchestrator(delays).RunAsync(provider, Options(maxAttempts: 3), CancellationToken.None);

        Assert.Equal(1, summary.Downloaded);
        Assert.Empty(summary.Failed);
        Assert.Equal(3, provider.Calls["a"]);
        Assert.Equal(new[] { TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2) }, delays);
        Assert.Single(LoadManifest().Entries);
    }

    [Fact]
    public async Task Transient_errors_stop_after_max_attempts_and_fail()
    {
        var provider = new ExampleFakeProvider();
        provider.Certs.Add(Cert("a"));
        provider.OnDownload = (_, _) => throw new TransientProviderException("still down");

        var summary = await NewOrchestrator().RunAsync(provider, Options(maxAttempts: 3), CancellationToken.None);

        Assert.Equal(3, provider.Calls["a"]);
        var failure = Assert.Single(summary.Failed);
        Assert.Equal("a", failure.CertificationId);
        Assert.Empty(LoadManifest().Entries);
    }

    [Fact]
    public async Task Permanent_error_is_not_retried()
    {
        var provider = new ExampleFakeProvider();
        provider.Certs.Add(Cert("a"));
        provider.OnDownload = (_, _) => throw new InvalidOperationException("selector missing");
        var delays = new List<TimeSpan>();

        var summary = await NewOrchestrator(delays).RunAsync(provider, Options(maxAttempts: 5), CancellationToken.None);

        Assert.Equal(1, provider.Calls["a"]);
        Assert.Empty(delays);
        var failure = Assert.Single(summary.Failed);
        Assert.Contains("selector missing", failure.Reason);
    }

    [Fact]
    public async Task Non_pdf_content_is_deleted_and_marked_failed()
    {
        var provider = new ExampleFakeProvider();
        provider.Certs.Add(Cert("a"));
        provider.OnDownload = (_, _) => HtmlBytes;

        var summary = await NewOrchestrator().RunAsync(provider, Options(), CancellationToken.None);

        Assert.Equal(0, summary.Downloaded);
        Assert.Equal("a", Assert.Single(summary.Failed).CertificationId);
        Assert.Empty(LoadManifest().Entries);
        Assert.Empty(Directory.GetFiles(_root, "*.pdf", SearchOption.AllDirectories));
        Assert.Equal(1, provider.Calls["a"]);
    }
}
