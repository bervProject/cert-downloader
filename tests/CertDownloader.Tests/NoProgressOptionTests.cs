using CertDownloader.Cli.Commands;
using CertDownloader.Core;
using Xunit;
namespace CertDownloader.Tests;

public class NoProgressOptionTests
{
    // Requirements 3.7: with --no-progress no reporter exists, so nothing is written.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NoProgress_ProducesNoReporter_AndNothingIsWritten(bool interactive)
    {
        var w = new StringWriter();

        using var reporter = CommandHelpers.CreateReporter(noProgress: true, w, interactive);
        // Mirrors the commands: a null reporter is passed as the progress receiver.
        IProgress<ProgressUpdate>? receiver = reporter;
        receiver?.Report(new ProgressUpdate(ProgressPhase.Download, 1, 2, "AZ-900"));

        Assert.Null(reporter);
        Assert.Equal(string.Empty, w.ToString());
    }

    [Fact]
    public void WithoutNoProgress_ReporterWritesToSuppliedWriter()
    {
        var w = new StringWriter();

        using var reporter = CommandHelpers.CreateReporter(noProgress: false, w, interactive: false);
        reporter!.Report(new ProgressUpdate(ProgressPhase.Download, 1, 2, "AZ-900"));

        Assert.NotEqual(string.Empty, w.ToString());
    }

    // Requirements 3.7: both commands accept the option.
    [Fact]
    public void ListAndDownload_AcceptNoProgressOption()
    {
        var services = new CliServices(null!, null!, null!, null!);

        var list = ListCommand.Create(services).Parse(new[] { "microsoft", "--no-progress" });
        var download = DownloadCommand.Create(services).Parse(new[] { "microsoft", "--no-progress" });

        Assert.Empty(list.Errors);
        Assert.Empty(download.Errors);
    }
}
