using System.CommandLine;
using CertDownloader.Credly;
using CertDownloader.Sync;
var user = new Option<string?>("--user") { Description = "Credly username (default: CREDLY_USERNAME)." };
var dryRun = new Option<bool>("--dry-run") { Description = "Print the plan without writing to Supabase." };
var root = new RootCommand("Pulls active certifications from Credly and syncs them to Supabase.") { user, dryRun };
root.SetAction(async (parseResult, ct) =>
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
        return await CredlyCommand.RunAsync(
            parseResult.GetValue(user),
            parseResult.GetValue(dryRun),
            Environment.GetEnvironmentVariable,
            Console.Out,
            Console.Error,
            new CredlyClient(http),
            settings => new SupabaseClient(http, settings),
            () => DateTimeOffset.UtcNow,
            cts.Token);
    }
    finally
    {
        Console.CancelKeyPress -= handler;
    }
});
return await root.Parse(args).InvokeAsync();
