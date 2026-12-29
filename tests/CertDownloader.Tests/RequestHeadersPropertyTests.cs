using System.Net;
using System.Text.RegularExpressions;
using CertDownloader.Core;
using CertDownloader.Sync;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

/// <summary>An API key in header-safe characters, sometimes JWT-shaped and sometimes a near miss.</summary>
public sealed record GeneratedApiKey(string Value);

public static class GeneratedApiKeyArbitrary
{
    private const string Chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_-.";
    private const string SegmentChars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_-";

    public static Arbitrary<GeneratedApiKey> Keys()
    {
        var segment = Gen.Choose(1, 12).SelectMany(n =>
            Gen.ArrayOf(Gen.Elements(SegmentChars.ToCharArray()), n).Select(a => new string(a)));
        var jwt = segment.SelectMany(a => segment.SelectMany(b => segment.Select(c => $"eyJ{a}.{b}.{c}")));
        var jwtNearMiss = segment.SelectMany(a => segment.Select(b => $"eyJ{a}.{b}"));
        var random = Gen.Choose(1, 40).SelectMany(n =>
            Gen.ArrayOf(Gen.Elements(Chars.ToCharArray()), n).Select(a => new string(a)));
        return Arb.From(Gen.OneOf(jwt, jwtNearMiss, random).Select(k => new GeneratedApiKey(k)));
    }
}

public class RequestHeadersPropertyTests
{
    private static readonly Regex ExpectedJwt = new(
        "^eyJ[A-Za-z0-9_-]*\\.[A-Za-z0-9_-]+\\.[A-Za-z0-9_-]+$", RegexOptions.CultureInvariant);

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];
        public List<(HttpMethod Method, Dictionary<string, string> Headers)> Seen { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var headers = request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value),
                StringComparer.OrdinalIgnoreCase);
            Seen.Add((request.Method, headers));
            var body = request.Method == HttpMethod.Patch ? "[{}]" : "[]";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    private static bool HeadersFollowKeyRule(RecordingHandler handler, string key)
    {
        if (handler.Seen.Count == 0)
        {
            return false;
        }

        var jwt = ExpectedJwt.IsMatch(key);
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "apikey", "Authorization", "Prefer", "Accept-Profile", "Content-Profile" };
        foreach (var (_, headers) in handler.Seen)
        {
            if (!headers.TryGetValue("apikey", out var apikey) || apikey != key)
            {
                return false;
            }
            var hasAuth = headers.TryGetValue("Authorization", out var auth);
            if (hasAuth != jwt || (jwt && auth != $"Bearer {key}"))
            {
                return false;
            }
            if (headers.Keys.Any(h => !allowed.Contains(h)))
            {
                return false;
            }
        }
        return true;
    }

    private static SupabaseClient NewClient(RecordingHandler handler, string key) =>
        new(new HttpClient(handler),
            new SupabaseSettings(new Uri("https://proj.supabase.co"), key, "certifications"),
            (_, _) => Task.CompletedTask);

    // Feature: supabase-migration, Property 7: Request headers and methods follow the key rule
    // **Validates: Requirements 2.4, 4.3**
    [Property(MaxTest = 100, Arbitrary = [typeof(GeneratedApiKeyArbitrary)])]
    public bool ReadAndWriteRequestsCarryKeyHeadersPerRule(GeneratedApiKey key)
    {
        var handler = new RecordingHandler();
        var client = NewClient(handler, key.Value);
        var entry = new ManifestEntry("a", "Title", "p/a.pdf", "abc", null,
            new DateTimeOffset(2024, 1, 2, 3, 4, 5, TimeSpan.Zero));

        client.GetByProviderAsync("microsoft", CancellationToken.None).GetAwaiter().GetResult();
        var results = client.WriteBatchAsync(
        [
            new CreateAction("Azure:a", entry),
            new UpdateAction("Azure:b", "id-1", entry),
        ], CancellationToken.None).GetAwaiter().GetResult();

        return results.All(r => r.Success)
            && handler.Seen.Count == 3
            && HeadersFollowKeyRule(handler, key.Value);
    }

    // Feature: supabase-migration, Property 7: Request headers and methods follow the key rule
    // **Validates: Requirements 2.4, 4.3**
    [Property(MaxTest = 100, Arbitrary = [typeof(GeneratedApiKeyArbitrary)])]
    public bool ReadOnlyClientReadsUseGetOnly(GeneratedApiKey key)
    {
        var handler = new RecordingHandler();
        var settings = SupabaseSettings.FromEnvironmentReadOnly(name => name switch
        {
            SupabaseSettings.UrlVariable => "https://proj.supabase.co",
            SupabaseSettings.PublishableKeyVariable => key.Value,
            _ => null,
        });
        var client = new SupabaseClient(new HttpClient(handler), settings, (_, _) => Task.CompletedTask);

        client.GetByProviderAsync("microsoft", CancellationToken.None).GetAwaiter().GetResult();

        return handler.Seen.Count > 0
            && handler.Seen.All(s => s.Method == HttpMethod.Get)
            && HeadersFollowKeyRule(handler, key.Value);
    }
}
