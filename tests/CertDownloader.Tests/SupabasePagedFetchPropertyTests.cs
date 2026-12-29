using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using CertDownloader.Core;
using CertDownloader.Sync;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

/// <summary>
/// Fake PostgREST server over a fixed row list. Honors the source=eq filter, offset, and limit,
/// but never returns more than <paramref name="pageCap"/> rows per response.
/// </summary>
internal sealed class PagedPostgrestHandler(IReadOnlyList<JsonObject> records, int pageCap) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri!.Query);
        var limit = Math.Min(int.Parse(query["limit"] ?? "100"), pageCap);
        var skip = int.Parse(query["offset"] ?? "0");
        var sourceFilter = query["source"];
        var source = sourceFilter is not null && sourceFilter.StartsWith("eq.", StringComparison.Ordinal)
            ? sourceFilter[3..]
            : null;

        var page = new JsonArray();
        foreach (var r in records
            .Where(r => source is null || r["source"]!.GetValue<string>() == source)
            .Skip(skip)
            .Take(limit))
        {
            page.Add(r.DeepClone());
        }

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(page.ToJsonString(), Encoding.UTF8, "application/json"),
        });
    }
}

/// <summary>Rows for the requested provider, rows of another provider, and the server page cap (1-1000).</summary>
public sealed record PagedScenario(int RequestedCount, int OtherCount, int PageCap);

public static class PagedScenarioArbitrary
{
    public static Arbitrary<PagedScenario> Scenarios() =>
        Arb.From(
            from requested in Gen.OneOf(
                Gen.Elements(new[] { 0, 1, 999, 1000, 1001, 1999, 2000, 2001, 2500 }),
                Gen.Choose(0, 60))
            from other in Gen.Choose(0, 30)
            from cap in Gen.OneOf(Gen.Elements(new[] { 1, 2, 999, 1000 }), Gen.Choose(1, 1000))
            select new PagedScenario(requested, other, cap));
}

public class SupabasePagedFetchPropertyTests
{
    // Feature: supabase-migration, Property 6: Paged read returns every row
    // **Validates: Requirements 4.1**
    [Property(MaxTest = 100, Arbitrary = [typeof(PagedScenarioArbitrary)])]
    public bool GetByProviderReturnsEveryRecordOfRequestedSourceAcrossPages(PagedScenario s)
    {
        const string provider = "microsoft";
        var requested = BuildRows(provider, "req", s.RequestedCount);
        var others = BuildRows("other", "oth", s.OtherCount);

        // Interleave so other-source rows are spread through the table.
        var all = new List<JsonObject>();
        var o = 0;
        for (var i = 0; i < requested.Count; i++)
        {
            all.Add(requested[i]);
            if (o < others.Count && i % 3 == 0)
            {
                all.Add(others[o++]);
            }
        }
        all.AddRange(others.Skip(o));

        using var http = new HttpClient(new PagedPostgrestHandler(all, s.PageCap));
        var settings = new SupabaseSettings(new Uri("https://proj.supabase.co"), "key", "certifications");
        var client = new SupabaseClient(http, settings, (_, _) => Task.CompletedTask);

        var result = client.GetByProviderAsync(provider, CancellationToken.None).GetAwaiter().GetResult();

        var expectedIds = requested.Select(r => r["id"]!.GetValue<string>()).ToList();
        var expectedSource = SourceMap.For(provider);
        return result.Select(r => r.Id).OrderBy(x => x, StringComparer.Ordinal)
                .SequenceEqual(expectedIds.OrderBy(x => x, StringComparer.Ordinal))
            && result.Select(r => r.SyncKey).Distinct().Count() == s.RequestedCount
            && result.All(r => r.SyncKey.StartsWith(expectedSource + ":", StringComparison.Ordinal));
    }

    private static List<JsonObject> BuildRows(string provider, string idPrefix, int count)
    {
        var rows = new List<JsonObject>();
        for (var i = 0; i < count; i++)
        {
            var entry = new ManifestEntry($"cert-{i}", $"Title {i}", $"p/{i}.pdf", $"sha{i}", null,
                new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero));
            var json = RecordMapper.ToCreatePayload(provider, entry);
            json["id"] = $"{idPrefix}{i:D6}";
            rows.Add(json);
        }

        return rows;
    }
}
