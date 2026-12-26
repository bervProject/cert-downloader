namespace CertDownloader.Core;

public sealed record Certification(
    string Id,
    string Title,
    DateOnly? EarnedOn,
    string? DetailUrl);
