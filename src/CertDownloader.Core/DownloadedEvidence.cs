namespace CertDownloader.Core;

public sealed record DownloadedEvidence(
    string PdfPath,
    string? ShareLink);
