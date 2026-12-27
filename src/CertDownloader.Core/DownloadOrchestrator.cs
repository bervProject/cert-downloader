using System.Security.Cryptography;

namespace CertDownloader.Core;

public sealed record RunOptions(string OutputDirectory, bool Force, int MaxAttempts);

public sealed record FailedItem(string CertificationId, string Reason);

public sealed record RunSummary(
    int Downloaded,
    int Skipped,
    IReadOnlyList<FailedItem> Failed,
    bool NeedsLogin);

public sealed class DownloadOrchestrator
{
    private static readonly TimeSpan BaseDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaxDelay = TimeSpan.FromSeconds(30);

    private readonly ManifestStore _manifestStore;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    public DownloadOrchestrator() : this(new ManifestStore())
    {
    }

    public DownloadOrchestrator(ManifestStore manifestStore)
        : this(manifestStore, static (delay, ct) => Task.Delay(delay, ct))
    {
    }

    /// <param name="delay">Waits between retry attempts; inject a no-op in tests.</param>
    public DownloadOrchestrator(ManifestStore manifestStore, Func<TimeSpan, CancellationToken, Task> delay)
    {
        _manifestStore = manifestStore ?? throw new ArgumentNullException(nameof(manifestStore));
        _delay = delay ?? throw new ArgumentNullException(nameof(delay));
    }

    /// <summary>Exponential backoff: 1s, 2s, 4s, ... capped at 30s. <paramref name="attempt"/> is 1-based.</summary>
    public static TimeSpan GetBackoff(int attempt)
    {
        var exponent = Math.Clamp(attempt - 1, 0, 20);
        var delay = TimeSpan.FromTicks(BaseDelay.Ticks << exponent);
        return delay > MaxDelay ? MaxDelay : delay;
    }

    public async Task<RunSummary> RunAsync(
        ICertificationProvider provider, RunOptions options, CancellationToken ct,
        IProgress<ProgressUpdate>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(options);

        if (!await provider.IsAuthenticatedAsync(ct).ConfigureAwait(false))
        {
            return new RunSummary(0, 0, Array.Empty<FailedItem>(), NeedsLogin: true);
        }

        Report(progress, new ProgressUpdate(ProgressPhase.List, 0, null, null));
        var certifications = await provider.ListAsync(progress, ct).ConfigureAwait(false);
        var total = certifications.Count;
        Report(progress, new ProgressUpdate(ProgressPhase.Download, 0, total, null));
        var done = 0;

        var providerFolder = FileNameSanitizer.Sanitize(provider.Name);
        var manifestPath = Path.Combine(options.OutputDirectory, providerFolder, "manifest.json");
        var manifest = _manifestStore.Load(manifestPath, provider.Name);
        var entries = manifest.Entries.ToList();

        var downloaded = 0;
        var skipped = 0;
        var failed = new List<FailedItem>();

        foreach (var cert in certifications)
        {
            ct.ThrowIfCancellationRequested();
            Report(progress, new ProgressUpdate(ProgressPhase.Download, done, total, cert.Title));

            var existingIndex = entries.FindIndex(e => e.CertificationId == cert.Id);
            if (existingIndex >= 0 && !options.Force)
            {
                skipped++;
                done++;
                Report(progress, new ProgressUpdate(ProgressPhase.Download, done, total, cert.Title));
                continue;
            }

            try
            {
                var entry = await DownloadWithRetryAsync(provider, cert, options, ct).ConfigureAwait(false);

                if (existingIndex >= 0)
                {
                    entries[existingIndex] = entry;
                }
                else
                {
                    entries.Add(entry);
                }

                // Persist after each success so a later crash keeps earlier progress.
                _manifestStore.Save(manifestPath, new Manifest(manifest.Provider, entries.ToList()));
                downloaded++;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                failed.Add(new FailedItem(cert.Id, ex.Message));
            }

            done++;
            Report(progress, new ProgressUpdate(ProgressPhase.Download, done, total, cert.Title));
        }

        return new RunSummary(downloaded, skipped, failed, NeedsLogin: false);
    }

    private static void Report(IProgress<ProgressUpdate>? progress, ProgressUpdate update)
    {
        try
        {
            progress?.Report(update);
        }
        catch (Exception)
        {
            // A faulty progress receiver must never affect the run.
        }
    }

    private async Task<ManifestEntry> DownloadWithRetryAsync(
        ICertificationProvider provider, Certification cert, RunOptions options, CancellationToken ct)
    {
        var maxAttempts = Math.Max(1, options.MaxAttempts);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await DownloadOneAsync(provider, cert, options, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (
                !ct.IsCancellationRequested
                && attempt < maxAttempts
                && TransientErrorClassifier.IsTransient(ex))
            {
                await _delay(GetBackoff(attempt), ct).ConfigureAwait(false);
            }
        }
    }

    private static async Task<ManifestEntry> DownloadOneAsync(
        ICertificationProvider provider, Certification cert, RunOptions options, CancellationToken ct)
    {
        var relativePath = PathBuilder.RelativePdfPath(provider.Name, cert);
        var targetPath = Path.Combine(options.OutputDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar));
        string? reportedPath = null;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(targetPath))!);

            var evidence = await provider.DownloadAsync(cert, targetPath, ct).ConfigureAwait(false);
            var pdfPath = string.IsNullOrEmpty(evidence.PdfPath) ? targetPath : evidence.PdfPath;
            reportedPath = pdfPath;

            if (!File.Exists(pdfPath))
            {
                throw new InvalidDataException("Provider did not produce a file.");
            }

            if (!PdfValidator.IsPdf(pdfPath))
            {
                throw new InvalidDataException("Downloaded file is not a valid PDF.");
            }

            string hash;
            await using (var stream = new FileStream(pdfPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false)).ToLowerInvariant();
            }

            return new ManifestEntry(
                cert.Id,
                cert.Title,
                relativePath,
                hash,
                evidence.ShareLink,
                DateTimeOffset.UtcNow,
                StartDate: evidence.StartDate ?? cert.EarnedOn,
                ExpirationDate: evidence.ExpirationDate,
                SourceCertificationId: evidence.SourceCertificationId);
        }
        catch
        {
            // Never leave partial or invalid files behind after a failed attempt.
            TryDelete(targetPath);
            if (reportedPath is not null)
            {
                TryDelete(reportedPath);
            }

            throw;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception)
        {
            // Best effort; the original failure is what matters.
        }
    }
}