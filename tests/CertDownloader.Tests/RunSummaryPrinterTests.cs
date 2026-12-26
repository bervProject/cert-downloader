using CertDownloader.Cli;
using CertDownloader.Core;
using CertDownloader.Core.Configuration;

namespace CertDownloader.Tests;

public class RunSummaryPrinterTests
{
    [Fact]
    public void Print_ShowsCountsAndFailedIdsWithReasons()
    {
        var summary = new RunSummary(2, 1, [new FailedItem("cert-1", "not a PDF")], false);
        var writer = new StringWriter();

        RunSummaryPrinter.Print(summary, "microsoft", writer);

        var text = writer.ToString();
        Assert.Contains("Downloaded: 2", text);
        Assert.Contains("skipped: 1", text);
        Assert.Contains("failed: 1", text);
        Assert.Contains("cert-1", text);
        Assert.Contains("not a PDF", text);
    }

    [Fact]
    public void Print_NeedsLogin_TellsUserToRunLogin()
    {
        var writer = new StringWriter();

        RunSummaryPrinter.Print(new RunSummary(0, 0, [], true), "microsoft", writer);

        Assert.Contains("`login microsoft`", writer.ToString());
    }

    [Fact]
    public void ForSummary_MapsToExitCodes()
    {
        Assert.Equal(0, ExitCodes.ForSummary(new RunSummary(1, 0, [], false)));
        Assert.Equal(1, ExitCodes.ForSummary(new RunSummary(0, 0, [new FailedItem("a", "x")], false)));
        Assert.Equal(2, ExitCodes.ForSummary(new RunSummary(0, 0, [], true)));
    }

    [Fact]
    public void ForException_MapsConfigAndUnknownProviderToThree()
    {
        Assert.Equal(3, ExitCodes.ForException(new ConfigurationException("bad")));
        Assert.Equal(3, ExitCodes.ForException(new UnknownProviderException("aws", ["microsoft"])));
        Assert.Null(ExitCodes.ForException(new InvalidOperationException()));
    }
}
