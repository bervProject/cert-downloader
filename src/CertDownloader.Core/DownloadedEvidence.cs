namespace CertDownloader.Core;

public sealed record DownloadedEvidence(
    string PdfPath,
    string? ShareLink,
    DateOnly? StartDate = null,
    DateOnly? ExpirationDate = null,
    string? SourceCertificationId = null);
