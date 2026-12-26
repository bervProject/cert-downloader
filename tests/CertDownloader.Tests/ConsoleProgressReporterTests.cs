using CertDownloader.Cli;
using CertDownloader.Core;
using Xunit;
namespace CertDownloader.Tests;

public class ConsoleProgressReporterTests
{
    private static ProgressUpdate Dl(int done, int total, string title = "AZ-900") =>
        new(ProgressPhase.Download, done, total, title);

    // Requirements 3.2
    [Fact]
    public void Interactive_RedrawsSingleLine_WithCarriageReturnsAndNoNewlines()
    {
        var w = new StringWriter();
        using var reporter = new ConsoleProgressReporter(w, interactive: true);

        reporter.Report(Dl(1, 4));
        reporter.Report(Dl(2, 4));

        var text = w.ToString();
        Assert.Equal(2, text.Count(c => c == '\r'));
        Assert.DoesNotContain('\n', text);
    }

    // Requirements 3.3
    [Fact]
    public void NonInteractive_WritesEachUpdateOnItsOwnLine_WithoutCarriageReturns()
    {
        var w = new StringWriter();
        using var reporter = new ConsoleProgressReporter(w, interactive: false);

        reporter.Report(new ProgressUpdate(ProgressPhase.List, 1, null, "5 certifications"));
        reporter.Report(new ProgressUpdate(ProgressPhase.List, 2, null, "10 certifications"));

        var text = w.ToString();
        Assert.DoesNotContain("\r", text.Replace("\r\n", "\n"));
        Assert.Equal(2, text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.EndsWith(w.NewLine, text);
    }

    // Requirements 3.5
    [Fact]
    public void Interactive_Complete_EndsOpenLineWithLineBreak_Once()
    {
        var w = new StringWriter();
        var reporter = new ConsoleProgressReporter(w, interactive: true);
        reporter.Report(Dl(4, 4));
        Assert.DoesNotContain('\n', w.ToString());

        reporter.Complete();
        reporter.Complete();
        reporter.Dispose();

        var text = w.ToString();
        Assert.EndsWith(w.NewLine, text);
        Assert.Equal(1, text.Split(w.NewLine).Length - 1);
    }

    // Requirements 3.5
    [Fact]
    public void Interactive_Complete_WritesNothing_WhenNoLineIsOpen()
    {
        var w = new StringWriter();
        using (var reporter = new ConsoleProgressReporter(w, interactive: true))
            reporter.Complete();

        Assert.Equal(string.Empty, w.ToString());
    }

    // Requirements 3.5
    [Fact]
    public void Dispose_LetsLaterOutputStartOnNewLine()
    {
        var w = new StringWriter();
        using (var reporter = new ConsoleProgressReporter(w, interactive: true))
            reporter.Report(Dl(2, 4));

        w.Write("summary");

        Assert.Contains(w.NewLine + "summary", w.ToString());
    }

    // Requirements 3.1, 4.3: progress goes only to the supplied writer, nothing to standard output.
    [Fact]
    public void Reporter_WritesOnlyToSuppliedWriter()
    {
        var original = Console.Out;
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        Console.SetOut(stdout);
        try
        {
            using var reporter = new ConsoleProgressReporter(stderr, interactive: false);
            reporter.Report(Dl(0, 2));
            reporter.Report(Dl(2, 2));
        }
        finally
        {
            Console.SetOut(original);
        }

        Assert.Equal(string.Empty, stdout.ToString());
        Assert.Contains("AZ-900", stderr.ToString());
    }
}
