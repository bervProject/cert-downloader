using CertDownloader.Core;
using CertDownloader.Core.Configuration;
using CertDownloader.Providers.Microsoft.Browser;
using Microsoft.Playwright;

namespace CertDownloader.Providers.Microsoft;

/// <summary>
/// Microsoft Learn provider. Authentication state lives in the persistent browser profile;
/// this class never reads, stores, or logs cookies, tokens, or credentials.
/// </summary>
public sealed partial class MicrosoftProvider : ICertificationProvider
{
    public const string ProviderName = "microsoft";
    public const string DefaultCredentialsUrl = "https://learn.microsoft.com/en-us/users/me/credentials";

    // /users/me/credentials may redirect to /users/<username>/credentials.
    private static readonly System.Text.RegularExpressions.Regex UserCredentialsPath =
        new(@"/users/[^/]+/credentials(/|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static readonly string[] LoginHosts = ["login.microsoftonline.com", "login.live.com"];

    private readonly IBrowserSessionFactory _browserFactory;
    private readonly AppConfiguration _config;

    public MicrosoftProvider(IBrowserSessionFactory browserFactory, AppConfiguration config)
    {
        _browserFactory = browserFactory ?? throw new ArgumentNullException(nameof(browserFactory));
        _config = config ?? throw new ArgumentNullException(nameof(config));
    }

    public string Name => ProviderName;

    /// <summary>Credentials page URL from configuration, or the default.</summary>
    internal string CredentialsUrl
    {
        get
        {
            var url = _config.GetProvider(ProviderName).CredentialsUrl;
            return string.IsNullOrWhiteSpace(url) ? DefaultCredentialsUrl : url;
        }
    }

    /// <summary>True when the URL points at a Microsoft sign-in host.</summary>
    internal static bool IsLoginUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return false;
        return LoginHosts.Any(h => uri.Host.Equals(h, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<bool> IsAuthenticatedAsync(CancellationToken ct)
    {
        await using var session = await _browserFactory.OpenAsync(Name, headed: false, ct).ConfigureAwait(false);
        var page = await session.Context.NewPageAsync().ConfigureAwait(false);

        try
        {
            await page.GotoAsync(CredentialsUrl, new PageGotoOptions
            {
                WaitUntil = WaitUntilState.DOMContentLoaded,
            }).ConfigureAwait(false);
        }
        catch (PlaywrightException) when (IsLoginUrl(page.Url))
        {
            // Navigation interrupted by a redirect to the sign-in page.
            return false;
        }

        // Sign-in redirects can happen after the first load (client-side or meta redirects).
        // Give them a short chance to land before judging.
        try
        {
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle, new PageWaitForLoadStateOptions
            {
                Timeout = 5000,
            }).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // Pages with long-lived connections never go idle; judge by the current URL.
        }

        ct.ThrowIfCancellationRequested();
        return !IsLoginUrl(page.Url) && IsOnCredentialsPage(page.Url);
    }

    public async Task LoginInteractiveAsync(CancellationToken ct)
    {
        await using var session = await _browserFactory.OpenAsync(Name, headed: true, ct).ConfigureAwait(false);
        var context = session.Context;

        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Close += (_, _) => closed.TrySetResult();

        var page = context.Pages.FirstOrDefault() ?? await context.NewPageAsync().ConfigureAwait(false);
        try
        {
            await page.GotoAsync(CredentialsUrl, new PageGotoOptions
            {
                WaitUntil = WaitUntilState.DOMContentLoaded,
            }).ConfigureAwait(false);
        }
        catch (PlaywrightException) when (IsLoginUrl(page.Url))
        {
            // Redirected to sign-in; the user continues there.
        }

        // Done when the user closes the browser, or any tab shows the signed-in credentials page.
        while (!closed.Task.IsCompleted)
        {
            ct.ThrowIfCancellationRequested();

            if (context.Pages.Any(p => !IsLoginUrl(p.Url) && IsOnCredentialsPage(p.Url)))
            {
                // Let session cookies settle into the profile before closing.
                await Task.Delay(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
                if (context.Pages.Any(p => !IsLoginUrl(p.Url) && IsOnCredentialsPage(p.Url)))
                    return;
            }

            await Task.WhenAny(closed.Task, Task.Delay(TimeSpan.FromSeconds(1), ct)).ConfigureAwait(false);
        }
    }

    private bool IsOnCredentialsPage(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || !Uri.TryCreate(CredentialsUrl, UriKind.Absolute, out var expected))
            return false;

        if (!uri.Host.Equals(expected.Host, StringComparison.OrdinalIgnoreCase))
            return false;

        // Compare the path segment that identifies the page, ignoring the locale prefix.
        return UserCredentialsPath.IsMatch(uri.AbsolutePath)
            || uri.AbsolutePath.TrimEnd('/').Equals(expected.AbsolutePath.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
    }
}
