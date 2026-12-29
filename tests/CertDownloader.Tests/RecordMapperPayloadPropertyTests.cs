using System.Text.Json.Nodes;
using CertDownloader.Core;
using CertDownloader.Sync;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

public sealed record CreatePayloadScenario(string Provider, ManifestEntry Entry);

public static class CreatePayloadGenerators
{
    private static Gen<DateOnly?> OptionalDate() =>
        Gen.OneOf(
            Gen.Constant<DateOnly?>(null),
            Gen.Choose(0, 20000).Select(d => (DateOnly?)new DateOnly(1980, 1, 1).AddDays(d)));

    private static Gen<string?> OptionalLink() =>
        Gen.OneOf(
            Gen.Constant<string?>(null),
            Gen.Elements("https://x/1", "https://example.com/c?id=a b&x=ü").Select(s => (string?)s));

    public static Arbitrary<CreatePayloadScenario> ScenarioArb() =>
        Gen.Elements("microsoft", "Microsoft", "aws", "other-provider").SelectMany(provider =>
        Gen.Elements("AZ-900", "Name with spaces ü", "t\"q").SelectMany(title =>
        Gen.Elements("cert-1", "cert-2").SelectMany(certId =>
        Gen.Elements<string?>(null, "", "  ", "CRED0001", "ABC123").SelectMany(sourceId =>
        OptionalLink().SelectMany(link =>
        OptionalDate().SelectMany(start =>
        OptionalDate().Select(exp =>
            new CreatePayloadScenario(provider,
                new ManifestEntry(certId, title, "p/a.pdf", "aa", link, DateTimeOffset.UnixEpoch, start, exp, sourceId)))))))))
        .ToArbitrary();
}

public class CreatePayloadProperties
{
    // Feature: supabase-migration, Property 3: Create payload shape
    // **Validates: Requirements 5.1, 5.3**
    [Property(MaxTest = 100, Arbitrary = new[] { typeof(CreatePayloadGenerators) })]
    public bool CreatePayload_HasRequiredAndOnlyPresentOptionalValues(CreatePayloadScenario s)
    {
        var e = s.Entry;
        JsonObject p = RecordMapper.ToCreatePayload(s.Provider, e);

        if (p.Any(kv => kv.Value is null)) return false;

        var allowed = new HashSet<string>
        {
            "source", "source_certification_id", "name", "link", "achieved_date", "expiration",
        };
        if (p.Any(kv => !allowed.Contains(kv.Key))) return false;

        if (p["source"]?.GetValue<string>() != SourceMap.For(s.Provider)) return false;
        if (p["source_certification_id"]?.GetValue<string>() != SyncKey.SourceId(e)) return false;
        if (p["name"]?.GetValue<string>() != e.Title) return false;

        if (p.ContainsKey("link") != (e.ShareLink is not null)) return false;
        if (e.ShareLink is not null && p["link"]?.GetValue<string>() != e.ShareLink) return false;

        return DateMatches(p, "achieved_date", e.StartDate) && DateMatches(p, "expiration", e.ExpirationDate);
    }

    private static bool DateMatches(JsonObject p, string key, DateOnly? expected)
    {
        if (p.ContainsKey(key) != expected.HasValue) return false;
        return expected is null || p[key]?.GetValue<string>() == expected.Value.ToString("yyyy-MM-dd");
    }
}
