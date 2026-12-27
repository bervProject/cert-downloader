using System.Text.Json.Nodes;
using CertDownloader.Core;
using CertDownloader.Sync;
using FsCheck;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

public class RecordMapperCreatePayloadDatesPropertyTests
{
    private static DateOnly? ToDate(int? dayNumber) =>
        dayNumber is { } n
            ? DateOnly.FromDayNumber(Math.Abs(n % (DateOnly.MaxValue.DayNumber + 1)))
            : null;

    private static bool IsParseDate(JsonNode? node, DateOnly expected) =>
        node is JsonObject o
        && o["__type"]?.GetValue<string>() == "Date"
        && o["iso"]?.GetValue<string>() == $"{expected:yyyy-MM-dd}T00:00:00.000Z";

    // Feature: certification-validity-dates, Property 7: Create payload carries present dates only
    // **Validates: Requirements 4.1, 4.2, 4.3, 4.4, 4.5**
    [Property(MaxTest = 100)]
    public bool CreatePayloadCarriesPresentDatesOnly(int? startDay, int? expirationDay)
    {
        var start = ToDate(startDay);
        var expiration = ToDate(expirationDay);
        var entry = new ManifestEntry(
            "id1", "Title", "path.pdf", "sha", null, DateTimeOffset.UnixEpoch, start, expiration);

        var payload = RecordMapper.ToCreatePayload("microsoft", entry);

        var startOk = start is { } s
            ? IsParseDate(payload["startDate"], s)
            : !payload.ContainsKey("startDate");
        var expirationOk = expiration is { } e
            ? IsParseDate(payload["expirationDate"], e)
            : !payload.ContainsKey("expirationDate");
        return startOk && expirationOk;
    }
}
