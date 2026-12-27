# Design Document

## Overview

This feature adds two optional calendar dates, `StartDate` and `ExpirationDate`, to each manifest entry, fills them during `download`, and synchronizes them to Back4App as `startDate` and `expirationDate`.

Key decisions:

- **Optional trailing parameters.** `ManifestEntry` and `DownloadedEvidence` get new optional trailing record parameters that default to `null`. Existing positional constructor calls (about 25 in tests and production) keep compiling, and `System.Text.Json` fills missing properties of old manifests with the default `null`.
- **`DateOnly?` as the model type.** The values are calendar dates with no time of day. `System.Text.Json` (.NET 7 and later) writes `DateOnly` as `yyyy-MM-dd`, which matches Requirement 1.3 and 1.4 without a custom converter.
- **No change to `Certification`.** It already carries `EarnedOn` from the list page, which serves as the start date fallback.
- **Read dates before printing.** `PrintCertificateCanvasToPdfAsync` mutates the DOM and the page is reloaded afterwards. Dates are read right after navigation, before any mutation.
- **Selectors default to empty.** The Detail_Page markup for dates has not been observed (the existing `date` selector is also empty). The new selectors `startDate` and `expirationDate` ship empty and are filled through `certdownloader.json`, as the existing code does for unobserved elements.
- **Parse Date at 00:00:00.000 UTC.** Back4App has a native Date type and the existing `downloadedAt` already uses it. The calendar date is recovered from the UTC instant, so a date round trip does not shift across time zones.
- **No backfill.** Skipped entries keep their current content (per user decision). Dates arrive through new downloads or `download --force`.
- **Null handling mirrors `shareLink`.** Omit on create, `{"__op":"Delete"}` on update, absent equals null when comparing.

## Architecture

```mermaid
flowchart LR
    Page[Detail_Page] -->|read before print| Prov[MicrosoftProvider]
    List[Certification list EarnedOn] --> Orch
    Prov -->|DownloadedEvidence with dates| Orch[DownloadOrchestrator]
    Orch -->|ManifestEntry with dates| Store[ManifestStore]
    Store --> M[(manifest.json)]
    M --> Sync[SyncRunner]
    Sync --> Plan[SyncPlanner]
    Plan --> Map[RecordMapper]
    Map --> B4A[(Back4App Certification)]
    B4A -->|FromJson| Plan
```

## Components and Interfaces

### CertDownloader.Core

`Manifest.cs`:

```csharp
public sealed record ManifestEntry(
    string CertificationId, string Title, string RelativePdfPath, string Sha256,
    string? ShareLink, DateTimeOffset DownloadedAt,
    DateOnly? StartDate = null, DateOnly? ExpirationDate = null);
```

`DownloadedEvidence.cs`:

```csharp
public sealed record DownloadedEvidence(
    string PdfPath, string? ShareLink,
    DateOnly? StartDate = null, DateOnly? ExpirationDate = null);
```

`DownloadOrchestrator.DownloadOneAsync` builds the entry with
`StartDate = evidence.StartDate ?? cert.EarnedOn` and `ExpirationDate = evidence.ExpirationDate`.

`ManifestStore` needs no code change. Serialization uses the existing `JsonSerializerOptions { WriteIndented = true }`, which writes `null` for absent dates and `yyyy-MM-dd` for present ones. A test pins this behavior so a future change to ignore-null options is caught.

### CertDownloader.Providers.Microsoft

`MicrosoftSelectors`: add names `StartDate = "startDate"` and `ExpirationDate = "expirationDate"`, empty defaults, and properties `StartDate` and `ExpirationDate`. Selectors are CSS or Playwright selector strings, evaluated against the Detail_Page.

`MicrosoftProvider.Download.cs`:

```csharp
internal static DateOnly? ResolveStartDate(DateOnly? fromPage, DateOnly? earnedOn) => fromPage ?? earnedOn;

private static async Task<DateOnly?> ReadDateAsync(IPage page, string selector, float timeoutMs);
```

`ReadDateAsync` returns `null` when the selector is blank, when no element matches within a short timeout (at most 3 seconds, so an unobserved selector never slows a download noticeably), when the text is not a recognized date, or when any `PlaywrightException` or `TimeoutException` occurs. It parses with the existing `MicrosoftListParser.ParseDate`, which already strips labels such as `Expires on:` and accepts ISO and English formats. `DownloadAsync` calls it for both selectors after navigation and before the print step, and returns them in `DownloadedEvidence`.

A cancellation (`OperationCanceledException`) is not swallowed.

### CertDownloader.Sync

`SyncPlanning.cs`:

```csharp
public sealed record RemoteRecord(
    string ObjectId, string SyncKey, string Title, string RelativePdfPath, string Sha256,
    string? ShareLink, DateTimeOffset DownloadedAt,
    DateOnly? StartDate = null, DateOnly? ExpirationDate = null);
```

`SyncPlanner.IsSame` additionally compares `entry.StartDate == record.StartDate && entry.ExpirationDate == record.ExpirationDate`. `DateOnly?` equality already treats two `null` values as equal.

`RecordMapper`:

- `ToCreatePayload`: add `startDate` and `expirationDate` as Parse Date objects only when present.
- `ToUpdatePayload`: for each date, a Parse Date object when present, otherwise `{"__op":"Delete"}`.
- `FromJson`: read both fields with a lenient reader that returns `null` for a missing key, JSON null, or an unparsable value, and otherwise the UTC calendar date of the `iso` string (object form or plain string, like `downloadedAt`).
- New helpers `ToParseDate(DateOnly)` and `ReadDateOnly(JsonNode?)`.

`Back4AppClient`, `SyncRunner`, `Batcher` and `SyncReporter` need no change.

### Documentation

README: manifest fields, selector override keys, Back4App fields, and the "new downloads or `--force`" note. Back4App creates new columns on first write unless the class schema is locked. The README tells users with a locked schema to add two Date columns.

## Data Models

Manifest entry (new fields at the end):

```json
{
  "CertificationId": "azure-fundamentals",
  "Title": "Microsoft Certified: Azure Fundamentals",
  "RelativePdfPath": "microsoft/.../Microsoft Certified_ Azure Fundamentals.pdf",
  "Sha256": "...",
  "ShareLink": "https://...",
  "DownloadedAt": "2026-12-26T12:48:35.8923917+00:00",
  "StartDate": "2023-03-05",
  "ExpirationDate": null
}
```

Back4App `Certification` class additions:

| Field | Parse type | When present |
| --- | --- | --- |
| `startDate` | Date | Manifest entry has a start date. Value is 00:00:00.000 UTC of that date. |
| `expirationDate` | Date | Manifest entry has an expiration date. Value is 00:00:00.000 UTC of that date. |

Date mapping: `DateOnly d` maps to `{"__type":"Date","iso":"yyyy-MM-ddT00:00:00.000Z"}`. Reading takes the UTC date part of the parsed instant.

## Error Handling

| Situation | Behavior |
| --- | --- |
| Date selector empty, no match, or unrecognized text | Date is `null`; download succeeds (2.5, 2.6, 3.5). |
| Playwright error or timeout while reading a date | Swallowed in `ReadDateAsync`; date is `null`; download continues (2.7). |
| Cancellation while reading a date | Propagates. |
| Old manifest without the new fields | Loads with `null` dates (1.7). |
| Remote record without date fields, or with null or an invalid value | Read as absent (4.10). A malformed date does not fail the sync run. |
| Back4App rejects the new field (locked schema) | Existing batch error handling records a failure per entry and exits with code 1. |

## Testing Strategy

Property-based tests use FsCheck with xUnit, which the test project already uses, at `MaxTest = 100` or more. Each test carries a comment `// Feature: certification-validity-dates, Property N` and the `**Validates**` reference.

Example and integration tests (not property-based):

- Legacy manifest JSON without the fields loads with `null` dates (1.7, 1.9).
- Provider date reading against fixture HTML with a fake or real Playwright page: selector match, no match, blank selector, throwing page (2.1, 2.2, 2.7). Live Microsoft pages are not tested.
- Selector override and empty defaults (2.8, 2.9).
- Orchestrator: skip keeps entry unchanged, `--force` replaces dates (3.3, 3.4).
- Planner edge case: legacy entry against legacy remote is unchanged (5.6).
- README contains the documented keys (6.1 to 6.4): manual review.

Property tests use the existing generators (`ManifestStoreProperties`, `FakeBack4AppClient`), extended with a `DateOnly?` generator.

## Correctness Properties

A property is a statement that holds for every valid input. Each property below maps to one property test.

### Property 1: Manifest save and load round trip preserves dates

*For any* manifest whose entries have arbitrary optional start and expiration dates, saving it with `ManifestStore.Save` and loading it with `ManifestStore.Load` yields an equal manifest.

**Validates: Requirements 1.8, 1.9**

### Property 2: Serialized dates have a fixed shape

*For any* manifest entry, the saved JSON has a `StartDate` property that is the string `yyyy-MM-dd` of the start date when present and JSON `null` otherwise, and an `ExpirationDate` property with the same rule.

**Validates: Requirements 1.3, 1.4, 1.5, 1.6**

### Property 3: Supported date text parses to the same date

*For any* calendar date, any supported format (ISO, `MMMM d, yyyy`, `MMM d, yyyy`, `d MMMM yyyy`, `d MMM yyyy`, `M/d/yyyy`), and any optional label prefix such as `Expires on:` or `Issued:`, `MicrosoftListParser.ParseDate` returns that date.

**Validates: Requirements 2.3**

### Property 4: Unrecognized date text yields no date

*For any* string that is blank or contains no recognizable date, `MicrosoftListParser.ParseDate` returns `null` and does not throw.

**Validates: Requirements 2.6**

### Property 5: Start date resolution prefers the page value

*For any* pair of optional dates (page value, list `EarnedOn`), `ResolveStartDate` returns the page value when present, otherwise `EarnedOn`, and `null` only when both are absent.

**Validates: Requirements 2.4, 2.5**

### Property 6: Orchestrator stores the reported dates

*For any* certification with an optional `EarnedOn` and any evidence with optional start and expiration dates, a successful download produces a manifest entry whose `StartDate` is the evidence start date or else `EarnedOn`, whose `ExpirationDate` is the evidence expiration date, and the download counts as downloaded, not failed.

**Validates: Requirements 3.1, 3.2, 3.5**

### Property 7: Create payload carries present dates only

*For any* manifest entry, `ToCreatePayload` contains `startDate` as a Parse Date at 00:00:00.000 UTC of the start date if and only if the entry has a start date, and likewise `expirationDate` for the expiration date.

**Validates: Requirements 4.1, 4.2, 4.3, 4.4, 4.5**

### Property 8: Update payload sets or deletes each date

*For any* manifest entry, `ToUpdatePayload` sets `startDate` to the Parse Date of the start date when present and to `{"__op":"Delete"}` otherwise, and applies the same rule to `expirationDate`.

**Validates: Requirements 4.6, 4.7, 4.8**

### Property 9: Mapping round trip preserves dates

*For any* manifest entry, converting it with `ToCreatePayload`, adding an `objectId`, and reading it back with `FromJson` yields a remote record with the same `StartDate` and `ExpirationDate`. A record whose date fields are missing, null or unparsable reads as absent dates.

**Validates: Requirements 4.9, 4.10**

### Property 10: Planner classification accounts for both dates

*For any* manifest entry and remote record with the same sync key, the planner returns an unchanged action if and only if title, path, hash, share link, download time and both dates are equal (absent equals absent), and an update action otherwise.

**Validates: Requirements 5.1, 5.2, 5.3, 5.4, 5.6**

### Property 11: Sync is idempotent with dates

*For any* manifest with arbitrary optional dates and any initial remote state, after one sync run without failures a second run against the same manifest reports zero create and zero update actions.

**Validates: Requirements 5.5**
