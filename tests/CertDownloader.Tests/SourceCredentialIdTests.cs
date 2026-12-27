using CertDownloader.Core;
using CertDownloader.Providers.Microsoft;
using CertDownloader.Sync;
using Xunit;

namespace CertDownloader.Tests;

public class SourceCredentialIdTests
{
    private static ManifestEntry Entry(string? sourceId) =>
        new("d365-fundamentals", "T", "p.pdf", "aa", null, DateTimeOffset.UnixEpoch, SourceCertificationId: sourceId);

    [Theory]
    [InlineData("Credential ID: 364BFDD4DCD6C4D4", "364BFDD4DCD6C4D4")]
    [InlineData("  Credential ID:   ABC 123 ", "ABC 123")]
    [InlineData("364BFDD4DCD6C4D4", "364BFDD4DCD6C4D4")]
    [InlineData("Credential ID:", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ParseCredentialId_ReadsValueAfterLabel(string? text, string? expected) =>
        Assert.Equal(expected, MicrosoftListParser.ParseCredentialId(text));

    [Fact]
    public void SourceMap_MapsMicrosoftToAzure_AndLeavesOthers()
    {
        Assert.Equal("Azure", SourceMap.For("microsoft"));
        Assert.Equal("Azure", SourceMap.For("Azure"));
        Assert.Equal("aws", SourceMap.For("aws"));
    }

    [Fact]
    public void SyncKey_UsesSourceAndCredentialId_FallingBackToCertificationId()
    {
        Assert.Equal("Azure:364BFDD4DCD6C4D4", SyncKey.For("microsoft", Entry("364BFDD4DCD6C4D4")));
        Assert.Equal("Azure:d365-fundamentals", SyncKey.For("microsoft", Entry(null)));
    }
}
