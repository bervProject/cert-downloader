using CertDownloader.Core;
namespace CertDownloader.Cli;

/// <summary>
/// Renders progress updates to a writer (standard error in production).
/// Interactive: redraws a single line with a carriage return.
/// Non-interactive: one line per update, with Download updates throttled to 10-point steps.
/// </summary>
internal sealed class ConsoleProgressReporter(TextWriter writer, bool interactive) : IProgress<ProgressUpdate>, IDisposable
{
    private const int ThrottlePoints = 10;

    private readonly object _gate = new();
    private int _lastLength;
    private bool _lineOpen;
    private bool _completed;
    private int? _lastWrittenPercentage;

    public void Report(ProgressUpdate update)
    {
        ArgumentNullException.ThrowIfNull(update);
        lock (_gate)
        {
            if (_completed) return;

            var line = ProgressFormatter.Format(update);

            if (interactive)
            {
                var padding = Math.Max(0, _lastLength - line.Length);
                writer.Write('\r');
                writer.Write(line);
                if (padding > 0) writer.Write(new string(' ', padding));
                writer.Flush();
                _lastLength = line.Length;
                _lineOpen = true;
                return;
            }

            if (update.Phase == ProgressPhase.Download && !ShouldWriteDownload(update)) return;

            writer.WriteLine(line);
            writer.Flush();
            if (update.Phase == ProgressPhase.Download)
                _lastWrittenPercentage = ProgressFormatter.Percentage(update.Completed, update.Total);
        }
    }

    /// <summary>Ends an open progress line with a line break. Safe to call more than once.</summary>
    public void Complete()
    {
        lock (_gate)
        {
            if (_completed) return;
            _completed = true;
            if (_lineOpen)
            {
                writer.WriteLine();
                writer.Flush();
                _lineOpen = false;
            }
        }
    }

    public void Dispose() => Complete();

    private bool ShouldWriteDownload(ProgressUpdate update)
    {
        var pct = ProgressFormatter.Percentage(update.Completed, update.Total);
        if (pct is null) return true;
        if (update.Completed >= update.Total) return true;
        return _lastWrittenPercentage is null || pct.Value - _lastWrittenPercentage.Value >= ThrottlePoints;
    }
}
