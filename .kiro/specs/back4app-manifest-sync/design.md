# Design Document

## Overview

`CertDownloader.Sync` is a new console project that reads a provider's `manifest.json` and upserts its entries into a Back4App (Parse Server) class through the Parse REST API. Only metadata is synced. The design splits the work into pure logic (settings validation, key computation, planning, payload mapping, batching) and thin I/O (manifest loading, HTTP client). Pure logic is covered by property tests. The HTTP client is covered by example tests with a fake `HttpMessageHandler`.

Key decisions:

- **Separate executable.** A new project `src/CertDownloader.Sync` references only `CertDownloader.Core`, so it does not pull in Playwright. It reuses `ManifestStore`, `ManifestEntry` and `AppConfiguration` loading for `outputDirectory`.
- **Plain `HttpClient` against the Parse REST API.** No Parse SDK. REST is small enough here (query, batch) and avoids a heavy dependency.
- **Deterministic `syncKey` field.** Each Remote_Record stores `syncKey = "<provider>:<certificationId>"`. Lookup is done by fetching all records of the provider and matching in memory, so no unique index is required at first. Users may add a unique index on `syncKey` in the Back4App dashboard for extra protection.
- **Secrets from environment variables only.** Nothing is written to `certdownloader.json`.
- **Idempotent by comparison.** The planner compares five fields and emits `Unchanged` when all match.
- **No deletes.** Remote records without a manifest entry are left alone.
- **System.CommandLine** for parsing, matching the existing CLI.

## Architecture

```mermaid
flowchart LR
    CLI[Program / SyncCommand] --> Settings[Back4AppSettings.FromEnvironment]
    CLI --> Load[ManifestStore.Load]
    CLI --> Runner[SyncRunner]
    Runner --> Client[IBack4AppClient]
    Client --> Http[Back4AppClient + HttpClient]
    Runner --> Planner[SyncPlanner]
    Runner --> Batcher[Batcher]
    Http --> Parse[(Back4App Parse REST API)]
```

Run flow:

1. Parse `sync <provider> [--output <dir>] [--dry-run]`.
2. Validate settings (exit 3 on failure, before any network call).
3. Load the manifest (exit 3 if missing or invalid). If empty, report and exit 0.
4. Validate unique sync keys (exit 3 on duplicate).
5. Fetch remote records for the provider (paged).
6. Build the `SyncPlan`.
7. Unless dry run, send create and update operations in batches of at most 50.
8. Print summary and return exit code 0, 1 or 3.

## Components and Interfaces

```csharp
public sealed record Back4AppSettings(string AppId, string RestApiKey, Uri ServerUrl, string ClassName)
{
    public static Back4AppSettings FromEnvironment(Func<string, string?> getVar); // throws SyncConfigurationException
}

public sealed record RemoteRecord(string ObjectId, string SyncKey, string Title,
    string RelativePdfPath, string Sha256, string? ShareLink, DateTimeOffset DownloadedAt);

public abstract record SyncAction(string SyncKey);
public sealed record CreateAction(string SyncKey, ManifestEntry Entry) : SyncAction(SyncKey);
public sealed record UpdateAction(string SyncKey, string ObjectId, ManifestEntry Entry) : SyncAction(SyncKey);
public sealed record UnchangedAction(string SyncKey) : SyncAction(SyncKey);

public sealed record SyncPlan(IReadOnlyList<SyncAction> Actions);

public static class SyncKey { public static string For(string provider, string certificationId); }

public static class SyncPlanner
{
    // Throws DuplicateSyncKeyException when two entries share a key.
    public static SyncPlan Plan(string provider, IReadOnlyList<ManifestEntry> entries, IReadOnlyList<RemoteRecord> remote);
}

public static class RecordMapper
{
    public static JsonObject ToCreatePayload(string provider, ManifestEntry entry);
    public static JsonObject ToUpdatePayload(ManifestEntry entry);   // shareLink null => {"__op":"Delete"}
    public static RemoteRecord FromJson(JsonObject obj);
}

public static class Batcher
{
    public static IReadOnlyList<IReadOnlyList<T>> Chunk<T>(IReadOnlyList<T> items, int size = 50);
}

public sealed record WriteResult(string SyncKey, bool Success, string? Error);

public interface IBack4AppClient
{
    Task<IReadOnlyList<RemoteRecord>> GetByProviderAsync(string provider, CancellationToken ct);
    Task<IReadOnlyList<WriteResult>> WriteBatchAsync(IReadOnlyList<SyncAction> writes, CancellationToken ct);
}

public sealed class SyncRunner
{
    public Task<SyncReport> RunAsync(string provider, IReadOnlyList<ManifestEntry> entries, bool dryRun, CancellationToken ct);
}

public sealed record SyncReport(int Created, int Updated, int Unchanged, IReadOnlyList<WriteResult> Failures);
```

`Back4AppClient` implements `IBack4AppClient` over `HttpClient`:

- **Query:** `GET {server}/classes/{class}?where={"provider":"<p>"}&limit=1000&skip=<n>&order=objectId`, repeated until a page returns fewer than 1000 records.
- **Batch:** `POST {server}/batch` with `{"requests":[{"method":"POST","path":"/classes/<class>","body":{...}},{"method":"PUT","path":"/classes/<class>/<objectId>","body":{...}}]}`. The response is an array whose items hold either `success` or `error`. Items map back to actions by index.
- **Headers:** `X-Parse-Application-Id` and `X-Parse-REST-API-Key` on every request. Values are never logged.
- **Retry:** a small retry helper retries 429, 500, 502, 503, 504 and `HttpRequestException` with exponential backoff, 3 attempts total. 401 and 403 throw `BackendAuthenticationException`. The delay function is injectable so tests do not sleep.
- **Parse paths:** the batch `path` must include the Parse mount prefix when the server URL has a path component. The client builds paths from `ServerUrl.AbsolutePath` to keep that correct.

Parse class fields:

| Field | Parse type | Source |
|---|---|---|
| `syncKey` | String | `<provider>:<CertificationId>` |
| `provider` | String | provider name |
| `certificationId` | String | `CertificationId` |
| `title` | String | `Title` |
| `relativePdfPath` | String | `RelativePdfPath` |
| `sha256` | String | `Sha256` |
| `shareLink` | String, optional | `ShareLink` |
| `downloadedAt` | Date (`{"__type":"Date","iso":"..."}`) | `DownloadedAt` in UTC ISO 8601 |

Date comparison uses UTC instant equality. Parse stores milliseconds, so the mapper truncates `DownloadedAt` to milliseconds in both the payload and the comparison to keep reruns idempotent.

Exit codes follow the existing CLI: 0 success, 1 one or more entries failed, 3 configuration or manifest error.

## Data Models

The manifest model is the existing `ManifestEntry`. The new records above are immutable and hold no secrets except `Back4AppSettings`, which overrides `ToString` to redact `AppId` and `RestApiKey`. Console output goes through a `SyncReporter` that only prints sync keys, counts and error messages. Error messages from Parse responses are scrubbed of the header values before printing.

## Error Handling

| Situation | Behavior |
|---|---|
| Missing or blank `BACK4APP_APP_ID` or `BACK4APP_REST_API_KEY` | Error naming the variable, exit 3, no network |
| Server URL not absolute HTTPS | Error, exit 3, no network |
| Manifest missing or invalid JSON | Error naming the path, exit 3 |
| Empty manifest | Message, exit 0 |
| Duplicate sync key | Error naming the key, exit 3, no writes |
| 401 or 403 | Authentication error, exit 3, no retry |
| 429, 5xx, network error | Retry up to 3 attempts total, then treated as a failed batch: every entry in it is recorded as failed |
| Per-operation error inside a batch response | That entry is recorded as failed, others continue |
| Any failures at the end | List failed sync keys with messages, exit 1 |
| Ctrl+C | Cancellation token stops further requests, non-zero exit |

## Testing Strategy

Tests go in `tests/CertDownloader.Tests`, using xUnit and FsCheck.Xunit, as in the existing suite. Property tests run at least 100 iterations (FsCheck default is 100; set `MaxTest = 100` explicitly where needed). Each property test carries a comment `Feature: back4app-manifest-sync, Property N: <text>`.

- **Property tests:** planner, mapper round trip, batcher, settings validation, paged fetch, idempotence, dry run, batch error isolation.
- **Example tests:** environment defaults and overrides, manifest path resolution and `--output` override, headers on every request, retry and no-retry statuses, summary output and exit codes.
- **Edge-case tests:** missing manifest, invalid JSON, empty manifest, duplicate keys, null vs missing share link, 401/403, cancellation.
- **Not unit tested:** solution membership, target framework, project references and README content. These are checked by the build (`dotnet build CertDownloader.sln`) and review.

An in-memory `FakeBack4AppClient` (implements `IBack4AppClient`, stores records in a dictionary, honors paging and batch error injection) is used for runner-level properties. `Back4AppClient` itself is tested with a fake `HttpMessageHandler`. No test touches the network.

## Correctness Properties

*A property is a characteristic or behavior that should hold true across all valid executions of the system. It is a formal statement of what the system should do, bridging human-readable specifications and machine-verifiable guarantees.*

### Property 1: Plan classifies every entry correctly

*For any* provider name, any list of manifest entries with distinct sync keys, and any list of remote records, `SyncPlanner.Plan` SHALL return exactly one action per entry, where the action is Create when no remote record has the entry's sync key, Update when a remote record has the key and at least one of title, relativePdfPath, sha256, shareLink or downloadedAt differs (with null and missing share link equal), and Unchanged otherwise. The plan SHALL contain no action for remote records whose sync key matches no entry, and no two Create actions SHALL share a sync key.

**Validates: Requirements 3.2, 3.3, 3.4, 3.5, 3.6, 3.8, 6.2**

### Property 2: Record mapping round trip

*For any* manifest entry, mapping it to a create payload and parsing the resulting JSON back with `RecordMapper.FromJson` SHALL yield a record whose title, relativePdfPath, sha256, shareLink and downloadedAt (truncated to milliseconds, as an instant) equal the entry's, whose `syncKey` equals `<provider>:<id>`, and whose `downloadedAt` is encoded as a Parse Date object.

**Validates: Requirements 4.1, 4.3**

### Property 3: Settings validation rejects invalid input

*For any* environment in which the application id or the REST API key is null, empty or whitespace, or the server URL is not an absolute HTTPS URL, `Back4AppSettings.FromEnvironment` SHALL throw a configuration exception before any request is made. *For any* environment with non-blank credentials and an absolute HTTPS URL (or no URL), it SHALL return settings with the supplied values or the defaults.

**Validates: Requirements 2.3, 2.4, 2.5, 2.6, 2.7, 2.8**

### Property 4: Batching preserves operations and respects the size limit

*For any* list of write actions, `Batcher.Chunk` SHALL return batches that each contain between 1 and 50 items and whose concatenation equals the input list in order.

**Validates: Requirements 4.5**

### Property 5: Paged fetch returns every record

*For any* set of remote records and any server page size, `Back4AppClient.GetByProviderAsync` against a fake paging server SHALL return exactly that set of records.

**Validates: Requirements 3.1**

### Property 6: Dry run performs no writes

*For any* manifest and any remote state, a dry run through `SyncRunner` SHALL issue zero write operations to the client and SHALL report counts equal to the number of Create, Update and Unchanged actions in the plan.

**Validates: Requirements 4.7, 4.8**

### Property 7: Sync is idempotent

*For any* manifest with distinct sync keys and any initial remote state, running `SyncRunner` twice against an in-memory fake that applies writes successfully SHALL report zero Create and zero Update actions on the second run, and the remote state after the second run SHALL equal the state after the first run.

**Validates: Requirements 6.1**

### Property 8: Failures are isolated per entry

*For any* manifest and any subset of write operations that the fake client fails, `SyncRunner` SHALL report exactly the failed sync keys as failures, SHALL still apply every non-failing write, and the resulting exit code SHALL be 1 when the subset is non-empty and 0 otherwise.

**Validates: Requirements 5.3, 5.4, 5.5**

### Property 9: Secrets never appear in output

*For any* application id and REST API key values and any run outcome (success, per-entry failure, HTTP error), all text written by the reporter and the exception messages shown to the user SHALL NOT contain either secret value.

**Validates: Requirements 2.9**
