namespace CertDownloader.Core;

public sealed record ManifestEntry(
    string CertificationId,
    string Title,
    string RelativePdfPath,
    string Sha256,
    string? ShareLink,
    DateTimeOffset DownloadedAt,
    DateOnly? StartDate = null,
    DateOnly? ExpirationDate = null,
    string? SourceCertificationId = null);

public sealed record Manifest(
    string Provider,
    IReadOnlyList<ManifestEntry> Entries)
{
    public static Manifest Empty(string provider) => new(provider, Array.Empty<ManifestEntry>());

    public bool Equals(Manifest? other) =>
        other is not null
        && Provider == other.Provider
        && Entries.SequenceEqual(other.Entries);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Provider);
        foreach (var entry in Entries)
        {
            hash.Add(entry);
        }
        return hash.ToHashCode();
    }
}
