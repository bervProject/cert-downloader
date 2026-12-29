using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CertDownloader.Sync;

public sealed record WriteResult(string SyncKey, bool Success, string? Error);

public interface ICertificationStore
{
    Task<IReadOnlyList<RemoteRecord>> GetByProviderAsync(string provider, CancellationToken ct);

    Task<IReadOnlyList<WriteResult>> WriteBatchAsync(IReadOnlyList<SyncAction> writes, CancellationToken ct);
}

/// <summary>Thrown on HTTP 401/403 from Supabase. Never retried. Message is scrubbed of secrets.</summary>
public sealed class BackendAuthenticationException(string message) : Exception(message);

/// <summary>Thrown when a Supabase request fails permanently or after retries. Message is scrubbed of secrets.</summary>
public sealed class BackendRequestException(string message) : Exception(message);

/// <summary>PostgREST (Supabase) client.</summary>
public sealed class SupabaseClient : ICertificationStore
{
    internal const int PageSize = 1000;
    private const int MaxAttempts = 3;
    internal const string Schema = "api";
    private const string Columns = "id,source,source_certification_id,name,link,achieved_date,expiration";

    private static readonly Regex JwtShape = new(
        "^eyJ[A-Za-z0-9_-]*\\.[A-Za-z0-9_-]+\\.[A-Za-z0-9_-]+$", RegexOptions.CultureInvariant);

    private readonly HttpClient _http;
    private readonly SupabaseSettings _settings;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly string _tableUrl;

    public SupabaseClient(
        HttpClient http,
        SupabaseSettings settings,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _delay = delay ?? Task.Delay;
        var origin = settings.Url.GetLeftPart(UriPartial.Authority);
        var path = settings.Url.AbsolutePath.TrimEnd('/');
        _tableUrl = $"{origin}{path}/rest/v1/{Uri.EscapeDataString(settings.Table)}";
    }

    public async Task<IReadOnlyList<RemoteRecord>> GetByProviderAsync(string provider, CancellationToken ct)
    {
        var source = Uri.EscapeDataString(SourceMap.For(provider));
        var results = new List<RemoteRecord>();
        var offset = 0;

        while (true)
        {
            var url = $"{_tableUrl}?select={Columns}&source=eq.{source}&order=id&limit={PageSize}&offset={offset}";
            using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, url), ct)
                .ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var items = ParseJson(body) as JsonArray
                ?? throw new FormatException("Unexpected Supabase query response.");

            if (items.Count == 0)
            {
                return results;
            }

            foreach (var item in items)
            {
                results.Add(RecordMapper.FromJson(item as JsonObject
                    ?? throw new FormatException("Unexpected Supabase record.")));
            }
            offset += items.Count;
        }
    }

    public async Task<IReadOnlyList<WriteResult>> WriteBatchAsync(
        IReadOnlyList<SyncAction> writes, CancellationToken ct)
    {
        var results = new List<WriteResult>(writes.Count);
        foreach (var write in writes)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                results.Add(write switch
                {
                    CreateAction c => await CreateAsync(c, ct).ConfigureAwait(false),
                    UpdateAction u => await UpdateAsync(u, ct).ConfigureAwait(false),
                    _ => throw new ArgumentException(
                        $"Unsupported write action: {write.GetType().Name}", nameof(writes)),
                });
            }
            catch (BackendRequestException ex)
            {
                results.Add(new WriteResult(write.SyncKey, false, ex.Message));
            }
        }
        return results;
    }

    private async Task<WriteResult> CreateAsync(CreateAction action, CancellationToken ct)
    {
        var payload = RecordMapper.ToCreatePayload(SourceOf(action.SyncKey), action.Entry).ToJsonString();
        using var response = await SendAsync(
            () => JsonRequest(HttpMethod.Post, _tableUrl, payload, "return=minimal"), ct).ConfigureAwait(false);
        return new WriteResult(action.SyncKey, true, null);
    }

    private async Task<WriteResult> UpdateAsync(UpdateAction action, CancellationToken ct)
    {
        var payload = RecordMapper.ToUpdatePayload(action.Entry, action.Remote).ToJsonString();
        var url = $"{_tableUrl}?id=eq.{Uri.EscapeDataString(action.Id)}";
        using var response = await SendAsync(
            () => JsonRequest(HttpMethod.Patch, url, payload, "return=representation"), ct).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (ParseJson(body) is JsonArray { Count: 0 })
        {
            return new WriteResult(action.SyncKey, false, "row not found");
        }
        return new WriteResult(action.SyncKey, true, null);
    }

    private static HttpRequestMessage JsonRequest(HttpMethod method, string url, string payload, string prefer)
    {
        var request = new HttpRequestMessage(method, url)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("Prefer", prefer);
        request.Headers.TryAddWithoutValidation("Content-Profile", Schema);
        return request;
    }

    private static JsonNode? ParseJson(string body)
    {
        try
        {
            return JsonNode.Parse(body);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Sends one request built by <paramref name="requestFactory"/> (re-created per attempt) with the API key
    /// headers. Retries transient failures. Returns only successful responses.
    /// </summary>
    private async Task<HttpResponseMessage> SendAsync(
        Func<HttpRequestMessage> requestFactory, CancellationToken ct)
    {
        var lastError = "unknown error";
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();

            HttpResponseMessage? response = null;
            try
            {
                using var request = requestFactory();
                request.Headers.TryAddWithoutValidation("apikey", _settings.ApiKey);
                request.Headers.TryAddWithoutValidation("Accept-Profile", Schema);
                if (JwtShape.IsMatch(_settings.ApiKey))
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.ApiKey);
                }
                response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            }
            catch (HttpRequestException ex)
            {
                lastError = $"{ex.GetType().Name}: {ex.Message}";
            }

            if (response is not null)
            {
                var status = (int)response.StatusCode;
                if (response.IsSuccessStatusCode)
                {
                    return response;
                }

                string body;
                try
                {
                    body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                }
                catch (HttpRequestException)
                {
                    body = string.Empty;
                }
                finally
                {
                    response.Dispose();
                }

                var described = DescribeBody(body);
                if (status is 401 or 403)
                {
                    throw new BackendAuthenticationException(
                        Scrub($"Supabase rejected the credentials (HTTP {status}). {described}".Trim()));
                }

                lastError = $"HTTP {status}. {described}".Trim();
                if (!IsTransient(status))
                {
                    throw new BackendRequestException(Scrub($"Supabase request failed: {lastError}"));
                }
            }

            if (attempt < MaxAttempts)
            {
                var backoff = TimeSpan.FromSeconds(Math.Pow(2, attempt - 1));
                await _delay(backoff, ct).ConfigureAwait(false);
            }
        }

        throw new BackendRequestException(
            Scrub($"Supabase request failed after {MaxAttempts} attempts: {lastError}"));
    }

    private static bool IsTransient(int status) => status is 429 or 500 or 502 or 503 or 504;

    private string Scrub(string text) =>
        string.IsNullOrEmpty(_settings.ApiKey)
            ? text
            : text.Replace(_settings.ApiKey, "***", StringComparison.Ordinal);

    // PostgREST errors are { "code", "message", "details", "hint" }. Other bodies are shown raw.
    private static string DescribeBody(string body)
    {
        if (ParseJson(body) is JsonObject o && o["message"] is JsonValue m && m.TryGetValue<string>(out var message))
        {
            var code = o["code"]?.ToString();
            return string.IsNullOrEmpty(code) ? message : $"{message} (code {code})";
        }
        return body;
    }

    // SyncKey is "<Source>:<SourceCertificationId>"; the source is everything before the first colon.
    private static string SourceOf(string syncKey)
    {
        var index = syncKey.IndexOf(':');
        return index < 0 ? syncKey : syncKey[..index];
    }
}
