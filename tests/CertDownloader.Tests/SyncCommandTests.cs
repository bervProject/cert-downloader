using CertDownloader.Core;
using CertDownloader.Sync;
using Xunit;

namespace CertDownloader.Tests;

/// <summary>Example tests for SyncCommand. Requirements 1.1-1.5, 3.7.</summary>
public sealed class SyncCommandTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "synccmd-" + Guid.NewGuid().ToString("N"));
    private readonly StringWriter _out = new();
    private readonly StringWriter _err = new();

    public SyncCommandTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static string? Env(string name) => name switch
    {
        Back4AppSettings.AppIdVariable => "app-id-secret",
        Back4AppSettings.RestApiKeyVariable => "rest-key-secret",
        _ => null,
    };

    private static ManifestEntry Entry(string id) =>
        new(id, "Title " + id, $"{id}/{id}.pdf", "abc123", null, new DateTimeOffset(2024, 1, 2, 3, 4, 5, TimeSpan.Zero));

    private string WriteManifest(string outputDir, string provider, string content)
    {
        var path = SyncCommand.ResolveManifestPath(outputDir, provider);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private string SaveManifest(string outputDir, string provider, params ManifestEntry[] entries)
    {
        var path = SyncCommand.ResolveManifestPath(outputDir, provider);
        new ManifestStore().Save(path, new Manifest(provider, entries));
        return path;
    }

    private string WriteConfig(string outputDir)
    {
        var path = Path.Combine(_root, "certdownloader.json");
        File.WriteAllText(path, "{\"outputDirectory\":" + System.Text.Json.JsonSerializer.Serialize(outputDir) +
            ",\"providers\":{\"microsoft\":{\"credentialsUrl\":\"https://learn.microsoft.com/credentials\",\"selectors\":{}}}}");
        return path;
    }

    private Task<int> Run(string? output, string configPath, IBack4AppClient client,
        Func<string, string?>? env = null, bool dryRun = false) =>
        SyncCommand.RunAsync("microsoft", output, dryRun, configPath, env ?? Env, _out, _err, _ => client,
            CancellationToken.None);

    private string MissingConfig => Path.Combine(_root, "no-config.json");

    [Fact]
    public void ResolveManifestPath_CombinesOutputProviderAndFileName()
    {
        var path = SyncCommand.ResolveManifestPath("out", "microsoft");
        Assert.Equal(Path.Combine("out", "microsoft", "manifest.json"), path);
    }

    [Fact]
    public async Task OutputOption_OverridesConfiguredOutputDirectory()
    {
        var cliOut = Path.Combine(_root, "cli");
        var cfgOut = Path.Combine(_root, "cfg");
        SaveManifest(cliOut, "microsoft", Entry("a"));
        // The configured directory has no manifest; success proves --output was used.
        var fake = new FakeBack4AppClient();

        var code = await Run(cliOut, WriteConfig(cfgOut), fake);

        Assert.Equal(0, code);
        Assert.Single(fake.Records);
    }

    [Fact]
    public async Task WithoutOutputOption_UsesOutputDirectoryFromConfig()
    {
        var cfgOut = Path.Combine(_root, "cfg");
        SaveManifest(cfgOut, "microsoft", Entry("a"), Entry("b"));
        var fake = new FakeBack4AppClient();

        var code = await Run(null, WriteConfig(cfgOut), fake);

        Assert.Equal(0, code);
        Assert.Equal(2, fake.Records.Count);
    }

    [Fact]
    public async Task MissingManifest_Returns3AndNamesExpectedPath()
    {
        var outDir = Path.Combine(_root, "empty");
        var fake = new FakeBack4AppClient();

        var code = await Run(outDir, MissingConfig, fake);

        Assert.Equal(3, code);
        Assert.Contains(SyncCommand.ResolveManifestPath(outDir, "microsoft"), _err.ToString());
        Assert.Equal(0, fake.WriteAttempts);
    }

    [Fact]
    public async Task InvalidJson_Returns3()
    {
        var outDir = Path.Combine(_root, "bad");
        WriteManifest(outDir, "microsoft", "{ not json");
        var fake = new FakeBack4AppClient();

        var code = await Run(outDir, MissingConfig, fake);

        Assert.Equal(3, code);
        Assert.Equal(0, fake.WriteAttempts);
    }

    [Fact]
    public async Task EmptyManifest_Returns0WithoutWrites()
    {
        var outDir = Path.Combine(_root, "emptym");
        SaveManifest(outDir, "microsoft");
        var fake = new FakeBack4AppClient();

        var code = await Run(outDir, MissingConfig, fake);

        Assert.Equal(0, code);
        Assert.Contains(SyncReporter.NothingToSyncMessage, _out.ToString());
        Assert.Equal(0, fake.WriteAttempts);
    }

    [Fact]
    public async Task DuplicateKeys_Returns3AndWritesNothing()
    {
        var outDir = Path.Combine(_root, "dup");
        SaveManifest(outDir, "microsoft", Entry("a"), Entry("a"));
        var fake = new FakeBack4AppClient();

        var code = await Run(outDir, MissingConfig, fake);

        Assert.Equal(3, code);
        Assert.Equal(0, fake.WriteAttempts);
        Assert.Empty(fake.Records);
    }

    [Theory]
    [InlineData(Back4AppSettings.AppIdVariable)]
    [InlineData(Back4AppSettings.RestApiKeyVariable)]
    public async Task MissingSettings_Returns3(string missingVariable)
    {
        var outDir = Path.Combine(_root, "set");
        SaveManifest(outDir, "microsoft", Entry("a"));
        var fake = new FakeBack4AppClient();

        var code = await Run(outDir, MissingConfig, fake, n => n == missingVariable ? null : Env(n));

        Assert.Equal(3, code);
        Assert.Equal(0, fake.WriteAttempts);
    }

    [Fact]
    public async Task AuthenticationError_Returns3WithoutLeakingSecrets()
    {
        var outDir = Path.Combine(_root, "auth");
        SaveManifest(outDir, "microsoft", Entry("a"));

        var code = await Run(outDir, MissingConfig, new AuthFailingClient());

        Assert.Equal(3, code);
        Assert.DoesNotContain("rest-key-secret", _err.ToString());
        Assert.DoesNotContain("app-id-secret", _err.ToString());
    }

    [Fact]
    public async Task EntryFailures_Return1()
    {
        var outDir = Path.Combine(_root, "fail");
        SaveManifest(outDir, "microsoft", Entry("a"), Entry("b"));
        var fake = new FakeBack4AppClient();
        fake.FailingSyncKeys.Add(SyncKey.For("microsoft", "b"));

        var code = await Run(outDir, MissingConfig, fake);

        Assert.Equal(1, code);
        Assert.Single(fake.Records);
    }

    [Fact]
    public async Task Success_Returns0()
    {
        var outDir = Path.Combine(_root, "ok");
        SaveManifest(outDir, "microsoft", Entry("a"), Entry("b"));
        var fake = new FakeBack4AppClient();

        var code = await Run(outDir, MissingConfig, fake);

        Assert.Equal(0, code);
        Assert.Equal(2, fake.Records.Count);
        Assert.Contains("Created: 2", _out.ToString());
    }

    private sealed class AuthFailingClient : IBack4AppClient
    {
        public Task<IReadOnlyList<RemoteRecord>> GetByProviderAsync(string provider, CancellationToken ct) =>
            throw new BackendAuthenticationException("Rejected app-id-secret / rest-key-secret (401).");

        public Task<IReadOnlyList<WriteResult>> WriteBatchAsync(IReadOnlyList<SyncAction> writes, CancellationToken ct) =>
            throw new BackendAuthenticationException("Rejected (401).");
    }
}
