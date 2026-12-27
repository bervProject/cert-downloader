namespace CertDownloader.Sync;

/// <param name="MasterKey">
/// Optional Parse master key. When set, requests send it instead of the REST API key, which bypasses
/// class-level permissions and ACLs. It is a full-access secret: never logged, always redacted.
/// </param>
public sealed record Back4AppSettings(string AppId, string RestApiKey, Uri ServerUrl, string ClassName, string? MasterKey = null)
{
    public const string AppIdVariable = "BACK4APP_APP_ID";
    public const string RestApiKeyVariable = "BACK4APP_REST_API_KEY";
    public const string ServerUrlVariable = "BACK4APP_SERVER_URL";
    public const string ClassNameVariable = "BACK4APP_CLASS_NAME";
    public const string MasterKeyVariable = "BACK4APP_MASTER_KEY";
    public const string DefaultServerUrl = "https://parseapi.back4app.com";
    public const string DefaultClassName = "Certification";

    /// <summary>
    /// Reads settings from environment variables. Throws <see cref="SyncConfigurationException"/>
    /// when a credential is blank or the server URL is not an absolute HTTPS URL.
    /// </summary>
    public static Back4AppSettings FromEnvironment(Func<string, string?> getVar)
    {
        ArgumentNullException.ThrowIfNull(getVar);

        var appId = getVar(AppIdVariable);
        if (string.IsNullOrWhiteSpace(appId))
        {
            throw new SyncConfigurationException($"Environment variable {AppIdVariable} is missing or blank.");
        }

        var masterKey = getVar(MasterKeyVariable);
        masterKey = string.IsNullOrWhiteSpace(masterKey) ? null : masterKey;
        // The REST API key is not used when a master key is given, so it is optional then.
        var apiKey = getVar(RestApiKeyVariable) ?? string.Empty;
        if (masterKey is null && string.IsNullOrWhiteSpace(apiKey))
        {
            throw new SyncConfigurationException($"Environment variable {RestApiKeyVariable} is missing or blank.");
        }

        var urlText = getVar(ServerUrlVariable);
        if (string.IsNullOrWhiteSpace(urlText))
        {
            urlText = DefaultServerUrl;
        }

        if (!Uri.TryCreate(urlText.Trim(), UriKind.Absolute, out var serverUrl)
            || serverUrl.Scheme != Uri.UriSchemeHttps)
        {
            throw new SyncConfigurationException(
                $"Environment variable {ServerUrlVariable} must be an absolute HTTPS URL.");
        }

        var className = getVar(ClassNameVariable);
        className = string.IsNullOrWhiteSpace(className) ? DefaultClassName : className;

        return new Back4AppSettings(appId, apiKey, serverUrl, className, masterKey);
    }

    public override string ToString() =>
        $"Back4AppSettings {{ AppId = ***, RestApiKey = ***, MasterKey = {(MasterKey is null ? "(none)" : "***")}, ServerUrl = {ServerUrl}, ClassName = {ClassName} }}";
}
