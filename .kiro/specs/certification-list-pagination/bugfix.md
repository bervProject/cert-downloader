# Bugfix Requirements Document

## Introduction

`list`, and the listing step of `download`, return only the certifications on the first page of the Microsoft Learn "View all" certifications view. Certifications on later pages are never listed, so they are never downloaded or recorded in the manifest. The listing loop in `MicrosoftProvider.ListAsync` advances only by clicking a numbered button whose accessible name is assumed to be "Page N of". Only "Page 2 of" was ever recorded from the live site, and the loop stops silently when that button is not found.

## Bug Analysis

### Current Behavior (Defect)

When the certification list spans more than one page, only the first page is returned and no error is reported.

1.1 WHEN the certification list has more than one page THEN the system returns only the certifications from the first page.
1.2 WHEN the numbered page button for the next page is not found on the current page THEN the system treats the list as finished and stops without reporting an error.
1.3 WHEN the pagination control shows only some page numbers at once (for example 1 2 3 … 10) THEN the system stops at the last page number that is currently rendered.
1.4 WHEN the run finishes after reading only the first page THEN the system reports success and writes a manifest that omits the remaining certifications.

### Expected Behavior (Correct)

The system reads every page of the list, in order, and reports an error instead of finishing quietly when it cannot tell whether more pages exist.

2.1 WHEN the certification list has more than one page THEN the system SHALL read every page in order and return the certifications from all pages.
2.2 WHEN the current page has a next-page control that is enabled THEN the system SHALL activate it and wait for the new page's certifications before reading them.
2.3 WHEN the pagination control shows only some page numbers at once THEN the system SHALL continue through all pages until no further page exists.
2.4 WHEN the current page is the last page THEN the system SHALL stop and return the collected certifications.
2.5 WHEN the page indicates that more pages exist but the system cannot advance to the next one THEN the system SHALL fail with a message naming the selector to configure, instead of returning a partial list.
2.6 WHEN a certification appears on more than one page THEN the system SHALL include it once, keeping the first occurrence.

### Unchanged Behavior (Regression Prevention)

3.1 WHEN the certification list fits on a single page and has no pagination control THEN the system SHALL CONTINUE TO return that page's certifications without error.
3.2 WHEN a selector is overridden under `providers.microsoft.selectors` in `certdownloader.json` THEN the system SHALL CONTINUE TO use the override in place of the default.
3.3 WHEN a card has no identifiable title or link THEN the system SHALL CONTINUE TO skip it.
3.4 WHEN the user cancels or a required selector is missing THEN the system SHALL CONTINUE TO stop with the existing cancellation or selector-diagnostics behavior.
3.5 WHEN an existing configuration sets `paginationPageButton` THEN the system SHALL CONTINUE TO accept it.
