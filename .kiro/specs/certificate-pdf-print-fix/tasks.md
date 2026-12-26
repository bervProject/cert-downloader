# Implementation Plan

## Overview

Fix the failing certificate download by printing the detail page to PDF when `certificateDownload` is not configured. Tasks run in order: exploration test, preservation tests, fix, regression run.

## Tasks

- [x] 1. Write the bug condition exploration test
  - [x] 1.1 Add a property test for `ChooseStrategy` that expects `PrintPage` for null, empty, and whitespace selectors
    - Add a stub `ChooseStrategy` that mirrors current behavior (always `ClickDownloadControl`) so the test compiles and fails on unfixed code
    - Use FsCheck.Xunit with at least 100 iterations
    - Confirm the test fails before the fix
    - _Requirements: 1.1, 2.1_

- [x] 2. Write preservation tests (before the fix)
  - [x] 2.1 Add a property test that any non-blank selector chooses `ClickDownloadControl`
    - Must pass on unfixed code
    - _Requirements: 3.1, 3.2_
  - [x] 2.2 Confirm the existing selector default and override tests still pass
    - _Requirements: 3.1_

- [x] 3. Implement the fix
  - [x] 3.1 Add `DownloadStrategy` and `ChooseStrategy` in `MicrosoftProvider.Download.cs`
    - _Requirements: 2.1, 3.1, 3.2_
  - [x] 3.2 Replace the blank-selector exception with the strategy branch
    - Keep the click-and-download code for `ClickDownloadControl`
    - For `PrintPage`, wait for network idle, emulate print media, and call `page.PdfAsync` to the target path
    - Keep timeout mapping to `TransientProviderException` and the share-link step unchanged
    - _Requirements: 1.1, 1.2, 2.1, 2.2, 2.3, 2.4, 3.3, 3.4, 3.5, 3.6, 3.7_
  - [x] 3.3 Update the `certificateDownload` comments in `MicrosoftSelectors.cs` and the README to say it is an optional override
    - _Requirements: 1.3, 2.1_
  - [x] 3.4 Verify the exploration test now passes
    - _Requirements: 2.1_
  - [x] 3.5 Verify the preservation tests still pass
    - _Requirements: 3.1, 3.2_

- [x] 3.6 Add an integration test that prints a local HTML fixture and checks the output starts with `%PDF-`
  - _Requirements: 2.2_

- [x] 4. Checkpoint: run the full test suite
  - Ensure all tests pass, then run the download for `azure-ai-engineer` with the default config and confirm a PDF is written
  - _Requirements: 2.1, 2.2, 2.3_

## Notes

- `page.PdfAsync` works only in headless Chromium. The download path already opens the browser headless.
- The printed PDF reflects the page's print stylesheet, so its layout may differ from a downloaded certificate.
