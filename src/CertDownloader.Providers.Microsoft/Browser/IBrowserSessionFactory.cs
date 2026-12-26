using Microsoft.Playwright;

namespace CertDownloader.Providers.Microsoft.Browser;

/// <summary>An open browser session backed by a persistent profile.</summary>
public interface IBrowserSession : IAsyncDisposable
{
    IBrowserContext Context { get; }

    /// <summary>Profile directory used by this session.</summary>
    string ProfileDirectory { get; }

    /// <summary>True when the browser window is visible.</summary>
    bool IsHeaded { get; }
}

/// <summary>Opens browser sessions with one persistent profile per provider.</summary>
public interface IBrowserSessionFactory
{
    /// <summary>
    /// Opens a persistent Chromium context for <paramref name="providerName"/>.
    /// A session is headed when <paramref name="headed"/> is true; otherwise the configured headless setting applies.
    /// </summary>
    Task<IBrowserSession> OpenAsync(string providerName, bool headed, CancellationToken ct);
}
