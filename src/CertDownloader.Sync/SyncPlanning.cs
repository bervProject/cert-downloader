using CertDownloader.Core;

namespace CertDownloader.Sync;

/// <summary>
/// A record in the Back4App class. <see cref="SyncKey"/> is "&lt;Source&gt;:&lt;SourceCertificationId&gt;",
/// computed from the record's fields (it is not stored).
/// </summary>
public sealed record RemoteRecord(
    string ObjectId,
    string SyncKey,
    string? Name,
    string? Link,
    DateOnly? AchievedDate = null,
    DateOnly? Expiration = null);

public abstract record SyncAction(string SyncKey);

public sealed record CreateAction(string SyncKey, ManifestEntry Entry) : SyncAction(SyncKey);

/// <summary>Update of an existing record. <paramref name="Remote"/> is the record as fetched, when known.</summary>
public sealed record UpdateAction(string SyncKey, string ObjectId, ManifestEntry Entry, RemoteRecord? Remote = null)
    : SyncAction(SyncKey);

public sealed record UnchangedAction(string SyncKey) : SyncAction(SyncKey);

public sealed record SyncPlan(IReadOnlyList<SyncAction> Actions);

public sealed class DuplicateSyncKeyException : Exception
{
    public DuplicateSyncKeyException(string syncKey)
        : base($"Duplicate sync key in manifest: {syncKey}")
    {
        SyncKey = syncKey;
    }

    public string SyncKey { get; }
}

public static class SyncPlanner
{
    /// <summary>
    /// Matches each entry to a remote record by Source and SourceCertificationId. A missing manifest value
    /// (share link, start date, expiration date) never counts as a difference, because the update leaves the
    /// stored value alone.
    /// </summary>
    public static SyncPlan Plan(
        string provider,
        IReadOnlyList<ManifestEntry> entries,
        IReadOnlyList<RemoteRecord> remote)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var keyed = new List<(string Key, ManifestEntry Entry)>(entries.Count);
        foreach (var entry in entries)
        {
            var key = SyncKey.For(provider, entry);
            if (!seen.Add(key))
            {
                throw new DuplicateSyncKeyException(key);
            }

            keyed.Add((key, entry));
        }

        var remoteByKey = new Dictionary<string, RemoteRecord>(StringComparer.Ordinal);
        foreach (var record in remote)
        {
            // If the backend already holds duplicates, update the first one only.
            remoteByKey.TryAdd(record.SyncKey, record);
        }

        var actions = new List<SyncAction>(keyed.Count);
        foreach (var (key, entry) in keyed)
        {
            if (!remoteByKey.TryGetValue(key, out var record))
            {
                actions.Add(new CreateAction(key, entry));
            }
            else if (IsSame(entry, record))
            {
                actions.Add(new UnchangedAction(key));
            }
            else
            {
                actions.Add(new UpdateAction(key, record.ObjectId, entry, record));
            }
        }

        return new SyncPlan(actions);
    }

    private static bool IsSame(ManifestEntry entry, RemoteRecord record) =>
        entry.Title == record.Name
        && (entry.ShareLink is null || entry.ShareLink == record.Link)
        && (entry.StartDate is null || entry.StartDate == record.AchievedDate)
        && (entry.ExpirationDate is null || entry.ExpirationDate == record.Expiration);
}
