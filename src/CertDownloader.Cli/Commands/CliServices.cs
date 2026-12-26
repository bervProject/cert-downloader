using CertDownloader.Core;
using CertDownloader.Core.Configuration;
using CertDownloader.Providers.Microsoft.Browser;

namespace CertDownloader.Cli.Commands;

/// <summary>Dependencies shared by all commands.</summary>
public sealed record CliServices(
    ProviderRegistry Registry,
    AppConfiguration Config,
    IBrowserSessionFactory BrowserFactory,
    DownloadOrchestrator Orchestrator);
