using CertDownloader.Credly;
using CertDownloader.Sync;
namespace CertDownloader.Tests;
public sealed class CredlyCommandTests
{
    private const string Page1 = """
        {"data":[
          {"id":"a1","issued_at":"2024-03-01","expires_at":"2099-03-01","badge_template":{"name":"Cert A","type_category":"Certification"}},
          {"id":"a2","issued_at":"2020-01-15T10:00:00.000Z","expires_at":null,"badge_template":{"name":"Cert B","type_category":"Certification"}},
          {"id":"a3","issued_at":"2019-01-01","expires_at":"2020-01-01","badge_template":{"name":"Expired","type_category":"Certification"}},
          {"id":"a4","issued_at":"2023-01-01","expires_at":null,"badge_template":{"name":"Course","type_category":"Course"}},
          {"id":"a1","issued_at":"2024-03-01","expires_at":"2099-03-01","badge_template":{"name":"Cert A","type_category":"Certification"}}
        ]}
        """;
    private sealed class PagedHandler : HttpMessageHandler
    {
        public List<string> Urls { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Urls.Add(request.RequestUri!.ToString());
            var page = request.RequestUri.Query.Contains("page=1&", StringComparison.Ordinal);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(page ? Page1 : """{"data":[]}"""),
            });
        }
    }
    private static string? Env(string name) => name switch
    {
        "SUPABASE_URL" => "https://example.supabase.co",
        "SUPABASE_SECRET_KEY" => "secret-key",
        _ => null,
    };
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    [Fact]
    public async Task Syncs_only_active_certifications_without_duplicates()
    {
        var handler = new PagedHandler();
        var store = new FakeCertificationStore();
        var stdout = new StringWriter();
        var code = await CredlyCommand.RunAsync(
            "someone", false, Env, stdout, new StringWriter(),
            new CredlyClient(new HttpClient(handler)), _ => store, () => Now, CancellationToken.None);
        Assert.Equal(0, code);
        Assert.Equal(2, handler.Urls.Count);
        Assert.Contains("/users/someone/badges?page=1&page_size=50", handler.Urls[0]);
        var records = store.Records.OrderBy(r => r.SyncKey).ToList();
        Assert.Equal(["Credly:a1", "Credly:a2"], records.Select(r => r.SyncKey));
        Assert.Equal("https://www.credly.com/badges/a1", records[0].Link);
        Assert.Equal(new DateOnly(2024, 3, 1), records[0].AchievedDate);
        Assert.Equal(new DateOnly(2099, 3, 1), records[0].Expiration);
        Assert.Equal(new DateOnly(2020, 1, 15), records[1].AchievedDate);
        Assert.Null(records[1].Expiration);
    }
    [Fact]
    public async Task Second_run_changes_nothing()
    {
        var store = new FakeCertificationStore();
        for (var i = 0; i < 2; i++)
        {
            await CredlyCommand.RunAsync(
                "someone", false, Env, new StringWriter(), new StringWriter(),
                new CredlyClient(new HttpClient(new PagedHandler())), _ => store, () => Now, CancellationToken.None);
        }
        Assert.Equal(2, store.WriteCount);
    }
    [Fact]
    public async Task Dry_run_writes_nothing()
    {
        var store = new FakeCertificationStore();
        var code = await CredlyCommand.RunAsync(
            "someone", true, Env, new StringWriter(), new StringWriter(),
            new CredlyClient(new HttpClient(new PagedHandler())), _ => store, () => Now, CancellationToken.None);
        Assert.Equal(0, code);
        Assert.Equal(0, store.WriteAttempts);
    }
    [Fact]
    public async Task Missing_username_is_a_config_error()
    {
        var stderr = new StringWriter();
        var code = await CredlyCommand.RunAsync(
            null, false, Env, new StringWriter(), stderr,
            new CredlyClient(new HttpClient(new PagedHandler())), _ => new FakeCertificationStore(), () => Now,
            CancellationToken.None);
        Assert.Equal(3, code);
        Assert.Contains("CREDLY_USERNAME", stderr.ToString());
    }
    [Fact]
    public async Task Client_fails_on_non_transient_http_error()
    {
        var handler = new StatusHandler(System.Net.HttpStatusCode.NotFound);
        var client = new CredlyClient(new HttpClient(handler));
        await Assert.ThrowsAsync<CredlyRequestException>(() => client.GetBadgesAsync("x", CancellationToken.None));
        Assert.Equal(1, handler.Calls);
    }
    [Fact]
    public async Task Client_retries_transient_errors()
    {
        var handler = new StatusHandler(System.Net.HttpStatusCode.ServiceUnavailable);
        var client = new CredlyClient(new HttpClient(handler), (_, _) => Task.CompletedTask);
        await Assert.ThrowsAsync<CredlyRequestException>(() => client.GetBadgesAsync("x", CancellationToken.None));
        Assert.Equal(3, handler.Calls);
    }
    private sealed class StatusHandler(System.Net.HttpStatusCode status) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(status));
        }
    }
}
