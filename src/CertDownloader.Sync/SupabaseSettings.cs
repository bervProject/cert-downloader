using System.Text.RegularExpressions;

namespace CertDownloader.Sync;

/// <summary>
/// Supabase connection settings. <see cref="Url"/> is the project URL without a trailing slash or
/// <c>/rest/v1</c> suffix. <see cref="ApiKey"/> is a full-access secret key for writes or a read-only
/// publishable key; it is never printed by <see cref="ToString"/>.
/// </summary>
public sealed record SupabaseSettings(Uri Url, string ApiKey, string Table)
{
    public const string UrlVariable = "SUPABASE_URL";
    public const string SecretKeyVariable = "SUPABASE_SECRET_KEY";
    public const string PublishableKeyVariable = "SUPABASE_PUBLISHABLE_KEY";
    public const string TableVariable = "SUPABASE_TABLE";
    public const string DefaultTable = "certifications";

    private static readonly Regex TablePattern = new("^[A-Za-z_][A-Za-z0-9_]{0,62}$", RegexOptions.CultureInvariant);

    /// <summary>For <c>sync</c>. Requires SUPABASE_URL and SUPABASE_SECRET_KEY.</summary>
    public static SupabaseSettings FromEnvironment(Func<string, string?> getVar) =>
        Read(getVar, SecretKeyVariable);

    /// <summary>For <c>linkedin-sync</c>. Requires SUPABASE_URL and SUPABASE_PUBLISHABLE_KEY. Never reads SUPABASE_SECRET_KEY.</summary>
    public static SupabaseSettings FromEnvironmentReadOnly(Func<string, string?> getVar) =>
        Read(getVar, PublishableKeyVariable);

    private static SupabaseSettings Read(Func<string, string?> getVar, string keyVariable)
    {
        ArgumentNullException.ThrowIfNull(getVar);

        var urlText = getVar(UrlVariable);
        if (string.IsNullOrWhiteSpace(urlText))
        {
            throw new SyncConfigurationException($"Environment variable {UrlVariable} is missing or blank.");
        }

        var url = ParseUrl(urlText);

        var apiKey = getVar(keyVariable);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new SyncConfigurationException($"Environment variable {keyVariable} is missing or blank.");
        }

        var table = getVar(TableVariable);
        if (string.IsNullOrWhiteSpace(table))
        {
            table = DefaultTable;
        }
        else if (!TablePattern.IsMatch(table))
        {
            throw new SyncConfigurationException(
                $"Environment variable {TableVariable} must be an identifier of 1 to 63 letters, digits or underscores, not starting with a digit.");
        }

        return new SupabaseSettings(url, apiKey, table);
    }

    private static Uri ParseUrl(string text)
    {
        if (!Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || string.IsNullOrEmpty(uri.Host)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new SyncConfigurationException($"Environment variable {UrlVariable} must be an absolute HTTPS URL.");
        }

        var path = uri.AbsolutePath.TrimEnd('/');
        if (path.EndsWith("/rest/v1", StringComparison.OrdinalIgnoreCase))
        {
            path = path[..^"/rest/v1".Length].TrimEnd('/');
        }

        return new UriBuilder(uri) { Path = path }.Uri;
    }

    public override string ToString() => $"SupabaseSettings {{ Url = {Url}, ApiKey = ***, Table = {Table} }}";
}
