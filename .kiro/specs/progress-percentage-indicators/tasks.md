# Implementation Plan: Progress Percentage Indicators

## Overview

Add `ProgressUpdate` to Core, emit it from the orchestrator and the Microsoft list collector, and render it in the CLI to standard error. All new interface members are default interface members or optional parameters so existing code and tests keep compiling.

## Tasks

- [x] 1. Add core progress types and orchestrator reporting
  - [x] 1.1 Create `ProgressPhase` and `ProgressUpdate` in `CertDownloader.Core/ProgressUpdate.cs`
    - _Requirements: 1.1, 1.5, 1.6_
  - [x] 1.2 Add default interface method `ListAsync(IProgress<ProgressUpdate>?, CancellationToken)` to `ICertificationProvider`
    - _Requirements: 1.2, 1.8_
  - [x] 1.3 Add optional `progress` parameter to `DownloadOrchestrator.RunAsync` with a guarded `Report` helper and the update sequence from the design
    - _Requirements: 1.1, 1.5, 1.6, 1.7, 1.8, 4.5_
  - [x] 1.4 Write property test for download start total
    - **Property 2: Download phase starts with the listed total**
    - **Validates: Requirements 1.5**
  - [x] 1.5 Write property test for completed count increments
    - **Property 3: Completed count increases by one per certification**
    - **Validates: Requirements 1.6**
  - [x] 1.6 Write property test for title in begin-download updates
    - **Property 4: Title appears in begin-download updates**
    - **Validates: Requirements 1.7, 2.6**
  - [x] 1.7 Write property test that the receiver does not change results
    - **Property 5: Progress receiver does not change results**
    - **Validates: Requirements 1.8, 4.5**
  - [x] 1.8 Write example test for the initial List update
    - _Requirements: 1.1_

- [x] 2. Report list progress from the Microsoft provider
  - [x] 2.1 Add default `GetTotalPagesAsync` to `ICertificationPageSource` and an optional `progress` parameter to `PagedListCollector.CollectAsync` that reports once per page
    - _Requirements: 1.2, 1.3, 1.4_
  - [x] 2.2 Implement `GetTotalPagesAsync` in `PlaywrightPageSource` from the highest numeric page button, returning `null` when none parses
    - _Requirements: 1.3, 1.4_
  - [x] 2.3 Implement the progress `ListAsync` overload in `MicrosoftProvider` and make the existing overload delegate to it
    - _Requirements: 1.2, 4.2_
  - [x] 2.4 Write property test for one list update per page with cumulative counts
    - **Property 1: List updates are one per page with cumulative counts**
    - **Validates: Requirements 1.2**
  - [x] 2.5 Write example tests for total present and total absent
    - _Requirements: 1.3, 1.4_

- [x] 3. Checkpoint
  - Build the solution and run the existing tests; ask the user if questions arise.

- [x] 4. Build the CLI progress renderer
  - [x] 4.1 Create `ProgressFormatter` with `Percentage` and `Format`
    - _Requirements: 2.1, 2.2, 2.3, 2.4, 2.5, 2.6_
  - [x] 4.2 Create `ConsoleProgressReporter` with interactive redraw, non-interactive throttled lines, locking, idempotent `Complete` and `Dispose`
    - _Requirements: 3.1, 3.2, 3.3, 3.4, 3.5_
  - [x] 4.3 Write property test for percentage formula and bounds
    - **Property 6: Percentage formula and bounds**
    - **Validates: Requirements 2.1, 2.3, 2.5**
  - [x] 4.4 Write property test for no percentage without a usable total
    - **Property 7: No percentage without a usable total**
    - **Validates: Requirements 2.2, 2.4**
  - [x] 4.5 Write property test for non-interactive throttling
    - **Property 8: Non-interactive throttling**
    - **Validates: Requirements 3.4**
  - [x] 4.6 Write example tests for redraw versus new lines, phase-end line break and stderr-only output
    - _Requirements: 3.1, 3.2, 3.3, 3.5, 4.3_

- [x] 5. Wire the commands
  - [x] 5.1 Add the `--no-progress` option and reporter creation (`!Console.IsErrorRedirected`) to `DownloadCommand` and `ListCommand`, disposing the reporter before any summary, listing or error output
    - _Requirements: 3.5, 3.6, 3.7, 4.1, 4.2, 4.3, 4.4_
  - [x] 5.2 Write example test for `--no-progress` producing no progress output
    - _Requirements: 3.7_
  - [x] 5.3 Document the progress output and `--no-progress` in `README.md`
    - _Requirements: 3.7_

- [x] 6. Final checkpoint
  - Run the full test suite and a manual `list` and `download` against the real site to confirm output; ask the user if questions arise.

## Notes

- Tasks marked with `*` are optional tests.
- Property tests use FsCheck.Xunit with at least 100 iterations and a tag comment `Feature: progress-percentage-indicators, Property N`.

## Task Dependency Graph

```json
{
"waves": [
  { "id": 0, "tasks": ["1.1", "4.1"] },
  { "id": 1, "tasks": ["1.2", "1.3", "2.1", "4.2", "4.3", "4.4"] },
  { "id": 2, "tasks": ["1.4", "1.5", "1.6", "1.7", "1.8", "2.2", "2.3", "2.4", "2.5", "4.5", "4.6"] },
  { "id": 3, "tasks": ["3"] },
  { "id": 4, "tasks": ["5.1"] },
  { "id": 5, "tasks": ["5.2", "5.3"] },
  { "id": 6, "tasks": ["6"] }
]
}
```
