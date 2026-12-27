using System.Net;
using System.Text.Json.Nodes;
using CertDownloader.Core;
using CertDownloader.Sync;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CertDownloader.Tests;

public enum SecretRunOutcome
{
    Success,
    PerEntryFailure,
    HttpServerError,
    HttpClientError,
    AuthFailure,
    BatchOperationError,
}

public sealed record SecretScenario(string AppId, string ApiKey, SecretRunOutcome Outcome);

public static class SecretScenarioArbitrary
{
    private const string Alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

    private static string Random(int seed, string prefix)
    {
        var rng = new System.Random(seed);
        var length = rng.Next(8, 33);
        // The prefix keeps the secrets from colliding with fixed output text by chance.
        return prefix + new string(Enumerable.Range(0, length).Select(_ => Alphabet[rng.Next(Alphabet.Length)]).ToArray());
    }

    public static Arbitrary<SecretScenario> Scenarios() =>
        Arb.From(
            from a in Gen.Choose(0, int.MaxValue)
            from k in Gen.Choose(0, int.MaxValue)
            from o in Gen.Elements(Enum.GetValues<SecretRunOutcome>())
            select new SecretScenario(Random(a, "ID9"), Random(k, "KEY9"), o));
}

public class SecretsNeverInOutputProperties
{
    private sealed class FixedResponseHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
    }

    private static ManifestEntry Entry(string id) =>
        new(id, "Title " + id, "p/" + id + ".pdf", "abc", null, new DateTimeOffset(2024, 1, 2, 3, 4, 5, TimeSpan.Zero));

    // Feature: back4app-manifest-sync, Property 9: Secrets never appear in output
    // **Validates: Requirements 2.9**
    [Property(MaxTest = 100, Arbitrary = [typeof(SecretScenarioArbitrary)])]
    public bool SecretsNeverAppearInReporterExceptionsOrSettingsText(SecretScenario s)
    {
        var echo = $"Invalid app {s.AppId} with key {s.ApiKey}; headers X-Parse-Application-Id: {s.AppId}, X-Parse-REST-API-Key: {s.ApiKey}";
        var settings = new Back4AppSettings(s.AppId, s.ApiKey, new Uri("https://parseapi.back4app.com"), "Certification");
        var texts = new List<string> { settings.ToString() };

        var writer = new StringWriter();
        var reporter = new SyncReporter(writer, [s.AppId, s.ApiKey]);
        var failures = new List<WriteResult>();

        switch (s.Outcome)
        {
            case SecretRunOutcome.Success:
                break;
            case SecretRunOutcome.PerEntryFailure:
                failures.Add(new WriteResult("microsoft:a", false, echo));
                failures.Add(new WriteResult("microsoft:b", false, null));
                break;
            case SecretRunOutcome.HttpServerError:
                texts.Add(CaptureClientMessage(settings, HttpStatusCode.InternalServerError, echo));
                break;
            case SecretRunOutcome.HttpClientError:
                texts.Add(CaptureClientMessage(settings, HttpStatusCode.BadRequest, echo));
                break;
            case SecretRunOutcome.AuthFailure:
                texts.Add(CaptureClientMessage(settings, HttpStatusCode.Unauthorized, echo));
                break;
            case SecretRunOutcome.BatchOperationError:
                {
                    var body = new JsonArray(new JsonObject
                    {
                        ["error"] = new JsonObject { ["code"] = 141, ["error"] = echo },
                    }).ToJsonString();
                    using var http = new HttpClient(new FixedResponseHandler(HttpStatusCode.OK, body));
                    var client = new Back4AppClient(http, settings, (_, _) => Task.CompletedTask);
                    var results = client.WriteBatchAsync([new CreateAction("microsoft:a", Entry("a"))], CancellationToken.None)
                        .GetAwaiter().GetResult();
                    failures.AddRange(results);
                    texts.AddRange(results.Select(r => r.Error ?? ""));
                    break;
                }
        }

        var report = new SyncReport(1, 2, 3, failures);
        reporter.ReportNothingToSync();
        reporter.Report(report, dryRun: false);
        reporter.Report(report, dryRun: true);
        texts.Add(writer.ToString());

        return texts.All(t => !t.Contains(s.AppId, StringComparison.Ordinal)
            && !t.Contains(s.ApiKey, StringComparison.Ordinal));
    }

    private static string CaptureClientMessage(Back4AppSettings settings, HttpStatusCode status, string body)
    {
        using var http = new HttpClient(new FixedResponseHandler(status, body));
        var client = new Back4AppClient(http, settings, (_, _) => Task.CompletedTask);
        try
        {
            client.GetByProviderAsync("microsoft", CancellationToken.None).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is BackendAuthenticationException or BackendRequestException)
        {
            return ex.Message;
        }
        return "";
    }
}
