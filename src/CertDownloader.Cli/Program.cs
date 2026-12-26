using System.CommandLine;
using CertDownloader.Cli;
using CertDownloader.Cli.Commands;
using CertDownloader.Core;
using CertDownloader.Core.Configuration;
using CertDownloader.Providers.Microsoft;
using CertDownloader.Providers.Microsoft.Browser;

AppConfiguration config;
try
{
    config = ConfigurationLoader.Load(Path.Combine(Directory.GetCurrentDirectory(), AppConfiguration.FileName));
}
catch (ConfigurationException ex)
{
    Console.Error.WriteLine(ex.Message);
    return ExitCodes.ConfigError;
}

await using var browserFactory = new PlaywrightBrowserSessionFactory(config);
var registry = new ProviderRegistry([new MicrosoftProvider(browserFactory, config)]);
var services = new CliServices(registry, config, browserFactory, new DownloadOrchestrator());

var root = new RootCommand("Downloads certification evidence (PDFs and shareable links).")
{
    LoginCommand.Create(services),
    DownloadCommand.Create(services),
    ListCommand.Create(services),
    ExploreCommand.Create(services),
};

return await root.Parse(args).InvokeAsync();
