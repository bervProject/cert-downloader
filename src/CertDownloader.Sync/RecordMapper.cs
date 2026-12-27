using System.Globalization;
using System.Text.Json.Nodes;
using CertDownloader.Core;

namespace CertDownloader.Sync;

/// <summary>
/// Maps manifest entries to the Back4App class fields:
/// Source, SourceCertificationId, Name (title), Link (share link), AchievedDate (start date) and
/// Expiration (expiration date). Dates are compared and written by UTC calendar date.
/// </summary>
public static class RecordMapper
{
    public static JsonObject ToCreatePayload(string provider, ManifestEntry entry)
    {
        var obj = new JsonObject
        {
            ["Source"] = SourceMap.For(provider),
            ["SourceCertificationId"] = SyncKey.SourceId(entry),
            ["Name"] = entry.Title,
        };

        if (entry.ShareLink is not null)
        {
            obj["Link"] = entry.ShareLink;
        }

        if (entry.StartDate is { } start)
        {
            obj["AchievedDate"] = ToParseDate(start);
        }

        if (entry.ExpirationDate is { } expiration)
        {
            obj["Expiration"] = ToParseDate(expiration);
        }

        return obj;
    }

    /// <summary>
    /// Fields to change on an existing record. Name is always set. Link, AchievedDate and Expiration are set
    /// only when the manifest has a value that differs from <paramref name="remote"/>, so a stored value is
    /// never deleted and a stored time of day is kept when the date already matches.
    /// </summary>
    public static JsonObject ToUpdatePayload(ManifestEntry entry, RemoteRecord? remote = null)
    {
        var obj = new JsonObject { ["Name"] = entry.Title };

        if (entry.ShareLink is not null && entry.ShareLink != remote?.Link)
        {
            obj["Link"] = entry.ShareLink;
        }

        if (entry.StartDate is { } start && start != remote?.AchievedDate)
        {
            obj["AchievedDate"] = ToParseDate(start);
        }

        if (entry.ExpirationDate is { } expiration && expiration != remote?.Expiration)
        {
            obj["Expiration"] = ToParseDate(expiration);
        }

        return obj;
    }

    public static RemoteRecord FromJson(JsonObject obj)
    {
        var source = GetString(obj, "Source");
        var sourceId = GetString(obj, "SourceCertificationId");
        return new RemoteRecord(
            ObjectId: GetString(obj, "objectId"),
            SyncKey: $"{source}:{sourceId}",
            Name: OptionalString(obj, "Name"),
            Link: OptionalString(obj, "Link"),
            AchievedDate: ReadDateOnly(obj["AchievedDate"]),
            Expiration: ReadDateOnly(obj["Expiration"]));
    }

    internal static JsonObject ToParseDate(DateOnly value) => new()
    {
        ["__type"] = "Date",
        ["iso"] = value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T00:00:00.000Z",
    };

    /// <summary>The UTC calendar date of a Parse Date or ISO string; null when missing or unparsable.</summary>
    internal static DateOnly? ReadDateOnly(JsonNode? node)
    {
        try
        {
            string? iso = node switch
            {
                JsonObject o => o["iso"] is JsonValue iv && iv.TryGetValue<string>(out var i) ? i : null,
                JsonValue v when v.TryGetValue<string>(out var s) => s,
                _ => null,
            };

            if (iso is null
                || !DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
            {
                return null;
            }

            return DateOnly.FromDateTime(parsed.UtcDateTime);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static string? OptionalString(JsonObject obj, string name) =>
        obj[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static string GetString(JsonObject obj, string name) =>
        obj[name] is JsonValue v && v.TryGetValue<string>(out var s)
            ? s
            : throw new FormatException($"Missing or invalid '{name}' in remote record.");
}
