namespace CertDownloader.Core;

public interface ICertificationProvider
{
    /// <summary>Provider name, for example "microsoft".</summary>
    string Name { get; }

    Task<bool> IsAuthenticatedAsync(CancellationToken ct);

    /// <summary>Opens a headed browser so the user can sign in.</summary>
    Task LoginInteractiveAsync(CancellationToken ct);

    Task<IReadOnlyList<Certification>> ListAsync(CancellationToken ct);

    /// <summary>
    /// Lists certifications and optionally reports progress. The default
    /// implementation ignores <paramref name="progress"/> and delegates to
    /// <see cref="ListAsync(CancellationToken)"/>.
    /// </summary>
    Task<IReadOnlyList<Certification>> ListAsync(
        IProgress<ProgressUpdate>? progress, CancellationToken ct) => ListAsync(ct);

    Task<DownloadedEvidence> DownloadAsync(
        Certification cert, string targetPdfPath, CancellationToken ct);
}
