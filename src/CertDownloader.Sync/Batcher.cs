namespace CertDownloader.Sync;

/// <summary>Splits write operations into batches that respect the Parse /batch limit.</summary>
public static class Batcher
{
    public const int DefaultSize = 50;

    public static IReadOnlyList<IReadOnlyList<T>> Chunk<T>(IReadOnlyList<T> items, int size = DefaultSize)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 1);

        var batches = new List<IReadOnlyList<T>>((items.Count + size - 1) / size);
        for (var i = 0; i < items.Count; i += size)
        {
            var count = Math.Min(size, items.Count - i);
            var batch = new T[count];
            for (var j = 0; j < count; j++)
            {
                batch[j] = items[i + j];
            }
            batches.Add(batch);
        }
        return batches;
    }
}
