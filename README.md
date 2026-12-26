# Cert Downloader

A .NET command-line tool that downloads certification evidence (certificate PDFs and shareable links) from sites that require sign-in. Microsoft Learn is supported. Other providers, such as AWS, can be added.

It drives Chromium with Playwright and a persistent browser profile. You sign in once in a visible browser, including MFA. The tool never sees or stores your password. Later runs reuse the saved session, headless by default.

## Setup

```powershell
dotnet build
pwsh src/CertDownloader.Cli/bin/Debug/net11.0/playwright.ps1 install chromium
```

Run the tool from the repo root, where `certdownloader.json` lives:

```powershell
dotnet run --project src/CertDownloader.Cli -- <command> ...
```

The examples below use `certdownloader` as shorthand for that command.

## Configuration

Settings are read from `certdownloader.json` in the current directory. If the file is missing, defaults are used.

```json
{
  "outputDirectory": "output",
  "profilesDirectory": null,
  "headless": true,
  "navigationTimeoutSeconds": 60,
  "maxAttempts": 3,
  "providers": {
    "microsoft": {
      "credentialsUrl": "https://learn.microsoft.com/en-us/users/<username>/credentials",
      "selectors": {
        "shareLinkField": "<selector>"
      }
    }
  }
}
```

| Setting | Meaning |
|---|---|
| `outputDirectory` | Where PDFs and manifests are written. Default `output`. |
| `profilesDirectory` | Browser profiles. `null` means `%LOCALAPPDATA%\CertDownloader\profiles`. |
| `headless` | Run the browser without a window for `download` and `list`. |
| `navigationTimeoutSeconds` | Must be greater than 0. |
| `maxAttempts` | Attempts per certification for transient errors, with exponential backoff. Must be at least 1. |
| `providers.microsoft.credentialsUrl` | Your own credentials page, `https://learn.microsoft.com/en-us/users/<username>/credentials`. Replace `<username>` with your Learn profile name. If unset, the default is `/users/me/credentials`. |
| `providers.microsoft.selectors` | Playwright selector overrides, keyed by name. Blank values are ignored. |

Selector names: `certificationsTab`, `certificationsViewAll`, `detailLink`, `paginationNext`, `paginationPageButton`, `title`, `date`, `certificateDownload`, `certificateCanvas`, `shareButton`, `shareCopyButton`, `shareLinkField`, `shareClose`. `paginationNext` is the next-page control and is tried first; the numbered `paginationPageButton` is the fallback. Defaults are in `src/CertDownloader.Providers.Microsoft/MicrosoftSelectors.cs`.

`certificateDownload` is an optional override. When it is empty (the default), only the certificate canvas on the detail page (`certificateCanvas`, default `[data-test-id="credential-hero"]`) is printed, to a one-page A4 landscape PDF, scaled to fit and centered inside 10 mm margins. The rest of the page (header, badge panel, skills) is left out. Set `certificateDownload` to a selector for a download control to click and download instead. Use `explore` to find one.

`shareLinkField` defaults to empty because it was not captured from the live page. When empty, the link is read from the clipboard after clicking the copy button.

## Commands

```powershell
certdownloader login microsoft
certdownloader download microsoft [--output <dir>] [--force] [--headed] [--no-progress]
certdownloader list microsoft [--headed] [--no-progress]
certdownloader explore microsoft
```

- **login**: opens a visible browser. Sign in, then follow the prompt. The session is saved in the profile directory.
- **download**: lists your certifications and downloads each PDF and its share link. Entries already in the manifest are skipped unless `--force` is given. `--output` overrides `outputDirectory`. `--headed` shows the browser for troubleshooting.
- **list**: prints `id`, earned date, and title for each certification, without downloading.
- `--no-progress` (`download` and `list`): turns off progress output. See [Progress output](#progress-output).
- **explore**: opens the page headed with the Playwright inspector so you can capture selectors for the config.

## Progress output

`download` and `list` report progress while they work. Progress is written to standard error, so standard output (for example the tab-separated rows from `list`) stays clean when you pipe or redirect it.

- **Listing** shows the page number and the certifications read so far, for example `Listing [ 50%] page 2/4, 24 certifications`. A percentage appears only when the site's pagination control exposes a page count. Otherwise the line reads `Listing page 2, 24 certifications`.
- **Downloading** shows a percentage, the completed count, and the title of the certification in progress, for example `Downloading [ 42%] 5/12  <title>`. Skipped and failed certifications count as completed.
- **Interactive terminal**: the progress line is redrawn in place.
- **Redirected or non-interactive standard error** (logs, CI): each update is a new line. To limit log noise, download lines are written only when the percentage has risen by at least 10 points since the last line, and for the final update. Listing writes one line per page.

The progress line is ended with a line break before the summary, the listing, or any error message.

Use `--no-progress` to write no progress output at all. Results, standard output and exit codes are the same with or without progress.

## Exit codes

| Code | Meaning |
|---|---|
| 0 | Success |
| 1 | One or more certifications failed |
| 2 | Login required. Run `login <provider>`. |
| 3 | Configuration error or unknown provider |

## Output layout and manifest

```
output/
  microsoft/
    manifest.json
    <title>-<id>-<hash>/<title>.pdf
    _diagnostics/        screenshots and HTML saved when a selector fails
```

Each certification gets its own folder. File names are sanitized, and the folder name includes a hash of the certification id, so identical titles do not collide.

`manifest.json` has one entry per downloaded certification: id, title, relative PDF path, SHA-256, share link, and download time. It is written atomically. Downloads that are not valid PDFs are deleted and reported as failures, with no manifest entry.

`output/` and browser profiles are excluded by `.gitignore`. Do not commit them.

## Adding a provider (for example AWS)

1. **Implement `ICertificationProvider`** (in `CertDownloader.Core`), for example in a new project `CertDownloader.Providers.Aws`:
   - `Name`: the provider name used on the command line, such as `"aws"`.
   - `IsAuthenticatedAsync`: return `false` when the session is missing or expired.
   - `LoginInteractiveAsync`: open a headed browser for the user to sign in.
   - `ListAsync`: return `Certification` records with a stable `Id`.
   - `DownloadAsync`: save the PDF to the given target path and return a `DownloadedEvidence` with the share link, if any.
   - Throw `TransientProviderException` for errors worth retrying.
   - Optionally implement `IExplorableProvider` to support `explore`.
   - You can reuse `IBrowserSessionFactory` from the Microsoft provider project, which keeps one profile directory per provider.
2. **Register it** in `src/CertDownloader.Cli/Program.cs`, and add a project reference from the CLI project:

   ```csharp
   var registry = new ProviderRegistry([
       new MicrosoftProvider(browserFactory, config),
       new AwsProvider(browserFactory, config),
   ]);
   ```

3. **Add config** under `providers` in `certdownloader.json`, for example `"aws": { "credentialsUrl": "...", "selectors": {} }`. Read it in the provider with `config.GetProvider("aws")`.

The orchestrator handles skipping, retries, PDF validation, hashing, and the manifest, so a provider only needs to implement the site-specific steps.
