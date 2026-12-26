# Share Link Missing After Print Bugfix Design

## Overview

`MicrosoftProvider.DownloadAsync` prints the certificate canvas with `PrintCertificateCanvasToPdfAsync` and then calls `ReadShareLinkAsync` on the same `IPage`. The print helper changes the live page: it emulates print media and runs `IsolateCanvasScript`, which sets `display: none !important` on every sibling along the canvas's ancestor chain. The share button sits outside the canvas, so it is hidden. `ReadShareLinkAsync` waits up to 10 seconds for a visible button, catches the timeout, and returns null. The result is `ShareLink: null` for every print-strategy download, with no warning.

The fix restores the page after printing (reset media emulation and reload the page) before the share-link step, and logs a warning when a download finishes without a share link. The printing logic and the click-download path are unchanged.

## Glossary

- **Print strategy**: the `PrintPage` branch of `DownloadAsync`, used when `certificateDownload` is blank.
- **Isolation**: the DOM and media changes made by `PrintCertificateCanvasToPdfAsync` so only the canvas prints.
- **Share step**: `ReadShareLinkAsync`, which clicks the share button, copies the link, and closes the dialog.

## Bug Details

### Bug Condition

The bug occurs when the share step runs on a page that the print step has isolated.

```pascal
FUNCTION isBugCondition(X)
  INPUT: X = { strategy, pageHasShareButton, pageRestoredBeforeShareStep }
  OUTPUT: boolean
  RETURN X.strategy = PrintPage
     AND X.pageHasShareButton
     AND NOT X.pageRestoredBeforeShareStep
END FUNCTION
```

### Examples

- `azure-ai-engineer` is downloaded with the default config. The PDF is written, and the manifest has `"ShareLink": null`. Expected: a link such as `https://learn.microsoft.com/...`.
- All 17 entries in the current `manifest.json` show this result.
- `certificateDownload` is set to a selector. The page is not isolated, so the share link is captured. This is not affected by the bug.
- A page has no share button. A null link is correct.

## Expected Behavior

### Fix Checking

```pascal
FOR ALL X WHERE isBugCondition(X) DO
  result <- DownloadAsync'(X)
  ASSERT result.ShareLink IS NOT NULL
     AND result.PdfPath exists
END FOR
```

### Preservation Checking

```pascal
FOR ALL X WHERE NOT isBugCondition(X) DO
  ASSERT DownloadAsync(X) = DownloadAsync'(X)
END FOR
```

## Hypothesized Root Cause

1. **Page left isolated (confirmed by code reading)**: `IsolateCanvasScript` hides the share button's container, and print media emulation stays on. `WaitForAsync(Visible)` times out.
2. **Silent timeout**: `ReadShareLinkAsync` treats a missing button as "no share control" and returns null with no output. This hid the regression.
3. **Print CSS (possible)**: the page's print stylesheet may also hide the share button while print media is emulated. Resetting media covers this.

## Correctness Properties

### Property 1: Bug Condition - Share link captured after printing

_For any_ download using the print strategy on a page that has a share control, the fixed `DownloadAsync` SHALL write the PDF and then return a non-null share link, so the manifest stores it.

**Validates: Requirements 2.1, 2.2, 2.3**

### Property 2: Preservation - Other flows unchanged

_For any_ input where the bug condition does not hold (click-download strategy, page without a share control, configured `shareLinkField`), the fixed code SHALL produce the same PDF, share link, dialog handling, and exceptions as the original code.

**Validates: Requirements 3.1, 3.2, 3.3, 3.4, 3.5, 3.6, 3.7**

### Property 3: Missing share control is reported

_For any_ print-strategy download that returns a null share link, the system SHALL write a warning to standard error naming the certification.

**Validates: Requirements 1.3, 2.4**

These behaviors depend on a browser page, so they are checked with example-based integration tests against a local HTML fixture, not property-based tests.

## Fix Implementation

### Changes Required

File: `src/CertDownloader.Providers.Microsoft/MicrosoftProvider.Download.cs`

1. Add `RestorePageAfterPrintAsync(IPage page, float timeoutMs)`. It calls `EmulateMediaAsync` with `Media = Media.Null` to clear print emulation, then `ReloadAsync` with `WaitUntil = DOMContentLoaded` to undo the DOM isolation.
2. In `DownloadAsync`, call it only in the `PrintPage` branch, after the PDF is saved and before `ReadShareLinkAsync`. The PDF is already on disk, so a reload failure cannot lose it.
3. After `ReadShareLinkAsync`, when the result is null, write `Warning: no share link captured for '<id>'` to `Console.Error`. The provider has no logger, so this keeps the change small.
4. Do not change `ReadShareLinkAsync`, `PrintCertificateCanvasToPdfAsync`, selectors, or `Manifest`.

The alternative is to read the share link before printing. It avoids a reload, but a share-step failure would then stop the PDF from being written, which changes current failure behavior. Restoring the page is preferred.

## Testing Strategy

- **Exploration test (fails before fix)**: load a local HTML fixture with a share button outside the canvas. Run `PrintCertificateCanvasToPdfAsync`, then assert the share button is visible. On unfixed code it is hidden.
- **Fix check**: the same flow with `RestorePageAfterPrintAsync` added. The share button is visible and the media is `screen`.
- **Preservation**: the existing `PrintPageIntegrationTests` (one-page PDF sized to the canvas) and `DownloadStrategyBugConditionProperties` keep passing. A fixture without a share button still yields a null link.
- **Warning check**: the null-link path writes the warning to standard error.
- **Manual**: run `download --force` for `azure-ai-engineer` and confirm `ShareLink` is non-null in `manifest.json`.
- Browser tests return early when Chromium is not installed, matching the existing tests.
