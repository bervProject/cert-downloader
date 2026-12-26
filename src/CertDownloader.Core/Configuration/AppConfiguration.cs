using System.Text.Json;
using System.Text.Json.Serialization;

namespace CertDownloader.Core.Configuration;

/// <summary>Per-provider settings from <c>certdownloader.json</c>.</summary>
public sealed class ProviderConfiguration
{
    public string? CredentialsUrl { get; set; }

    /// <summary>Selector overrides keyed by selector name.</summary>
    public Dictionary<string, string> Selectors { get; set; } = new();
}

/// <summary>Application settings loaded from <c>certdownloader.json</c>.</summary>
public sealed class AppConfiguration
{
    public const string FileName = "certdownloader.json";

    public string OutputDirectory { get; set; } = "output";

    /// <summary>Null means %LOCALAPPDATA%\CertDownloader\profiles.</summary>
    public string? ProfilesDirectory { get; set; }

    public bool Headless { get; set; } = true;
    public int NavigationTimeoutSeconds { get; set; } = 60;
    public int MaxAttempts { get; set; } = 3;

    public Dictionary<string, ProviderConfiguration> Providers { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    public string ResolveProfilesDirectory() =>
        !string.IsNullOrWhiteSpace(ProfilesDirectory)
            ? ProfilesDirectory
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CertDownloader", "profiles");

    /// <summary>Returns the settings for a provider, or empty settings if none are configured.</summary>
    public ProviderConfiguration GetProvider(string name) =>
        Providers.TryGetValue(name, out var p) ? p : new ProviderConfiguration();
}

public sealed class ConfigurationException(string message, Exception? inner = null)
    : Exception(message, inner);

public static class ConfigurationLoader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>
    /// Loads configuration from <paramref name="path"/>. A missing file yields defaults.
    /// Invalid JSON or out-of-range values throw <see cref="ConfigurationException"/>.
    /// </summary>
    public static AppConfiguration Load(string path)
    {
        if (!File.Exists(path))
            return new AppConfiguration();

        return Parse(File.ReadAllText(path), path);
    }

    public static AppConfiguration Parse(string json, string source = "configuration")
    {
        AppConfiguration config;
        try
        {
            config = JsonSerializer.Deserialize<AppConfiguration>(json, Options) ?? new AppConfiguration();
        }
        catch (JsonException ex)
        {
            throw new ConfigurationException($"Invalid configuration in '{source}': {ex.Message}", ex);
        }

        // Null collections/strings in JSON fall back to defaults.
        if (string.IsNullOrWhiteSpace(config.OutputDirectory)) config.OutputDirectory = "output";
        config.Providers = config.Providers is null
            ? new(StringComparer.OrdinalIgnoreCase)
            : new(config.Providers, StringComparer.OrdinalIgnoreCase);
        foreach (var key in config.Providers.Keys.ToList())
        {
            var p = config.Providers[key] ?? new ProviderConfiguration();
            p.Selectors ??= new();
            config.Providers[key] = p;
        }

        if (config.NavigationTimeoutSeconds <= 0)
            throw new ConfigurationException($"Invalid configuration in '{source}': navigationTimeoutSeconds must be greater than 0.");
        if (config.MaxAttempts < 1)
            throw new ConfigurationException($"Invalid configuration in '{source}': maxAttempts must be at least 1.");

        return config;
    }
}
