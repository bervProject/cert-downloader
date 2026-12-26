# Bugfix Design

## Overview

`MicrosoftProvider.DownloadAsync` throws when `selectors.certificateDownload` is blank, and the default is blank. The fix adds a second way to produce the PDF. When no download control is configured, the provider renders the loaded detail page to PDF with Playwright's `page.PdfAsync`. When a control is configured, the existing click-and-download path runs unchanged. The share-link step is untouched.

## Glossary

- **Bug_Condition (C)**: `certificateDownload` is null, empty, or whitespace when `DownloadAsync` runs.
- **Property (P)**: In that case a valid PDF of the detail page is saved at the target path and the share link is read.
- **Preservation**: Behavior for configured selectors, missing detail URL, share flow, cancellation, and timeouts stays the same.
- **Download strategy**: The choice between `ClickDownloadControl` and `PrintPage`.

## Bug Details

### Bug Condition

```pascal
FUNCTION isBugCondition(input)
  INPUT: input of type DownloadRequest (cert, selectors)
  RETURN input.cert.DetailUrl is not blank
     AND IsNullOrWhiteSpace(input.selectors.CertificateDownload)
END FUNCTION
```

The current code throws `InvalidOperationException` for these inputs (see `MicrosoftProvider.Download.cs`).

### Examples

- `azure-ai-engineer` with the default `"selectors": {}` currently fails with the "not configured" message. It should produce `azure-ai-engineer.pdf`.
- `certificateDownload` set to `role=button[name="Download"]` clicks that button today and continues to.
- `certificateDownload` set to a selector that does not exist raises a selector-not-found error today and continues to.

## Expected Behavior

For every input where C holds, the system saves a PDF rendering of the detail page at `targetPdfPath`, then reads the share link and returns `DownloadedEvidence`. A Playwright timeout while rendering becomes `TransientProviderException`.

## Hypothesized Root Cause

1. The download control was never observed on the live page (`TODO 8.2` in `MicrosoftSelectors.cs`), so the default is empty.
2. The code treats an empty selector as a fatal configuration error and has no other way to produce a PDF.
3. Public guidance describes Print then Save to PDF on the details page, which suggests no download button exists.

## Correctness Properties

### Property 1: Strategy selection matches configuration

*For any* selector string, the chosen strategy SHALL be `PrintPage` when the string is null, empty, or whitespace, and `ClickDownloadControl` otherwise. A configured selector SHALL never select `PrintPage`.

**Validates: Requirements 2.1, 3.1, 3.2**

Integration and example checks cover the criteria that are not properties:

- 2.2, 2.3, 3.4, 3.5 need a real browser and use an integration check.
- 2.4, 3.3, 3.6, 3.7 use example tests.

The property test uses FsCheck.Xunit (already in the test project) with at least 100 iterations.

## Fix Implementation

### Changes Required

**File**: `src/CertDownloader.Providers.Microsoft/MicrosoftProvider.Download.cs`

1. Remove the `InvalidOperationException` for a blank selector.
2. Add an internal pure helper `DownloadStrategy ChooseStrategy(string? certificateDownloadSelector)`, with enum `DownloadStrategy { ClickDownloadControl, PrintPage }`.
3. For `ClickDownloadControl`, keep the existing `RequireAsync` and `RunAndWaitForDownloadAsync` code as is.
4. For `PrintPage`, call `page.EmulateMediaAsync(new() { Media = Media.Print })` and then `page.PdfAsync(new() { Path = targetPdfPath, PrintBackground = true, Format = "A4" })`. Wait for `NetworkIdle` (bounded by the navigation timeout) before rendering so the certificate content has loaded.
5. Leave `ReadShareLinkAsync` and the timeout `catch` as is.

**Constraint**: `PdfAsync` works only in headless Chromium. The download path already opens the browser with `headed: false`, so no change is needed. A comment records this.

**File**: `src/CertDownloader.Providers.Microsoft/MicrosoftSelectors.cs` and `README.md`

6. Update the `certificateDownload` comment and README text. The selector is now an optional override. When it is empty, the page is printed to PDF.

## Testing Strategy

- **Fix checking**: Property 1 for strategy selection, plus an integration run against a local HTML fixture served to Playwright to confirm that a blank selector yields a file starting with `%PDF-`.
- **Preservation checking**: Run the property over non-blank selectors to confirm they never choose printing. Keep existing tests, including the selector default and override tests in `MicrosoftListParserTests.cs` (the default stays `""`).
- **Examples**: A timeout during printing maps to `TransientProviderException`. A missing detail URL still throws.
