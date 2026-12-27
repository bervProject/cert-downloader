using CertDownloader.Core;

namespace CertDownloader.Sync;

public sealed record RemoteRecord(
    string ObjectId,
    string SyncKey,
    string Title,
    string RelativePdfPath,
    string Sha256,
    string? ShareLink,
    DateTimeOffset DownloadedAt,
    DateOnly? StartDate = null,
    DateOnly? ExpirationDate = null);

public abstract record SyncAction(string SyncKey);

public sealed record CreateAction(string SyncKey, ManifestEntry Entry) : SyncAction(SyncKey);

public sealed record UpdateAction(string SyncKey, string ObjectId, ManifestEntry Entry) : SyncAction(SyncKey);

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
    public static SyncPlan Plan(
        string provider,
        IReadOnlyList<ManifestEntry> entries,
        IReadOnlyList<RemoteRecord> remote)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var keyed = new List<(string Key, ManifestEntry Entry)>(entries.Count);
        foreach (var entry in entries)
        {
            var key = SyncKey.For(provider, entry.CertificationId);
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
                actions.Add(new UpdateAction(key, record.ObjectId, entry));
            }
        }

        return new SyncPlan(actions);
    }

    private static bool IsSame(ManifestEntry entry, RemoteRecord record) =>
        entry.Title == record.Title
        && entry.RelativePdfPath == record.RelativePdfPath
        && entry.Sha256 == record.Sha256
        && NormalizeLink(entry.ShareLink) == NormalizeLink(record.ShareLink)
        && TruncateToMilliseconds(entry.DownloadedAt) == TruncateToMilliseconds(record.DownloadedAt)
        && entry.StartDate == record.StartDate
        && entry.ExpirationDate == record.ExpirationDate;

    private static string? NormalizeLink(string? link) => link;

    internal static DateTimeOffset TruncateToMilliseconds(DateTimeOffset value)
    {
        var utc = value.UtcDateTime;
        return new DateTimeOffset(utc.Ticks - utc.Ticks % TimeSpan.TicksPerMillisecond, TimeSpan.Zero);
    }
}
