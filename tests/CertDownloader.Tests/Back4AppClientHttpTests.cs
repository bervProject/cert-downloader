using System.Net;
using System.Text.Json.Nodes;
using CertDownloader.Core;
using CertDownloader.Sync;

namespace CertDownloader.Tests;

/// <summary>
/// Example tests for Back4AppClient headers, batch paths and retry behavior.
/// Validates: Requirements 4.2, 4.6, 5.1, 5.2.
/// </summary>
public class Back4AppClientHttpTests
{
    private const string AppId = "app-id-value";
    private const string ApiKey = "rest-key-value";

    private sealed record Captured(HttpMethod Method, Uri Uri, string? AppId, string? ApiKey, string Body);

    private sealed class ScriptedHttpHandler(Func<int, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Captured> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Requests.Add(new Captured(
                request.Method,
                request.RequestUri!,
                request.Headers.TryGetValues("X-Parse-Application-Id", out var a) ? a.Single() : null,
                request.Headers.TryGetValues("X-Parse-REST-API-Key", out var k) ? k.Single() : null,
                body));
            return respond(Requests.Count);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json) };

    private static (Back4AppClient Client, List<TimeSpan> Delays) Create(ScriptedHttpHandler handler, string server = "https://parseapi.back4app.com")
    {
        var delays = new List<TimeSpan>();
        var settings = new Back4AppSettings(AppId, ApiKey, new Uri(server), "Certification");
        var client = new Back4AppClient(new HttpClient(handler), settings, (d, _) =>
        {
            delays.Add(d);
            return Task.CompletedTask;
        });
        return (client, delays);
    }

    private static ManifestEntry Entry(string id) =>
        new(id, "Title " + id, "p/" + id + ".pdf", "abc", null, new DateTimeOffset(2024, 1, 2, 3, 4, 5, TimeSpan.Zero));

    private static IReadOnlyList<SyncAction> OneCreateOneUpdate() =>
    [
        new CreateAction("microsoft:a", Entry("a")),
        new UpdateAction("microsoft:b", "obj123", Entry("b")),
    ];

    private static string BatchOk(int n) =>
        new JsonArray(Enumerable.Range(0, n).Select(_ => (JsonNode)new JsonObject { ["success"] = new JsonObject() }).ToArray()).ToJsonString();

    [Fact]
    public async Task Headers_PresentOnQueryAndBatchRequests()
    {
        var handler = new ScriptedHttpHandler(n =>
            n == 1 ? Json(HttpStatusCode.OK, "{\"results\":[]}") : Json(HttpStatusCode.OK, BatchOk(2)));
        var (client, _) = Create(handler);

        await client.GetByProviderAsync("microsoft", CancellationToken.None);
        await client.WriteBatchAsync(OneCreateOneUpdate(), CancellationToken.None);

        Assert.Equal(2, handler.Requests.Count);
        Assert.All(handler.Requests, r =>
        {
            Assert.Equal(AppId, r.AppId);
            Assert.Equal(ApiKey, r.ApiKey);
        });
    }

    [Fact]
    public async Task Headers_PresentOnEveryRetryAttempt()
    {
        var handler = new ScriptedHttpHandler(n =>
            n < 3 ? Json(HttpStatusCode.ServiceUnavailable, "") : Json(HttpStatusCode.OK, "{\"results\":[]}"));
        var (client, _) = Create(handler);

        await client.GetByProviderAsync("microsoft", CancellationToken.None);

        Assert.Equal(3, handler.Requests.Count);
        Assert.All(handler.Requests, r =>
        {
            Assert.Equal(AppId, r.AppId);
            Assert.Equal(ApiKey, r.ApiKey);
        });
    }

    [Fact]
    public async Task Batch_UpdateUsesPutWithObjectIdAndCreateUsesPost()
    {
        var handler = new ScriptedHttpHandler(_ => Json(HttpStatusCode.OK, BatchOk(2)));
        var (client, _) = Create(handler);

        var results = await client.WriteBatchAsync(OneCreateOneUpdate(), CancellationToken.None);

        Assert.All(results, r => Assert.True(r.Success));
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.EndsWith("/batch", request.Uri.AbsolutePath);
        var ops = (JsonArray)JsonNode.Parse(request.Body)!["requests"]!;
        Assert.Equal("POST", ops[0]!["method"]!.GetValue<string>());
        Assert.Equal("/classes/Certification", ops[0]!["path"]!.GetValue<string>());
        Assert.Equal("PUT", ops[1]!["method"]!.GetValue<string>());
        Assert.Contains("obj123", ops[1]!["path"]!.GetValue<string>());
    }

    [Fact]
    public async Task Batch_PathIncludesServerPathPrefix()
    {
        var handler = new ScriptedHttpHandler(_ => Json(HttpStatusCode.OK, BatchOk(2)));
        var (client, _) = Create(handler, "https://example.com/parse");

        await client.WriteBatchAsync(OneCreateOneUpdate(), CancellationToken.None);

        var ops = (JsonArray)JsonNode.Parse(handler.Requests[0].Body)!["requests"]!;
        Assert.Equal("/parse/classes/Certification/obj123", ops[1]!["path"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(429)]
    [InlineData(500)]
    [InlineData(502)]
    [InlineData(503)]
    [InlineData(504)]
    public async Task TransientStatus_RetriedThreeAttemptsThenFails(int status)
    {
        var handler = new ScriptedHttpHandler(_ => Json((HttpStatusCode)status, "oops"));
        var (client, delays) = Create(handler);

        await Assert.ThrowsAsync<BackendRequestException>(() =>
            client.GetByProviderAsync("microsoft", CancellationToken.None));

        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal(2, delays.Count);
        Assert.All(delays, d => Assert.True(d > TimeSpan.Zero));
        Assert.True(delays[1] > delays[0]);
    }

    [Fact]
    public async Task HttpRequestException_RetriedThreeAttemptsThenFails()
    {
        var count = 0;
        var handler = new ScriptedHttpHandler(_ =>
        {
            count++;
            throw new HttpRequestException("network down");
        });
        var (client, delays) = Create(handler);

        await Assert.ThrowsAsync<BackendRequestException>(() =>
            client.WriteBatchAsync(OneCreateOneUpdate(), CancellationToken.None));

        Assert.Equal(3, count);
        Assert.Equal(2, delays.Count);
    }

    [Fact]
    public async Task TransientFailureThenSuccess_ReturnsResultAfterRetry()
    {
        var handler = new ScriptedHttpHandler(n =>
            n == 1 ? Json(HttpStatusCode.TooManyRequests, "") : Json(HttpStatusCode.OK, BatchOk(2)));
        var (client, delays) = Create(handler);

        var results = await client.WriteBatchAsync(OneCreateOneUpdate(), CancellationToken.None);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Single(delays);
        Assert.All(results, r => Assert.True(r.Success));
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    public async Task AuthStatus_ThrowsAuthenticationExceptionWithoutRetry(int status)
    {
        var handler = new ScriptedHttpHandler(_ => Json((HttpStatusCode)status, $"bad {AppId} {ApiKey}"));
        var (client, delays) = Create(handler);

        var ex = await Assert.ThrowsAsync<BackendAuthenticationException>(() =>
            client.GetByProviderAsync("microsoft", CancellationToken.None));

        Assert.Single(handler.Requests);
        Assert.Empty(delays);
        Assert.DoesNotContain(AppId, ex.Message);
        Assert.DoesNotContain(ApiKey, ex.Message);
    }
}
