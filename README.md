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

Selector names: `certificationsTab`, `certificationsViewAll`, `detailLink`, `paginationNext`, `paginationPageButton`, `title`, `date`, `startDate`, `expirationDate`, `certificateDownload`, `certificateCanvas`, `shareButton`, `shareCopyButton`, `shareLinkField`, `shareClose`. `paginationNext` is the next-page control and is tried first; the numbered `paginationPageButton` is the fallback. Defaults are in `src/CertDownloader.Providers.Microsoft/MicrosoftSelectors.cs`.

`certificateDownload` is an optional override. When it is empty (the default), only the certificate canvas on the detail page (`certificateCanvas`, default `[data-test-id="credential-hero"]`) is printed, to a one-page A4 landscape PDF, scaled to fit and centered inside 10 mm margins. The rest of the page (header, badge panel, skills) is left out. Set `certificateDownload` to a selector for a download control to click and download instead. Use `explore` to find one.

`startDate` and `expirationDate` read the validity dates from the certification detail page. They default to the `<li>` items "Earned on" and "Expires on" inside `[data-test-id='credential-verification']`. The browser runs with locale `en-US` and the detail URL is rewritten to `/en-us/` before opening, so the English labels are used. Text such as `Expires on: June 10, 2027 at 6:59 AM (UTC +07:00)` is accepted (the time and zone are ignored; only English dates are parsed). Override either selector in config if the markup differs. When `startDate` matches nothing, the earned date from the certification list (`date` selector, empty by default) is used as the start date. When `expirationDate` matches nothing or is not a recognized date, the entry has no expiration date. A missing date never fails a download.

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

## Syncing the manifest to Supabase

`CertDownloader.Sync` is a separate console project. It reads `manifest.json` and copies the entries to a Supabase (Postgres) table through the PostgREST API. Only metadata is synced. PDF files are not uploaded.

```powershell
dotnet run --project src/CertDownloader.Sync -- sync <provider> [--output <dir>] [--dry-run]
```

- `<provider>`: the provider name, for example `microsoft`. The manifest is read from `<output>/<provider>/manifest.json`.
- `--output`: overrides `outputDirectory` from `certdownloader.json`.
- `--dry-run`: computes the plan and prints the number of entries to create, update and leave unchanged. Nothing is written to Supabase.

The sync is idempotent. A second run with the same manifest creates and updates nothing. Rows that have no matching manifest entry are left untouched. Failed requests (HTTP 429, 500, 502, 503, 504, or a network error) are retried up to 3 attempts in total with exponential backoff. Writes are sent in batches of at most 50.

### Table and schema
This tool does not create the table. Another component manages it. The tool reads and writes the table in the `api` schema, which must be exposed in the Supabase API settings. It sends the `Accept-Profile: api` and `Content-Profile: api` headers.

### Environment variables

Credentials are read from the environment, never from a file. Keys are not printed.

| Command | Variable | Meaning |
|---|---|---|
| `sync` | `SUPABASE_URL` | Project URL, for example `https://<ref>.supabase.co`. Required. Must be an absolute HTTPS URL. |
| `sync` | `SUPABASE_SECRET_KEY` | Secret key. Required. |
| `sync` | `SUPABASE_TABLE` | Optional table name. Default `certifications`. Letters, digits and underscores only, up to 63 characters, not starting with a digit. |
| `linkedin-sync` | `SUPABASE_URL` | Same as above. Required. |
| `linkedin-sync` | `SUPABASE_PUBLISHABLE_KEY` | Publishable key. Required. |
| `linkedin-sync` | `SUPABASE_TABLE` | Optional, same as above. |

```powershell
$env:SUPABASE_URL = "https://<ref>.supabase.co"
$env:SUPABASE_SECRET_KEY = "<secret key>"
dotnet run --project src/CertDownloader.Sync -- sync microsoft --dry-run
```

### Secret key and publishable key

- The Secret_Key bypasses Row Level Security and can read and write every row. Only `sync` uses it. Keep it out of shell history, scripts, CI logs and client-side code.
- The Publishable_Key is subject to Row Level Security and is safe to expose. `linkedin-sync` uses it to read rows.

Access depends on the Row Level Security policies set by the component that manages the table. Do not store data in this table that you do not want readable by anyone who has the publishable key.

### Table columns

Each manifest entry maps to one row. A row is matched by `source` and `source_certification_id`, which are unique together. `source` is the provider mapped to a label (`microsoft` becomes `Azure`; other providers keep their name). For Microsoft, `source_certification_id` is the Credential ID shown on the certification page. When a manifest entry has none, `CertificationId` is used instead.

| Column | Type | Source |
|---|---|---|
| `source` | text | Provider mapped to a source label (`microsoft` is `Azure`). |
| `source_certification_id` | text | Manifest `SourceCertificationId` (Microsoft Credential ID). |
| `name` | text | Certification title. |
| `link` | text | Manifest share link. |
| `achieved_date` | date | Manifest `StartDate`. |
| `expiration` | date | Manifest `ExpirationDate`. |

A row is updated when `name` differs, or when the manifest has a link or date that differs from the stored one. A value missing from the manifest never clears the stored value. Sync writes no other columns.

### Sync exit codes

| Code | Meaning |
|---|---|
| 0 | Success, or the manifest has no entries |
| 1 | One or more entries failed to sync. The failed keys and messages are printed. |
| 3 | Configuration error: missing manifest, invalid manifest JSON, missing or invalid settings, duplicate sync key, or authentication failure (HTTP 401 or 403) |
| 130 | Cancelled with Ctrl+C |

## Output layout and manifest

```
output/
  microsoft/
    manifest.json
    <title>-<id>-<hash>/<title>.pdf
    _diagnostics/        screenshots and HTML saved when a selector fails
```

Each certification gets its own folder. File names are sanitized, and the folder name includes a hash of the certification id, so identical titles do not collide.

`manifest.json` has one entry per downloaded certification: id, title, relative PDF path, SHA-256, share link, download time, and the optional `StartDate` and `ExpirationDate`. Both dates are written as `yyyy-MM-dd`, or `null` when unknown. Many certifications never expire, so `ExpirationDate` is often `null`. Manifests written before these fields existed still load, with both dates empty. Existing entries get dates only through new downloads or `download --force`; entries skipped by a normal `download` are left unchanged. The manifest is written atomically. Downloads that are not valid PDFs are deleted and reported as failures, with no manifest entry.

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

## Credly sync
`src/CertDownloader.Credly` pulls your public Credly badges and syncs them to the same Supabase `certifications` table as `CertDownloader.Sync`, with `source = 'Credly'`. Only badges with `type_category = Certification` that have not expired are kept. Existing rows are matched on `(source, source_certification_id)`.

```powershell
dotnet run --project src/CertDownloader.Credly -- --user <credly-username> [--dry-run]
```

It reads `SUPABASE_URL` and `SUPABASE_SECRET_KEY` (and optionally `SUPABASE_TABLE`) from the environment. `--user` can be replaced by `CREDLY_USERNAME`.

The workflow `.github/workflows/credly-sync.yml` runs it daily at 02:00 UTC and on demand (with an optional dry run). Set the repository secrets `SUPABASE_URL` and `SUPABASE_SECRET_KEY` and the repository variable `CREDLY_USERNAME`.
