using System.Text.Json.Nodes;
using CertDownloader.Core;
using CertDownloader.Sync;
using FsCheck.Xunit;
using Xunit;

namespace CertDownloader.Tests;

/// <summary>Mapping between manifest entries and the Supabase columns (source, source_certification_id, name, link, achieved_date, expiration).</summary>
public class RecordMapperTests
{
    // Shape of an existing row in the table.
    private const string ExistingRecord = """
        {"id":"0b7e2a52-8f3c-4a6e-9d11-2f6c1c5d7a10","achieved_date":"2022-08-20",
         "name":"Microsoft Certified: Dynamics 365 Fundamentals (CRM)",
         "link":"https://learn.microsoft.com/en-us/users/berviantoleo/credentials/364BFDD4DCD6C4D4",
         "source_certification_id":"364BFDD4DCD6C4D4","source":"Azure",
         "created_at":"2025-03-08T05:39:22.606+00:00","expiration":null}
        """;
    private static ManifestEntry Entry(string? link = "https://learn.microsoft.com/en-us/users/berviantoleo/credentials/364BFDD4DCD6C4D4",
        DateOnly? start = null, DateOnly? expiration = null) =>
        new("d365-fundamentals-customer-engagement-apps-crm", "Microsoft Certified: Dynamics 365 Fundamentals (CRM)",
            "p.pdf", "aa", link, DateTimeOffset.UnixEpoch, start ?? new DateOnly(2022, 8, 20), expiration, "364BFDD4DCD6C4D4");

    [Fact]
    public void FromJson_ReadsExistingRecord()
    {
        var record = RecordMapper.FromJson(JsonNode.Parse(ExistingRecord)!.AsObject());
        Assert.Equal("0b7e2a52-8f3c-4a6e-9d11-2f6c1c5d7a10", record.Id);
        Assert.Equal("Azure:364BFDD4DCD6C4D4", record.SyncKey);
        Assert.Equal("Microsoft Certified: Dynamics 365 Fundamentals (CRM)", record.Name);
        Assert.Equal(new DateOnly(2022, 8, 20), record.AchievedDate);
        Assert.Null(record.Expiration);
    }

    [Fact]
    public void ExistingRecord_MatchingEntry_IsUnchanged()
    {
        var record = RecordMapper.FromJson(JsonNode.Parse(ExistingRecord)!.AsObject());
        Assert.IsType<UnchangedAction>(Assert.Single(SyncPlanner.Plan("microsoft", [Entry()], [record]).Actions));
    }

    [Fact]
    public void ExistingRecord_ChangedLink_IsUpdated_AndKeepsAchievedDate()
    {
        var record = RecordMapper.FromJson(JsonNode.Parse(ExistingRecord)!.AsObject());
        var entry = Entry(link: "https://new/link");
        var update = Assert.IsType<UpdateAction>(Assert.Single(SyncPlanner.Plan("microsoft", [entry], [record]).Actions));
        Assert.Equal("0b7e2a52-8f3c-4a6e-9d11-2f6c1c5d7a10", update.Id);

        var payload = RecordMapper.ToUpdatePayload(update.Entry, update.Remote);
        Assert.Equal("https://new/link", payload["link"]!.GetValue<string>());
        Assert.False(payload.ContainsKey("achieved_date"));
        Assert.False(payload.ContainsKey("expiration"));
    }

    [Fact]
    public void CreatePayload_UsesColumns()
    {
        var payload = RecordMapper.ToCreatePayload("microsoft", Entry(expiration: new DateOnly(2027, 6, 10)));
        Assert.Equal("Azure", payload["source"]!.GetValue<string>());
        Assert.Equal("364BFDD4DCD6C4D4", payload["source_certification_id"]!.GetValue<string>());
        Assert.Equal("Microsoft Certified: Dynamics 365 Fundamentals (CRM)", payload["name"]!.GetValue<string>());
        Assert.StartsWith("https://learn.microsoft.com/", payload["link"]!.GetValue<string>());
        Assert.Equal("2022-08-20", payload["achieved_date"]!.GetValue<string>());
        Assert.Equal("2027-06-10", payload["expiration"]!.GetValue<string>());
        Assert.Equal(
            new[] { "source", "source_certification_id", "name", "link", "achieved_date", "expiration" },
            payload.Select(kv => kv.Key));
    }

    [Fact]
    public void CreatePayload_OmitsMissingValues()
    {
        var entry = Entry(link: null) with { StartDate = null };
        var payload = RecordMapper.ToCreatePayload("microsoft", entry);
        Assert.False(payload.ContainsKey("link"));
        Assert.False(payload.ContainsKey("achieved_date"));
        Assert.False(payload.ContainsKey("expiration"));
    }

    [Fact]
    public void UpdatePayload_NeverDeletesStoredValues()
    {
        var entry = Entry(link: null) with { StartDate = null };
        var payload = RecordMapper.ToUpdatePayload(entry, new RemoteRecord("o", "Azure:x", "old", "https://l",
            new DateOnly(2022, 1, 1), new DateOnly(2025, 1, 1)));
        Assert.Equal(new[] { "name" }, payload.Select(kv => kv.Key));
    }

    // Create then read back yields the entry's values.
    [Property(MaxTest = 100)]
    public bool CreatePayload_RoundTrips(bool hasLink, int? startDay, int? expirationDay)
    {
        DateOnly? Day(int? n) => n is { } v ? new DateOnly(2000, 1, 1).AddDays(Math.Abs(v % 20000)) : null;
        var entry = Entry(hasLink ? "https://x/1" : null) with { StartDate = Day(startDay), ExpirationDate = Day(expirationDay) };
        var payload = RecordMapper.ToCreatePayload("microsoft", entry);
        payload["id"] = "obj1";
        var r = RecordMapper.FromJson(payload);
        return r.SyncKey == SyncKey.For("microsoft", entry)
            && r.Name == entry.Title
            && r.Link == entry.ShareLink
            && r.AchievedDate == entry.StartDate
            && r.Expiration == entry.ExpirationDate;
    }

    [Theory]
    [InlineData("id")]
    [InlineData("source")]
    [InlineData("source_certification_id")]
    public void FromJson_MissingRequiredColumn_Throws(string column)
    {
        var obj = JsonNode.Parse(ExistingRecord)!.AsObject();
        obj.Remove(column);
        Assert.Throws<FormatException>(() => RecordMapper.FromJson(obj));
    }

    [Fact]
    public void FromJson_MissingOptionalColumns_ReadAsNull()
    {
        var obj = JsonNode.Parse(ExistingRecord)!.AsObject();
        obj.Remove("link");
        obj.Remove("achieved_date");
        var r = RecordMapper.FromJson(obj);
        Assert.Null(r.Link);
        Assert.Null(r.AchievedDate);
        Assert.Null(r.Expiration);
    }

    [Theory]
    [InlineData("\"not a date\"")]
    [InlineData("42")]
    public void FromJson_MalformedDate_Throws(string node)
    {
        var obj = JsonNode.Parse(ExistingRecord)!.AsObject();
        obj["achieved_date"] = JsonNode.Parse(node);
        Assert.Throws<FormatException>(() => RecordMapper.FromJson(obj));
    }

    [Theory]
    [InlineData("\"2022-08-20T00:00:00Z\"")]
    [InlineData("\"2022-08-20T00:00:00+00:00\"")]
    [InlineData("\"2022-08-20 00:00:00+00\"")]
    public void FromJson_TimestampDate_UsesCalendarDate(string node)
    {
        var obj = JsonNode.Parse(ExistingRecord)!.AsObject();
        obj["achieved_date"] = JsonNode.Parse(node);
        Assert.Equal(new DateOnly(2022, 8, 20), RecordMapper.FromJson(obj).AchievedDate);
    }
}