# Implementation Plan: Certification Validity Dates

## Overview

Add optional `StartDate` and `ExpirationDate` to manifest entries, read them in the Microsoft provider, carry them through the orchestrator, and sync them to Back4App as `startDate` and `expirationDate`. The implementation language is C# (.NET, xUnit, FsCheck), as in the existing solution. Property tests are optional tasks and run at 100 iterations or more.

## Tasks

- [x] 1. Add validity dates to the core model and download flow
  - [x] 1.1 Add `DateOnly? StartDate = null, DateOnly? ExpirationDate = null` as trailing parameters of `ManifestEntry` and `DownloadedEvidence`
    - Keep existing positional constructor calls compiling
    - _Requirements: 1.1, 1.2, 1.9_
  - [x] 1.2 Update `DownloadOrchestrator.DownloadOneAsync` to set `StartDate = evidence.StartDate ?? cert.EarnedOn` and `ExpirationDate = evidence.ExpirationDate`
    - Leave skipped entries untouched; `--force` replaces the whole entry
    - _Requirements: 3.1, 3.2, 3.3, 3.4, 3.5_
  - [x] 1.3 Write property test for manifest round trip with dates
    - **Property 1: Manifest save and load round trip preserves dates**
    - Extend the generators in `ManifestStoreProperties.cs` with a `DateOnly?` generator
    - **Validates: Requirements 1.8, 1.9**
  - [x] 1.4 Write property test for serialized date shape
    - **Property 2: Serialized dates have a fixed shape**
    - **Validates: Requirements 1.3, 1.4, 1.5, 1.6**
  - [x] 1.5 Write property test for orchestrator date storage
    - **Property 6: Orchestrator stores the reported dates**
    - **Validates: Requirements 3.1, 3.2, 3.5**
  - [x] 1.6 Write example tests for legacy manifest loading, skip without `--force`, and `--force` replacing dates
    - Legacy JSON sample lacks both fields and loads with `null` dates
    - _Requirements: 1.7, 3.3, 3.4_

- [x] 2. Checkpoint: core model and orchestrator
  - Build the solution and run the tests; ask the user if questions arise.

- [x] 3. Read validity dates in the Microsoft provider
  - [x] 3.1 Add `startDate` and `expirationDate` to `MicrosoftSelectors` (names, empty defaults, properties)
    - Override through `providers.microsoft.selectors` using the existing mechanism
    - _Requirements: 2.8, 2.9_
  - [x] 3.2 Add `ResolveStartDate` and `ReadDateAsync` to `MicrosoftProvider.Download.cs`, and call them in `DownloadAsync` after navigation and before the print step
    - `ReadDateAsync` returns `null` for a blank selector, no match within 3 seconds, unrecognized text, or any `PlaywrightException` or `TimeoutException`; it does not swallow cancellation
    - Return both dates in `DownloadedEvidence`
    - _Requirements: 2.1, 2.2, 2.3, 2.4, 2.5, 2.6, 2.7_
  - [x] 3.3 Write property test for supported date text
    - **Property 3: Supported date text parses to the same date**
    - **Validates: Requirements 2.3**
  - [x] 3.4 Write property test for unrecognized date text
    - **Property 4: Unrecognized date text yields no date**
    - **Validates: Requirements 2.6**
  - [x] 3.5 Write property test for start date resolution
    - **Property 5: Start date resolution prefers the page value**
    - **Validates: Requirements 2.4, 2.5**
  - [x] 3.6 Write example tests for selector defaults and overrides, and for date reading with a matching, missing, blank and throwing selector
    - _Requirements: 2.1, 2.2, 2.7, 2.8, 2.9_

- [x] 4. Synchronize validity dates to Back4App
  - [x] 4.1 Add `DateOnly? StartDate = null, DateOnly? ExpirationDate = null` to `RemoteRecord` and compare both in `SyncPlanner.IsSame`
    - _Requirements: 5.1, 5.2, 5.3, 5.4, 5.6_
  - [x] 4.2 Update `RecordMapper`: add `startDate` and `expirationDate` to create and update payloads, add `ToParseDate(DateOnly)` and a lenient `ReadDateOnly`, and read both in `FromJson`
    - Parse Date at 00:00:00.000 UTC; omit on create and `{"__op":"Delete"}` on update when absent; missing, null or malformed reads as absent
    - _Requirements: 4.1, 4.2, 4.3, 4.4, 4.5, 4.6, 4.7, 4.8, 4.9, 4.10_
  - [x] 4.3 Update `FakeBack4AppClient` and the sync test generators to store and generate the two dates
    - _Requirements: 5.5_
  - [x] 4.4 Write property test for create payloads
    - **Property 7: Create payload carries present dates only**
    - **Validates: Requirements 4.1, 4.2, 4.3, 4.4, 4.5**
  - [x] 4.5 Write property test for update payloads
    - **Property 8: Update payload sets or deletes each date**
    - **Validates: Requirements 4.6, 4.7, 4.8**
  - [x] 4.6 Write property test for mapping round trip
    - **Property 9: Mapping round trip preserves dates**
    - **Validates: Requirements 4.9, 4.10**
  - [x] 4.7 Write property test for planner classification
    - **Property 10: Planner classification accounts for both dates**
    - Include the case of an entry and a remote record that both have no dates
    - **Validates: Requirements 5.1, 5.2, 5.3, 5.4, 5.6**
  - [x] 4.8 Write property test for sync idempotence
    - **Property 11: Sync is idempotent with dates**
    - **Validates: Requirements 5.5**

- [x] 5. Checkpoint: provider and sync
  - Build the solution and run all tests; ask the user if questions arise.

- [x] 6. Update the README
  - Document the `StartDate` and `ExpirationDate` manifest fields as optional, the `startDate` and `expirationDate` selector keys, the Back4App Date fields (and the locked-schema note), and that existing entries get dates only through new downloads or `download --force`
  - _Requirements: 6.1, 6.2, 6.3, 6.4_

## Task Dependency Graph

```json
{
"waves": [
  { "id": 0, "tasks": ["1.1"] },
  { "id": 1, "tasks": ["1.2", "1.3", "1.4", "3.1", "3.3", "3.4", "4.1", "4.2"] },
  { "id": 2, "tasks": ["1.5", "1.6", "3.2", "4.3"] },
  { "id": 3, "tasks": ["2", "3.5", "3.6", "4.4", "4.5", "4.6", "4.7", "4.8"] },
  { "id": 4, "tasks": ["5", "6"] }
]
}
```
