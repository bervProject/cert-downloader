using System.Net;
using System.Text.Json.Nodes;
using CertDownloader.Core;
using CertDownloader.Sync;

namespace CertDownloader.Tests;

/// <summary>
/// Example tests for SupabaseClient headers, per-write requests, errors and retry behavior.
/// Validates: Requirements 4.1, 4.3, 5.4, 5.6, 5.7, 7.1-7.4.
/// </summary>
public class SupabaseClientHttpTests
{
    private const string ApiKey = "sb_secret_value";
    private const string Jwt = "eyJhbGciOi.eyJyb2xlIjoi.c2ln-_";

    private sealed record Captured(
        HttpMethod Method, Uri Uri, string? ApiKey, string? Bearer, string? Prefer, string Body);

    private sealed class ScriptedHttpHandler(Func<int, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Captured> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Requests.Add(new Captured(
                request.Method,
                request.RequestUri!,
                request.Headers.TryGetValues("apikey", out var k) ? k.Single() : null,
                request.Headers.Authorization?.ToString(),
                request.Headers.TryGetValues("Prefer", out var p) ? p.Single() : null,
                body));
            return respond(Requests.Count);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json) };

    private static (SupabaseClient Client, List<TimeSpan> Delays) Create(
        ScriptedHttpHandler handler, string key = ApiKey, string url = "https://proj.supabase.co")
    {
        var delays = new List<TimeSpan>();
        var settings = new SupabaseSettings(new Uri(url), key, "certifications");
        var client = new SupabaseClient(new HttpClient(handler), settings, (d, _) =>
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
        new CreateAction("Azure:a", Entry("a")),
        new UpdateAction("Azure:b", "id-123", Entry("b")),
    ];

    [Fact]
    public async Task Headers_ApikeyOnlyForNonJwtKey()
    {
        var handler = new ScriptedHttpHandler(_ => Json(HttpStatusCode.OK, "[]"));
        var (client, _) = Create(handler);

        await client.GetByProviderAsync("microsoft", CancellationToken.None);

        var r = Assert.Single(handler.Requests);
        Assert.Equal(ApiKey, r.ApiKey);
        Assert.Null(r.Bearer);
    }

    [Fact]
    public async Task Headers_JwtKeyAlsoSendsBearer()
    {
        var handler = new ScriptedHttpHandler(_ => Json(HttpStatusCode.OK, "[]"));
        var (client, _) = Create(handler, Jwt);

        await client.GetByProviderAsync("microsoft", CancellationToken.None);

        var r = Assert.Single(handler.Requests);
        Assert.Equal(Jwt, r.ApiKey);
        Assert.Equal("Bearer " + Jwt, r.Bearer);
    }

    [Fact]
    public async Task Read_BuildsPagedQueryAndStopsOnEmptyPage()
    {
        var row = RecordMapper.ToCreatePayload("microsoft", Entry("a"));
        row["id"] = "id-1";
        var handler = new ScriptedHttpHandler(n =>
            Json(HttpStatusCode.OK, n == 1 ? new JsonArray(row.DeepClone()).ToJsonString() : "[]"));
        var (client, _) = Create(handler);

        var result = await client.GetByProviderAsync("microsoft", CancellationToken.None);

        Assert.Single(result);
        Assert.Equal(2, handler.Requests.Count);
        var first = handler.Requests[0].Uri;
        Assert.Equal("/rest/v1/certifications", first.AbsolutePath);
        Assert.Contains("source=eq.Azure", first.Query);
        Assert.Contains("order=id", first.Query);
        Assert.Contains("limit=1000", first.Query);
        Assert.Contains("offset=0", first.Query);
        Assert.Contains("offset=1", handler.Requests[1].Uri.Query);
    }

    [Fact]
    public async Task Write_OnePostPerCreateAndOnePatchPerUpdate()
    {
        var handler = new ScriptedHttpHandler(n =>
            n == 1 ? Json(HttpStatusCode.Created, "") : Json(HttpStatusCode.OK, "[{\"id\":\"id-123\"}]"));
        var (client, _) = Create(handler);

        var results = await client.WriteBatchAsync(OneCreateOneUpdate(), CancellationToken.None);

        Assert.All(results, r => Assert.True(r.Success));
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(HttpMethod.Post, handler.Requests[0].Method);
        Assert.Equal("return=minimal", handler.Requests[0].Prefer);
        Assert.Equal("/rest/v1/certifications", handler.Requests[0].Uri.AbsolutePath);
        Assert.Equal("Azure", JsonNode.Parse(handler.Requests[0].Body)!["source"]!.GetValue<string>());
        Assert.Equal(HttpMethod.Patch, handler.Requests[1].Method);
        Assert.Equal("return=representation", handler.Requests[1].Prefer);
        Assert.Equal("?id=eq.id-123", handler.Requests[1].Uri.Query);
    }

    [Fact]
    public async Task Update_EmptyArrayResponse_IsFailedRowNotFound()
    {
        var handler = new ScriptedHttpHandler(_ => Json(HttpStatusCode.OK, "[]"));
        var (client, _) = Create(handler);

        var results = await client.WriteBatchAsync(
            [new UpdateAction("Azure:b", "gone", Entry("b"))], CancellationToken.None);

        var r = Assert.Single(results);
        Assert.False(r.Success);
        Assert.Contains("row not found", r.Error);
    }

    [Fact]
    public async Task Write_PostgrestError_BecomesFailedResultAndOthersContinue()
    {
        var handler = new ScriptedHttpHandler(n => n == 1
            ? Json(HttpStatusCode.Conflict, "{\"code\":\"23505\",\"message\":\"duplicate key\",\"details\":null}")
            : Json(HttpStatusCode.OK, "[{\"id\":\"id-123\"}]"));
        var (client, _) = Create(handler);

        var results = await client.WriteBatchAsync(OneCreateOneUpdate(), CancellationToken.None);

        Assert.False(results[0].Success);
        Assert.Equal("Supabase request failed: HTTP 409. duplicate key (code 23505)", results[0].Error);
        Assert.True(results[1].Success);
    }

    [Theory]
    [InlineData(400, "{\"code\":\"22P02\",\"message\":\"bad input\"}", "bad input")]
    [InlineData(409, "{\"code\":\"23505\",\"message\":\"duplicate key\"}", "duplicate key")]
    public async Task OtherClientError_NotRetriedAndMessageShown(int status, string body, string message)
    {
        var handler = new ScriptedHttpHandler(_ => Json((HttpStatusCode)status, body));
        var (client, delays) = Create(handler);

        var results = await client.WriteBatchAsync([new CreateAction("Azure:a", Entry("a"))], CancellationToken.None);

        var r = Assert.Single(results);
        Assert.False(r.Success);
        Assert.Contains(message, r.Error);
        Assert.Single(handler.Requests);
        Assert.Empty(delays);
    }

    [Fact]
    public async Task Write_TransientFailureRetriedThreeAttempts_ThenNextWriteStillSent()
    {
        var handler = new ScriptedHttpHandler(n => n <= 3
            ? Json(HttpStatusCode.ServiceUnavailable, "down")
            : Json(HttpStatusCode.OK, "[{\"id\":\"id-123\"}]"));
        var (client, delays) = Create(handler);

        var results = await client.WriteBatchAsync(OneCreateOneUpdate(), CancellationToken.None);

        Assert.False(results[0].Success);
        Assert.True(results[1].Success);
        Assert.Equal(4, handler.Requests.Count);
        Assert.Equal(2, delays.Count);
        Assert.Equal(HttpMethod.Post, handler.Requests[2].Method);
        Assert.Equal(HttpMethod.Patch, handler.Requests[3].Method);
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
        Assert.True(delays[1] > delays[0]);
    }

    [Fact]
    public async Task HttpRequestException_OnWrite_RetriedThenReportedAsFailedResult()
    {
        var count = 0;
        var handler = new ScriptedHttpHandler(_ =>
        {
            count++;
            throw new HttpRequestException("network down");
        });
        var (client, delays) = Create(handler);

        var results = await client.WriteBatchAsync([new CreateAction("Azure:a", Entry("a"))], CancellationToken.None);

        Assert.False(Assert.Single(results).Success);
        Assert.Equal(3, count);
        Assert.Equal(2, delays.Count);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    public async Task AuthStatus_ThrowsAuthenticationExceptionWithoutRetryAndScrubbed(int status)
    {
        var handler = new ScriptedHttpHandler(_ => Json((HttpStatusCode)status, $"bad {ApiKey}"));
        var (client, delays) = Create(handler);

        var ex = await Assert.ThrowsAsync<BackendAuthenticationException>(() =>
            client.WriteBatchAsync(OneCreateOneUpdate(), CancellationToken.None));

        Assert.Single(handler.Requests);
        Assert.Empty(delays);
        Assert.DoesNotContain(ApiKey, ex.Message);
    }
}
