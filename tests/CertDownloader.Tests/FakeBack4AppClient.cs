using CertDownloader.Sync;

namespace CertDownloader.Tests;

/// <summary>In-memory IBack4AppClient for sync tests.</summary>
public sealed class FakeBack4AppClient : IBack4AppClient
{
    private readonly Dictionary<string, RemoteRecord> _store = new(); // objectId -> record
    private int _nextId = 1;

    /// <summary>Number of records returned per page (GetByProviderAsync pages internally).</summary>
    public int PageSize { get; set; } = 1000;

    /// <summary>Sync keys whose writes fail.</summary>
    public HashSet<string> FailingSyncKeys { get; } = new(StringComparer.Ordinal);

    /// <summary>Number of write operations attempted (failed and succeeded).</summary>
    public int WriteAttempts { get; private set; }

    /// <summary>Number of write operations applied successfully.</summary>
    public int WriteCount { get; private set; }

    /// <summary>Number of WriteBatchAsync calls.</summary>
    public int BatchCalls { get; private set; }

    /// <summary>Number of pages fetched by GetByProviderAsync.</summary>
    public int PagesFetched { get; private set; }

    public IReadOnlyList<RemoteRecord> Records => _store.Values.ToList();

    public RemoteRecord Seed(RemoteRecord record)
    {
        var stored = string.IsNullOrEmpty(record.ObjectId) ? record with { ObjectId = NewId() } : record;
        _store[stored.ObjectId] = stored;
        return stored;
    }

    public Task<IReadOnlyList<RemoteRecord>> GetByProviderAsync(string provider, CancellationToken ct)
    {
        var prefix = SourceMap.For(provider) + ":";
        var matching = _store.Values
            .Where(r => r.SyncKey.StartsWith(prefix, StringComparison.Ordinal))
            .OrderBy(r => r.ObjectId, StringComparer.Ordinal)
            .ToList();

        var size = Math.Max(1, PageSize);
        var result = new List<RemoteRecord>();
        var skip = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var page = matching.Skip(skip).Take(size).ToList();
            PagesFetched++;
            result.AddRange(page);
            if (page.Count < size)
            {
                break;
            }
            skip += page.Count;
        }
        return Task.FromResult<IReadOnlyList<RemoteRecord>>(result);
    }

    public Task<IReadOnlyList<WriteResult>> WriteBatchAsync(IReadOnlyList<SyncAction> writes, CancellationToken ct)
    {
        BatchCalls++;
        var results = new List<WriteResult>(writes.Count);
        foreach (var write in writes)
        {
            ct.ThrowIfCancellationRequested();
            WriteAttempts++;

            if (FailingSyncKeys.Contains(write.SyncKey))
            {
                results.Add(new WriteResult(write.SyncKey, false, "Injected failure."));
                continue;
            }

            switch (write)
            {
                case CreateAction c:
                    var id = NewId();
                    _store[id] = new RemoteRecord(id, c.SyncKey, c.Entry.Title, c.Entry.ShareLink,
                        c.Entry.StartDate, c.Entry.ExpirationDate);
                    break;
                case UpdateAction u:
                    if (!_store.ContainsKey(u.ObjectId))
                    {
                        results.Add(new WriteResult(write.SyncKey, false, $"Object not found: {u.ObjectId}"));
                        continue;
                    }
                    _store[u.ObjectId] = ApplyUpdate(_store[u.ObjectId], u.Entry);
                    break;
                default:
                    results.Add(new WriteResult(write.SyncKey, false, $"Unsupported action: {write.GetType().Name}"));
                    continue;
            }

            WriteCount++;
            results.Add(new WriteResult(write.SyncKey, true, null));
        }
        return Task.FromResult<IReadOnlyList<WriteResult>>(results);
    }

    private string NewId() => $"obj{_nextId++:D6}";

    // Mirrors RecordMapper.ToUpdatePayload: Name is always set; a missing manifest value keeps the stored one.
    private static RemoteRecord ApplyUpdate(RemoteRecord r, CertDownloader.Core.ManifestEntry e) => r with
    {
        Name = e.Title,
        Link = e.ShareLink ?? r.Link,
        AchievedDate = e.StartDate ?? r.AchievedDate,
        Expiration = e.ExpirationDate ?? r.Expiration,
    };

    /// <summary>A remote record holding exactly the entry's values.</summary>
    public static RemoteRecord Matching(string syncKey, CertDownloader.Core.ManifestEntry e, string objectId = "") =>
        new(objectId, syncKey, e.Title, e.ShareLink, e.StartDate, e.ExpirationDate);
}
