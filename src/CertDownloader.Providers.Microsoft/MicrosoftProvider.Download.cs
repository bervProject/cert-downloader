using CertDownloader.Core;
using Microsoft.Playwright;

namespace CertDownloader.Providers.Microsoft;

/// <summary>How the certificate PDF is produced.</summary>
internal enum DownloadStrategy
{
    ClickDownloadControl,
    PrintPage,
}

public sealed partial class MicrosoftProvider
{
    /// <summary>
    /// Chooses how to produce the PDF: print the page when no download selector is configured
    /// (null, empty, or whitespace), otherwise click the configured download control.
    /// </summary>
    internal static DownloadStrategy ChooseStrategy(string? certificateDownloadSelector)
        => string.IsNullOrWhiteSpace(certificateDownloadSelector)
            ? DownloadStrategy.PrintPage
            : DownloadStrategy.ClickDownloadControl;

    /// <summary>
    /// Hides everything on the page except <paramref name="canvas"/> (every sibling along its ancestor chain,
    /// and the spacing of those ancestors), so the canvas sits alone at the top-left of the document.
    /// </summary>
    private const string IsolateCanvasScript = """
        (el) => {
          const important = (node, prop, value) => node.style.setProperty(prop, value, 'important');
          for (let node = el; node.parentElement; node = node.parentElement) {
            const parent = node.parentElement;
            for (const sibling of parent.children) {
              if (sibling !== node) important(sibling, 'display', 'none');
            }
            for (const prop of ['margin', 'padding', 'border', 'min-height', 'max-width'])
              important(parent, prop, prop === 'max-width' ? 'none' : '0');
            important(parent, 'background', 'none');
          }
          important(el, 'margin', '0');
        }
        """;

    /// <summary>
    /// Prints only the certificate canvas found by <paramref name="canvasSelector"/> to a one-page PDF at
    /// <paramref name="targetPdfPath"/>, with the page sized to the canvas. Works in headless Chromium only.
    /// A missing canvas raises <see cref="SelectorNotFoundException"/> through <paramref name="diagnostics"/>.
    /// </summary>
    internal static async Task PrintCertificateCanvasToPdfAsync(
        IPage page, string canvasSelector, SelectorDiagnostics diagnostics, string targetPdfPath, float timeoutMs)
    {
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle,
            new PageWaitForLoadStateOptions { Timeout = timeoutMs }).ConfigureAwait(false);
        var canvas = await diagnostics.RequireAsync(page,
            MicrosoftSelectors.Names.CertificateCanvas, canvasSelector, timeoutMs).ConfigureAwait(false);

        await page.EmulateMediaAsync(new PageEmulateMediaOptions { Media = Media.Print }).ConfigureAwait(false);
        await canvas.EvaluateAsync(IsolateCanvasScript).ConfigureAwait(false);
        var box = await canvas.BoundingBoxAsync().ConfigureAwait(false)
            ?? throw await diagnostics.FailAsync(page, MicrosoftSelectors.Names.CertificateCanvas,
                canvasSelector).ConfigureAwait(false);

        var inv = System.Globalization.CultureInfo.InvariantCulture;
        await page.PdfAsync(new PagePdfOptions
        {
            Path = targetPdfPath,
            PrintBackground = true,
            Width = Math.Ceiling(box.Width).ToString(inv) + "px",
            Height = Math.Ceiling(box.Height).ToString(inv) + "px",
            Margin = new Margin { Top = "0", Right = "0", Bottom = "0", Left = "0" },
            PageRanges = "1",
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Restores the page after <see cref="PrintCertificateCanvasToPdfAsync"/>: clears print media emulation
    /// and reloads the page to undo the DOM isolation, so controls outside the canvas are visible again.
    /// </summary>
    internal static async Task RestorePageAfterPrintAsync(IPage page, float timeoutMs)
    {
        await page.EmulateMediaAsync(new PageEmulateMediaOptions { Media = Media.Null }).ConfigureAwait(false);
        await page.ReloadAsync(new PageReloadOptions
        {
            WaitUntil = WaitUntilState.DOMContentLoaded,
            Timeout = timeoutMs,
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Opens the certification detail page, downloads the certificate PDF to
    /// <paramref name="targetPdfPath"/>, and reads the shareable link when a share control exists.
    /// Playwright timeouts become <see cref="TransientProviderException"/>; selector failures
    /// (<see cref="SelectorNotFoundException"/>) stay permanent.
    /// </summary>
    public async Task<DownloadedEvidence> DownloadAsync(
        Certification cert, string targetPdfPath, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(cert);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPdfPath);

        if (string.IsNullOrWhiteSpace(cert.DetailUrl))
            throw new InvalidOperationException($"Certification '{cert.Id}' has no detail URL.");

        var selectors = new MicrosoftSelectors(_config.GetProvider(Name));
        var diagnostics = new SelectorDiagnostics(_config.OutputDirectory, Name);
        var timeoutMs = _config.NavigationTimeoutSeconds * 1000f;

        var directory = Path.GetDirectoryName(Path.GetFullPath(targetPdfPath));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        try
        {
            await using var session = await _browserFactory.OpenAsync(Name, headed: false, ct).ConfigureAwait(false);
            var page = await session.Context.NewPageAsync().ConfigureAwait(false);

            await page.GotoAsync(cert.DetailUrl, new PageGotoOptions
            {
                WaitUntil = WaitUntilState.DOMContentLoaded,
                Timeout = timeoutMs,
            }).ConfigureAwait(false);

            ct.ThrowIfCancellationRequested();

            if (ChooseStrategy(selectors.CertificateDownload) == DownloadStrategy.ClickDownloadControl)
            {
                var downloadControl = await diagnostics.RequireAsync(page,
                    MicrosoftSelectors.Names.CertificateDownload, selectors.CertificateDownload, timeoutMs)
                    .ConfigureAwait(false);
                var download = await page.RunAndWaitForDownloadAsync(
                    () => downloadControl.ClickAsync(new LocatorClickOptions { Timeout = timeoutMs }),
                    new PageRunAndWaitForDownloadOptions { Timeout = timeoutMs }).ConfigureAwait(false);

                await download.SaveAsAsync(targetPdfPath).ConfigureAwait(false);
            }
            else
            {
                // Page.PdfAsync works only in headless Chromium; the session above is opened with headed: false.
                await PrintCertificateCanvasToPdfAsync(page, selectors.CertificateCanvas, diagnostics,
                    targetPdfPath, timeoutMs).ConfigureAwait(false);

                // The PDF is on disk; undo the print isolation so the share button is visible again.
                await RestorePageAfterPrintAsync(page, timeoutMs).ConfigureAwait(false);
            }

            ct.ThrowIfCancellationRequested();

            var shareLink = await ReadShareLinkAsync(session.Context, page, selectors, diagnostics, timeoutMs).ConfigureAwait(false);
            if (shareLink is null)
            {
                Console.Error.WriteLine($"Warning: no share link captured for '{cert.Id}'");
            }

            return new DownloadedEvidence(targetPdfPath, shareLink);
        }
        catch (TimeoutException ex)
        {
            throw new TransientProviderException(
                $"Timed out downloading certification '{cert.Id}': {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Returns the shareable link, or null when the page has no share control. Flow (observed): click the
    /// share button, click "Copy Credential Link", close the dialog. The link is read from the dialog's input
    /// when a <c>shareLinkField</c> selector is configured (not observed), otherwise from the clipboard.
    /// </summary>
    private static async Task<string?> ReadShareLinkAsync(
        IBrowserContext context, IPage page, MicrosoftSelectors selectors, SelectorDiagnostics diagnostics,
        float timeoutMs)
    {
        var shareButton = page.Locator(selectors.ShareButton).First;
        try
        {
            await shareButton.WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Visible,
                Timeout = Math.Min(timeoutMs, 10_000f),
            }).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return null;
        }

        var useClipboard = string.IsNullOrWhiteSpace(selectors.ShareLinkField);
        if (useClipboard)
        {
            await context.GrantPermissionsAsync(["clipboard-read", "clipboard-write"]).ConfigureAwait(false);
        }

        await shareButton.ClickAsync(new LocatorClickOptions { Timeout = timeoutMs }).ConfigureAwait(false);

        var copy = await diagnostics.RequireAsync(page,
            MicrosoftSelectors.Names.ShareCopyButton, selectors.ShareCopyButton, timeoutMs).ConfigureAwait(false);
        await copy.ClickAsync(new LocatorClickOptions { Timeout = timeoutMs }).ConfigureAwait(false);

        string? link;
        if (useClipboard)
        {
            link = await ReadClipboardLinkAsync(page).ConfigureAwait(false);
            if (link is null)
                throw await diagnostics.FailAsync(page, "shareLinkClipboard",
                    "navigator.clipboard.readText() after 'Copy Credential Link'").ConfigureAwait(false);
        }
        else
        {
            var field = await diagnostics.RequireAsync(page,
                MicrosoftSelectors.Names.ShareLinkField, selectors.ShareLinkField, timeoutMs).ConfigureAwait(false);
            link = (await field.InputValueAsync(new LocatorInputValueOptions { Timeout = timeoutMs })
                .ConfigureAwait(false))?.Trim();
            if (string.IsNullOrEmpty(link)) link = null;
        }

        await CloseShareDialogAsync(page, selectors).ConfigureAwait(false);
        return link;
    }

    /// <summary>Reads an http(s) URL from the clipboard, retrying briefly while the copy completes.</summary>
    private static async Task<string?> ReadClipboardLinkAsync(IPage page)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var text = (await page.EvaluateAsync<string?>("() => navigator.clipboard.readText()")
                .ConfigureAwait(false))?.Trim();
            if (!string.IsNullOrEmpty(text)
                && Uri.TryCreate(text, UriKind.Absolute, out var uri)
                && uri.Scheme is "http" or "https")
                return text;
            await Task.Delay(300).ConfigureAwait(false);
        }
        return null;
    }

    /// <summary>Best effort: the link has already been read, so a missing Close button is not an error.</summary>
    private static async Task CloseShareDialogAsync(IPage page, MicrosoftSelectors selectors)
    {
        try
        {
            await page.Locator(selectors.ShareClose).First
                .ClickAsync(new LocatorClickOptions { Timeout = 3000 }).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or PlaywrightException)
        {
        }
    }
}