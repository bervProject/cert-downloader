using System.Security.Cryptography;
using System.Text;

namespace CertDownloader.Core;

public static class PathBuilder
{
    private const int HashLength = 16;

    // <provider>/<sanitized-title>-<shortid>/<sanitized-title>.pdf (forward slashes, relative)
    public static string RelativePdfPath(string provider, Certification cert)
    {
        var title = FileNameSanitizer.Sanitize(cert.Title);
        var folder = $"{title}-{ShortId(cert.Id)}";
        return $"{FileNameSanitizer.Sanitize(provider)}/{folder}/{title}.pdf";
    }

    // Readable sanitized id prefix plus a hash of the exact id. The hash keeps ids that
    // sanitize to the same text (or differ only by case) from sharing a folder.
    private static string ShortId(string id)
    {
        id ??= string.Empty;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id)))
            .ToLowerInvariant()[..HashLength];
        var readable = FileNameSanitizer.Sanitize(id);
        if (readable.Length > 20)
        {
            readable = readable[..20].TrimEnd(' ', '.');
        }
        return $"{readable}-{hash}";
    }
}
