# Bugfix Requirements Document

## Introduction

After the certificate PDF was changed to print only the certificate canvas, every entry in `manifest.json` has `"ShareLink": null`. The download flow prints the canvas first and reads the share link afterward on the same page. The print step hides all other elements on the live page and emulates print media, so the share button is no longer visible. The share-link step then waits for the button, times out, and returns null without any error. The PDF is still written, so the run looks successful.

## Bug Analysis

### Current Behavior (Defect)

1.1 WHEN a certification is downloaded using the print strategy (`certificateDownload` is blank) THEN the system hides every element outside the certificate canvas on the live page and leaves print media emulation on
1.2 WHEN the share-link step runs after the canvas has been printed THEN the system cannot find a visible share button and returns a null share link
1.3 WHEN the share button is not visible within the wait time THEN the system records `ShareLink` as null and reports no warning or error
1.4 WHEN the manifest is written for a print-strategy download THEN the system stores `"ShareLink": null` even though the certification has a share control

### Expected Behavior (Correct)

2.1 WHEN a certification is downloaded using the print strategy THEN the system SHALL restore the page to its normal on-screen state (screen media, original layout) before the share-link step runs
2.2 WHEN the certification page has a share control THEN the system SHALL return the share link after the PDF has been printed
2.3 WHEN the manifest is written for a certification that has a share control THEN the system SHALL store the non-null share link in `ShareLink`
2.4 WHEN the share button is not found after the PDF has been printed THEN the system SHALL log a warning that no share link was captured, instead of failing silently

### Unchanged Behavior (Regression Prevention)

3.1 WHEN a certification is downloaded using the print strategy THEN the system SHALL CONTINUE TO produce a one-page PDF containing only the certificate canvas, sized to the canvas
3.2 WHEN `certificateDownload` is set to a selector THEN the system SHALL CONTINUE TO click that control, save the download, and then read the share link
3.3 WHEN the page has no share control THEN the system SHALL CONTINUE TO return a null share link and store the PDF
3.4 WHEN `shareLinkField` is configured THEN the system SHALL CONTINUE TO read the link from that input field; otherwise the system SHALL CONTINUE TO read it from the clipboard
3.5 WHEN the share dialog was used THEN the system SHALL CONTINUE TO close it on a best-effort basis
3.6 WHEN a Playwright timeout occurs THEN the system SHALL CONTINUE TO raise `TransientProviderException`, and a missing required selector SHALL CONTINUE TO raise `SelectorNotFoundException`
3.7 WHEN a manifest entry already exists and `--force` is not given THEN the system SHALL CONTINUE TO skip the certification
