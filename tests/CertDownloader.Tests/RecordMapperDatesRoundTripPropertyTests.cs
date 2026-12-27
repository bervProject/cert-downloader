using System.Text.Json.Nodes;
using CertDownloader.Core;
using CertDownloader.Sync;
using FsCheck;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

public class RecordMapperDatesRoundTripPropertyTests
{
    private static DateOnly? ToDate(int? dayNumber) =>
        dayNumber is { } n
            ? DateOnly.FromDayNumber(Math.Abs(n % (DateOnly.MaxValue.DayNumber + 1)))
            : null;

    // Feature: certification-validity-dates, Property 9: Mapping round trip preserves dates
    // **Validates: Requirements 4.9, 4.10**
    [Property(MaxTest = 100)]
    public bool CreatePayloadWithObjectIdRoundTripsDates(int? startDay, int? expirationDay)
    {
        var start = ToDate(startDay);
        var expiration = ToDate(expirationDay);
        var entry = new ManifestEntry(
            "id1", "Title", "path.pdf", "sha", null, DateTimeOffset.UnixEpoch, start, expiration);

        var payload = RecordMapper.ToCreatePayload("microsoft", entry);
        payload["objectId"] = "obj1";
        var record = RecordMapper.FromJson(payload);

        return record.StartDate == start && record.ExpirationDate == expiration;
    }

    // Feature: certification-validity-dates, Property 9: Mapping round trip preserves dates
    // **Validates: Requirements 4.9, 4.10**
    [Property(MaxTest = 100)]
    public bool MissingNullOrUnparsableDatesReadAsAbsent(NonEmptyString garbage, int kind)
    {
        var entry = new ManifestEntry(
            "id1", "Title", "path.pdf", "sha", null, DateTimeOffset.UnixEpoch, null, null);
        var payload = RecordMapper.ToCreatePayload("microsoft", entry);
        payload["objectId"] = "obj1";

        // Prefix guarantees the text is not a parsable date.
        var bad = "x!" + garbage.Get;
        JsonNode? Make() => Math.Abs((long)kind % 5) switch
        {
            0 => null,
            1 => JsonValue.Create(bad),
            2 => new JsonObject { ["__type"] = "Date", ["iso"] = bad },
            3 => new JsonObject { ["__type"] = "Date" },
            _ => JsonValue.Create(42),
        };

        payload["startDate"] = Make();
        payload["expirationDate"] = Make();
        var record = RecordMapper.FromJson(payload);
        return record.StartDate is null && record.ExpirationDate is null;
    }
}
