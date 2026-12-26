using CertDownloader.Core.Configuration;
using Xunit;

namespace CertDownloader.Tests;

public class ConfigurationLoaderTests
{
    [Fact]
    public void MissingFile_YieldsDefaults()
    {
        var c = ConfigurationLoader.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json"));
        Assert.Equal("output", c.OutputDirectory);
        Assert.Null(c.ProfilesDirectory);
        Assert.True(c.Headless);
        Assert.Equal(60, c.NavigationTimeoutSeconds);
        Assert.Equal(3, c.MaxAttempts);
        Assert.Empty(c.GetProvider("microsoft").Selectors);
    }

    [Fact]
    public void PartialFile_OverridesOnlyGivenValues()
    {
        var c = ConfigurationLoader.Parse("""
            { "headless": false, "maxAttempts": 5,
              "providers": { "microsoft": { "credentialsUrl": "https://x/y", "selectors": { "card": ".c" } } } }
            """);
        Assert.False(c.Headless);
        Assert.Equal(5, c.MaxAttempts);
        Assert.Equal("output", c.OutputDirectory);
        var p = c.GetProvider("Microsoft");
        Assert.Equal("https://x/y", p.CredentialsUrl);
        Assert.Equal(".c", p.Selectors["card"]);
    }

    [Fact]
    public void InvalidJson_Throws() =>
        Assert.Throws<ConfigurationException>(() => ConfigurationLoader.Parse("{ nope"));

    [Fact]
    public void InvalidMaxAttempts_Throws() =>
        Assert.Throws<ConfigurationException>(() => ConfigurationLoader.Parse("""{ "maxAttempts": 0 }"""));
}
