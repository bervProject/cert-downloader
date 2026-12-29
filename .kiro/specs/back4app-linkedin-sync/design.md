# Design Document

## Overview

The `linkedin-sync <provider>` command is a second command of the existing `CertDownloader.Sync` console project. It reads the provider's certification records from Supabase (read only, publishable key only), compares each record with a local ledger of what was last written to LinkedIn, and drives a visible Playwright browser to add missing certifications and to edit changed ones.

Key decisions:

- **Pure core, thin browser adapter.** Planning, change detection, form-value mapping, matching, ledger handling, pacing and failure policy are pure or file-based code with no Playwright reference. A single interface, `ILinkedInSession`, hides the browser. Property-based tests run against a fake session. The Playwright adapter is verified by a manual smoke run.
- **Ledger snapshot decides changes.** Changes are detected by comparing Supabase values with the `Synced_Snapshot` in the local ledger, not by reading LinkedIn. This keeps the diff deterministic and testable. LinkedIn is read only to find an existing entry (adoption and edit lookup).
- **Month-and-year granularity.** LinkedIn stores no day, so the snapshot stores `yyyy-MM`. A change of day inside the same month is not a change.
- **Absent never clears.** A field that is absent in Supabase is never reported as changed and never cleared on LinkedIn. This mirrors the existing Supabase sync rule.
- **Read-only Supabase access.** A new `SupabaseSettings.FromEnvironmentReadOnly` requires `SUPABASE_URL` and `SUPABASE_PUBLISHABLE_KEY`, and never reads `SUPABASE_SECRET_KEY`, even when it is set. `SupabaseClient.GetByProviderAsync` is reused unchanged and sends only GET requests. The `sync` command keeps `SupabaseSettings.FromEnvironment`.
- **Source label.** `CertDownloader.Sync` stores `Source = "Azure"` for the `microsoft` provider (`SourceMap`). The default issuer mapping is therefore `Azure` to `Microsoft`.
- **Playwright dependency.** `Microsoft.Playwright` is added to `CertDownloader.Sync`. The previous Sync design avoided it, but requirement 12.1 places the command in this project, and the Playwright browsers are already installed for the downloader. The alternative, a separate project that references Sync, would need the session interface moved out of Sync and adds a project for one adapter.
- **Fragile UI isolated.** All LinkedIn page addresses and locators live in one class, `LinkedInSelectors`, using role and label locators. The first implementation task is a spike that confirms the Add_Form, Edit_Form and entry list on a real profile.
- **No delete capability.** `ILinkedInSession` has no delete or navigation method. The tool cannot delete entries or reach other pages by construction.

## Architecture

```mermaid
flowchart TD
    CLI[Program.cs linkedin-sync] --> Cmd[LinkedInSyncCommand]
    Cmd --> Env[SupabaseSettings.FromEnvironmentReadOnly]
    Cmd --> B4A[SupabaseClient.GetByProviderAsync]
    Cmd --> Map[IssuerMap]
    Cmd --> Led[LedgerStore]
    B4A --> Plan[LinkedInPlanner]
    Map --> Plan
    Led --> Plan
    Plan -->|dry-run| Rep[Reporter]
    Plan --> Run[LinkedInSyncRunner]
    Run --> Sess[ILinkedInSession]
    Sess --> PW[PlaywrightLinkedInSession]
    PW --> LI[(LinkedIn)]
    Run --> Led
    Run --> Pace[Pacer]
    Run --> Rep
```

Run sequence for a non-dry run:

```mermaid
sequenceDiagram
    participant U as User
    participant C as Command
    participant B as Supabase
    participant R as Runner
    participant S as Session
    U->>C: linkedin-sync microsoft
    C->>C: load settings, issuer map, ledger
    C->>B: GET records (REST key)
    C->>C: plan adds, updates, unchanged
    alt nothing to write
        C-->>U: report, exit 0
    else writes planned
        C->>S: open visible browser, ensure login
        S-->>U: log in manually if needed
        R->>S: read profile entries
        loop each planned record
            R->>S: adopt, add or edit
            R->>R: save ledger entry
            R->>R: pacing delay
        end
        C-->>U: report, exit code
    end
```

## Components and Interfaces

All types are in namespace `CertDownloader.Sync.LinkedIn` inside `src/CertDownloader.Sync/LinkedIn/`.

### Data types

```csharp
public readonly record struct YearMonth(int Year, int Month);          // serialized "yyyy-MM"

public sealed record CertSnapshot(
    string Name, string Issuer,
    YearMonth? Issued, YearMonth? Expires, string? Url);

[Flags] public enum Field { None = 0, Name = 1, Issued = 2, Expires = 4, Url = 8 }
```

`Issuer` is part of the snapshot for locating the profile entry. It is not diffed: a change of the issuer mapping does not edit existing entries.

### Pure functions

```csharp
public static class SnapshotBuilder
{
    // Source is the part of RemoteRecord.SyncKey before the first colon.
    public static CertSnapshot From(RemoteRecord record, string issuer);
}

public static class ChangeDetector
{
    // A field is changed iff the new value is present and differs from the old value.
    public static Field Diff(CertSnapshot? synced, CertSnapshot current);
}

public abstract record PlanItem(string SyncKey, CertSnapshot Current);
public sealed record AddCandidate(string SyncKey, CertSnapshot Current) : PlanItem(SyncKey, Current);
public sealed record UpdateItem(string SyncKey, CertSnapshot Current, CertSnapshot Synced, Field Changed) : PlanItem(SyncKey, Current);
public sealed record UnchangedItem(string SyncKey, CertSnapshot Current) : PlanItem(SyncKey, Current);
public sealed record UnmappedItem(string SyncKey, string Source);

public sealed record LinkedInPlan(IReadOnlyList<PlanItem> Items);

public static class LinkedInPlanner
{
    public static LinkedInPlan Plan(
        IReadOnlyList<RemoteRecord> records, SyncLedger ledger,
        IssuerMap issuers, IReadOnlySet<string> forced);
}

public static class FormValues
{
    // Pure mapping used for typing into the Add_Form.
    public static AddFormValues ForAdd(CertSnapshot s);          // Name, Issuer, Issued, Expires, NoExpiry, Url
    public static EditPlan ForEdit(CertSnapshot current, Field changed);
}

public static class EntryMatcher
{
    // Case-insensitive, whitespace-collapsed match on name and issuer.
    public static ProfileEntry? Find(IEnumerable<ProfileEntry> entries, string name, string issuer);
}

public static class PlanLimiter
{
    // Keeps at most `limit` write operations; adoptions are not counted.
    public static int WriteBudget(int? limit);
}

public static class UrlGuard
{
    // True only for https://www.linkedin.com/ URLs of the own profile, its certification pages and forms,
    // and the login and checkpoint pages needed to authenticate.
    public static bool IsAllowed(Uri url);
}

public sealed class IssuerMap
{
    public static IssuerMap Default { get; }                       // { "Azure": "Microsoft" }
    public static IssuerMap Load(string path);                     // throws SyncConfigurationException
    public string? Lookup(string source);
}
```

Planner rules, evaluated per record in this order:

1. The Source has no issuer mapping: `UnmappedItem`. It is reported as failed with "no issuing organization mapped".
2. The Sync_Key is in `forced`: `UpdateItem` with `Changed = Name | Issued | Expires | Url`, or `AddCandidate` when it is not in the ledger.
3. The Sync_Key is not in the ledger: `AddCandidate`.
4. `ChangeDetector.Diff(ledger snapshot, current) != None`: `UpdateItem`.
5. Otherwise: `UnchangedItem`.

### Ledger

```csharp
public sealed record LedgerEntry(CertSnapshot Snapshot, DateTimeOffset SyncedAt);

public sealed class SyncLedger
{
    public IReadOnlyDictionary<string, LedgerEntry> Entries { get; }
    public SyncLedger With(string syncKey, LedgerEntry entry);     // immutable update
}

public sealed class LedgerStore
{
    public SyncLedger Load(string path);                           // missing file => empty; bad JSON => LedgerFormatException
    public void Save(string path, SyncLedger ledger);              // temp file in same directory, then File.Move(overwrite: true)
}
```

The default path is `%LOCALAPPDATA%\CertDownloader\linkedin-ledger.json`, overridable with `--ledger`. The file format is:

```json
{
  "version": 1,
  "entries": {
    "Azure:azure-fundamentals-e0bf": {
      "snapshot": { "name": "...", "issuer": "Microsoft", "issued": "2024-05", "expires": "2025-05", "url": "https://..." },
      "syncedAt": "2026-12-27T10:00:00Z"
    }
  }
}
```

### Browser session

```csharp
public sealed record ProfileEntry(string Name, string Issuer, YearMonth? Issued, YearMonth? Expires, string? Url);

public interface ILinkedInSession : IAsyncDisposable
{
    Task EnsureLoggedInAsync(TimeSpan timeout, CancellationToken ct);       // pauses for manual login or challenge
    Task<IReadOnlyList<ProfileEntry>> ReadEntriesAsync(CancellationToken ct);
    Task<WriteOutcome> AddAsync(AddFormValues values, CancellationToken ct);
    Task<WriteOutcome> EditAsync(ProfileEntry target, EditPlan plan, CancellationToken ct);
}

public abstract record WriteOutcome;
public sealed record Saved(ProfileEntry Result) : WriteOutcome;           // LinkedIn confirmed the saved entry
public sealed record Failed(string Reason) : WriteOutcome;                // form closed without saving
public sealed record EntryNotFound() : WriteOutcome;
public sealed record RateLimited() : WriteOutcome;                        // "unusual activity" or rate-limit warning
```

`PlaywrightLinkedInSession` implements the interface with:

- `Playwright.Chromium.LaunchPersistentContextAsync(profileDir, new() { Headless = false })`. The profile directory is `%LOCALAPPDATA%\CertDownloader\linkedin-profile`.
- A default timeout of 30 000 ms on every locator. On a timeout it saves a full-page screenshot to the output directory and returns `Failed`.
- A route handler that aborts any navigation or request document whose URL fails `UrlGuard.IsAllowed`.
- Login detection by the presence of the signed-in navigation bar. Pages whose URL path contains `/login`, `/checkpoint` or `/authwall` mean "wait for the user". The wait polls every 2 seconds up to the timeout (5 minutes).
- The issuer field: type the organization, pick the suggestion with an exact name match, and otherwise leave the typed text as free text.
- The "does not expire" checkbox is set to match the plan, and the month and year are chosen through the form's drop-downs.

`LinkedInSelectors` holds the page addresses and locators for the entry list, Add_Form and Edit_Form. This is the only file that changes when LinkedIn changes its UI.

### Runner

```csharp
public sealed class LinkedInSyncRunner(
    ILinkedInSession session, LedgerStore store, string ledgerPath,
    Func<DateTimeOffset> clock, Func<TimeSpan, CancellationToken, Task> delay)
{
    public Task<RunReport> RunAsync(LinkedInPlan plan, SyncLedger ledger, int? limit, CancellationToken ct);
}

public sealed record RunReport(
    int Added, int Updated, int Adopted, int Unchanged, IReadOnlyList<FailedItem> Failed, bool Aborted);
public sealed record FailedItem(string SyncKey, string Reason);
```

Runner algorithm:

1. Report `UnmappedItem`s as failed. Count `UnchangedItem`s.
2. If there are no `AddCandidate` or `UpdateItem`, return without opening the session.
3. Print the terms-of-service notice, then `session.EnsureLoggedInAsync`, then `session.ReadEntriesAsync`.
4. For each item in plan order, while the write budget remains and no abort condition holds:
   - `AddCandidate`: `EntryMatcher.Find` on the current name and issuer. On a match, adopt: store a snapshot built from the matching entry, then re-diff the current record against it and continue as an `UpdateItem` when `Diff != None`. Otherwise call `AddAsync` (one write).
   - `UpdateItem`: find the entry by the **ledger snapshot's** name and issuer. If it is not found, record `Failed("profile entry not found")` and do not add. Otherwise call `EditAsync` with `FormValues.ForEdit(current, changed)` (one write).
   - On `Saved`: replace the ledger entry with the snapshot built from the saved result and `clock()`, call `store.Save`, reset the consecutive-failure counter.
   - On `Failed` or `EntryNotFound`: record the failure, leave the ledger entry as it was, increment the consecutive-failure counter. Three in a row aborts the run.
   - On `RateLimited`: abort the run at once.
   - After each write that is followed by another write, `await delay(Pacing, ct)` with `Pacing = 5 s`. Adoptions are not writes and cause no delay.
5. Cancellation: `OperationCanceledException` propagates after the last `store.Save`. The command disposes the session, which closes the browser.

The saved snapshot stores what LinkedIn confirmed, which equals the written values. Because the diff compares month and year, a confirmed result always produces an empty diff against the same Supabase record, which makes a second run idempotent.

### Command

`LinkedInSyncCommand.RunAsync` mirrors `SyncCommand.RunAsync`: it validates configuration first (read-only settings, issuer map, ledger parse), then fetches records, plans, and either reports (dry run) or runs. It reuses `SyncExitCodes` (0 success, 1 failures, 3 configuration, 130 cancelled) and the existing secret redaction. Options on `linkedin-sync`:

| Option | Meaning |
|---|---|
| `<provider>` | Required. Provider name, for example `microsoft`. |
| `--dry-run` | Print the plan only. |
| `--ledger <path>` | Ledger file. |
| `--issuer-map <path>` | JSON file `{ "<Source>": "<Issuer>" }`. |
| `--force <Sync_Key>` | Repeatable. Rewrite all synced fields of that record. |
| `--limit <n>` | Maximum number of LinkedIn write operations. |
| `--output <dir>` | Directory for failure screenshots (default: `outputDirectory`). |

A permission error from Supabase (`BackendAuthenticationException`, HTTP 401 or 403) prints that the table needs a select policy for the `anon` role and exits with code 3 before the browser opens.

## Data Models

- `RemoteRecord` (existing): `Id`, `SyncKey`, `Name`, `Link`, `AchievedDate`, `Expiration`.
- `CertSnapshot`, `YearMonth`, `Field` as above. `YearMonth` is built from a `DateOnly` using its UTC calendar date as stored by `RecordMapper`.
- `AddFormValues`: `Name`, `Issuer`, `Issued`, `Expires`, `NoExpiry` (`true` iff `Expires` is null), `Url`.
- `EditPlan`: the set of `Field`s to change with their new values, plus `NoExpiry = false` when `Expires` is in the set.
- Issuer map file: a JSON object of string to string.

## Error Handling

| Condition | Behavior | Exit code |
|---|---|---|
| Missing `SUPABASE_URL` or `SUPABASE_PUBLISHABLE_KEY`, bad URL | Name the variable, no browser | 3 |
| `SUPABASE_SECRET_KEY` set | Ignored, never sent | n/a |
| Supabase 401 or 403 | Message that the table needs a select policy for the `anon` role | 3 |
| Supabase transient failure after retries | Message, no browser | 1 |
| Ledger file unparsable | Print path, file untouched | 3 |
| Issuer map unreadable | Print path | 3 |
| Login not completed in 5 minutes | Close browser | 1 |
| Challenge shown | Wait for the user | n/a |
| Element timeout (30 s) | Screenshot, record failed, continue | 1 at end |
| Three consecutive failures | Abort run | 1 |
| Rate-limit or "unusual activity" warning | Abort run | 1 |
| Unmapped source | Record failed, no form opened | 1 at end |
| Ctrl+C | Keep saved ledger entries, close browser | 130 |

Secrets are redacted from every message with the existing redaction code. The LinkedIn password is never requested.

## Testing Strategy

Property-based tests use FsCheck.Xunit 3.6.0 (already referenced by the test project) with at least 100 iterations (`MaxTest = 100`). Each test carries the tag comment `// Feature: back4app-linkedin-sync, Property N: <title>`. Pure code is tested against generated `RemoteRecord`s, snapshots and ledgers. Runner tests use a `FakeLinkedInSession` that records every call, scripts outcomes, and tracks whether a form is open.

| Area | Strategy |
|---|---|
| Planner, diff, form values, matcher, ledger, runner policy, pacing, URL guard, issuer map, redaction, dry-run output | Property-based tests (Properties 1 to 18) |
| Settings errors, ordering "no browser before configuration succeeds", unparsable ledger, issuer-map errors, usage text, login wait and timeout, challenge pause, free-text issuer fallback, entry-not-found, ToS notice order, Ctrl+C, sequential writes | Example tests with fakes |
| Existing `sync` command | Existing tests remain unchanged and must pass |
| Playwright adapter: visible window, login, add form, edit form, save confirmation, 30 s timeout screenshot | Manual smoke test on the user's own profile with one certification, because it needs a real LinkedIn session and cannot run in CI |
| README | Reviewed manually |

Requirement coverage: 1.1 to 1.9 (example tests, Properties 16 and 17), 2.1 to 2.9 (Properties 1, 3, 4, 5, ledger examples), 3.1 to 3.6 (Property 2), 4.1 to 4.5 (Property 18, examples), 5.1 to 5.7 (examples, manual smoke), 6.1 to 6.12 (Properties 6, 8, 9, examples, manual smoke), 7.1 to 7.9 (Properties 7, 8, 9, examples, manual smoke), 8.1 to 8.7 (Properties 9, 10, examples), 9.1 to 9.7 (Properties 9, 11, 12, examples, manual smoke), 10.1 to 10.6 (Properties 13, 14, examples), 11.1 to 11.4 (Property 15, examples), 12.1 to 12.4 (examples, README review).

## Correctness Properties

A property is a statement that holds for all valid inputs. Each is implemented by one property-based test.

### Property 1: Planner classifies every record exactly once

*For any* list of Supabase records with distinct Sync_Keys, any ledger and any issuer map, the plan has exactly one item per record, and the item is `UnmappedItem` iff the Source has no mapping, otherwise `AddCandidate` iff the Sync_Key is not in the ledger, otherwise `UpdateItem` iff `Diff` is not `None`, otherwise `UnchangedItem`. `UpdateItem`s exist only for Sync_Keys in the ledger, and each Sync_Key is `Source:SourceCertificationId` of its record.

**Validates: Requirements 2.1, 2.2, 2.3, 2.4, 2.5, 7.8, 11.3**

### Property 2: Diff reports exactly the present fields that differ by month and year

*For any* synced snapshot (or none) and any current snapshot, `Diff` contains `Name` iff the names differ, and contains `Issued`, `Expires` or `Url` iff the current value is present and differs from the synced value (compared by year and month for dates). A current value that is absent is never reported. Changing only the day of a date within the same month never changes the result. When the synced snapshot is none, every present field is reported.

**Validates: Requirements 3.1, 3.2, 3.3, 3.4, 3.5, 3.6**

### Property 3: A fully successful run leaves nothing to do

*For any* list of records, ledger and issuer map, when the runner processes the plan and every write returns `Saved` with the written values, planning again with the resulting ledger yields only `UnchangedItem`s.

**Validates: Requirements 2.7, 8.1, 8.2**

### Property 4: Force always rewrites the named record

*For any* plan inputs and any Sync_Key that is among the mapped records, adding that key to `forced` makes its item an `UpdateItem` with all four fields changed when it is in the ledger, or an `AddCandidate` when it is not, and leaves every other item unchanged.

**Validates: Requirements 2.8**

### Property 5: The limit bounds the write operations

*For any* plan, any starting profile entries and any non-negative `limit`, the number of `AddAsync` plus `EditAsync` calls is at most `limit`, and equals `min(limit, writes needed)` when no failure occurs.

**Validates: Requirements 2.9**

### Property 6: Add form values mirror the record

*For any* snapshot, `ForAdd` returns the name, issuer and URL unchanged, the issue and expiration month and year of the snapshot when present, and `NoExpiry = true` iff `Expires` is absent.

**Validates: Requirements 6.4, 6.5, 6.6, 6.7, 6.8, 6.9**

### Property 7: Edit plan touches only changed fields

*For any* current snapshot and any `Field` set, `ForEdit` contains exactly the values of the fields in the set, contains no other field, and sets `NoExpiry = false` iff `Expires` is in the set.

**Validates: Requirements 7.3**

### Property 8: Entry matching ignores case and spacing only

*For any* list of profile entries, name and issuer, `EntryMatcher.Find` returns an entry iff some entry has equal name and issuer after case folding and whitespace collapsing. When it returns null for an `AddCandidate`, the runner calls `AddAsync`, and when it returns an entry, the runner adopts and does not call `AddAsync`. An `UpdateItem` is located by the name and issuer of the ledger snapshot, not the current record.

**Validates: Requirements 6.2, 6.3, 6.12, 7.1**

### Property 9: The ledger reflects exactly the successful writes

*For any* plan and any scripted sequence of outcomes (`Saved`, `Failed`, `EntryNotFound`) that does not trigger an abort, after the run each Sync_Key whose write was `Saved` has a ledger entry equal to the saved snapshot, each Sync_Key whose write failed has the same ledger entry as before (or none), and every item of the plan was attempted. An `UpdateItem` whose entry is not found never calls `AddAsync`.

**Validates: Requirements 6.12, 7.6, 8.1, 8.2, 8.3, 8.4, 9.1**

### Property 10: Ledger serialization round-trips

*For any* ledger, `Save` followed by `Load` returns an equal ledger, and the saved file is valid JSON.

**Validates: Requirements 8.5, 2.5**

### Property 11: Three consecutive failures abort the run

*For any* scripted sequence of write outcomes, the runner stops immediately after the first occurrence of three consecutive non-`Saved` outcomes, and not before. A `RateLimited` outcome stops the run at that item. No further write is attempted after a stop.

**Validates: Requirements 9.3, 9.4**

### Property 12: Report counts and exit code agree with the outcomes

*For any* run, `Added + Updated + Adopted + Unchanged + Failed + not attempted` equals the number of records, each count matches the outcomes, and the exit code is 0 iff there are no failed items and the run was not aborted.

**Validates: Requirements 9.5, 9.6, 9.7**

### Property 13: Writes are paced

*For any* plan with `n` write operations, the injected delay function is called with a duration of at least 5 seconds between each pair of consecutive writes, and no delay is requested before the first write or after the last.

**Validates: Requirements 10.1**

### Property 14: URL guard allows only the user's own pages

*For any* URL, `UrlGuard.IsAllowed` is true iff the scheme is https, the host is `www.linkedin.com`, and the path belongs to the allowed set (own profile, certification detail and forms, login and checkpoint pages). Every other URL, including other hosts that merely contain "linkedin.com" in the host or path, is rejected.

**Validates: Requirements 10.4**

### Property 15: Issuer map lookup

*For any* mapping file content with string-to-string entries, `Lookup(source)` returns the listed issuer for each listed source and null for every unlisted source, and the default map returns `Microsoft` for `Azure`.

**Validates: Requirements 11.1, 11.2**

### Property 16: The secret key is never sent

*For any* environment that contains a non-blank `SUPABASE_SECRET_KEY`, the read-only settings carry the value of `SUPABASE_PUBLISHABLE_KEY` as their key, and every HTTP request made by the client built from them has the `apikey` header, never contains the secret key value, and uses the GET method.

**Validates: Requirements 1.5, 1.6, 1.7**

### Property 17: Secrets are redacted from output

*For any* non-empty secret strings (Supabase URL, publishable key) and any message that contains them, the redacted output contains none of them.

**Validates: Requirements 1.9**

### Property 18: Dry-run output describes the plan

*For any* plan, the dry-run output contains for each `AddCandidate` its Sync_Key, name, issuer, dates and URL, for each `UpdateItem` its Sync_Key and each changed field with old and new value, and counts of candidate adds, updates and unchanged records equal to the sizes of those groups.

**Validates: Requirements 4.1, 4.2, 4.3**
