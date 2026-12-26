using CertDownloader.Core;
using Microsoft.Playwright;

namespace CertDownloader.Providers.Microsoft;

public sealed partial class MicrosoftProvider : IExplorableProvider
{
    /// <summary>Opens the credentials page headed and pauses so the Playwright inspector can be used.</summary>
    public async Task ExploreAsync(CancellationToken ct)
    {
        await using var session = await _browserFactory.OpenAsync(Name, headed: true, ct).ConfigureAwait(false);
        var page = session.Context.Pages.FirstOrDefault() ?? await session.Context.NewPageAsync().ConfigureAwait(false);
        try
        {
            await page.GotoAsync(CredentialsUrl, new PageGotoOptions
            {
                WaitUntil = WaitUntilState.DOMContentLoaded,
            }).ConfigureAwait(false);
        }
        catch (PlaywrightException) when (IsLoginUrl(page.Url))
        {
            // Redirected to sign-in; the inspector is still useful there.
        }
        ct.ThrowIfCancellationRequested();
        await page.PauseAsync().ConfigureAwait(false);
    }
}
