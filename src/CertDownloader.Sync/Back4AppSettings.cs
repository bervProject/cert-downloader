namespace CertDownloader.Sync;

public sealed record Back4AppSettings(string AppId, string RestApiKey, Uri ServerUrl, string ClassName)
{
    public const string AppIdVariable = "BACK4APP_APP_ID";
    public const string RestApiKeyVariable = "BACK4APP_REST_API_KEY";
    public const string ServerUrlVariable = "BACK4APP_SERVER_URL";
    public const string ClassNameVariable = "BACK4APP_CLASS_NAME";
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

        var apiKey = getVar(RestApiKeyVariable);
        if (string.IsNullOrWhiteSpace(apiKey))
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

        return new Back4AppSettings(appId, apiKey, serverUrl, className);
    }

    public override string ToString() =>
        $"Back4AppSettings {{ AppId = ***, RestApiKey = ***, ServerUrl = {ServerUrl}, ClassName = {ClassName} }}";
}
