using CertDownloader.Core;
using CertDownloader.Core.Configuration;
namespace CertDownloader.Cli;

/// <summary>Process exit codes: 0 success, 1 failures, 2 login required, 3 configuration or unknown provider.</summary>
public static class ExitCodes
{
    public const int Success = 0;
    public const int Failures = 1;
    public const int LoginRequired = 2;
    public const int ConfigError = 3;

    /// <summary>Maps a run summary to an exit code. Login required takes precedence over failures.</summary>
    public static int ForSummary(RunSummary summary)
    {
        if (summary.NeedsLogin) return LoginRequired;
        return summary.Failed.Count > 0 ? Failures : Success;
    }

    /// <summary>Maps configuration and unknown-provider errors to <see cref="ConfigError"/>; returns null for other exceptions.</summary>
    public static int? ForException(Exception ex) =>
        ex is ConfigurationException or UnknownProviderException ? ConfigError : null;
}
