using CertDownloader.Core;
using CertDownloader.Sync;

namespace CertDownloader.Tests;

/// <summary>Example tests for SyncReporter summary text and cancellation. Requirements 4.8, 5.5, 5.6.</summary>
public class SyncReporterAndCancellationTests
{
    private static string Capture(Action<SyncReporter> act, params string[] secrets)
    {
        var sw = new StringWriter();
        act(new SyncReporter(sw, secrets));
        return sw.ToString();
    }

    private static ManifestEntry Entry(int i) => new(
        $"cert-{i}", $"title-{i}", $"p/{i}.pdf", $"sha{i}", null,
        new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero));

    [Fact]
    public void RealRun_PrintsCounts()
    {
        var text = Capture(r => r.Report(new SyncReport(3, 2, 5, []), dryRun: false));

        Assert.Contains("Created: 3", text);
        Assert.Contains("Updated: 2", text);
        Assert.Contains("Unchanged: 5", text);
        Assert.DoesNotContain("Failed", text);
        Assert.DoesNotContain("Dry run", text);
    }

    [Fact]
    public void DryRun_PrintsPlannedCounts()
    {
        var text = Capture(r => r.Report(new SyncReport(3, 2, 5, []), dryRun: true));

        Assert.Contains("Dry run", text);
        Assert.Contains("Planned create: 3", text);
        Assert.Contains("Planned update: 2", text);
        Assert.Contains("Planned unchanged: 5", text);
    }

    [Fact]
    public void Failures_AreListedWithKeysAndMessages_AndSecretsMasked()
    {
        var report = new SyncReport(1, 0, 0,
        [
            new WriteResult("microsoft:a", false, "boom"),
            new WriteResult("microsoft:b", false, "bad key s3cret"),
        ]);

        var text = Capture(r => r.Report(report, dryRun: false), "s3cret");

        Assert.Contains("Failed: 2", text);
        Assert.Contains("microsoft:a: boom", text);
        Assert.Contains("microsoft:b: bad key ***", text);
        Assert.DoesNotContain("s3cret", text);
        Assert.Equal(1, SyncReporter.GetExitCode(report));
        Assert.Equal(0, SyncReporter.GetExitCode(new SyncReport(1, 0, 0, [])));
    }

    [Fact]
    public void NothingToSync_PrintsMessage()
    {
        var text = Capture(r => r.ReportNothingToSync());

        Assert.Equal(SyncReporter.NothingToSyncMessage + Environment.NewLine, text);
    }

    [Fact]
    public async Task Runner_PreCancelled_SendsNoRequests_AndThrows()
    {
        var fake = new FakeCertificationStore();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new SyncRunner(fake).RunAsync("microsoft", [Entry(1)], false, cts.Token));

        Assert.Equal(0, fake.BatchCalls);
        Assert.Equal(0, fake.PagesFetched);
    }

    [Fact]
    public async Task Runner_CancelledBetweenBatches_StopsSendingRequests()
    {
        using var cts = new CancellationTokenSource();
        var client = new CancelAfterFirstBatchClient(cts);
        var entries = Enumerable.Range(0, 120).Select(Entry).ToList(); // 3 batches of <= 50

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new SyncRunner(client).RunAsync("microsoft", entries, false, cts.Token));

        Assert.Equal(1, client.BatchCalls);
    }

    [Fact]
    public async Task Command_Cancelled_ReturnsExit130()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sync-cancel-" + Guid.NewGuid().ToString("N"));
        try
        {
            var manifestPath = SyncCommand.ResolveManifestPath(dir, "microsoft");
            Directory.CreateDirectory(Path.GetDirectoryName(manifestPath)!);
            new ManifestStore().Save(manifestPath, new Manifest("microsoft", [Entry(1)]));

            var env = new Dictionary<string, string>
            {
                [SupabaseSettings.UrlVariable] = "https://proj.supabase.co",
                [SupabaseSettings.SecretKeyVariable] = "secret-key-value",
            };
            var fake = new FakeCertificationStore();
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var err = new StringWriter();

            var code = await SyncCommand.RunAsync("microsoft", dir, false, "unused.json",
                k => env.GetValueOrDefault(k), new StringWriter(), err, _ => fake, cts.Token);

            Assert.Equal(130, code);
            Assert.Equal(0, fake.BatchCalls);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
    }

    private sealed class CancelAfterFirstBatchClient(CancellationTokenSource cts) : ICertificationStore
    {
        public int BatchCalls { get; private set; }

        public Task<IReadOnlyList<RemoteRecord>> GetByProviderAsync(string provider, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<RemoteRecord>>([]);

        public Task<IReadOnlyList<WriteResult>> WriteBatchAsync(IReadOnlyList<SyncAction> writes, CancellationToken ct)
        {
            BatchCalls++;
            cts.Cancel();
            return Task.FromResult<IReadOnlyList<WriteResult>>(
                writes.Select(w => new WriteResult(w.SyncKey, true, null)).ToList());
        }
    }
}
