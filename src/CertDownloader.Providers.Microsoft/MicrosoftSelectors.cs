using CertDownloader.Core.Configuration;

namespace CertDownloader.Providers.Microsoft;

/// <summary>
/// Selectors for the Microsoft Learn credentials pages, as Playwright selector strings
/// (CSS, <c>role=...</c>, or chains joined with <c>&gt;&gt;</c>), passed to <c>page.Locator(...)</c>.
/// <para>
/// Defaults marked OBSERVED come from a user-supplied Playwright codegen recording of the signed-in site.
/// Defaults marked HEURISTIC are best guesses not seen in the recording. Defaults that are empty were NOT
/// observed (TODO for task 8.2). Any selector can be overridden without rebuilding under
/// <c>providers.microsoft.selectors</c> in <c>certdownloader.json</c>, keyed by the names in <see cref="Names"/>.
/// Setting an override to a blank value is ignored, so an empty default can only be filled, not cleared.
/// </para>
/// </summary>
public sealed class MicrosoftSelectors
{
    /// <summary>Placeholder in <see cref="Names.PaginationPageButton"/> replaced by the page number.</summary>
    public const string PageNumberToken = "{page}";

    /// <summary>Selector names, used as override keys in configuration and in failure messages.</summary>
    public static class Names
    {
        public const string CertificationsTab = "certificationsTab";
        public const string CertificationsViewAll = "certificationsViewAll";
        public const string DetailLink = "detailLink";
        public const string PaginationNext = "paginationNext";
        public const string PaginationPageButton = "paginationPageButton";
        public const string Title = "title";
        public const string Date = "date";
        public const string CertificateDownload = "certificateDownload";
        public const string CertificateCanvas = "certificateCanvas";
        public const string ShareButton = "shareButton";
        public const string ShareCopyButton = "shareCopyButton";
        public const string ShareLinkField = "shareLinkField";
        public const string ShareClose = "shareClose";
        public const string StartDate = "startDate";
        public const string ExpirationDate = "expirationDate";
        public const string CredentialId = "credentialId";
    }

    private static readonly IReadOnlyDictionary<string, string> Defaults =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // OBSERVED: GetByRole(Tab, Name = "Certifications")
            [Names.CertificationsTab] = "role=tab[name=\"Certifications\"]",
            // OBSERVED: Locator("#certifications-dashboard-certifications").GetByRole(Link, Name = "View all")
            [Names.CertificationsViewAll] = "#certifications-dashboard-certifications >> role=link[name=\"View all\"]",
            // OBSERVED: GetByRole(Link, Name = "View certification details"); one per certification card.
            [Names.DetailLink] = "role=link[name=\"View certification details\"]",
            // HEURISTIC (not observed): the next-page control, tried first. Confirm with `explore` and
            // override via providers.microsoft.selectors.paginationNext if the accessible name differs.
            [Names.PaginationNext] = "role=button[name=\"Next\"]",
            // PARTLY OBSERVED: only "Page 2 of" was recorded. Other page numbers are assumed to follow the
            // same pattern ("Page {page} of"). This numbered button is the fallback used when the next-page
            // control (paginationNext) is absent.
            [Names.PaginationPageButton] = "role=button[name=\"Page {page} of\"]",
            // HEURISTIC (not observed): CSS only. Evaluated inside the smallest element around a detail link
            // that contains no other detail link. When nothing matches, the id from the URL is the title.
            [Names.Title] = "h1, h2, h3, h4, h5, h6",
            // NOT OBSERVED: CSS only, same scope as title. Empty means no earned date is read.
            [Names.Date] = "",
            // OPTIONAL OVERRIDE: the certificate PDF download control was not in the recording.
            // When empty (the default), only the certificate canvas (certificateCanvas) is printed to PDF.
            // Set providers.microsoft.selectors.certificateDownload to click a download control instead.
            [Names.CertificateDownload] = "",
            // OBSERVED (probe of the detail page): the certificate canvas, i.e. the framed certificate shown
            // next to the badge. The page's Print button (#cert-action-print-btn) only calls window.print()
            // for the whole page; the provider prints this element alone, on one page sized to it.
            [Names.CertificateCanvas] = "[data-test-id=\"credential-hero\"]",
            // OBSERVED: Locator("[data-test-id=\"cert-action-share-btn\"]") on the detail page.
            [Names.ShareButton] = "[data-test-id=\"cert-action-share-btn\"]",
            // OBSERVED: GetByRole(Button, Name = "Copy Credential Link"). Copies the link to the clipboard.
            [Names.ShareCopyButton] = "role=button[name=\"Copy Credential Link\"]",
            // NOT OBSERVED (TODO 8.2): whether the share dialog has an input showing the link, and its
            // selector. Empty means the link is read from the clipboard after clicking the copy button.
            [Names.ShareLinkField] = "",
            // OBSERVED: GetByRole(Button, Name = "Close") closes the share dialog.
            [Names.ShareClose] = "role=button[name=\"Close\"]",
            // OBSERVED markup (Indonesian page), English labels assumed: <li> inside the credential-verification list
            // with "Earned on: June 9, 2024". Override via providers.microsoft.selectors.startDate.
            [Names.StartDate] = "[data-test-id='credential-verification'] li:has-text('Earned on')",
            // Same list; English label assumed: "Expires on: June 10, 2027 at 6:59 AM (UTC +07:00)".
            // Override via providers.microsoft.selectors.expirationDate.
            [Names.ExpirationDate] = "[data-test-id='credential-verification'] li:has-text('Expires on')",
            // OBSERVED markup: <li> in the credential-verification list, "Credential ID: 364BFDD4DCD6C4D4".
            // This is the id Microsoft shows for the credential, not the slug in the detail URL.
            // Override via providers.microsoft.selectors.credentialId.
            [Names.CredentialId] = "[data-test-id='credential-verification'] li:has-text('Credential ID')",
        };

    private readonly Dictionary<string, string> _effective;

    public MicrosoftSelectors(ProviderConfiguration? configuration = null)
    {
        _effective = new Dictionary<string, string>(Defaults, StringComparer.OrdinalIgnoreCase);
        if (configuration?.Selectors is { } overrides)
        {
            foreach (var (name, value) in overrides)
            {
                if (!string.IsNullOrWhiteSpace(value))
                    _effective[name] = value;
            }
        }
    }

    public string CertificationsTab => Get(Names.CertificationsTab);
    public string CertificationsViewAll => Get(Names.CertificationsViewAll);
    public string DetailLink => Get(Names.DetailLink);
    public string PaginationNext => Get(Names.PaginationNext);
    public string PaginationPageButton => Get(Names.PaginationPageButton);
    public string Title => Get(Names.Title);
    public string Date => Get(Names.Date);
    public string CertificateDownload => Get(Names.CertificateDownload);
    public string CertificateCanvas => Get(Names.CertificateCanvas);
    public string ShareButton => Get(Names.ShareButton);
    public string ShareCopyButton => Get(Names.ShareCopyButton);
    public string ShareLinkField => Get(Names.ShareLinkField);
    public string ShareClose => Get(Names.ShareClose);
    public string StartDate => Get(Names.StartDate);
    public string ExpirationDate => Get(Names.ExpirationDate);
    public string CredentialId => Get(Names.CredentialId);

    /// <summary>The pagination button selector for a 1-based page number.</summary>
    public string PageButton(int pageNumber) =>
        PaginationPageButton.Replace(PageNumberToken, pageNumber.ToString(System.Globalization.CultureInfo.InvariantCulture),
            StringComparison.Ordinal);

    /// <summary>Returns the effective selector (override if configured, otherwise the default). May be empty.</summary>
    public string Get(string name) =>
        _effective.TryGetValue(name, out var selector)
            ? selector
            : throw new KeyNotFoundException($"Unknown selector name '{name}'.");
}
