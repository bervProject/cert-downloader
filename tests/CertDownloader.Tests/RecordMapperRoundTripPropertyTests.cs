using System.Text.Json.Nodes;
using CertDownloader.Core;
using CertDownloader.Sync;
using FsCheck;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

public class RecordMapperRoundTripPropertyTests
{
    // Feature: back4app-manifest-sync, Property 2: Record mapping round trip
    // **Validates: Requirements 4.1, 4.3**
    [Property(MaxTest = 100)]
    public bool CreatePayloadRoundTripsThroughFromJson(
        NonNull<string> provider,
        NonNull<string> id,
        NonNull<string> title,
        NonNull<string> pdfPath,
        NonNull<string> sha,
        string? shareLink,
        long ticks,
        int offsetMinutes)
    {
        // DateTimeOffset range: year 1..9999, offset within +/-14h in whole minutes.
        var minTicks = TimeSpan.FromDays(2).Ticks;
        var maxTicks = DateTime.MaxValue.Ticks - TimeSpan.FromDays(2).Ticks;
        var clamped = minTicks + (long)(((decimal)Math.Abs((double)(ticks % (maxTicks - minTicks)))) % (maxTicks - minTicks));
        var offset = TimeSpan.FromMinutes(Math.Abs(offsetMinutes % 841) - 0);
        if (offset > TimeSpan.FromHours(14)) offset = TimeSpan.Zero;
        var downloadedAt = new DateTimeOffset(clamped, offset);

        var entry = new ManifestEntry(id.Get, title.Get, pdfPath.Get, sha.Get, shareLink, downloadedAt);

        var payload = RecordMapper.ToCreatePayload(provider.Get, entry);
        payload["objectId"] = "obj1";
        var parsed = RecordMapper.FromJson(payload);

        var dateNode = payload["downloadedAt"] as JsonObject;
        var truncated = new DateTimeOffset(
            downloadedAt.UtcDateTime.Ticks - downloadedAt.UtcDateTime.Ticks % TimeSpan.TicksPerMillisecond,
            TimeSpan.Zero);

        return parsed.SyncKey == $"{provider.Get}:{id.Get}"
            && parsed.Title == entry.Title
            && parsed.RelativePdfPath == entry.RelativePdfPath
            && parsed.Sha256 == entry.Sha256
            && parsed.ShareLink == entry.ShareLink
            && parsed.DownloadedAt.UtcDateTime == truncated.UtcDateTime
            && dateNode?["__type"]?.GetValue<string>() == "Date";
    }
}
