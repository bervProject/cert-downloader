# Implementation Plan: Back4App Manifest Sync

## Overview

Add a `CertDownloader.Sync` console project that reads a provider manifest and upserts its metadata into Back4App through the Parse REST API. Pure logic (settings, keys, planner, mapper, batcher) is built first and tested with FsCheck. Then the HTTP client, the runner and the command are added, followed by docs.

## Tasks

- [x] 1. Create the project and wire it into the solution
  - [x] 1.1 Create `src/CertDownloader.Sync/CertDownloader.Sync.csproj` (Exe, net11.0, ImplicitUsings, Nullable, `System.CommandLine`), referencing only `CertDownloader.Core`
    - Add `InternalsVisibleTo` for `CertDownloader.Tests`
    - _Requirements: 7.1, 7.2, 7.3, 7.4_
  - [x] 1.2 Add the project to `CertDownloader.sln` and add a project reference from `tests/CertDownloader.Tests`
    - _Requirements: 7.1_

- [x] 2. Implement settings and sync key
  - [x] 2.1 Implement `Back4AppSettings.FromEnvironment(Func<string, string?>)`, `SyncConfigurationException`, and `SyncKey.For`
    - Read `BACK4APP_APP_ID`, `BACK4APP_REST_API_KEY`, `BACK4APP_SERVER_URL`, `BACK4APP_CLASS_NAME` with the defaults from the design
    - Reject blank credentials and non-absolute-HTTPS URLs; redact secrets in `ToString`
    - _Requirements: 2.1, 2.2, 2.3, 2.4, 2.5, 2.6, 2.7, 2.8, 2.9, 3.2_
  - [x] 2.2 Write property test for settings validation
    - **Property 3: Settings validation rejects invalid input**
    - **Validates: Requirements 2.3, 2.4, 2.5, 2.6, 2.7, 2.8**
  - [x] 2.3 Write example tests for environment defaults and overrides
    - _Requirements: 2.1, 2.2, 2.3, 2.4, 2.5, 2.6_

- [x] 3. Implement planner, mapper and batcher
  - [x] 3.1 Implement `RemoteRecord`, `SyncAction` records, `SyncPlan`, and `SyncPlanner.Plan` including duplicate-key detection (`DuplicateSyncKeyException`) and millisecond-truncated date comparison
    - _Requirements: 3.2, 3.3, 3.4, 3.5, 3.6, 3.7, 3.8, 6.2_
  - [x] 3.2 Write property test for plan classification
    - **Property 1: Plan classifies every entry correctly**
    - **Validates: Requirements 3.2, 3.3, 3.4, 3.5, 3.6, 3.8, 6.2**
  - [x] 3.3 Implement `RecordMapper` (`ToCreatePayload`, `ToUpdatePayload`, `FromJson`) with Parse Date encoding and `{"__op":"Delete"}` for null share link
    - _Requirements: 4.1, 4.3, 4.4_
  - [x] 3.4 Write property test for mapping round trip
    - **Property 2: Record mapping round trip**
    - **Validates: Requirements 4.1, 4.3**
  - [x] 3.5 Write edge-case tests for null share link on create (field omitted) and update (Delete op)
    - _Requirements: 4.4, 3.6_
  - [x] 3.6 Implement `Batcher.Chunk` with a default size of 50
    - _Requirements: 4.5_
  - [x] 3.7 Write property test for batching
    - **Property 4: Batching preserves operations and respects the size limit**
    - **Validates: Requirements 4.5**

- [x] 4. Checkpoint
  - Ensure all tests pass, ask the user if questions arise.

- [x] 5. Implement the Back4App HTTP client
  - [x] 5.1 Define `IBack4AppClient` and `WriteResult`; implement `Back4AppClient` with `GetByProviderAsync` (paged query, limit 1000) and `WriteBatchAsync` (`/batch`, per-operation result mapping by index)
    - Build request paths from the server URL path prefix
    - Send `X-Parse-Application-Id` and `X-Parse-REST-API-Key` on every request
    - _Requirements: 3.1, 4.1, 4.2, 4.5, 4.6_
  - [x] 5.2 Add the retry helper (429, 500, 502, 503, 504, `HttpRequestException`; 3 attempts; injectable delay) and `BackendAuthenticationException` for 401 and 403; scrub secrets from error messages
    - _Requirements: 5.1, 5.2, 2.9_
  - [x] 5.3 Write property test for paged fetch using a fake `HttpMessageHandler`
    - **Property 5: Paged fetch returns every record**
    - **Validates: Requirements 3.1**
  - [x] 5.4 Write example tests for headers on every request, update request path using `objectId`, retry counts for transient statuses, and no retry for 401/403
    - _Requirements: 4.2, 4.6, 5.1, 5.2_

- [x] 6. Implement the runner and reporter
  - [x] 6.1 Implement `SyncRunner.RunAsync` (fetch, plan, dry-run short-circuit, chunked writes, per-entry failure collection, cancellation) and `SyncReport`
    - Treat an exhausted-retry batch failure as a failure of every entry in that batch
    - _Requirements: 3.1, 4.7, 5.1, 5.3, 5.6, 6.1_
  - [x] 6.2 Implement `SyncReporter` for summary, dry-run counts and failure listing, with no secret values
    - _Requirements: 4.8, 5.4, 5.5, 2.9_
  - [x] 6.3 Create `FakeBack4AppClient` in the test project (in-memory store, paging, injectable per-key failures, write counter)
    - _Requirements: 7.5_
  - [x] 6.4 Write property test for dry run
    - **Property 6: Dry run performs no writes**
    - **Validates: Requirements 4.7, 4.8**
  - [x] 6.5 Write property test for idempotence
    - **Property 7: Sync is idempotent**
    - **Validates: Requirements 6.1**
  - [x] 6.6 Write property test for failure isolation
    - **Property 8: Failures are isolated per entry**
    - **Validates: Requirements 5.3, 5.4, 5.5**
  - [x] 6.7 Write property test that secrets never appear in output
    - **Property 9: Secrets never appear in output**
    - **Validates: Requirements 2.9**
  - [x] 6.8 Write example tests for the summary text and cancellation behavior
    - _Requirements: 4.8, 5.5, 5.6_

- [x] 7. Implement the `sync` command
  - [x] 7.1 Implement `Program.cs` with `sync <provider> [--output <dir>] [--dry-run]`
    - Resolve the manifest path as `<output>/<provider>/manifest.json`, using `outputDirectory` from `certdownloader.json` when `--output` is not given
    - Load with `ManifestStore`; handle missing file, invalid JSON, empty manifest, duplicate keys, settings errors, and authentication errors with exit codes 3, 0, 3, 3, 3, 3
    - Map failures to exit code 1 and wire Ctrl+C to the cancellation token
    - _Requirements: 1.1, 1.2, 1.3, 1.4, 1.5, 2.7, 2.8, 3.7, 5.2, 5.4, 5.5, 5.6_
  - [x] 7.2 Write example and edge-case tests for manifest path resolution, `--output` override, missing file, invalid JSON, empty manifest, duplicate keys and exit codes
    - _Requirements: 1.1, 1.2, 1.3, 1.4, 1.5, 3.7_

- [x] 8. Document the feature
  - [x] 8.1 Update `README.md` with the `sync` command, environment variables, Parse class fields, dry-run option and exit codes
    - _Requirements: 7.6_

- [x] 9. Final checkpoint
  - Ensure `dotnet build CertDownloader.sln` and `dotnet test CertDownloader.sln` pass, ask the user if questions arise.

## Notes

- Tasks marked with `*` are optional tests and can be skipped for a faster MVP.
- Property tests use FsCheck.Xunit with at least 100 iterations and a comment `Feature: back4app-manifest-sync, Property N`.
- No test may call the real Back4App service.

## Task Dependency Graph

```json
{
"waves": [
  { "id": 0, "tasks": ["1.1"] },
  { "id": 1, "tasks": ["1.2"] },
  { "id": 2, "tasks": ["2.1", "3.1", "3.3", "3.6"] },
  { "id": 3, "tasks": ["2.2", "2.3", "3.2", "3.4", "3.5", "3.7"] },
  { "id": 4, "tasks": ["4"] },
  { "id": 5, "tasks": ["5.1"] },
  { "id": 6, "tasks": ["5.2", "6.3"] },
  { "id": 7, "tasks": ["5.3", "5.4", "6.1"] },
  { "id": 8, "tasks": ["6.2"] },
  { "id": 9, "tasks": ["6.4", "6.5", "6.6", "6.7", "6.8", "7.1"] },
  { "id": 10, "tasks": ["7.2", "8.1"] },
  { "id": 11, "tasks": ["9"] }
]
}
```
