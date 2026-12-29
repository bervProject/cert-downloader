using CertDownloader.Sync;
using Xunit;

namespace CertDownloader.Tests;

public class SupabaseSettingsEnvironmentTests
{
    private static Func<string, string?> Env(params (string Key, string Value)[] vars)
    {
        var map = vars.ToDictionary(v => v.Key, v => v.Value);
        return name => map.TryGetValue(name, out var value) ? value : null;
    }

    [Fact]
    public void Reads_Url_SecretKey_And_Table()
    {
        var s = SupabaseSettings.FromEnvironment(Env(
            ("SUPABASE_URL", "https://abc.supabase.co"),
            ("SUPABASE_SECRET_KEY", "secret"),
            ("SUPABASE_TABLE", "my_certs")));

        Assert.Equal(new Uri("https://abc.supabase.co"), s.Url);
        Assert.Equal("secret", s.ApiKey);
        Assert.Equal("my_certs", s.Table);
    }

    [Fact]
    public void Uses_Default_Table_When_Unset()
    {
        var s = SupabaseSettings.FromEnvironment(Env(
            ("SUPABASE_URL", "https://abc.supabase.co"),
            ("SUPABASE_SECRET_KEY", "k")));

        Assert.Equal("certifications", s.Table);
    }

    [Fact]
    public void Uses_Default_Table_When_Blank()
    {
        var s = SupabaseSettings.FromEnvironment(Env(
            ("SUPABASE_URL", "https://abc.supabase.co"),
            ("SUPABASE_SECRET_KEY", "k"),
            ("SUPABASE_TABLE", "  ")));

        Assert.Equal("certifications", s.Table);
    }

    [Fact]
    public void ReadOnly_Reads_Url_PublishableKey_And_Table()
    {
        var s = SupabaseSettings.FromEnvironmentReadOnly(Env(
            ("SUPABASE_URL", "https://abc.supabase.co"),
            ("SUPABASE_PUBLISHABLE_KEY", "pub"),
            ("SUPABASE_TABLE", "my_certs")));

        Assert.Equal(new Uri("https://abc.supabase.co"), s.Url);
        Assert.Equal("pub", s.ApiKey);
        Assert.Equal("my_certs", s.Table);
    }

    [Theory]
    [InlineData("https://abc.supabase.co/")]
    [InlineData("https://abc.supabase.co/rest/v1")]
    [InlineData("https://abc.supabase.co/rest/v1/")]
    public void Normalizes_Url(string url)
    {
        var s = SupabaseSettings.FromEnvironment(Env(("SUPABASE_URL", url), ("SUPABASE_SECRET_KEY", "k")));
        Assert.Equal("https://abc.supabase.co/", s.Url.AbsoluteUri);
    }

    [Theory]
    [InlineData("http://abc.supabase.co")]
    [InlineData("abc.supabase.co")]
    public void Rejects_NonHttps_Url(string url)
    {
        Assert.Throws<SyncConfigurationException>(() =>
            SupabaseSettings.FromEnvironment(Env(("SUPABASE_URL", url), ("SUPABASE_SECRET_KEY", "k"))));
    }

    [Theory]
    [InlineData("1abc")]
    [InlineData("a/b")]
    [InlineData("a?x=1")]
    public void Rejects_Invalid_Table(string table)
    {
        Assert.Throws<SyncConfigurationException>(() => SupabaseSettings.FromEnvironment(Env(
            ("SUPABASE_URL", "https://abc.supabase.co"), ("SUPABASE_SECRET_KEY", "k"), ("SUPABASE_TABLE", table))));
    }

    [Fact]
    public void ReadOnly_Ignores_SecretKey()
    {
        var s = SupabaseSettings.FromEnvironmentReadOnly(Env(
            ("SUPABASE_URL", "https://abc.supabase.co"),
            ("SUPABASE_SECRET_KEY", "secret"),
            ("SUPABASE_PUBLISHABLE_KEY", "pub")));

        Assert.Equal("pub", s.ApiKey);
    }

    [Fact]
    public void ToString_Hides_Key()
    {
        var s = new SupabaseSettings(new Uri("https://abc.supabase.co"), "topsecret", "certifications");
        Assert.DoesNotContain("topsecret", s.ToString());
    }
}
