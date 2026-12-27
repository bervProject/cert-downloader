using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CertDownloader.Core;

namespace CertDownloader.Providers.Microsoft;

/// <summary>Raw values read from one certification card. Any field may be missing.</summary>
public sealed record RawCertificationCard(
    string? Href,
    string? Title,
    string? DateText,
    string? DateAttribute = null);

/// <summary>
/// Pure parsing of values read from the credentials page (no browser access), so it can be tested
/// against fixtures. Which elements the values come from is decided by <see cref="MicrosoftSelectors"/>.
/// </summary>
public static class MicrosoftListParser
{
    private static readonly string[] DateFormats =
    [
        "MMMM d, yyyy", "MMM d, yyyy", "d MMMM yyyy", "d MMM yyyy", "M/d/yyyy", "yyyy-MM-dd",
    ];

    /// <summary>
    /// Builds a certification from a raw card. Returns null when the card has neither a title nor a link
    /// (nothing to identify it by).
    /// </summary>
    public static Certification? ParseCard(RawCertificationCard card, Uri pageUri)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(pageUri);

        var title = NormalizeWhitespace(card.Title);
        var detailUrl = ResolveUrl(card.Href, pageUri);

        var id = DeriveId(detailUrl) ?? Slugify(title);
        if (id is null)
            return null;

        if (string.IsNullOrEmpty(title))
            title = id;

        var earned = ParseDate(card.DateAttribute) ?? ParseDate(card.DateText);
        return new Certification(id, title, earned, detailUrl);
    }

    /// <summary>Parses all cards, dropping unidentifiable ones and duplicates (first occurrence wins).</summary>
    public static IReadOnlyList<Certification> ParseCards(IEnumerable<RawCertificationCard> cards, Uri pageUri)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<Certification>();
        foreach (var card in cards)
        {
            var cert = ParseCard(card, pageUri);
            if (cert is not null && seen.Add(cert.Id))
                result.Add(cert);
        }
        return result;
    }

    /// <summary>Resolves a possibly relative href against the page URL; null if empty or not http(s).</summary>
    public static string? ResolveUrl(string? href, Uri pageUri)
    {
        if (string.IsNullOrWhiteSpace(href)) return null;
        if (!Uri.TryCreate(pageUri, href.Trim(), out var uri)) return null;
        if (uri.Scheme is not ("http" or "https")) return null;
        return uri.AbsoluteUri;
    }

    /// <summary>
    /// Stable id from the last path segment of the detail URL (the credential id), lowercased.
    /// Locale prefixes and query strings do not affect it. Null when there is no usable segment.
    /// </summary>
    public static string? DeriveId(string? detailUrl)
    {
        if (string.IsNullOrWhiteSpace(detailUrl) || !Uri.TryCreate(detailUrl, UriKind.Absolute, out var uri))
            return null;

        var segment = uri.AbsolutePath
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .LastOrDefault();
        if (string.IsNullOrEmpty(segment)) return null;

        segment = Uri.UnescapeDataString(segment).Trim().ToLowerInvariant();
        // A bare page name such as "credentials" is not an identifier.
        return segment is "credentials" or "me" or "certifications" ? null : segment.Length == 0 ? null : segment;
    }

    /// <summary>
    /// Rewrites a leading locale path segment (for example <c>/id-id/</c>) to <c>/en-us/</c> so the English page
    /// is opened. URLs without a locale segment, and unparsable values, are returned unchanged.
    /// </summary>
    public static string ToEnglishUrl(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return url;
        var path = uri.AbsolutePath;
        var rewritten = LocaleSegment.Replace(path, "/en-us", 1);
        if (ReferenceEquals(rewritten, path) || rewritten == path) return url;
        return new UriBuilder(uri) { Path = rewritten }.Uri.AbsoluteUri;
    }
    /// <summary>
    /// Extracts the value from text such as "Credential ID: 364BFDD4DCD6C4D4". The label is optional.
    /// Null when the text is blank or has no value after the label.
    /// </summary>
    public static string? ParseCredentialId(string? text)
    {
        var value = NormalizeWhitespace(text);
        if (string.IsNullOrEmpty(value)) return null;
        var colon = value.IndexOf(':');
        if (colon >= 0) value = value[(colon + 1)..].Trim();
        return value.Length == 0 ? null : value;
    }
    private static readonly Regex LocaleSegment =
        new(@"^/[a-z]{2,3}(-[a-z0-9]{2,4})+(?=/)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    /// <summary>Parses an ISO or common English date; null if blank or unrecognized.</summary>
    public static DateOnly? ParseDate(string? text)
    {
        var value = NormalizeWhitespace(text);
        if (string.IsNullOrEmpty(value)) return null;

        // Drop a trailing time and zone such as " at 6:59 AM (UTC +07:00)", before the label is handled
        // so the colons in the time are not mistaken for the label separator.
        var paren = value.IndexOf('(');
        if (paren >= 0) value = value[..paren].Trim();
        var at = Regex.Match(value, @"\s+at\s", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (at.Success) value = value[..at.Index].Trim();
        // Strip a leading label such as "Earned on:" / "Expires on:" / "Issued:" if present.
        var colon = value.IndexOf(':');
        if (colon >= 0 && colon < value.Length - 1 && !char.IsDigit(value[0])) value = value[(colon + 1)..].Trim();
        if (DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var iso)
            && value.Length >= 8 && char.IsDigit(value[0]) && value.Contains('-'))
            return DateOnly.FromDateTime(iso.UtcDateTime);

        if (DateOnly.TryParseExact(value, DateFormats, CultureInfo.GetCultureInfo("en-US"),
                DateTimeStyles.None, out var d))
            return d;

        return null;
    }

    private static string? Slugify(string? title)
    {
        if (string.IsNullOrEmpty(title)) return null;
        var sb = new StringBuilder();
        foreach (var c in title.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c)) sb.Append(c);
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        var slug = sb.ToString().Trim('-');
        return slug.Length == 0 ? null : slug;
    }

    private static string? NormalizeWhitespace(string? s) =>
        s is null ? null : string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
