using System.Text;
using System.Text.Json.Nodes;

namespace CertDownloader.Sync;

public sealed record WriteResult(string SyncKey, bool Success, string? Error);

public interface IBack4AppClient
{
    Task<IReadOnlyList<RemoteRecord>> GetByProviderAsync(string provider, CancellationToken ct);

    Task<IReadOnlyList<WriteResult>> WriteBatchAsync(IReadOnlyList<SyncAction> writes, CancellationToken ct);
}

/// <summary>Thrown on HTTP 401/403 from Back4App. Never retried. Message is scrubbed of secrets.</summary>
public sealed class BackendAuthenticationException(string message) : Exception(message);

/// <summary>Thrown when a Back4App request fails permanently or after retries. Message is scrubbed of secrets.</summary>
public sealed class BackendRequestException(string message) : Exception(message);

/// <summary>Parse REST API client for Back4App.</summary>
public sealed class Back4AppClient : IBack4AppClient
{
    internal const int PageSize = 1000;
    private const string AppIdHeader = "X-Parse-Application-Id";
    private const string ApiKeyHeader = "X-Parse-REST-API-Key";
    private const string MasterKeyHeader = "X-Parse-Master-Key";

    private readonly HttpClient _http;
    private readonly Back4AppSettings _settings;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly string _origin;
    private readonly string _pathPrefix;

    public Back4AppClient(
        HttpClient http,
        Back4AppSettings settings,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _delay = delay ?? Task.Delay;
        _origin = settings.ServerUrl.GetLeftPart(UriPartial.Authority);
        _pathPrefix = settings.ServerUrl.AbsolutePath.TrimEnd('/');
    }

    /// <summary>Delay function reserved for the retry helper.</summary>
    internal Func<TimeSpan, CancellationToken, Task> Delay => _delay;

    private string ClassPath => $"{_pathPrefix}/classes/{Uri.EscapeDataString(_settings.ClassName)}";

    public async Task<IReadOnlyList<RemoteRecord>> GetByProviderAsync(string provider, CancellationToken ct)
    {
        var where = new JsonObject { ["Source"] = SourceMap.For(provider) }.ToJsonString();
        var results = new List<RemoteRecord>();
        var skip = 0;

        while (true)
        {
            var url = $"{_origin}{ClassPath}?where={Uri.EscapeDataString(where)}&limit={PageSize}&skip={skip}&order=objectId";
            using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, url), ct)
                .ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var items = (JsonNode.Parse(body) as JsonObject)?["results"] as JsonArray
                ?? throw new FormatException("Unexpected Back4App query response.");

            foreach (var item in items)
            {
                results.Add(RecordMapper.FromJson(item as JsonObject
                    ?? throw new FormatException("Unexpected Back4App record.")));
            }

            if (items.Count < PageSize)
            {
                return results;
            }
            skip += items.Count;
        }
    }

    public async Task<IReadOnlyList<WriteResult>> WriteBatchAsync(
        IReadOnlyList<SyncAction> writes, CancellationToken ct)
    {
        if (writes.Count == 0)
        {
            return [];
        }

        var requests = new JsonArray();
        foreach (var write in writes)
        {
            requests.Add(write switch
            {
                CreateAction c => new JsonObject
                {
                    ["method"] = "POST",
                    ["path"] = ClassPath,
                    ["body"] = RecordMapper.ToCreatePayload(SourceOf(c.SyncKey), c.Entry),
                },
                UpdateAction u => new JsonObject
                {
                    ["method"] = "PUT",
                    ["path"] = $"{ClassPath}/{Uri.EscapeDataString(u.ObjectId)}",
                    ["body"] = RecordMapper.ToUpdatePayload(u.Entry, u.Remote),
                },
                _ => throw new ArgumentException($"Unsupported write action: {write.GetType().Name}", nameof(writes)),
            });
        }

        var payload = new JsonObject { ["requests"] = requests }.ToJsonString();
        var url = $"{_origin}{_pathPrefix}/batch";

        using var response = await SendAsync(
            () => new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json"),
            }, ct).ConfigureAwait(false);

        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var items = JsonNode.Parse(body) as JsonArray;

        var results = new List<WriteResult>(writes.Count);
        for (var i = 0; i < writes.Count; i++)
        {
            var key = writes[i].SyncKey;
            if (items is null || i >= items.Count || items[i] is not JsonObject item)
            {
                results.Add(new WriteResult(key, false, "Missing result in batch response."));
            }
            else if (item["error"] is JsonNode error)
            {
                results.Add(new WriteResult(key, false, Scrub(DescribeError(error))));
            }
            else
            {
                results.Add(new WriteResult(key, true, null));
            }
        }
        return results;
    }

    /// <summary>
    /// Sends one request built by <paramref name="requestFactory"/> with the Parse headers.
    /// A factory is used so a retry helper can re-create the request per attempt.
    /// </summary>
    private async Task<HttpResponseMessage> SendAsync(
        Func<HttpRequestMessage> requestFactory, CancellationToken ct)
    {
        string lastError = "unknown error";
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();

            HttpResponseMessage? response = null;
            try
            {
                using var request = requestFactory();
                request.Headers.TryAddWithoutValidation(AppIdHeader, _settings.AppId);
                if (_settings.MasterKey is { } masterKey)
                {
                    request.Headers.TryAddWithoutValidation(MasterKeyHeader, masterKey);
                }
                else
                {
                    request.Headers.TryAddWithoutValidation(ApiKeyHeader, _settings.RestApiKey);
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

                if (status is 401 or 403)
                {
                    throw new BackendAuthenticationException(
                        Scrub($"Back4App rejected the credentials (HTTP {status}). {body}".Trim()));
                }

                lastError = $"HTTP {status}. {body}".Trim();
                if (!IsTransient(status))
                {
                    throw new BackendRequestException(Scrub($"Back4App request failed: {lastError}"));
                }
            }

            if (attempt < MaxAttempts)
            {
                var backoff = TimeSpan.FromSeconds(Math.Pow(2, attempt - 1));
                await _delay(backoff, ct).ConfigureAwait(false);
            }
        }

        throw new BackendRequestException(
            Scrub($"Back4App request failed after {MaxAttempts} attempts: {lastError}"));
    }

    private const int MaxAttempts = 3;

    private static bool IsTransient(int status) => status is 429 or 500 or 502 or 503 or 504;

    private string Scrub(string text)
    {
        foreach (var secret in new[] { _settings.MasterKey, _settings.RestApiKey, _settings.AppId })
        {
            if (!string.IsNullOrEmpty(secret))
            {
                text = text.Replace(secret, "***", StringComparison.Ordinal);
            }
        }
        return text;
    }

    // SyncKey is "<Source>:<SourceCertificationId>"; the source is everything before the first colon.
    private static string SourceOf(string syncKey)
    {
        var index = syncKey.IndexOf(':');
        return index < 0 ? syncKey : syncKey[..index];
    }

    private static string DescribeError(JsonNode error)
    {
        if (error is JsonObject o)
        {
            var message = o["error"]?.ToString();
            var code = o["code"]?.ToString();
            return code is null ? message ?? o.ToJsonString() : $"{message} (code {code})";
        }
        return error.ToString();
    }
}
