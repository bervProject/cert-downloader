using CertDownloader.Sync;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

public class BatcherProperties
{
    // Feature: back4app-manifest-sync, Property 4: Batching preserves operations and respects the size limit
    // **Validates: Requirements 4.5**
    [Property(MaxTest = 100)]
    public bool Chunk_PreservesOrderAndRespectsSizeLimit(int[] items)
    {
        IReadOnlyList<int> input = items ?? [];
        var batches = Batcher.Chunk(input);

        var eachBatchValid = batches.All(b => b.Count >= 1 && b.Count <= 50);
        var concatenated = batches.SelectMany(b => b).ToList();

        return eachBatchValid && concatenated.SequenceEqual(input);
    }

    [Property(MaxTest = 100)]
    public bool Chunk_LargeLists_RespectLimit(byte extra)
    {
        // Ensure lists beyond several batches are exercised.
        IReadOnlyList<int> input = Enumerable.Range(0, 100 + extra).ToList();
        var batches = Batcher.Chunk(input);

        return batches.All(b => b.Count >= 1 && b.Count <= 50)
            && batches.SelectMany(b => b).SequenceEqual(input);
    }
}
