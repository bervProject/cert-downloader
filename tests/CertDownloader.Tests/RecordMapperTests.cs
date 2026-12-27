using System.Text.Json.Nodes;
using CertDownloader.Core;
using CertDownloader.Sync;
using FsCheck.Xunit;
using Xunit;

namespace CertDownloader.Tests;

/// <summary>Mapping between manifest entries and the Back4App class (Source, SourceCertificationId, Name, Link, AchievedDate, Expiration).</summary>
public class RecordMapperTests
{
    // Shape of an existing record in the class.
    private const string ExistingRecord = """
        {"objectId":"FWDUqGhhZO","AchievedDate":{"__type":"Date","iso":"2022-08-20T12:00:06.000Z"},
         "Name":"Microsoft Certified: Dynamics 365 Fundamentals (CRM)",
         "Link":"https://learn.microsoft.com/en-us/users/berviantoleo/credentials/364BFDD4DCD6C4D4",
         "SourceCertificationId":"364BFDD4DCD6C4D4","Source":"Azure",
         "createdAt":"2025-03-08T05:39:22.606Z","updatedAt":"2026-12-27T08:46:52.828Z","Expiration":null}
        """;

    private static ManifestEntry Entry(string? link = "https://learn.microsoft.com/en-us/users/berviantoleo/credentials/364BFDD4DCD6C4D4",
        DateOnly? start = null, DateOnly? expiration = null) =>
        new("d365-fundamentals-customer-engagement-apps-crm", "Microsoft Certified: Dynamics 365 Fundamentals (CRM)",
            "p.pdf", "aa", link, DateTimeOffset.UnixEpoch, start ?? new DateOnly(2022, 8, 20), expiration, "364BFDD4DCD6C4D4");

    private static bool IsParseDate(JsonNode? node, DateOnly expected) =>
        node is JsonObject o
        && o["__type"]?.GetValue<string>() == "Date"
        && o["iso"]?.GetValue<string>() == $"{expected:yyyy-MM-dd}T00:00:00.000Z";

    [Fact]
    public void FromJson_ReadsExistingRecord()
    {
        var record = RecordMapper.FromJson(JsonNode.Parse(ExistingRecord)!.AsObject());
        Assert.Equal("FWDUqGhhZO", record.ObjectId);
        Assert.Equal("Azure:364BFDD4DCD6C4D4", record.SyncKey);
        Assert.Equal("Microsoft Certified: Dynamics 365 Fundamentals (CRM)", record.Name);
        Assert.Equal(new DateOnly(2022, 8, 20), record.AchievedDate);
        Assert.Null(record.Expiration);
    }

    [Fact]
    public void ExistingRecord_MatchingEntry_IsUnchanged_DespiteTimeOfDay()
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
        Assert.Equal("FWDUqGhhZO", update.ObjectId);

        var payload = RecordMapper.ToUpdatePayload(update.Entry, update.Remote);
        Assert.Equal("https://new/link", payload["Link"]!.GetValue<string>());
        Assert.False(payload.ContainsKey("AchievedDate"));
        Assert.False(payload.ContainsKey("Expiration"));
    }

    [Fact]
    public void CreatePayload_UsesClassFields()
    {
        var payload = RecordMapper.ToCreatePayload("microsoft", Entry(expiration: new DateOnly(2027, 6, 10)));
        Assert.Equal("Azure", payload["Source"]!.GetValue<string>());
        Assert.Equal("364BFDD4DCD6C4D4", payload["SourceCertificationId"]!.GetValue<string>());
        Assert.Equal("Microsoft Certified: Dynamics 365 Fundamentals (CRM)", payload["Name"]!.GetValue<string>());
        Assert.StartsWith("https://learn.microsoft.com/", payload["Link"]!.GetValue<string>());
        Assert.True(IsParseDate(payload["AchievedDate"], new DateOnly(2022, 8, 20)));
        Assert.True(IsParseDate(payload["Expiration"], new DateOnly(2027, 6, 10)));
        Assert.Equal(
            new[] { "Source", "SourceCertificationId", "Name", "Link", "AchievedDate", "Expiration" },
            payload.Select(kv => kv.Key));
    }

    [Fact]
    public void CreatePayload_OmitsMissingValues()
    {
        var entry = Entry(link: null) with { StartDate = null };
        var payload = RecordMapper.ToCreatePayload("microsoft", entry);
        Assert.False(payload.ContainsKey("Link"));
        Assert.False(payload.ContainsKey("AchievedDate"));
        Assert.False(payload.ContainsKey("Expiration"));
    }

    [Fact]
    public void UpdatePayload_NeverDeletesStoredValues()
    {
        var entry = Entry(link: null) with { StartDate = null };
        var payload = RecordMapper.ToUpdatePayload(entry, new RemoteRecord("o", "Azure:x", "old", "https://l",
            new DateOnly(2022, 1, 1), new DateOnly(2025, 1, 1)));
        Assert.Equal(new[] { "Name" }, payload.Select(kv => kv.Key));
    }

    // Create then read back yields the entry's values.
    [Property(MaxTest = 100)]
    public bool CreatePayload_RoundTrips(bool hasLink, int? startDay, int? expirationDay)
    {
        DateOnly? Day(int? n) => n is { } v ? new DateOnly(2000, 1, 1).AddDays(Math.Abs(v % 20000)) : null;
        var entry = Entry(hasLink ? "https://x/1" : null) with { StartDate = Day(startDay), ExpirationDate = Day(expirationDay) };
        var payload = RecordMapper.ToCreatePayload("microsoft", entry);
        payload["objectId"] = "obj1";
        var r = RecordMapper.FromJson(payload);
        return r.SyncKey == SyncKey.For("microsoft", entry)
            && r.Name == entry.Title
            && r.Link == entry.ShareLink
            && r.AchievedDate == entry.StartDate
            && r.Expiration == entry.ExpirationDate;
    }

    [Theory]
    [InlineData("\"not a date\"")]
    [InlineData("{\"__type\":\"Date\"}")]
    [InlineData("42")]
    [InlineData("null")]
    public void FromJson_UnparsableDatesReadAsAbsent(string node)
    {
        var obj = JsonNode.Parse(ExistingRecord)!.AsObject();
        obj["AchievedDate"] = JsonNode.Parse(node);
        Assert.Null(RecordMapper.FromJson(obj).AchievedDate);
    }
}
