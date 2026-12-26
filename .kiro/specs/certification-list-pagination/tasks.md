# Implementation Plan

## Overview

Fix the listing loop so every page of certifications is collected, using a pure collector with a fake-testable page source, a new `paginationNext` selector, and an explicit error when the loop cannot advance. Language: C# (.NET), tests with xUnit and FsCheck.Xunit.

## Tasks

- [x] 1. Write bug condition exploration test
  - **Property 1: Bug Condition** - All pages are collected
  - **CRITICAL**: This test MUST FAIL on unfixed code. Do not fix the code or the test when it fails.
  - Add a fake page source in `tests/CertDownloader.Tests` where only a next control works and numbered buttons never match
  - Drive the current loop logic (extracted unchanged into a test helper) and assert all pages are returned
  - Run on unfixed code and record the counterexample (only page 1 returned, no error)
  - _Requirements: 1.1, 1.2, 1.3, 2.1, 2.3_

- [x] 2. Write preservation property tests (BEFORE implementing the fix)
  - **Property 3: Preservation** - Single page is returned unchanged
  - **IMPORTANT**: Follow observation-first methodology
  - Observe on unfixed code: a single page with no pagination returns `ParseCards` of that page
  - Add FsCheck property (100+ iterations) for single-page inputs, and example tests for selector overrides, `PageButton(2)` substitution, blank-override handling, and cancellation
  - Run on unfixed code and confirm tests pass
  - _Requirements: 3.1, 3.2, 3.3, 3.4, 3.5_

- [x] 3. Fix for first-page-only certification listing

  - [x] 3.1 Add the `paginationNext` selector
    - Add `Names.PaginationNext`, default `role=button[name="Next"]` (HEURISTIC), and the `PaginationNext` property in `MicrosoftSelectors.cs`
    - Keep `paginationPageButton` and `PageButton(n)` unchanged; update comments
    - _Bug_Condition: isBugCondition(site) where the numbered next button is not found_
    - _Requirements: 2.2, 2.3, 3.2, 3.5_

  - [x] 3.2 Add the collector and page-source abstraction
    - Create `PagedListCollector.cs` with `ICertificationPageSource` and `PagedListCollector.CollectAsync`
    - Add `PaginationException` (non-transient) naming `paginationNext` and `paginationPageButton`
    - Stop only when the source reports no more pages; throw when more pages exist but advance fails; enforce `maxPages`; honor cancellation
    - _Expected_Behavior: all pages in order, de-duplicated, or an error naming the selector_
    - _Requirements: 2.1, 2.4, 2.5, 2.6_

  - [x] 3.3 Implement the Playwright page source and wire it into `ListAsync`
    - Next control first (present and not disabled), numbered button as fallback
    - Reuse `WaitForPageChangeAsync` after advancing
    - Replace the inline loop in `MicrosoftProvider.List.cs`
    - _Requirements: 2.1, 2.2, 2.3, 2.4_

  - [x] 3.4 Document the new selector
    - Add `paginationNext` to the selector names in `README.md`
    - _Requirements: 3.2_

  - [x] 3.5 Verify the bug condition exploration test now passes
    - **Property 1: Expected Behavior** - All pages are collected
    - Re-run the test from task 1 against the collector; do not write a new test
    - _Requirements: 2.1, 2.2, 2.3, 2.4, 2.6_

  - [x] 3.6 Add the failure-to-advance property test
    - **Property 2: Bug Condition** - Failure to advance is not silent
    - FsCheck property (100+ iterations): 2+ pages, a failing index, assert `PaginationException` naming `paginationNext`
    - Add unit tests for `maxPages` exceeded and the error message
    - _Requirements: 2.5_

  - [x] 3.7 Verify preservation tests still pass
    - **Property 3: Preservation** - Single page is returned unchanged
    - Re-run the tests from task 2 and `MicrosoftListParserTests`; confirm no regressions
    - _Requirements: 3.1, 3.2, 3.3, 3.4, 3.5_

- [x] 4. Checkpoint - Ensure all tests pass
  - Run `dotnet test`; ask the user if questions arise
  - Manual: run `explore` on the live Certifications "View all" page, confirm the next control's accessible name, set `paginationNext` if it differs, then run `list` and compare the count with the site
  - _Requirements: 2.1, 2.5_

## Notes

- The live next-page control has not been observed. The `Next` default is a guess; the manual check in task 4 settles it.
- Bugfix tasks run in order; there is no dependency graph.
