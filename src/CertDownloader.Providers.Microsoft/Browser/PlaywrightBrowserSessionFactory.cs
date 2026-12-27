using CertDownloader.Core.Configuration;
using Microsoft.Playwright;

namespace CertDownloader.Providers.Microsoft.Browser;

/// <summary>
/// Launches Chromium with a persistent profile stored at
/// <c>&lt;profilesDirectory&gt;/&lt;provider&gt;</c>. Cookies and tokens stay in the profile
/// and are never read or logged by this class.
/// </summary>
public sealed class PlaywrightBrowserSessionFactory : IBrowserSessionFactory, IAsyncDisposable
{
    private readonly AppConfiguration _config;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private IPlaywright? _playwright;

    public PlaywrightBrowserSessionFactory(AppConfiguration config)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
    }

    /// <summary>Headless unless the configuration disables it or a headed override is requested.</summary>
    public static bool ResolveHeadless(bool configuredHeadless, bool headedOverride) =>
        configuredHeadless && !headedOverride;

    /// <summary>Returns the profile directory for a provider under the profiles directory.</summary>
    public static string GetProfileDirectory(string profilesDirectory, string providerName)
    {
        if (string.IsNullOrWhiteSpace(providerName))
            throw new ArgumentException("Provider name is required.", nameof(providerName));

        // One directory per provider; reject names that could escape the profiles directory.
        var name = providerName.Trim();
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name is "." or "..")
            throw new ArgumentException($"Invalid provider name '{providerName}'.", nameof(providerName));

        return Path.Combine(profilesDirectory, name.ToLowerInvariant());
    }

    public async Task<IBrowserSession> OpenAsync(string providerName, bool headed, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        var profileDir = GetProfileDirectory(_config.ResolveProfilesDirectory(), providerName);
        Directory.CreateDirectory(profileDir);

        var playwright = await GetPlaywrightAsync(ct).ConfigureAwait(false);
        var headless = ResolveHeadless(_config.Headless, headed);

        var context = await playwright.Chromium.LaunchPersistentContextAsync(
            profileDir,
            new BrowserTypeLaunchPersistentContextOptions
            {
                Headless = headless,
                AcceptDownloads = true,
                Locale = "en-US",
                Timeout = _config.NavigationTimeoutSeconds * 1000f,
            }).ConfigureAwait(false);

        var timeoutMs = _config.NavigationTimeoutSeconds * 1000f;
        context.SetDefaultTimeout(timeoutMs);
        context.SetDefaultNavigationTimeout(timeoutMs);

        return new Session(context, profileDir, !headless);
    }

    private async Task<IPlaywright> GetPlaywrightAsync(CancellationToken ct)
    {
        if (_playwright is not null) return _playwright;

        await _initLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return _playwright ??= await Playwright.CreateAsync().ConfigureAwait(false);
        }
        finally
        {
            _initLock.Release();
        }
    }

    public ValueTask DisposeAsync()
    {
        _playwright?.Dispose();
        _playwright = null;
        _initLock.Dispose();
        return ValueTask.CompletedTask;
    }

    private sealed class Session(IBrowserContext context, string profileDirectory, bool isHeaded) : IBrowserSession
    {
        public IBrowserContext Context { get; } = context;
        public string ProfileDirectory { get; } = profileDirectory;
        public bool IsHeaded { get; } = isHeaded;

        public async ValueTask DisposeAsync()
        {
            try
            {
                await Context.CloseAsync().ConfigureAwait(false);
            }
            catch (PlaywrightException)
            {
                // Already closed, for example when the user closed the window.
            }
        }
    }
}
