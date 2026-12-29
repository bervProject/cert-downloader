using System.Globalization;
using System.Text.Json.Nodes;
using CertDownloader.Core;
namespace CertDownloader.Sync;
/// <summary>
/// Maps manifest entries to the Supabase table columns:
/// source, source_certification_id, name (title), link (share link), achieved_date (start date) and
/// expiration (expiration date). Dates are <c>date</c> columns sent and read as yyyy-MM-dd.
/// </summary>
public static class RecordMapper
{
    private const string DateFormat = "yyyy-MM-dd";

    public static JsonObject ToCreatePayload(string provider, ManifestEntry entry)
    {
        var obj = new JsonObject
        {
            ["source"] = SourceMap.For(provider),
            ["source_certification_id"] = SyncKey.SourceId(entry),
            ["name"] = entry.Title,
        };
        if (entry.ShareLink is not null)
        {
            obj["link"] = entry.ShareLink;
        }
        if (entry.StartDate is { } start)
        {
            obj["achieved_date"] = FormatDate(start);
        }
        if (entry.ExpirationDate is { } expiration)
        {
            obj["expiration"] = FormatDate(expiration);
        }
        return obj;
    }

    /// <summary>
    /// Columns to change on an existing row. name is always set. link, achieved_date and expiration are set
    /// only when the manifest has a value that differs from <paramref name="remote"/>. No key is ever null,
    /// so a stored value is never cleared.
    /// </summary>
    public static JsonObject ToUpdatePayload(ManifestEntry entry, RemoteRecord? remote = null)
    {
        var obj = new JsonObject { ["name"] = entry.Title };
        if (entry.ShareLink is not null && entry.ShareLink != remote?.Link)
        {
            obj["link"] = entry.ShareLink;
        }
        if (entry.StartDate is { } start && start != remote?.AchievedDate)
        {
            obj["achieved_date"] = FormatDate(start);
        }
        if (entry.ExpirationDate is { } expiration && expiration != remote?.Expiration)
        {
            obj["expiration"] = FormatDate(expiration);
        }
        return obj;
    }

    /// <exception cref="FormatException">The row lacks id, source or source_certification_id, or a date is malformed.</exception>
    public static RemoteRecord FromJson(JsonObject row)
    {
        var source = GetString(row, "source");
        var sourceId = GetString(row, "source_certification_id");
        return new RemoteRecord(
            Id: GetString(row, "id"),
            SyncKey: $"{source}:{sourceId}",
            Name: OptionalString(row, "name"),
            Link: OptionalString(row, "link"),
            AchievedDate: OptionalDate(row, "achieved_date"),
            Expiration: OptionalDate(row, "expiration"));
    }

    private static string FormatDate(DateOnly value) => value.ToString(DateFormat, CultureInfo.InvariantCulture);

    private static DateOnly? OptionalDate(JsonObject row, string name)
    {
        if (row[name] is null)
        {
            return null;
        }
        var text = OptionalString(row, name)
            ?? throw new FormatException($"Invalid '{name}' in remote record.");
        // The table is managed elsewhere, so the column may be a date or a timestamp (2024-01-31T00:00:00+00:00).
        // Only the leading yyyy-MM-dd calendar date is used.
        if (text.Length > DateFormat.Length && (text[DateFormat.Length] is 'T' or ' '))
        {
            text = text[..DateFormat.Length];
        }
        return DateOnly.TryParseExact(text, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : throw new FormatException($"Invalid '{name}' in remote record.");
    }

    private static string? OptionalString(JsonObject obj, string name) =>
        obj[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static string GetString(JsonObject obj, string name) =>
        obj[name] is JsonValue v && v.TryGetValue<string>(out var s)
            ? s
            : throw new FormatException($"Missing or invalid '{name}' in remote record.");
}
