using System.Text.Json.Nodes;
using CertDownloader.Core;
using CertDownloader.Sync;
using FsCheck;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

public class RecordMapperUpdatePayloadDatesProperties
{
    private static DateOnly? ToDate(int? n) =>
        n is { } v ? DateOnly.FromDayNumber(Math.Abs(v % 3_000_000)) : null;

    private static bool IsDelete(JsonNode? node) =>
        node is JsonObject o && o.Count == 1 && o["__op"]?.GetValue<string>() == "Delete";

    private static bool IsParseDate(JsonNode? node, DateOnly expected) =>
        node is JsonObject o
        && o.Count == 2
        && o["__type"]?.GetValue<string>() == "Date"
        && o["iso"]?.GetValue<string>() == expected.ToString("yyyy-MM-dd") + "T00:00:00.000Z";

    private static bool Check(JsonNode? node, DateOnly? date) =>
        date is { } d ? IsParseDate(node, d) : IsDelete(node);

    // Feature: certification-validity-dates, Property 8: Update payload sets or deletes each date
    // **Validates: Requirements 4.6, 4.7, 4.8**
    [Property(MaxTest = 100)]
    public bool UpdatePayloadSetsOrDeletesEachDate(int? start, int? expiration)
    {
        var startDate = ToDate(start);
        var expirationDate = ToDate(expiration);
        var entry = new ManifestEntry(
            "id", "title", "path.pdf", "sha", null, DateTimeOffset.UnixEpoch,
            startDate, expirationDate);

        var payload = RecordMapper.ToUpdatePayload(entry);

        return payload.ContainsKey("startDate")
            && payload.ContainsKey("expirationDate")
            && Check(payload["startDate"], startDate)
            && Check(payload["expirationDate"], expirationDate);
    }
}
