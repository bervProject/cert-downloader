using System.Text.Json;
using System.Text.Json.Nodes;
namespace CertDownloader.Credly;
public sealed class CredlyRequestException(string message) : Exception(message);
/// <summary>Reads the public badge list of a Credly user, page by page.</summary>
public sealed class CredlyClient(HttpClient http, Func<TimeSpan, CancellationToken, Task>? delay = null)
{
    internal const int PageSize = 50;
    internal const int MaxPages = 100;
    private const int MaxAttempts = 3;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;
    public async Task<IReadOnlyList<CredlyBadge>> GetBadgesAsync(string username, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        var badges = new List<CredlyBadge>();
        for (var page = 1; page <= MaxPages; page++)
        {
            var url = $"https://www.credly.com/users/{Uri.EscapeDataString(username)}/badges"
                + $"?page={page}&page_size={PageSize}&sort=expires_at_date";
            var body = await GetAsync(url, ct).ConfigureAwait(false);
            JsonNode? root;
            try
            {
                root = JsonNode.Parse(body);
            }
            catch (JsonException ex)
            {
                throw new CredlyRequestException($"Credly returned invalid JSON: {ex.Message}");
            }
            if (root?["data"] is not JsonArray data || data.Count == 0)
            {
                return badges;
            }
            badges.AddRange(data.Select(CredlyBadge.FromJson).OfType<CredlyBadge>());
        }
        throw new CredlyRequestException($"Stopped after {MaxPages} pages; Credly kept returning badges.");
    }
    private async Task<string> GetAsync(string url, CancellationToken ct)
    {
        var lastError = "unknown error";
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.TryAddWithoutValidation("Accept", "application/json");
                request.Headers.TryAddWithoutValidation("User-Agent", "CertDownloader.Credly");
                using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
                var status = (int)response.StatusCode;
                if (response.IsSuccessStatusCode)
                {
                    return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                }
                lastError = $"HTTP {status}";
                if (status is not (429 or 500 or 502 or 503 or 504))
                {
                    throw new CredlyRequestException($"Credly request failed: {lastError}");
                }
            }
            catch (HttpRequestException ex)
            {
                lastError = $"{ex.GetType().Name}: {ex.Message}";
            }
            if (attempt < MaxAttempts)
            {
                await _delay(TimeSpan.FromSeconds(Math.Pow(2, attempt - 1)), ct).ConfigureAwait(false);
            }
        }
        throw new CredlyRequestException($"Credly request failed after {MaxAttempts} attempts: {lastError}");
    }
}
