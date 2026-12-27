using System.Globalization;
using System.Text.Json.Nodes;
using CertDownloader.Core;

namespace CertDownloader.Sync;

public static class RecordMapper
{
    private const string IsoFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";

    public static JsonObject ToCreatePayload(string provider, ManifestEntry entry)
    {
        var obj = new JsonObject
        {
            ["syncKey"] = $"{provider}:{entry.CertificationId}",
            ["provider"] = provider,
            ["certificationId"] = entry.CertificationId,
            ["title"] = entry.Title,
            ["relativePdfPath"] = entry.RelativePdfPath,
            ["sha256"] = entry.Sha256,
            ["downloadedAt"] = ToParseDate(entry.DownloadedAt),
        };
        if (entry.ShareLink is not null)
        {
            obj["shareLink"] = entry.ShareLink;
        }
        if (entry.StartDate is { } start)
        {
            obj["startDate"] = ToParseDate(start);
        }
        if (entry.ExpirationDate is { } expiration)
        {
            obj["expirationDate"] = ToParseDate(expiration);
        }
        return obj;
    }

    public static JsonObject ToUpdatePayload(ManifestEntry entry) => new()
    {
        ["title"] = entry.Title,
        ["relativePdfPath"] = entry.RelativePdfPath,
        ["sha256"] = entry.Sha256,
        ["shareLink"] = entry.ShareLink is null
            ? new JsonObject { ["__op"] = "Delete" }
            : JsonValue.Create(entry.ShareLink),
        ["downloadedAt"] = ToParseDate(entry.DownloadedAt),
        ["startDate"] = entry.StartDate is { } start
            ? ToParseDate(start)
            : new JsonObject { ["__op"] = "Delete" },
        ["expirationDate"] = entry.ExpirationDate is { } expiration
            ? ToParseDate(expiration)
            : new JsonObject { ["__op"] = "Delete" },
    };

    public static RemoteRecord FromJson(JsonObject obj)
    {
        var shareNode = obj["shareLink"];
        return new RemoteRecord(
            ObjectId: GetString(obj, "objectId"),
            SyncKey: GetString(obj, "syncKey"),
            Title: GetString(obj, "title"),
            RelativePdfPath: GetString(obj, "relativePdfPath"),
            Sha256: GetString(obj, "sha256"),
            ShareLink: shareNode is JsonValue v && v.TryGetValue<string>(out var s) ? s : null,
            DownloadedAt: ParseDate(obj["downloadedAt"]),
            StartDate: ReadDateOnly(obj["startDate"]),
            ExpirationDate: ReadDateOnly(obj["expirationDate"]));
    }

    internal static JsonObject ToParseDate(DateOnly value) => new()
    {
        ["__type"] = "Date",
        ["iso"] = value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T00:00:00.000Z",
    };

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

    private static JsonObject ToParseDate(DateTimeOffset value)
    {
        var utc = value.UtcDateTime;
        utc = new DateTime(utc.Ticks - utc.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
        return new JsonObject
        {
            ["__type"] = "Date",
            ["iso"] = utc.ToString(IsoFormat, CultureInfo.InvariantCulture),
        };
    }

    private static DateTimeOffset ParseDate(JsonNode? node)
    {
        string? iso = node switch
        {
            JsonObject o => o["iso"]?.GetValue<string>(),
            JsonValue v when v.TryGetValue<string>(out var s) => s,
            _ => null,
        };
        if (iso is null)
        {
            throw new FormatException("Missing or invalid 'downloadedAt' in remote record.");
        }
        return DateTimeOffset.Parse(iso, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
    }

    private static string GetString(JsonObject obj, string name) =>
        obj[name] is JsonValue v && v.TryGetValue<string>(out var s)
            ? s
            : throw new FormatException($"Missing or invalid '{name}' in remote record.");
}
