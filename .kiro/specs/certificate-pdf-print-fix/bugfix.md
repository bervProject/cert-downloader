# Bugfix Requirements Document

## Introduction

Downloading a Microsoft certification fails with "The certificate PDF download control is not configured. Set providers.microsoft.selectors.certificateDownload in certdownloader.json." (seen for `azure-ai-engineer`). The `certificateDownload` selector has no default, and the Microsoft Learn detail page appears to offer Print then Save to PDF instead of a download button. As a result, every download fails unless the user finds and configures a selector. The fix renders the certification detail page to a PDF with the browser when no download control is configured.

## Bug Analysis

### Current Behavior (Defect)

When `providers.microsoft.selectors.certificateDownload` is empty, which is the default, the download for a certification aborts before any PDF is produced.

1.1 WHEN a certification is downloaded and `certificateDownload` is not configured THEN the system throws a permanent error saying the control is not configured, and writes no PDF.
1.2 WHEN the download fails with that error THEN the system does not read the share link for that certification, because the share step runs only after the PDF step.
1.3 WHEN the detail page offers Print then Save to PDF instead of a download button THEN the system has no way to produce a PDF without a user-supplied selector.

### Expected Behavior (Correct)

2.1 WHEN a certification is downloaded and `certificateDownload` is not configured THEN the system SHALL render the certification detail page to a PDF at the target path.
2.2 WHEN the PDF is rendered from the detail page THEN the system SHALL save a non-empty file whose contents begin with the PDF header.
2.3 WHEN the PDF has been saved THEN the system SHALL read the share link as it does today and return both in the downloaded evidence.
2.4 WHEN rendering the page to PDF fails with a Playwright timeout THEN the system SHALL report a transient provider error so the existing retry logic applies.

### Unchanged Behavior (Regression Prevention)

3.1 WHEN `certificateDownload` is configured THEN the system SHALL CONTINUE TO click that control and save the file it downloads.
3.2 WHEN the configured download control cannot be found THEN the system SHALL CONTINUE TO fail with a selector-not-found error and save diagnostics, and SHALL NOT fall back to printing.
3.3 WHEN a certification has no detail URL THEN the system SHALL CONTINUE TO fail with an error stating that it has no detail URL.
3.4 WHEN the detail page has no share control THEN the system SHALL CONTINUE TO return a null share link.
3.5 WHEN the share link is read THEN the system SHALL CONTINUE TO use the configured share link field, or the clipboard when none is configured.
3.6 WHEN the operation is cancelled THEN the system SHALL CONTINUE TO stop with a cancellation exception.
3.7 WHEN a Playwright timeout occurs during navigation or download THEN the system SHALL CONTINUE TO raise a transient provider error.
