# Design Document

## Overview

The core library emits `ProgressUpdate` records through `IProgress<ProgressUpdate>`. A new CLI class, `ConsoleProgressReporter`, implements `IProgress<ProgressUpdate>` and renders them to standard error. Both `list` and `download` create one reporter unless `--no-progress` is given.

Key decisions:

- **Percentage only when the total is known.** The download phase knows its total after listing. The list phase gets a total only if the pagination control exposes a page count; otherwise it shows `page N, M certifications` with no percentage. A percentage invented from a guess would mislead.
- **No breaking changes to existing interfaces.** `ICertificationProvider` gets a default interface method `ListAsync(IProgress<ProgressUpdate>?, CancellationToken)` that calls the existing `ListAsync`. `ICertificationPageSource` gets a default `GetTotalPagesAsync` returning `null`. Existing test fakes keep compiling.
- **Progress goes to standard error.** Standard output of `list` (tab-separated rows) stays pipeable.
- **Optional receiver.** `DownloadOrchestrator.RunAsync` gets a trailing `IProgress<ProgressUpdate>? progress = null` parameter.
- **Progress never fails a run.** The orchestrator calls the receiver through a guarded helper that swallows exceptions.

## Architecture

```mermaid
flowchart LR
    subgraph Core
        O[DownloadOrchestrator]
        I[ICertificationProvider]
    end
    subgraph Microsoft
        P[MicrosoftProvider.ListAsync]
        C[PagedListCollector]
    end
    subgraph Cli
        D[DownloadCommand]
        L[ListCommand]
        R[ConsoleProgressReporter]
        F[ProgressFormatter]
    end
    D --> O
    L --> I
    O --> I
    I --> P --> C
    O -- ProgressUpdate --> R
    C -- ProgressUpdate --> R
    R --> F
    R -- stderr --> T[(Console.Error)]
```

## Components and Interfaces

### Core: `ProgressUpdate` (new, `CertDownloader.Core/ProgressUpdate.cs`)

```csharp
public enum ProgressPhase { List, Download }

public sealed record ProgressUpdate(
    ProgressPhase Phase,
    int Completed,
    int? Total,
    string? Message);
```

For the List phase, `Completed` is the number of pages read and `Message` carries the running certification count (for example `12 certifications`). For the Download phase, `Completed` is the number of finished certifications and `Message` is the title of the certification in progress.

### Core: `ICertificationProvider`

```csharp
Task<IReadOnlyList<Certification>> ListAsync(IProgress<ProgressUpdate>? progress, CancellationToken ct)
    => ListAsync(ct);
```

`MicrosoftProvider` implements this overload and passes `progress` to `PagedListCollector.CollectAsync`. The existing `ListAsync(ct)` calls the new overload with `null`.

### Core: `DownloadOrchestrator.RunAsync`

Signature: `RunAsync(provider, options, ct, IProgress<ProgressUpdate>? progress = null)`.

Flow:

1. Report `(List, 0, null, null)`.
2. Call `provider.ListAsync(progress, ct)`.
3. Report `(Download, 0, count, null)`.
4. For each certification, report `(Download, done, count, cert.Title)` before the work and `(Download, done + 1, count, cert.Title)` after it finishes, whether it was downloaded, skipped or failed. Retry attempts do not change the count.

A private `Report` method wraps `progress?.Report(...)` in try/catch so a faulty receiver cannot affect results.

### Microsoft: `PagedListCollector`

`CollectAsync` gains an optional `IProgress<ProgressUpdate>? progress = null`. After each `ReadCurrentPageAsync` it reports `(List, pageNumber, total, "<n> certifications")`, where `total` comes from `ICertificationPageSource.GetTotalPagesAsync` (default `null`). `PlaywrightPageSource` implements it by reading the highest numeric page button in the pagination control; if none parses, it returns `null`. The call is made once, after the first page is read.

### CLI: `ProgressFormatter` (new, pure)

```csharp
internal static class ProgressFormatter
{
    public static int? Percentage(int completed, int? total);   // null when total is null or <= 0
    public static string Format(ProgressUpdate update);
}
```

`Percentage` returns `Math.Clamp(completed * 100 / total, 0, 100)` using 64-bit arithmetic. `Format` produces:

- Download: `Downloading [ 42%] 5/12  <title>`
- List with total: `Listing [ 50%] page 2/4, 24 certifications`
- List without total: `Listing page 2, 24 certifications`

### CLI: `ConsoleProgressReporter` (new)

```csharp
internal sealed class ConsoleProgressReporter(TextWriter writer, bool interactive) : IProgress<ProgressUpdate>, IDisposable
{
    public void Report(ProgressUpdate update);
    public void Complete();   // ends an open line with a line break; idempotent
    public void Dispose() => Complete();
}
```

- Interactive: writes `\r` + padded line, no newline, so the line is redrawn. `Complete` writes the line break.
- Non-interactive: writes a line per update, except Download updates are written only when the percentage rose at least 10 points since the last written line or `Completed == Total`. List updates are always written (one per page).
- `interactive` is `!Console.IsErrorRedirected`.
- `Report` is guarded by a lock, because `IProgress<T>` may be called from any thread.

### CLI: command wiring

- A shared `--no-progress` option is added to `list` and `download`.
- `DownloadCommand` creates the reporter inside a `using`, passes it to `Orchestrator.RunAsync`, and disposes it before `RunSummaryPrinter.Print` so the summary starts on a new line.
- `ListCommand` does the same around `p.ListAsync(reporter, ct)`, before printing certifications.
- `CommandHelpers.RunAsync` error paths run after the `using` scope ends, so the error message follows a line break.

## Data Models

`ProgressUpdate` is the only new data type. No persisted data changes. The manifest format is unchanged.

## Error Handling

- A throwing `IProgress` receiver is caught in the orchestrator and collector helpers. The run continues and no failure is recorded.
- Cancellation and failures dispose the reporter through `using`, ending the line before the message is printed.
- `Total <= 0` yields no percentage, so there is no division by zero.
- `Completed > Total` or negative values are clamped.

## Testing Strategy

Tests use xUnit and FsCheck (already referenced, FsCheck.Xunit 3.6.0). Each property test runs at least 100 iterations (FsCheck default is 100; set `MaxTest = 100` explicitly). Each property test carries a tag comment: `Feature: progress-percentage-indicators, Property N: <text>`.

Example tests cover: orchestrator first updates (1.1), page total present/absent (1.3, 1.4), reporter line redraw versus new lines (3.2, 3.3), phase-end line break (3.5, 3.6), stderr-only writes (3.1, 4.3), and `--no-progress` (3.7). Command wiring (4.1, 4.2) and unchanged exit codes (4.4) are covered by existing tests plus a build check. The live Playwright page count reader is not unit-testable and is verified manually against the real site.

## Correctness Properties

### Property 1: List updates are one per page with cumulative counts

For any sequence of pages with card counts, `PagedListCollector.CollectAsync` reports exactly one List update per page read, page numbers run 1..N, and the certification count in each message equals the cumulative cards read so far.

**Validates: Requirements 1.2**

### Property 2: Download phase starts with the listed total

For any list of certifications, the first Download update has `Completed = 0` and `Total` equal to the list length.

**Validates: Requirements 1.5**

### Property 3: Completed count increases by one per certification

For any mix of downloaded, skipped and failed certifications, the sequence of Download completed counts after each certification is 1, 2, ..., N, never decreases, and ends at N.

**Validates: Requirements 1.6**

### Property 4: Title appears in begin-download updates

For any certification title, the Download update published before that certification is processed has a message containing the title, and the formatted line contains the title.

**Validates: Requirements 1.7, 2.6**

### Property 5: Progress receiver does not change results

For any set of certifications and outcomes, the `RunSummary` is the same whether the progress receiver is absent, normal, or throws on every call.

**Validates: Requirements 1.8, 4.5**

### Property 6: Percentage formula and bounds

For any completed count and any total greater than 0, `Percentage` equals the floor of `completed * 100 / total` clamped to 0..100; when `completed == total` it equals 100.

**Validates: Requirements 2.1, 2.3, 2.5**

### Property 7: No percentage without a usable total

For any update with a null total or a total of 0 or less, the formatted line contains no `%` character and no exception is thrown.

**Validates: Requirements 2.2, 2.4**

### Property 8: Non-interactive throttling

For any sequence of non-decreasing Download updates written in non-interactive mode, each written line's percentage is at least 10 points above the previous written line's, except the final line where `Completed == Total`.

**Validates: Requirements 3.4**
