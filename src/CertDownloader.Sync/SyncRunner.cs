using CertDownloader.Core;

namespace CertDownloader.Sync;

/// <summary>
/// Outcome of a sync run. For a real run, Created and Updated count successful writes only.
/// For a dry run they equal the number of planned Create and Update actions.
/// </summary>
public sealed record SyncReport(int Created, int Updated, int Unchanged, IReadOnlyList<WriteResult> Failures);

public sealed class SyncRunner(ICertificationStore client)
{
    public async Task<SyncReport> RunAsync(
        string provider,
        IReadOnlyList<ManifestEntry> entries,
        bool dryRun,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(entries);

        ct.ThrowIfCancellationRequested();
        var remote = await client.GetByProviderAsync(provider, ct).ConfigureAwait(false);
        var plan = SyncPlanner.Plan(provider, entries, remote);

        var writes = plan.Actions.Where(a => a is CreateAction or UpdateAction).ToList();
        var unchanged = plan.Actions.Count - writes.Count;

        if (dryRun)
        {
            var plannedCreates = writes.Count(a => a is CreateAction);
            return new SyncReport(plannedCreates, writes.Count - plannedCreates, unchanged, []);
        }

        var created = 0;
        var updated = 0;
        var failures = new List<WriteResult>();

        foreach (var batch in Batcher.Chunk(writes))
        {
            ct.ThrowIfCancellationRequested();

            IReadOnlyList<WriteResult> results;
            try
            {
                results = await client.WriteBatchAsync(batch, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not BackendAuthenticationException and not OperationCanceledException)
            {
                failures.AddRange(batch.Select(a => new WriteResult(a.SyncKey, false, ex.Message)));
                continue;
            }

            var byKey = new Dictionary<string, WriteResult>(StringComparer.Ordinal);
            foreach (var r in results)
            {
                byKey.TryAdd(r.SyncKey, r);
            }

            foreach (var action in batch)
            {
                if (!byKey.TryGetValue(action.SyncKey, out var result))
                {
                    failures.Add(new WriteResult(action.SyncKey, false, "No result returned for write."));
                }
                else if (!result.Success)
                {
                    failures.Add(result);
                }
                else if (action is CreateAction)
                {
                    created++;
                }
                else
                {
                    updated++;
                }
            }
        }

        return new SyncReport(created, updated, unchanged, failures);
    }
}
