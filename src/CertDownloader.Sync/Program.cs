using System.CommandLine;
using CertDownloader.Core.Configuration;
using CertDownloader.Sync;

var provider = new Argument<string>("provider") { Description = "Provider name, for example microsoft." };
var output = new Option<string?>("--output") { Description = "Output directory (default: outputDirectory from certdownloader.json)." };
var dryRun = new Option<bool>("--dry-run") { Description = "Print the plan without writing to Supabase." };
var sync = new Command("sync", "Sync a provider manifest to Supabase.") { provider, output, dryRun };

sync.SetAction(async (parseResult, ct) =>
{
    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
    ConsoleCancelEventHandler handler = (_, e) =>
    {
        e.Cancel = true;
        cts.Cancel();
    };
    Console.CancelKeyPress += handler;
    try
    {
        using var http = new HttpClient();
        return await SyncCommand.RunAsync(
            parseResult.GetValue(provider)!,
            parseResult.GetValue(output),
            parseResult.GetValue(dryRun),
            Path.Combine(Directory.GetCurrentDirectory(), AppConfiguration.FileName),
            Environment.GetEnvironmentVariable,
            Console.Out,
            Console.Error,
            settings => new SupabaseClient(http, settings),
            cts.Token);
    }
    finally
    {
        Console.CancelKeyPress -= handler;
    }
});

var root = new RootCommand("Syncs certification manifests to Supabase.") { sync };
return await root.Parse(args).InvokeAsync();
