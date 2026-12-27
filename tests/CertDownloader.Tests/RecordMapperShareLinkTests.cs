using System.Text.Json.Nodes;
using CertDownloader.Core;
using CertDownloader.Sync;
using Xunit;

namespace CertDownloader.Tests;

// Requirements 4.4, 3.6
public class RecordMapperShareLinkTests
{
    private static ManifestEntry Entry(string? shareLink) =>
        new("id-1", "Title", "a/b.pdf", "abc123", shareLink,
            new DateTimeOffset(2024, 5, 6, 7, 8, 9, 123, TimeSpan.Zero));

    [Fact]
    public void Create_payload_omits_shareLink_when_null()
    {
        var payload = RecordMapper.ToCreatePayload("microsoft", Entry(null));

        Assert.False(payload.ContainsKey("shareLink"));
    }

    [Fact]
    public void Create_payload_includes_shareLink_when_present()
    {
        var payload = RecordMapper.ToCreatePayload("microsoft", Entry("https://x.test/s"));

        Assert.Equal("https://x.test/s", payload["shareLink"]!.GetValue<string>());
    }

    [Fact]
    public void Update_payload_uses_Delete_op_when_shareLink_null()
    {
        var payload = RecordMapper.ToUpdatePayload(Entry(null));

        var op = Assert.IsType<JsonObject>(payload["shareLink"]);
        Assert.Equal("Delete", op["__op"]!.GetValue<string>());
        Assert.Single(op);
    }

    [Fact]
    public void Update_payload_sets_shareLink_string_when_present()
    {
        var payload = RecordMapper.ToUpdatePayload(Entry("https://x.test/s"));

        Assert.Equal("https://x.test/s", payload["shareLink"]!.GetValue<string>());
    }

    [Fact]
    public void FromJson_treats_missing_shareLink_as_null()
    {
        var json = RecordMapper.ToCreatePayload("microsoft", Entry(null));
        json["objectId"] = "obj1";

        var record = RecordMapper.FromJson(json);

        Assert.Null(record.ShareLink);
    }
}
