using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using CertDownloader.Core;
using CertDownloader.Sync;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

/// <summary>Fake Parse server that serves a fixed record list, honoring limit and skip.</summary>
internal sealed class PagedParseQueryHandler(IReadOnlyList<JsonObject> records) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri!.Query);
        var limit = int.Parse(query["limit"] ?? "100");
        var skip = int.Parse(query["skip"] ?? "0");

        var page = new JsonArray();
        foreach (var r in records.Skip(skip).Take(limit))
        {
            page.Add(r.DeepClone());
        }

        var body = new JsonObject { ["results"] = page }.ToJsonString();
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        });
    }
}

public static class PagedRecordCountArbitrary
{
    public static Arbitrary<PagedRecordCount> Counts() =>
        Arb.From(Gen.OneOf(
            Gen.Elements(new[] { 0, 1, 999, 1000, 1001, 1999, 2000, 2001, 2500 }),
            Gen.Choose(0, 50))
            .Select(n => new PagedRecordCount(n)));
}

public sealed record PagedRecordCount(int Value);

public class Back4AppPagedFetchPropertyTests
{
    // Feature: back4app-manifest-sync, Property 5: Paged fetch returns every record
    // **Validates: Requirements 3.1**
    [Property(MaxTest = 100, Arbitrary = [typeof(PagedRecordCountArbitrary)])]
    public bool GetByProviderReturnsEveryRecordAcrossPages(PagedRecordCount count)
    {
        const string provider = "microsoft";
        var records = new List<JsonObject>();
        for (var i = 0; i < count.Value; i++)
        {
            var entry = new ManifestEntry($"cert-{i}", $"Title {i}", $"p/{i}.pdf", $"sha{i}", null,
                new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero));
            var json = RecordMapper.ToCreatePayload(provider, entry);
            json["objectId"] = $"obj{i:D6}";
            records.Add(json);
        }

        using var http = new HttpClient(new PagedParseQueryHandler(records));
        var settings = new Back4AppSettings("app", "key", new Uri("https://parseapi.back4app.com"), "Certification");
        var client = new Back4AppClient(http, settings, (_, _) => Task.CompletedTask);

        var result = client.GetByProviderAsync(provider, CancellationToken.None).GetAwaiter().GetResult();

        return result.Select(r => r.ObjectId).SequenceEqual(records.Select(r => r["objectId"]!.GetValue<string>()))
            && result.Select(r => r.SyncKey).Distinct().Count() == count.Value;
    }
}
