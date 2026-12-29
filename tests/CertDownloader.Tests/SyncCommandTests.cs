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
        SupabaseSettings.UrlVariable => "https://proj.supabase.co",
        SupabaseSettings.SecretKeyVariable => "secret-key-value",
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

    private Task<int> Run(string? output, string configPath, ICertificationStore client,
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
        var fake = new FakeCertificationStore();

        var code = await Run(cliOut, WriteConfig(cfgOut), fake);

        Assert.Equal(0, code);
        Assert.Single(fake.Records);
    }

    [Fact]
    public async Task WithoutOutputOption_UsesOutputDirectoryFromConfig()
    {
        var cfgOut = Path.Combine(_root, "cfg");
        SaveManifest(cfgOut, "microsoft", Entry("a"), Entry("b"));
        var fake = new FakeCertificationStore();

        var code = await Run(null, WriteConfig(cfgOut), fake);

        Assert.Equal(0, code);
        Assert.Equal(2, fake.Records.Count);
    }

    [Fact]
    public async Task MissingManifest_Returns3AndNamesExpectedPath()
    {
        var outDir = Path.Combine(_root, "empty");
        var fake = new FakeCertificationStore();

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
        var fake = new FakeCertificationStore();

        var code = await Run(outDir, MissingConfig, fake);

        Assert.Equal(3, code);
        Assert.Equal(0, fake.WriteAttempts);
    }

    [Fact]
    public async Task EmptyManifest_Returns0WithoutWrites()
    {
        var outDir = Path.Combine(_root, "emptym");
        SaveManifest(outDir, "microsoft");
        var fake = new FakeCertificationStore();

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
        var fake = new FakeCertificationStore();

        var code = await Run(outDir, MissingConfig, fake);

        Assert.Equal(3, code);
        Assert.Equal(0, fake.WriteAttempts);
        Assert.Empty(fake.Records);
    }

    [Theory]
    [InlineData(SupabaseSettings.UrlVariable)]
    [InlineData(SupabaseSettings.SecretKeyVariable)]
    public async Task MissingSettings_Returns3(string missingVariable)
    {
        var outDir = Path.Combine(_root, "set");
        SaveManifest(outDir, "microsoft", Entry("a"));
        var fake = new FakeCertificationStore();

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
        Assert.DoesNotContain("secret-key-value", _err.ToString());
    }

    [Fact]
    public async Task EntryFailures_Return1()
    {
        var outDir = Path.Combine(_root, "fail");
        SaveManifest(outDir, "microsoft", Entry("a"), Entry("b"));
        var fake = new FakeCertificationStore();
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
        var fake = new FakeCertificationStore();

        var code = await Run(outDir, MissingConfig, fake);

        Assert.Equal(0, code);
        Assert.Equal(2, fake.Records.Count);
        Assert.Contains("Created: 2", _out.ToString());
    }

    [Fact]
    public async Task DuplicateKeys_NamesSyncKeyOnStderr_AndSendsNoRequest()
    {
        var outDir = Path.Combine(_root, "dupname");
        SaveManifest(outDir, "microsoft", Entry("a"), Entry("a"));
        var fake = new FakeCertificationStore();

        var code = await Run(outDir, MissingConfig, fake);

        Assert.Equal(3, code);
        Assert.Contains(SyncKey.For("microsoft", "a"), _err.ToString());
        Assert.Equal(0, fake.PagesFetched);
        Assert.Equal(0, fake.BatchCalls);
    }

    [Fact]
    public async Task AuthenticationError_PrintsAuthenticationMessage()
    {
        var outDir = Path.Combine(_root, "authmsg");
        SaveManifest(outDir, "microsoft", Entry("a"));

        var code = await Run(outDir, MissingConfig, new AuthFailingClient());

        Assert.Equal(3, code);
        Assert.Contains("Authentication error", _err.ToString());
    }

    [Fact]
    public async Task Failures_PrintSummaryWithFailedKey_AndExit1()
    {
        var outDir = Path.Combine(_root, "summary");
        SaveManifest(outDir, "microsoft", Entry("a"), Entry("b"));
        var fake = new FakeCertificationStore();
        fake.FailingSyncKeys.Add(SyncKey.For("microsoft", "b"));

        var code = await Run(outDir, MissingConfig, fake);

        Assert.Equal(1, code);
        var text = _out.ToString();
        Assert.Contains("Created: 1", text);
        Assert.Contains("Failed: 1", text);
        Assert.Contains(SyncKey.For("microsoft", "b"), text);
    }

    [Fact]
    public async Task DryRun_PrintsPlan_WritesNothing_AndExit0()
    {
        var outDir = Path.Combine(_root, "dry");
        SaveManifest(outDir, "microsoft", Entry("a"), Entry("b"));
        var fake = new FakeCertificationStore();

        var code = await Run(outDir, MissingConfig, fake, dryRun: true);

        Assert.Equal(0, code);
        Assert.Contains("Planned create: 2", _out.ToString());
        Assert.Equal(0, fake.WriteAttempts);
        Assert.Empty(fake.Records);
    }

    [Fact]
    public async Task SecondRun_ReportsZeroCreatesAndUpdates()
    {
        var outDir = Path.Combine(_root, "twice");
        SaveManifest(outDir, "microsoft", Entry("a"), Entry("b"));
        var fake = new FakeCertificationStore();

        Assert.Equal(0, await Run(outDir, MissingConfig, fake));
        Assert.Contains("Created: 2", _out.ToString());
        _out.GetStringBuilder().Clear();

        Assert.Equal(0, await Run(outDir, MissingConfig, fake));
        var text = _out.ToString();
        Assert.Contains("Created: 0", text);
        Assert.Contains("Updated: 0", text);
        Assert.Contains("Unchanged: 2", text);
    }

    [Fact]
    public async Task Sync_ParsesProviderOutputAndDryRun()
    {
        // Runs the real executable. A missing manifest gives exit 3 and names the path built
        // from <provider> and --output, without any network access.
        var dll = Path.Combine(AppContext.BaseDirectory, "CertDownloader.Sync.dll");
        var outDir = Path.Combine(_root, "cli-parse");
        var psi = new System.Diagnostics.ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = _root,
        };
        foreach (var arg in new[] { dll, "sync", "microsoft", "--output", outDir, "--dry-run" })
        {
            psi.ArgumentList.Add(arg);
        }
        psi.Environment[SupabaseSettings.UrlVariable] = "https://proj.supabase.co";
        psi.Environment[SupabaseSettings.SecretKeyVariable] = "secret-key-value";

        using var process = System.Diagnostics.Process.Start(psi)!;
        var stderrTask = process.StandardError.ReadToEndAsync();
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await process.WaitForExitAsync(timeout.Token);
        var stderr = await stderrTask;
        await stdoutTask;

        Assert.Equal(3, process.ExitCode);
        Assert.Contains(SyncCommand.ResolveManifestPath(outDir, "microsoft"), stderr);
    }

    private sealed class AuthFailingClient : ICertificationStore
    {
        public Task<IReadOnlyList<RemoteRecord>> GetByProviderAsync(string provider, CancellationToken ct) =>
            throw new BackendAuthenticationException("Rejected secret-key-value (401).");

        public Task<IReadOnlyList<WriteResult>> WriteBatchAsync(IReadOnlyList<SyncAction> writes, CancellationToken ct) =>
            throw new BackendAuthenticationException("Rejected (401).");
    }
}
