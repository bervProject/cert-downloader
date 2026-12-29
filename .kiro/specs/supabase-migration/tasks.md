# Implementation Plan: Migrate Back4App Sync to Supabase

## Overview

The work is C# on .NET in `src/CertDownloader.Sync`, with tests in `tests/CertDownloader.Tests` (xUnit and FsCheck.Xunit). Types are renamed first so later tasks compile against the final names. Settings, mapper and client follow, each with its tests. Command wiring, the SQL migration, the README and the cleanup of Back4App references come last. Existing planner, runner and reporter tests are kept and re-tagged to the properties of this spec.

## Tasks

- [x] 1. Rename types and implement Supabase settings
  - [x] 1.1 Rename `Back4AppSettings` to `SupabaseSettings`, `Back4AppClient` to `SupabaseClient`, `IBack4AppClient` to `ICertificationStore`, `ObjectId` to `Id` on `RemoteRecord` and `UpdateAction`, and in tests `FakeBack4AppClient` to `FakeCertificationStore` and the `Back4AppSettings*Tests` classes to `SupabaseSettings*Tests`, using the rename and move tools so references update; rename the files to match
    - _Requirements: 9.1, 9.3_
  - [x] 1.2 Implement `SupabaseSettings` with `FromEnvironment` (`SUPABASE_URL`, `SUPABASE_SECRET_KEY`, `SUPABASE_TABLE`) and `FromEnvironmentReadOnly` (`SUPABASE_URL`, `SUPABASE_PUBLISHABLE_KEY`, `SUPABASE_TABLE`, never reading the secret key), HTTPS URL validation with trailing slash and `/rest/v1` normalization, table identifier validation `^[A-Za-z_][A-Za-z0-9_]{0,62}$`, the default table `certifications`, and a `ToString` that hides the key; remove the `BACK4APP_*` constants and master key support
    - _Requirements: 1.1, 1.2, 1.3, 1.4, 1.5, 1.6, 2.1, 2.2, 2.3, 9.1_
  - [x] 1.3 Write property test for write-settings validation
    - **Property 1: Write-settings validation**
    - **Validates: Requirements 1.2, 1.3, 1.4, 1.5, 1.6**
  - [x] 1.4 Write property test for read-only settings
    - **Property 2: Read-only settings never carry the secret key**
    - **Validates: Requirements 2.1, 2.2, 2.3**
  - [x] 1.5 Write example tests for reading the three variables, the default table name, and an unset `SUPABASE_TABLE`
    - _Requirements: 1.1, 1.5_

- [x] 2. Implement record mapping
  - [x] 2.1 Rewrite `RecordMapper` for the Supabase columns: `ToCreatePayload` (source, source_certification_id, name, optional link, achieved_date, expiration), `ToUpdatePayload` (name always, other fields only when present and different, never null), `FromJson` (row to `RemoteRecord`, `date` strings parsed as `yyyy-MM-dd`, null or missing optional columns as no value, `FormatException` for a row without `id`, `source` or `source_certification_id`), and drop the Parse date helpers
    - _Requirements: 4.2, 5.1, 5.2, 5.3_
  - [x] 2.2 Write property test for the create payload
    - **Property 3: Create payload shape**
    - **Validates: Requirements 5.1, 5.3**
  - [x] 2.3 Write property test for the update payload
    - **Property 4: Update payload never clears a value**
    - **Validates: Requirements 5.2, 5.3**
  - [x] 2.4 Write property test for the row round trip
    - **Property 5: Row mapping round trip**
    - **Validates: Requirements 4.2**

- [x] 3. Implement the Supabase client
  - [x] 3.1 Rewrite `SupabaseClient`: paged `GET` with `select`, `source=eq.<Source>`, `order=id`, `limit=1000` and `offset` until an empty page; `WriteBatchAsync` sending one `POST` per create and one `PATCH ?id=eq.<id>` with `Prefer: return=representation` per update (empty result means "row not found"), converting a `BackendRequestException` of one write into a failed `WriteResult`; `apikey` header on every request and `Authorization: Bearer` only for JWT-shaped keys; retry of 429, 500, 502, 503, 504 and network errors for 3 attempts with injectable delay; 401 and 403 as `BackendAuthenticationException`; PostgREST error messages formatted as `message (code <code>)`; key scrubbed from every message
    - _Requirements: 4.1, 4.3, 5.4, 5.6, 5.7, 7.1, 7.2, 7.3, 7.4_
  - [x] 3.2 Write property test for paged reads
    - **Property 6: Paged read returns every row**
    - **Validates: Requirements 4.1**
  - [x] 3.3 Write property test for headers and methods
    - **Property 7: Request headers and methods follow the key rule**
    - **Validates: Requirements 2.4, 4.3**
  - [x] 3.4 Write example tests with a fake `HttpMessageHandler` for 401 and 403 (no retry), 429 and 5xx (3 attempts, no real sleep), 400 and 409 (no retry, message shown), one request per write in plan order, a failing write not stopping the others, and an update that matches no row
    - _Requirements: 5.4, 5.6, 5.7, 7.1, 7.2, 7.3_

- [x] 4. Checkpoint: settings, mapper and client
  - Run `dotnet build CertDownloader.sln` and `dotnet test`, and ask the user if questions arise.

- [x] 5. Wire the commands and verify sync behavior
  - [x] 5.1 Update `SyncCommand` and `Program.cs` to use `SupabaseSettings.FromEnvironment` and `SupabaseClient`, redact the API key, change the command description to Supabase, keep the `<provider>`, `--output` and `--dry-run` arguments, and keep the exit codes 0, 1, 3 and 130
    - _Requirements: 1.1, 6.4, 6.5, 7.1, 7.4, 9.1, 9.2_
  - [x] 5.2 Re-tag and adapt the existing planner, idempotence, failure isolation and dry-run property tests to the renamed types
    - **Property 8: Plan classifies every entry correctly**
    - **Validates: Requirements 6.1, 6.3**
    - **Property 9: Sync is idempotent**
    - **Validates: Requirements 6.2**
    - **Property 10: Failures are isolated per write**
    - **Validates: Requirements 5.4**
    - **Property 11: Dry run performs no writes**
    - **Validates: Requirements 5.5**
  - [x] 5.3 Write property test for secret redaction
    - **Property 12: Secrets never appear in output**
    - **Validates: Requirements 7.4**
  - [x] 5.4 Write example tests for the summary and exit codes, a duplicate Sync_Key exiting with code 3 before any write, an authentication error exiting with code 3, and that `sync` still parses `<provider>`, `--output` and `--dry-run`
    - _Requirements: 6.4, 6.5, 7.1, 9.2_

- [x] 6. Add documentation and cleanup
  - [x] 6.1 Send Accept-Profile: api on every request and Content-Profile: api on writes; allow both headers in the header property test
    - _Requirements: 3.1_
  - [x] 6.2 Remove the SQL migration and its example test; the table is managed by another component
    - _Requirements: 3.2_
  - [x] 6.3 Replace the "Syncing the manifest to Back4App" section of `README.md` with a Supabase section: the table and the `api` schema, the environment variables per command, Secret_Key versus Publishable_Key, the Row Level Security policies owned by the other component, and a note that existing Back4App data is not copied and `sync` repopulates the table
    - _Requirements: 10.1_
  - [x] 6.4 Update the `back4app-linkedin-sync` spec files with the Supabase replacements from the "LinkedIn spec deltas" table of this design (settings factory, environment variables, client name, 401 and 403 message, header rule), so the LinkedIn command is implemented against Supabase
    - _Requirements: 2.1, 2.3, 2.4, 8.1, 8.2, 8.3_
  - [x] 6.5 Search `src`, `tests` and `README.md` for `Back4App`, `BACK4APP`, `Parse` and `objectId`, and remove every remaining reference
    - _Requirements: 9.1_

- [x] 7. Final checkpoint
  - Run `dotnet build CertDownloader.sln` and `dotnet test`. Then ask the user to apply the migration to their Supabase project, run `sync microsoft --dry-run`, `sync microsoft` and `sync microsoft` again, and confirm the second run changes nothing.

## Notes

- Tasks marked with `*` are optional and can be skipped for a faster first version. Property tests carry the comment `// Feature: supabase-migration, Property N: <title>` and run at least 100 iterations (`MaxTest = 100`).
- The `linkedin-sync` command from the `back4app-linkedin-sync` spec is not implemented yet. This plan prepares its read-only settings and client (tasks 1.2, 3.1 and 6.4). The command itself is built by that spec's tasks.
- Existing Back4App data is not migrated. Running `sync` repopulates the table.

## Task Dependency Graph

```json
{
  "waves": [
    { "id": 0, "tasks": ["1.1"] },
    { "id": 1, "tasks": ["1.2", "2.1", "6.1"] },
    { "id": 2, "tasks": ["1.3", "1.4", "1.5", "2.2", "2.3", "2.4", "3.1", "6.2"] },
    { "id": 3, "tasks": ["3.2", "3.3", "3.4"] },
    { "id": 4, "tasks": ["4"] },
    { "id": 5, "tasks": ["5.1"] },
    { "id": 6, "tasks": ["5.2", "5.3", "5.4", "6.3", "6.4"] },
    { "id": 7, "tasks": ["6.5"] },
    { "id": 8, "tasks": ["7"] }
  ]
}
```
