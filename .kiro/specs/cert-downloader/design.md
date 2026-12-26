# Design Document

## Overview

Cert Downloader is a .NET command-line tool that downloads certification evidence (certificate PDFs and shareable links) from sites that require authentication. The first provider is Microsoft Learn. AWS and others are added later as additional providers.

### Key decisions

| Decision | Choice | Reason |
|---|---|---|
| Automation | Playwright for .NET driving Chromium | Handles modern SPA pages, downloads, and persistent sessions. |
| Authentication | Persistent browser profile, interactive headed login once | Microsoft sign-in uses MFA and bot protection. The tool never sees or stores the password. |
| Later runs | Reuse the profile, headless by default | Unattended downloads while the session is valid. |
| Extensibility | `ICertificationProvider` plugin interface | AWS can be added without touching the orchestrator. |
| Idempotence | JSON manifest per provider | Re-runs skip what was already downloaded. |
| CLI | `System.CommandLine` | Standard .NET CLI parsing. |
| Tests | xUnit + FsCheck (property-based) | Pure logic (naming, manifest, orchestration) is tested with generated inputs. |

### Why not the alternatives

- **Replaying HTTP requests with copied cookies:** short-lived tokens and bot checks make this fragile, and it handles secrets in plain text.
- **Headless login automation with stored credentials:** blocked by MFA and a security risk.
- **Attaching to the user's everyday browser over CDP:** works, but ties the tool to the user's browser state. A dedicated profile is cleaner. It stays a possible fallback.

### Page exploration

The Microsoft Learn page structure (certifications list, certificate download button, share dialog) must be confirmed against the live page. Selectors live in a single `MicrosoftSelectors` class and a config override so they are easy to correct. A `explore` command opens the page headed with the Playwright inspector so the selectors can be captured together with the user.

## Architecture

```mermaid
flowchart TD
    CLI[CertDownloader.Cli<br/>login / download / explore / list] --> ORCH[DownloadOrchestrator]
    CLI --> REG[ProviderRegistry]
    REG --> MS[MicrosoftProvider]
    REG -.future.-> AWS[AwsProvider]
    ORCH --> PROV[ICertificationProvider]
    MS --> BS[IBrowserSessionFactory]
    BS --> PW[Playwright persistent context<br/>profile dir per provider]
    ORCH --> NAME[PathBuilder / FileNameSanitizer]
    ORCH --> VAL[PdfValidator]
    ORCH --> MAN[ManifestStore]
    ORCH --> FS[(output/provider/slug/*.pdf)]
    MAN --> MJ[(manifest.json)]
```

### Solution layout

```
cert-downloader/
  CertDownloader.sln
  src/
    CertDownloader.Core/               # abstractions + pure logic (no Playwright)
    CertDownloader.Providers.Microsoft/
    CertDownloader.Cli/
  tests/
    CertDownloader.Tests/
  certdownloader.json                  # settings
  .gitignore                           # excludes profiles/ and output/
```

### Run flow

```mermaid
sequenceDiagram
    actor U as User
    participant C as CLI
    participant O as Orchestrator
    participant P as MicrosoftProvider
    participant B as Browser profile
    U->>C: login microsoft
    C->>P: OpenForLoginAsync (headed)
    P->>B: launch persistent context
    U->>B: sign in (MFA)
    U->>C: press Enter / browser closed
    C-->>U: session saved
    U->>C: download microsoft
    C->>O: RunAsync(provider)
    O->>P: IsAuthenticatedAsync
    alt not signed in
        O-->>C: NeedsLogin (exit code 2)
    else signed in
        O->>P: ListAsync
        loop each certification
            O->>O: skip if in manifest and not --force
            O->>P: DownloadAsync(cert, targetPath)
            O->>O: validate PDF, hash, record manifest
        end
        O-->>C: summary
    end
```

## Components and Interfaces

### Core (`CertDownloader.Core`)

```csharp
public sealed record Certification(
    string Id,              // stable provider id, e.g. credential id / slug
    string Title,
    DateOnly? EarnedOn,
    string? DetailUrl);

public sealed record DownloadedEvidence(
    string PdfPath,
    string? ShareLink);

public interface ICertificationProvider
{
    string Name { get; }                                   // "microsoft"
    Task<bool> IsAuthenticatedAsync(CancellationToken ct);
    Task LoginInteractiveAsync(CancellationToken ct);      // headed, user signs in
    Task<IReadOnlyList<Certification>> ListAsync(CancellationToken ct);
    Task<DownloadedEvidence> DownloadAsync(
        Certification cert, string targetPdfPath, CancellationToken ct);
}

public sealed class ProviderRegistry
{
    public ProviderRegistry(IEnumerable<ICertificationProvider> providers);
    public ICertificationProvider Get(string name);        // throws UnknownProviderException
}

public static class FileNameSanitizer
{
    public static string Sanitize(string title);
}

public static class PathBuilder
{
    // output/<provider>/<sanitized-title>-<shortid>/<sanitized-title>.pdf (relative)
    public static string RelativePdfPath(string provider, Certification cert);
}

public static class PdfValidator
{
    public static bool IsPdf(ReadOnlySpan<byte> content);  // starts with "%PDF-"
}

public sealed class ManifestStore
{
    public Manifest Load(string path);
    public void Save(string path, Manifest manifest);      // atomic write (temp + move)
}

public sealed class DownloadOrchestrator
{
    public Task<RunSummary> RunAsync(
        ICertificationProvider provider, RunOptions options, CancellationToken ct);
}
```

### Microsoft provider

- `MicrosoftProvider` implements `ICertificationProvider`.
- Uses `IBrowserSessionFactory` to open a Chromium persistent context at `%LOCALAPPDATA%\CertDownloader\profiles\microsoft`.
- `IsAuthenticatedAsync`: navigates to the credentials page and checks for a signed-in marker. A redirect to `login.microsoftonline.com` or `login.live.com` means not authenticated.
- `ListAsync`: opens `https://learn.microsoft.com/en-us/users/me/credentials`, waits for the certification cards, and reads id, title, and date.
- `DownloadAsync`: opens the certification detail, uses `page.RunAndWaitForDownloadAsync` on the certificate download control, saves to `targetPdfPath`, then opens the share dialog and reads the shareable link.
- Selectors are in `MicrosoftSelectors` with overrides from config.

### Browser session (`IBrowserSessionFactory`)

Wraps `Playwright.Chromium.LaunchPersistentContextAsync(profileDir, new() { Headless = ... , AcceptDownloads = true })`. Login always uses headed mode. Download uses the configured value, default headless. A `--headed` flag overrides it for troubleshooting.

### CLI commands

| Command | Purpose |
|---|---|
| `login <provider>` | Open headed browser so the user can sign in. |
| `download <provider> [--output <dir>] [--force] [--headed]` | List and download evidence. |
| `list <provider>` | List certifications without downloading. |
| `explore <provider>` | Open the page headed with the Playwright inspector to capture selectors. |

Exit codes: `0` success, `1` one or more certifications failed, `2` login required, `3` configuration or unknown provider error.

### Configuration (`certdownloader.json`)

```json
{
  "outputDirectory": "output",
  "profilesDirectory": null,
  "headless": true,
  "navigationTimeoutSeconds": 60,
  "maxAttempts": 3,
  "providers": {
    "microsoft": {
      "credentialsUrl": "https://learn.microsoft.com/en-us/users/me/credentials",
      "selectors": {}
    }
  }
}
```

`profilesDirectory: null` means `%LOCALAPPDATA%\CertDownloader\profiles`.

## Data Models

```csharp
public sealed record ManifestEntry(
    string CertificationId,
    string Title,
    string RelativePdfPath,
    string Sha256,
    string? ShareLink,
    DateTimeOffset DownloadedAt);

public sealed record Manifest(
    string Provider,
    IReadOnlyList<ManifestEntry> Entries);

public sealed record RunOptions(
    string OutputDirectory, bool Force, int MaxAttempts);

public sealed record RunSummary(
    int Downloaded, int Skipped, IReadOnlyList<FailedItem> Failed, bool NeedsLogin);

public sealed record FailedItem(string CertificationId, string Reason);
```

Manifest is stored at `output/<provider>/manifest.json` as indented JSON via `System.Text.Json`.

## Error Handling

| Situation | Behavior |
|---|---|
| Session missing or expired | Orchestrator returns `NeedsLogin`; CLI prints "run `login <provider>`" and exits `2`. |
| Unknown provider name | `UnknownProviderException`; exit `3` with the list of known providers. |
| Transient failure (timeout, network) | Retry up to `maxAttempts` with exponential backoff. |
| One certification fails after retries | Record in `Failed`, continue with the others, exit `1`. |
| Downloaded file is not a PDF | Delete the file, treat as a failure, do not write a manifest entry. |
| Selector not found | Failure message names the selector and saves a screenshot and HTML snapshot to `output/<provider>/_diagnostics/`. |
| Manifest write | Atomic temp-file then move, so a crash cannot corrupt it. |

Logging never writes cookies, tokens, or page storage. Browser profiles and `output/` are excluded by `.gitignore`.

## Testing Strategy

- **Property-based tests (FsCheck, at least 100 iterations each):** file name sanitizing, path uniqueness, manifest round trip, orchestrator idempotence, failure isolation, PDF validation.
- **Example tests (xUnit):** provider registry lookup, `--force` behavior, configuration loading, needs-login result, path layout, retry behavior with a fake provider.
- **Parsing tests:** Microsoft list/share parsing against saved HTML fixtures once the page has been explored.
- **Integration/manual:** `login`, then `download microsoft` against the real site, because it needs a real account and MFA.
- **Smoke:** `.gitignore` contains the profile and output paths.

## Correctness Properties

### Property 1: Sanitized names are filesystem-safe

*For any* certification title, `FileNameSanitizer.Sanitize` returns a non-empty string that contains no character from `Path.GetInvalidFileNameChars()`, has at most 100 characters, does not end with a space or dot, and is not a Windows reserved device name.

**Validates: Requirements 4.1**

### Property 2: Distinct certifications get distinct paths

*For any* set of certifications with distinct ids for the same provider, including titles that are identical or sanitize to the same value, `PathBuilder.RelativePdfPath` returns pairwise distinct paths.

**Validates: Requirements 4.2**

### Property 3: Manifest round trip

*For any* valid manifest, saving it with `ManifestStore` and loading it back yields a manifest equal to the original.

**Validates: Requirements 5.1**

### Property 4: Re-running is idempotent

*For any* list of certifications returned by a working provider, running the orchestrator twice without `--force` downloads every certification in the first run, downloads none in the second run, and leaves the manifest unchanged.

**Validates: Requirements 5.2**

### Property 5: Failures are isolated

*For any* list of certifications and any subset of them that fail permanently, the orchestrator downloads and records every certification outside the subset, lists exactly the subset in the failed items, and records no manifest entry for a failed certification.

**Validates: Requirements 6.1**

### Property 6: Orchestrator processes each certification once

*For any* list of certifications with distinct ids returned by a provider, a first run with an empty manifest calls `DownloadAsync` exactly once per certification.

**Validates: Requirements 2.1**

### Property 7: PDF validation by signature

*For any* byte sequence, `PdfValidator.IsPdf` returns true if and only if the sequence begins with the bytes `%PDF-`.

**Validates: Requirements 6.3**
