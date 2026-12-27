namespace CertDownloader.Sync;

/// <summary>
/// Writes sync results to a <see cref="TextWriter"/>. Prints only counts, sync keys and error messages.
/// Any secret values supplied to the constructor are masked in all output.
/// </summary>
public sealed class SyncReporter
{
    public const string NothingToSyncMessage = "Nothing to sync: the manifest has no entries.";
    private const string Mask = "***";

    private readonly TextWriter _out;
    private readonly string[] _secrets;

    public SyncReporter(TextWriter output, IEnumerable<string?>? secretsToRedact = null)
    {
        ArgumentNullException.ThrowIfNull(output);
        _out = output;
        _secrets = (secretsToRedact ?? [])
            .Where(s => !string.IsNullOrEmpty(s))
            .Select(s => s!)
            .OrderByDescending(s => s.Length)
            .ToArray();
    }

    public void ReportNothingToSync() => _out.WriteLine(NothingToSyncMessage);

    /// <summary>Prints the summary (or dry-run plan) and, when present, the failure listing.</summary>
    public void Report(SyncReport report, bool dryRun)
    {
        ArgumentNullException.ThrowIfNull(report);

        if (dryRun)
        {
            _out.WriteLine("Dry run: no changes were written.");
            _out.WriteLine($"Planned create: {report.Created}");
            _out.WriteLine($"Planned update: {report.Updated}");
            _out.WriteLine($"Planned unchanged: {report.Unchanged}");
            return;
        }

        _out.WriteLine($"Created: {report.Created}");
        _out.WriteLine($"Updated: {report.Updated}");
        _out.WriteLine($"Unchanged: {report.Unchanged}");

        if (report.Failures.Count > 0)
        {
            _out.WriteLine($"Failed: {report.Failures.Count}");
            foreach (var failure in report.Failures)
            {
                _out.WriteLine($"  {Redact(failure.SyncKey)}: {Redact(failure.Error ?? "Unknown error.")}");
            }
        }
    }

    /// <summary>0 when there are no failures, 1 otherwise.</summary>
    public static int GetExitCode(SyncReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return report.Failures.Count == 0 ? 0 : 1;
    }

    private string Redact(string text)
    {
        foreach (var secret in _secrets)
        {
            text = text.Replace(secret, Mask, StringComparison.Ordinal);
        }
        return text;
    }
}
