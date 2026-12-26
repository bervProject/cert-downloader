# Bugfix Design: Certification list pagination

## Overview

`MicrosoftProvider.ListAsync` reads one page of certifications, then looks for a button named "Page N+1 of" and clicks it. If that button is absent, the loop ends and the partial list is returned as if complete. Only "Page 2 of" was recorded from the live site, so the pattern for other pages and the control's behavior for long lists are guesses. The reported symptom is that only the first page is listed.

The fix has three parts:

1. Move the page loop into a pure, testable collector driven by a small page-source abstraction.
2. Advance with a configurable next-page control first, then fall back to the numbered button.
3. Stop only when the page source says there is no next page. When it says more pages exist but cannot advance, throw instead of returning a partial list.

The exact accessible name of the next-page control is still unobserved. The fix adds a `paginationNext` selector with a best-guess default and keeps `paginationPageButton`. The `explore` command can be used to confirm or override both.

## Glossary

- **Bug_Condition (C)**: The certification list spans more than one page, and the numbered "Page N+1 of" button is not found on the current page or the loop cannot otherwise advance.
- **Property (P)**: Every page is read in order, or an error naming the selector is raised.
- **Preservation**: Single-page lists, selector overrides, card parsing, cancellation, and selector diagnostics behave as before.
- **Page source**: An object that reads the current page's cards and tries to advance to the next page.
- **Collector**: The pure loop that calls the page source until no pages remain.

## Bug Details

### Bug Condition

The bug occurs when the list has more than one page and the numbered button for the next page is not found (different accessible name, link instead of button, or not rendered because the control elides page numbers). The loop treats "not found" as "last page".

```
FUNCTION isBugCondition(site)
  INPUT: site, the paginated list as rendered by the live page
  OUTPUT: boolean

  RETURN site.pageCount > 1
         AND (site.nextPageButtonNameMatches("Page {n+1} of") = false
              OR site.rendersOnlyNearbyPageNumbers = true)
END FUNCTION
```

### Examples

- Three pages, next control named "Next page": only page 1 is returned, no error (expected: all three pages).
- Ten pages, control renders 1 2 3 … 10 and the button for page 4 appears only after clicking page 3: the loop could stop early if a number is not yet rendered (expected: continue through page 10).
- One page, no pagination control: returns the single page (unchanged).
- Next control is present and enabled but clicking it does not change the list: raises a transient error after the existing timeout (unchanged), not a silent stop.

## Expected Behavior

### Preservation Requirements

**Unchanged Behaviors:**
- A single-page list with no pagination control returns without error (3.1).
- Overrides under `providers.microsoft.selectors` replace defaults, and blank values are ignored (3.2).
- Cards with no title and no link are skipped (3.3).
- Cancellation and missing-selector diagnostics behave as before (3.4).
- `paginationPageButton` remains a valid selector name and `PageButton(n)` substitution is unchanged (3.5).

**Scope:** Inputs where the list fits on one page, and all behavior outside the listing loop (login, download, manifest), are unaffected.

## Hypothesized Root Cause

1. **Unverified selector pattern**: `role=button[name="Page {page} of"]` was recorded only for page 2. The real control may be a link, may use a different name for other pages, or may expose a "Next" control instead.
2. **Silent termination**: Absence of the next button is treated as the last page, with no cross-check against the page's own indication of more pages.
3. **Elided page numbers**: A control showing 1 2 3 … N does not render every number at once, so a loop keyed on "page N+1 exists in the DOM" depends on the control's rendering.
4. **No page-count cross-check**: The page's own total, when shown in the control's accessible name ("Page 2 of 5"), is not used.

Confirm hypotheses 1 and 3 with `explore` against the live page before finalizing default values. If the live control differs from both defaults, the user supplies selectors via configuration.

## Correctness Properties

### Property 1: Bug Condition - All pages are collected

_For any_ sequence of pages (one or more) served by a page source that can advance until the last page, the collector SHALL return the concatenation of every page's certifications in page order, with duplicates removed (first occurrence kept), and SHALL read each page exactly once.

**Validates: Requirements 2.1, 2.2, 2.3, 2.4, 2.6**

### Property 2: Bug Condition - Failure to advance is not silent

_For any_ sequence of two or more pages and any page index `k` before the last, if the page source reports that more pages exist after page `k` but cannot advance, the collector SHALL throw an error naming the pagination selector and SHALL NOT return a partial list.

**Validates: Requirements 2.5**

### Property 3: Preservation - Single page is returned unchanged

_For any_ single page of certifications where the page source reports no further page, the collector SHALL return exactly the parsed, de-duplicated certifications of that page and SHALL NOT call advance.

**Validates: Requirements 3.1, 3.3**

## Fix Implementation

### Changes Required

**File**: `src/CertDownloader.Providers.Microsoft/MicrosoftSelectors.cs`
- Add `Names.PaginationNext = "paginationNext"` with a default of `role=button[name="Next"]` (HEURISTIC, to be confirmed with `explore`). Expose a `PaginationNext` property.
- Keep `PaginationPageButton` and `PageButton(n)` unchanged. Update the comment to say the numbered button is the fallback.

**File**: `src/CertDownloader.Providers.Microsoft/PagedListCollector.cs` (new)
- Define `ICertificationPageSource` with `ReadCurrentPageAsync(ct)` returning `IReadOnlyList<RawCertificationCard>`, `HasMorePages(ct)` returning one of `Yes`, `No`, and `AdvanceAsync(ct)` returning `bool` (true when the page changed).
- Define `PagedListCollector.CollectAsync(source, pageUri, maxPages, ct)`. Loop: read the page, append the cards, ask whether more pages exist, stop on `No`, call `AdvanceAsync` on `Yes`. If `AdvanceAsync` returns false, throw a new `PaginationException` (non-transient, so the orchestrator does not retry) with the selector names `paginationNext` and `paginationPageButton`. Honor the cancellation token. Throw if `maxPages` is exceeded. Return `MicrosoftListParser.ParseCards`.

**File**: `src/CertDownloader.Providers.Microsoft/MicrosoftProvider.List.cs`
- Add a Playwright-backed `ICertificationPageSource`.
  - `HasMorePages`: next control present and not disabled (`aria-disabled`/`disabled`), or the numbered button for the next page present.
  - `AdvanceAsync`: click the next control if enabled, else the numbered button. Reuse `WaitForPageChangeAsync`. Return false when neither control exists.
- Replace the inline loop in `ListAsync` with a call to the collector.

**File**: `README.md`
- Add `paginationNext` to the selector names list.

## Testing Strategy

### Validation Approach

Two phases: first show the bug on unfixed code, then verify the fix and preservation. The collector is pure and is tested with a fake page source. Browser behavior on the live site is checked manually with `explore`.

### Exploratory Bug Condition Checking

**Goal**: Show the defect before the fix and confirm or refute the root cause.

**Test Plan**: Model the current loop behavior with a fake page source whose numbered button never matches. Run it against the unfixed loop logic.

**Test Cases**:
1. Three pages, only a next control works: the unfixed loop returns page 1 only (fails on unfixed code).
2. Elided numbers: page N+1 is not reachable by number from page 1 (fails on unfixed code).

**Expected Counterexamples**: A list containing only page 1 with no error. If the live site differs from the fake, the live selector guess (hypothesis 1) is the cause and `explore` output is needed.

### Fix Checking

**Goal**: For every input where the bug condition holds, the fixed code returns all pages or raises the documented error.

**Pseudocode:**
```
FOR ALL site WHERE isBugCondition(site) DO
  result := collect_fixed(site)
  ASSERT result = allCertificationsInOrder(site) OR raisedErrorNamingSelector(result)
END FOR
```

### Preservation Checking

**Goal**: For inputs where the bug condition does not hold, the fixed code matches the original.

**Pseudocode:**
```
FOR ALL site WHERE NOT isBugCondition(site) DO
  ASSERT collect_original(site) = collect_fixed(site)
END FOR
```

**Testing Approach**: Property-based testing with FsCheck.Xunit 3.6.0 (already referenced) and at least 100 iterations per property. Observe behavior on unfixed code for single-page inputs first, then encode it.

**Test Cases**:
1. Single page, no pagination: result equals `ParseCards` of that page.
2. Selector override: `paginationNext` and `paginationPageButton` overrides replace defaults; blank overrides are ignored.
3. Cancellation: a cancelled token stops the collector before the next read.
4. Existing `MicrosoftListParserTests` still pass.

### Unit Tests

- `MicrosoftSelectors` exposes `paginationNext` default and honors an override.
- `PageButton(2)` still returns `role=button[name="Page 2 of"]`.
- Collector: single page, two pages, `maxPages` exceeded, advance failure message names both selectors.

### Property-Based Tests

- Property 1: generate lists of pages (1 to 30 pages, 0 to 20 cards each, overlapping ids allowed). Assert the result equals the first-occurrence de-duplicated concatenation and each page is read once.
- Property 2: generate 2+ pages and a failing index. Assert a thrown error mentioning `paginationNext`.
- Property 3: generate one page. Assert the result equals `ParseCards` and advance was never called.

### Integration Tests

- Manual: run `explore` on the signed-in Certifications "View all" page with more than one page, confirm the next control's accessible name, and set `paginationNext` if it differs. Then run `list` and compare the count to the site.
