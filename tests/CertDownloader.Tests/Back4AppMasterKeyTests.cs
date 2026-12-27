using System.Net;
using CertDownloader.Sync;
using Xunit;

namespace CertDownloader.Tests;

public class Back4AppMasterKeyTests
{
    private sealed class CaptureHandler : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"results\":[]}") });
        }
    }

    private static Func<string, string?> Env(params (string Key, string Value)[] vars) =>
        name => vars.FirstOrDefault(v => v.Key == name).Value;

    [Fact]
    public void FromEnvironment_ReadsMasterKey_AndRestKeyBecomesOptional()
    {
        var s = Back4AppSettings.FromEnvironment(Env(
            (Back4AppSettings.AppIdVariable, "app"), (Back4AppSettings.MasterKeyVariable, "master-secret")));
        Assert.Equal("master-secret", s.MasterKey);
        Assert.Equal(string.Empty, s.RestApiKey);
    }

    [Fact]
    public void FromEnvironment_BlankMasterKey_IsIgnored_AndRestKeyStillRequired()
    {
        Assert.Throws<SyncConfigurationException>(() => Back4AppSettings.FromEnvironment(Env(
            (Back4AppSettings.AppIdVariable, "app"), (Back4AppSettings.MasterKeyVariable, "  "))));
    }

    [Fact]
    public void ToString_RedactsMasterKey()
    {
        var s = new Back4AppSettings("app", "rest", new Uri("https://parseapi.back4app.com"), "C", "master-secret");
        Assert.DoesNotContain("master-secret", s.ToString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Client_SendsMasterKeyInsteadOfRestKey_WhenSet(bool withMaster)
    {
        var handler = new CaptureHandler();
        var settings = new Back4AppSettings("app", "rest", new Uri("https://parseapi.back4app.com"), "C",
            withMaster ? "master-secret" : null);
        await new Back4AppClient(new HttpClient(handler), settings).GetByProviderAsync("microsoft", CancellationToken.None);

        var headers = Assert.Single(handler.Requests).Headers;
        Assert.Equal(withMaster, headers.Contains("X-Parse-Master-Key"));
        Assert.Equal(!withMaster, headers.Contains("X-Parse-REST-API-Key"));
    }
}
