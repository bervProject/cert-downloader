# Implementation Plan

## Overview

Restore the page after printing the certificate canvas so the share link can be read, and warn when no link is captured. Tasks run in order: exploration test, preservation tests, fix, regression run.

## Tasks

- [x] 1. Write the bug condition exploration test
  - [x] 1.1 Add `ShareLinkAfterPrintTests.cs` with a local HTML fixture that has a share button outside the canvas
    - Run `PrintCertificateCanvasToPdfAsync`, then assert the share button is visible and print media is not emulated
    - Add a stub `RestorePageAfterPrintAsync` that does nothing so the test compiles and fails on unfixed code
    - Return early when Chromium is not installed, like `PrintPageIntegrationTests`
    - Confirm the test fails before the fix
    - _Requirements: 1.1, 1.2, 2.1_

- [x] 2. Write preservation tests (before the fix)
  - [x] 2.1 Confirm `PrintPageIntegrationTests` and `DownloadStrategyBugConditionProperties` pass on unfixed code
    - _Requirements: 3.1, 3.2_
  - [x] 2.2 Add a test that a fixture without a share button still yields a null link and a PDF
    - Must pass on unfixed code
    - _Requirements: 3.3_

- [x] 3. Implement the fix
  - [x] 3.1 Implement `RestorePageAfterPrintAsync` in `MicrosoftProvider.Download.cs`
    - Clear print media with `Media.Null`, then reload with `DOMContentLoaded`
    - _Requirements: 2.1_
  - [x] 3.2 Call it in the `PrintPage` branch of `DownloadAsync` after the PDF is saved and before `ReadShareLinkAsync`
    - Leave the click-download branch, `ReadShareLinkAsync`, and exception mapping unchanged
    - _Requirements: 2.2, 2.3, 3.2, 3.4, 3.5, 3.6_
  - [x] 3.3 Write a warning to `Console.Error` when the share link is null after the share step
    - _Requirements: 1.3, 2.4_
  - [x] 3.4 Verify the exploration test now passes
    - _Requirements: 2.1, 2.2_
  - [x] 3.5 Verify the preservation tests still pass
    - _Requirements: 3.1, 3.2, 3.3_

- [x] 4. Checkpoint: run the full test suite
  - Ensure all tests pass
  - Run `download --force` for `azure-ai-engineer` with the default config and confirm `ShareLink` is non-null in `manifest.json` and the PDF is one page
  - _Requirements: 2.2, 2.3, 3.1, 3.7_

## Notes

- The reload happens only in the print strategy and after the PDF is on disk, so a reload failure cannot lose the PDF.
- Existing manifest entries with `ShareLink: null` are skipped on later runs. Use `--force` to refresh them.
