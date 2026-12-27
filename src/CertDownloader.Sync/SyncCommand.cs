using System.Text.Json;
using CertDownloader.Core;
using CertDownloader.Core.Configuration;

namespace CertDownloader.Sync;

/// <summary>Exit codes of the sync tool.</summary>
internal static class SyncExitCodes
{
    public const int Success = 0;
    public const int Failures = 1;
    public const int ConfigError = 3;
    public const int Cancelled = 130;
}

/// <summary>Testable logic of the <c>sync</c> command.</summary>
internal static class SyncCommand
{
    /// <summary>
    /// Runs the sync. <paramref name="output"/> overrides the configured output directory;
    /// when null, <c>outputDirectory</c> is read from <paramref name="configPath"/>.
    /// </summary>
    public static async Task<int> RunAsync(
        string provider,
        string? output,
        bool dryRun,
        string configPath,
        Func<string, string?> getEnv,
        TextWriter stdout,
        TextWriter stderr,
        Func<Back4AppSettings, IBack4AppClient> clientFactory,
        CancellationToken ct)
    {
        string[] secrets = [];
        try
        {
            // Settings first: configuration errors must occur before any network access.
            var settings = Back4AppSettings.FromEnvironment(getEnv);
            secrets = settings.MasterKey is null
                ? [settings.AppId, settings.RestApiKey]
                : [settings.AppId, settings.RestApiKey, settings.MasterKey];
            var reporter = new SyncReporter(stdout, secrets);

            var outputDir = output ?? ConfigurationLoader.Load(configPath).OutputDirectory;
            var manifestPath = ResolveManifestPath(outputDir, provider);

            if (!File.Exists(manifestPath))
            {
                stderr.WriteLine($"Manifest not found. Expected file: {manifestPath}");
                return SyncExitCodes.ConfigError;
            }

            Manifest manifest;
            try
            {
                manifest = new ManifestStore().Load(manifestPath, provider);
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException)
            {
                stderr.WriteLine($"Manifest file '{manifestPath}' is not valid JSON: {ex.Message}");
                return SyncExitCodes.ConfigError;
            }

            if (manifest.Entries.Count == 0)
            {
                reporter.ReportNothingToSync();
                return SyncExitCodes.Success;
            }

            // Detect duplicate sync keys before any network call.
            SyncPlanner.Plan(provider, manifest.Entries, []);

            var client = clientFactory(settings);
            var report = await new SyncRunner(client).RunAsync(provider, manifest.Entries, dryRun, ct)
                .ConfigureAwait(false);
            reporter.Report(report, dryRun);
            return SyncReporter.GetExitCode(report);
        }
        catch (OperationCanceledException)
        {
            stderr.WriteLine("Sync cancelled.");
            return SyncExitCodes.Cancelled;
        }
        catch (SyncConfigurationException ex)
        {
            stderr.WriteLine(Redact(ex.Message, secrets));
            return SyncExitCodes.ConfigError;
        }
        catch (ConfigurationException ex)
        {
            stderr.WriteLine(Redact(ex.Message, secrets));
            return SyncExitCodes.ConfigError;
        }
        catch (DuplicateSyncKeyException ex)
        {
            stderr.WriteLine(Redact(ex.Message, secrets));
            return SyncExitCodes.ConfigError;
        }
        catch (BackendAuthenticationException ex)
        {
            stderr.WriteLine($"Authentication error: {Redact(ex.Message, secrets)}");
            return SyncExitCodes.ConfigError;
        }
        catch (Exception ex) when (ex is BackendRequestException or HttpRequestException or FormatException)
        {
            stderr.WriteLine($"Sync failed: {Redact(ex.Message, secrets)}");
            return SyncExitCodes.Failures;
        }
    }

    /// <summary>Returns <c>&lt;output&gt;/&lt;provider&gt;/manifest.json</c>.</summary>
    public static string ResolveManifestPath(string outputDirectory, string provider) =>
        Path.Combine(outputDirectory, provider, "manifest.json");

    private static string Redact(string text, string[] secrets)
    {
        foreach (var secret in secrets.Where(s => !string.IsNullOrEmpty(s)).OrderByDescending(s => s.Length))
        {
            text = text.Replace(secret, "***", StringComparison.Ordinal);
        }
        return text;
    }
}
