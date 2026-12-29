# Implementation Plan: Supabase to LinkedIn Sync

## Overview

The work is C# on .NET inside `src/CertDownloader.Sync/LinkedIn/`, with tests in `tests/CertDownloader.Tests` (xUnit and FsCheck.Xunit). Pure logic comes first and is tested with property-based tests. The runner is then built against a fake browser session. The Playwright adapter comes last because it depends on the real LinkedIn page structure.

## Tasks

- [ ] 1. Set up the LinkedIn module and core types
  - [ ] 1.1 Add the `Microsoft.Playwright` package to `CertDownloader.Sync.csproj` (same version as `CertDownloader.Providers.Microsoft`), create the `LinkedIn` folder and namespace `CertDownloader.Sync.LinkedIn`, and add `YearMonth` (with `yyyy-MM` conversion from a UTC `DateOnly`), `CertSnapshot`, `Field` flags and `ProfileEntry`
    - _Requirements: 3.1, 12.1_

- [ ] 2. Implement snapshot building, change detection and the issuer map
  - [ ] 2.1 Implement `SnapshotBuilder.From` and `ChangeDetector.Diff` so a field is changed only when the new value is present and differs, with dates compared by year and month
    - _Requirements: 3.1, 3.2, 3.3, 3.4, 3.5, 3.6_
  - [ ]* 2.2 Write property test for change detection
    - **Property 2: Diff reports exactly the present fields that differ by month and year**
    - **Validates: Requirements 3.1, 3.2, 3.3, 3.4, 3.5, 3.6**
  - [ ] 2.3 Implement `IssuerMap` with the default `Azure` to `Microsoft` mapping, `Load(path)` for `--issuer-map` files, and a `SyncConfigurationException` naming the path on read or parse failure
    - _Requirements: 11.1, 11.2, 11.3, 11.4_
  - [ ]* 2.4 Write property test for issuer map lookup
    - **Property 15: Issuer map lookup**
    - **Validates: Requirements 11.1, 11.2**
  - [ ]* 2.5 Write example tests for an unreadable and an unparsable issuer map file
    - _Requirements: 11.4_

- [ ] 3. Implement the planner
  - [ ] 3.1 Implement `PlanItem` types and `LinkedInPlanner.Plan` with the rule order: unmapped, forced, not in ledger, changed, unchanged
    - _Requirements: 2.1, 2.2, 2.3, 2.4, 2.5, 2.8, 7.8, 11.3_
  - [ ]* 3.2 Write property test for planner classification
    - **Property 1: Planner classifies every record exactly once**
    - **Validates: Requirements 2.1, 2.2, 2.3, 2.4, 2.5, 7.8, 11.3**
  - [ ]* 3.3 Write property test for `--force`
    - **Property 4: Force always rewrites the named record**
    - **Validates: Requirements 2.8**

- [ ] 4. Implement the sync ledger
  - [ ] 4.1 Implement `SyncLedger`, `LedgerEntry` and `LedgerStore` with the version 1 JSON format, a missing file read as empty, a `LedgerFormatException` carrying the path on bad JSON, and saving through a temp file in the same directory followed by `File.Move` with overwrite
    - _Requirements: 2.5, 2.6, 8.5, 8.6_
  - [ ]* 4.2 Write property test for ledger round trip
    - **Property 10: Ledger serialization round-trips**
    - **Validates: Requirements 8.5, 2.5**
  - [ ]* 4.3 Write example tests for a corrupt ledger (file bytes unchanged after the failed load), a missing ledger, and the `--ledger` path override
    - _Requirements: 2.6, 8.6_

- [ ] 5. Implement form values, entry matching and the URL guard
  - [ ] 5.1 Implement `FormValues.ForAdd`, `FormValues.ForEdit` and `EntryMatcher.Find` (case-insensitive, whitespace-collapsed match on name and issuer)
    - _Requirements: 6.2, 6.3, 6.4, 6.5, 6.6, 6.7, 6.8, 6.9, 7.1, 7.3, 7.4_
  - [ ]* 5.2 Write property test for add form values
    - **Property 6: Add form values mirror the record**
    - **Validates: Requirements 6.4, 6.5, 6.6, 6.7, 6.8, 6.9**
  - [ ]* 5.3 Write property test for edit plans
    - **Property 7: Edit plan touches only changed fields**
    - **Validates: Requirements 7.3**
  - [ ] 5.4 Implement `UrlGuard.IsAllowed` for https `www.linkedin.com` pages of the own profile, certification pages and forms, and the login and checkpoint pages
    - _Requirements: 10.4_
  - [ ]* 5.5 Write property test for the URL guard
    - **Property 14: URL guard allows only the user's own pages**
    - **Validates: Requirements 10.4**

- [ ] 6. Implement read-only Supabase access
  - [ ] 6.1 Use `SupabaseSettings.FromEnvironmentReadOnly` (added by the supabase-migration spec), which requires `SUPABASE_URL` and `SUPABASE_PUBLISHABLE_KEY`, validates the URL and table, and never reads `SUPABASE_SECRET_KEY`; leave `FromEnvironment` and the `sync` command unchanged
    - _Requirements: 1.2, 1.3, 1.5, 1.6, 1.7, 12.2_
  - [ ]* 6.2 Write property test for the secret key
    - **Property 16: The secret key is never sent**
    - **Validates: Requirements 1.5, 1.6, 1.7**
  - [ ]* 6.3 Write example tests for missing variables naming the variable, and for a 403 response producing the read-permission message
    - _Requirements: 1.3, 1.4, 1.8_

- [ ] 7. Checkpoint: pure logic
  - Run `dotnet test` and confirm the existing `sync` tests and all new tests pass. Ask the user if questions arise.

- [ ] 8. Implement the session interface and the runner
  - [ ] 8.1 Define `ILinkedInSession`, `WriteOutcome` (`Saved`, `Failed`, `EntryNotFound`, `RateLimited`) and add a `FakeLinkedInSession` test double that records calls, scripts outcomes and tracks whether a form is open
    - _Requirements: 6.1, 7.9, 10.3, 10.5_
  - [ ] 8.2 Implement `LinkedInSyncRunner`: skip opening the session when no writes are planned, adopt matching entries and re-diff them, add, edit by ledger-snapshot name and issuer, save the ledger after every success, count failures, stop on three consecutive failures or a rate-limit outcome, honour `--limit`, wait the 5 second pacing delay between writes, and keep saved entries on cancellation
    - _Requirements: 2.7, 2.9, 6.1, 6.2, 6.3, 6.10, 6.12, 7.1, 7.2, 7.5, 7.6, 7.7, 8.1, 8.2, 8.3, 8.4, 8.7, 9.1, 9.3, 9.4, 10.1, 10.3_
  - [ ]* 8.3 Write property test for idempotence after a successful run
    - **Property 3: A fully successful run leaves nothing to do**
    - **Validates: Requirements 2.7, 8.1, 8.2**
  - [ ]* 8.4 Write property test for the write limit
    - **Property 5: The limit bounds the write operations**
    - **Validates: Requirements 2.9**
  - [ ]* 8.5 Write property test for add versus adopt decisions
    - **Property 8: Entry matching ignores case and spacing only**
    - **Validates: Requirements 6.2, 6.3, 6.12, 7.1**
  - [ ]* 8.6 Write property test for ledger contents after a run
    - **Property 9: The ledger reflects exactly the successful writes**
    - **Validates: Requirements 6.12, 7.6, 8.1, 8.2, 8.3, 8.4, 9.1**
  - [ ]* 8.7 Write property test for abort rules
    - **Property 11: Three consecutive failures abort the run**
    - **Validates: Requirements 9.3, 9.4**
  - [ ]* 8.8 Write property test for report counts and exit code
    - **Property 12: Report counts and exit code agree with the outcomes**
    - **Validates: Requirements 9.5, 9.6, 9.7**
  - [ ]* 8.9 Write property test for pacing
    - **Property 13: Writes are paced**
    - **Validates: Requirements 10.1**
  - [ ]* 8.10 Write example tests for the runner: profile entries read before the first write, entry not found makes no Add_Form call, one form open at a time, cancellation after k writes keeps k ledger entries, no session opened when nothing is planned
    - _Requirements: 6.1, 7.6, 8.7, 10.3_

- [ ] 9. Implement reporting
  - [ ] 9.1 Implement the dry-run report (adds with all values, updates with old and new values per changed field, counts), the end-of-run summary with failed Sync_Keys, the terms-of-service notice, and secret redaction reusing the existing `Redact` logic
    - _Requirements: 1.9, 4.1, 4.2, 4.3, 9.5, 10.6_
  - [ ]* 9.2 Write property test for dry-run output
    - **Property 18: Dry-run output describes the plan**
    - **Validates: Requirements 4.1, 4.2, 4.3**
  - [ ]* 9.3 Write property test for redaction
    - **Property 17: Secrets are redacted from output**
    - **Validates: Requirements 1.9**

- [ ] 10. Wire the command
  - [ ] 10.1 Implement `LinkedInSyncCommand.RunAsync`: load read-only settings, issuer map and ledger before any network call, fetch records with `SupabaseClient.GetByProviderAsync`, plan, print the dry-run report without opening a session, otherwise run the runner; map errors to `SyncExitCodes` (3 configuration and Supabase permission, 1 failures, 130 cancelled)
    - _Requirements: 1.1, 1.3, 1.4, 1.8, 2.6, 4.4, 4.5, 8.6, 9.6, 9.7, 11.4_
  - [ ] 10.2 Register the `linkedin-sync` command in `Program.cs` with `<provider>`, `--dry-run`, `--ledger`, `--issuer-map`, `--force` (repeatable), `--limit` and `--output`, with no password option, and leave the `sync` command unchanged
    - _Requirements: 2.9, 5.5, 8.6, 12.1, 12.2, 12.3_
  - [ ]* 10.3 Write example tests for command ordering (no session before configuration succeeds), dry-run (no session, ledger file unchanged), Supabase failure exit code, usage text on missing provider or unknown option, and that `sync` still parses
    - _Requirements: 1.3, 1.4, 4.4, 4.5, 12.2, 12.3_

- [ ] 11. Implement the Playwright adapter
  - [ ] 11.1 Inspect the Add_Form, Edit_Form and certification list on a real LinkedIn profile and implement `LinkedInSelectors` with the page addresses and role or label locators
    - _Requirements: 6.1, 6.4, 6.5, 6.6, 6.7, 6.8, 6.9, 7.2_
  - [ ] 11.2 Implement `PlaywrightLinkedInSession` launch and login: persistent visible Chromium context in `%LOCALAPPDATA%\CertDownloader\linkedin-profile`, 30 second locator timeout, route guard using `UrlGuard`, manual login wait with a 5 minute timeout, and pause on CAPTCHA, checkpoint or verification pages
    - _Requirements: 5.1, 5.2, 5.3, 5.4, 5.6, 5.7, 9.2, 10.4_
  - [ ] 11.3 Implement `ReadEntriesAsync`, `AddAsync` and `EditAsync`: fill only the planned fields, free-text issuer fallback, uncheck "does not expire" when the expiration changes, confirm the saved entry, close the form without saving on failure, save a screenshot to the output directory on a timeout, and return `RateLimited` on a rate-limit or unusual-activity warning
    - _Requirements: 6.3, 6.4, 6.5, 6.6, 6.7, 6.8, 6.9, 6.10, 6.11, 7.2, 7.3, 7.4, 7.5, 9.1, 9.2, 9.4_

- [ ] 12. Document the command
  - [ ] 12.1 Add a "Syncing Supabase to LinkedIn" section to `README.md` with the command, options, read-only publishable key setup, add and edit behavior, the ledger location, and the terms-of-service notice
    - _Requirements: 12.4_

- [ ] 13. Final checkpoint
  - Run `dotnet test`, then run `linkedin-sync microsoft --dry-run` against the real Supabase table, and ask the user to run one real certification through LinkedIn as a manual smoke test.

## Notes

- Tasks marked with `*` are optional and can be skipped for a faster first version. The property tests are tagged with `// Feature: back4app-linkedin-sync, Property N: <title>` and run at least 100 iterations (`MaxTest = 100`).
- The Playwright adapter cannot run in CI because it needs a logged-in LinkedIn session, so it is verified by a manual smoke test on the user's own profile.
- LinkedIn can change its page structure at any time. Only `LinkedInSelectors` should need edits when it does.

## Task Dependency Graph

```json
{
  "waves": [
    { "id": 0, "tasks": ["1.1"] },
    { "id": 1, "tasks": ["2.1", "2.3", "4.1", "5.1", "5.4", "6.1"] },
    { "id": 2, "tasks": ["2.2", "2.4", "2.5", "3.1", "4.2", "4.3", "5.2", "5.3", "5.5", "6.2", "6.3"] },
    { "id": 3, "tasks": ["3.2", "3.3"] },
    { "id": 4, "tasks": ["7"] },
    { "id": 5, "tasks": ["8.1", "9.1", "11.1"] },
    { "id": 6, "tasks": ["8.2", "9.2", "9.3", "11.2"] },
    { "id": 7, "tasks": ["8.3", "8.4", "8.5", "8.6", "8.7", "8.8", "8.9", "8.10", "10.1", "11.3"] },
    { "id": 8, "tasks": ["10.2", "10.3"] },
    { "id": 9, "tasks": ["12.1"] },
    { "id": 10, "tasks": ["13"] }
  ]
}
```
