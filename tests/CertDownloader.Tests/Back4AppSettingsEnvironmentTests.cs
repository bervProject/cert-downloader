using CertDownloader.Sync;
using Xunit;

namespace CertDownloader.Tests;

public class Back4AppSettingsEnvironmentTests
{
    private static Func<string, string?> Env(params (string Key, string Value)[] vars)
    {
        var map = vars.ToDictionary(v => v.Key, v => v.Value);
        return name => map.TryGetValue(name, out var value) ? value : null;
    }

    [Fact]
    public void Reads_AppId_And_RestApiKey_From_Environment()
    {
        var settings = Back4AppSettings.FromEnvironment(Env(
            ("BACK4APP_APP_ID", "app-id"),
            ("BACK4APP_REST_API_KEY", "rest-key")));

        Assert.Equal("app-id", settings.AppId);
        Assert.Equal("rest-key", settings.RestApiKey);
    }

    [Fact]
    public void Uses_Default_ServerUrl_And_ClassName_When_Unset()
    {
        var settings = Back4AppSettings.FromEnvironment(Env(
            ("BACK4APP_APP_ID", "a"),
            ("BACK4APP_REST_API_KEY", "k")));

        Assert.Equal(new Uri("https://parseapi.back4app.com"), settings.ServerUrl);
        Assert.Equal("Certification", settings.ClassName);
    }

    [Fact]
    public void Uses_ServerUrl_Override()
    {
        var settings = Back4AppSettings.FromEnvironment(Env(
            ("BACK4APP_APP_ID", "a"),
            ("BACK4APP_REST_API_KEY", "k"),
            ("BACK4APP_SERVER_URL", "https://example.com/parse")));

        Assert.Equal(new Uri("https://example.com/parse"), settings.ServerUrl);
    }

    [Fact]
    public void Uses_ClassName_Override()
    {
        var settings = Back4AppSettings.FromEnvironment(Env(
            ("BACK4APP_APP_ID", "a"),
            ("BACK4APP_REST_API_KEY", "k"),
            ("BACK4APP_CLASS_NAME", "MyCerts")));

        Assert.Equal("MyCerts", settings.ClassName);
    }
}
