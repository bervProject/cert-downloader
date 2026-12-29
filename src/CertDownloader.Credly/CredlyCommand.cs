using CertDownloader.Core;
using CertDownloader.Sync;
namespace CertDownloader.Credly;
internal static class CredlyExitCodes
{
    public const int Success = 0;
    public const int Failures = 1;
    public const int ConfigError = 3;
    public const int Cancelled = 130;
}
/// <summary>Testable logic of the <c>credly-pull</c> tool: pull badges, keep active certifications, sync to Supabase.</summary>
internal static class CredlyCommand
{
    public const string Source = "Credly";
    public const string UsernameVariable = "CREDLY_USERNAME";
    public static async Task<int> RunAsync(
        string? username,
        bool dryRun,
        Func<string, string?> getEnv,
        TextWriter stdout,
        TextWriter stderr,
        CredlyClient credly,
        Func<SupabaseSettings, ICertificationStore> storeFactory,
        Func<DateTimeOffset> clock,
        CancellationToken ct)
    {
        string[] secrets = [];
        try
        {
            var settings = SupabaseSettings.FromEnvironment(getEnv);
            secrets = [settings.ApiKey];
            var user = string.IsNullOrWhiteSpace(username) ? getEnv(UsernameVariable) : username;
            if (string.IsNullOrWhiteSpace(user))
            {
                stderr.WriteLine($"Provide --user or set {UsernameVariable}.");
                return CredlyExitCodes.ConfigError;
            }
            var now = clock();
            var today = DateOnly.FromDateTime(now.UtcDateTime);
            var badges = await credly.GetBadgesAsync(user.Trim(), ct).ConfigureAwait(false);
            var entries = badges
                .Where(b => b.IsActiveCertification(today))
                .GroupBy(b => b.Id, StringComparer.Ordinal)
                .Select(g => g.First().ToManifestEntry(now))
                .ToList();
            stdout.WriteLine($"Credly: {badges.Count} badges, {entries.Count} active certifications.");
            var reporter = new SyncReporter(stdout, secrets);
            if (entries.Count == 0)
            {
                reporter.ReportNothingToSync();
                return CredlyExitCodes.Success;
            }
            var report = await new SyncRunner(storeFactory(settings)).RunAsync(Source, entries, dryRun, ct)
                .ConfigureAwait(false);
            reporter.Report(report, dryRun);
            return SyncReporter.GetExitCode(report);
        }
        catch (OperationCanceledException)
        {
            stderr.WriteLine("Cancelled.");
            return CredlyExitCodes.Cancelled;
        }
        catch (SyncConfigurationException ex)
        {
            stderr.WriteLine(Redact(ex.Message, secrets));
            return CredlyExitCodes.ConfigError;
        }
        catch (BackendAuthenticationException ex)
        {
            stderr.WriteLine($"Authentication error: {Redact(ex.Message, secrets)}");
            return CredlyExitCodes.ConfigError;
        }
        catch (Exception ex) when (ex is CredlyRequestException or BackendRequestException
                                       or HttpRequestException or FormatException)
        {
            stderr.WriteLine($"Pull failed: {Redact(ex.Message, secrets)}");
            return CredlyExitCodes.Failures;
        }
    }
    private static string Redact(string text, string[] secrets)
    {
        foreach (var secret in secrets.Where(s => !string.IsNullOrEmpty(s)).OrderByDescending(s => s.Length))
        {
            text = text.Replace(secret, "***", StringComparison.Ordinal);
        }
        return text;
    }
}
