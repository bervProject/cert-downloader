using System.Globalization;
using System.Text.Json.Nodes;
using CertDownloader.Core;
namespace CertDownloader.Credly;
/// <summary>The fields of a Credly badge that the sync uses.</summary>
public sealed record CredlyBadge(
    string Id,
    string Name,
    string? TypeCategory,
    DateOnly? IssuedAt,
    DateOnly? ExpiresAt)
{
    public const string BadgeUrlPrefix = "https://www.credly.com/badges/";
    public const string CertificationCategory = "Certification";
    /// <summary>Reads one element of the Credly <c>data</c> array. Returns null when id or name is missing.</summary>
    public static CredlyBadge? FromJson(JsonNode? node)
    {
        if (node is not JsonObject obj)
        {
            return null;
        }
        var id = Str(obj["id"]);
        var template = obj["badge_template"] as JsonObject;
        var name = Str(template?["name"]);
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name))
        {
            return null;
        }
        return new CredlyBadge(
            id,
            name,
            Str(template?["type_category"]),
            Date(obj["issued_at"]),
            Date(obj["expires_at"]));
    }
    /// <summary>True for certification badges that have no expiry or expire on or after <paramref name="today"/>.</summary>
    public bool IsActiveCertification(DateOnly today) =>
        string.Equals(TypeCategory, CertificationCategory, StringComparison.Ordinal)
        && (ExpiresAt is null || ExpiresAt >= today);
    public ManifestEntry ToManifestEntry(DateTimeOffset now) => new(
        CertificationId: Id,
        Title: Name,
        RelativePdfPath: string.Empty,
        Sha256: string.Empty,
        ShareLink: BadgeUrlPrefix + Id,
        DownloadedAt: now,
        StartDate: IssuedAt,
        ExpirationDate: ExpiresAt,
        SourceCertificationId: Id);
    private static string? Str(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    private static DateOnly? Date(JsonNode? node)
    {
        var text = Str(node);
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }
        return DateTimeOffset.TryParse(
            text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d)
            ? DateOnly.FromDateTime(d.UtcDateTime)
            : null;
    }
}
