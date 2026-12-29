# Design Document

## Overview

This design replaces Back4App (Parse Server) with Supabase (Postgres plus PostgREST) as the backend of `CertDownloader.Sync`. It covers two commands:

- `sync <provider>`: copies `manifest.json` entries to the backend (writes).
- `linkedin-sync <provider>`: reads the same records to drive LinkedIn (read only). The command is specified in `back4app-linkedin-sync` and is not yet implemented, so it is built directly against Supabase.

Key decisions:

- **Replace, not add.** All Back4App code, environment variables and documentation are removed. The old specs `back4app-manifest-sync` and `back4app-linkedin-sync` stay as history. Where they conflict with this spec, this spec wins.
- **Plain `HttpClient` against PostgREST.** No Supabase SDK. The calls are small (filtered GET, POST, PATCH) and the project already uses plain REST with its own retry helper.
- **Same record model.** The table has one row per certification, with the same logical fields as the Back4App class: `Source`, `SourceCertificationId`, `Name`, `Link`, `AchievedDate`, `Expiration`. `SyncKey` stays `<Source>:<SourceCertificationId>`. The planner, `SourceMap`, `SyncKey`, `Batcher`, `SyncReporter` and `SyncRunner` keep their behavior.
- **Native `date` columns.** Back4App stored timestamps, which forced the time-of-day handling in `RecordMapper`. Postgres `date` stores only the calendar date, so dates are sent and read as `yyyy-MM-dd`.
- **One request per write.** PostgREST bulk upserts null-fill keys that are missing from some rows, which would break the rule "an absent value never clears a stored one". Each create is a `POST` of one row and each update is a `PATCH` of one row, so failures are isolated per entry. `WriteBatchAsync` sends the requests of a batch sequentially.
- **Planner decides, database protects.** The planner picks create or update. A unique constraint on `(source, source_certification_id)` stops duplicates if two runs overlap.
- **Two keys, two privilege levels.** `sync` uses a Supabase secret key (`sb_secret_...`, bypasses Row Level Security). `linkedin-sync` uses the publishable key (`sb_publishable_...`) and a select-only policy. `linkedin-sync` never reads `SUPABASE_SECRET_KEY`, so it cannot write by construction.
- **Key header rule.** New-format keys are not JWTs. The client always sends `apikey`, and sends `Authorization: Bearer` only when the key looks like a JWT (legacy `anon` or `service_role` keys), which keeps both key formats working ([Supabase docs on API keys](https://supabase.com/docs/guides/getting-started/migrating-to-new-api-keys)).
- **No data copy.** Existing Back4App data is not migrated. Running `sync` repopulates the table because the sync is idempotent.

## Architecture

```mermaid
flowchart LR
    subgraph Sync[CertDownloader.Sync]
        P[Program.cs] --> SC[SyncCommand]
        P --> LC[LinkedInSyncCommand]
        SC --> S1[SupabaseSettings.FromEnvironment]
        LC --> S2[SupabaseSettings.FromEnvironmentReadOnly]
        SC --> R[SyncRunner]
        R --> PL[SyncPlanner]
        R --> B[Batcher]
        R --> I[ICertificationStore]
        LC --> I
        I --> C[SupabaseClient]
        C --> M[RecordMapper]
    end
    C -->|HTTPS PostgREST| DB[(Supabase Postgres: api.certifications)]
```

Run flow of `sync` (unchanged except the backend):

1. Parse `sync <provider> [--output <dir>] [--dry-run]`.
2. Read and validate settings (exit 3 on failure, before any network call).
3. Load the manifest (exit 3 if missing or invalid). If it is empty, report and exit 0.
4. Detect duplicate sync keys (exit 3).
5. `GetByProviderAsync` pages through the provider's rows.
6. Build the plan. Unless dry run, send creates and updates in batches of at most 50, one request per write.
7. Print the summary. Exit 0, 1 or 3.

## Components and Interfaces

All types are in namespace `CertDownloader.Sync` in `src/CertDownloader.Sync/`.

### Renames

| Before | After |
|---|---|
| `Back4AppSettings` (`Back4AppSettings.cs`) | `SupabaseSettings` (`SupabaseSettings.cs`) |
| `Back4AppClient` (`Back4AppClient.cs`) | `SupabaseClient` (`SupabaseClient.cs`) |
| `IBack4AppClient` | `ICertificationStore` |
| `RemoteRecord.ObjectId`, `UpdateAction.ObjectId` | `RemoteRecord.Id`, `UpdateAction.Id` |
| `FakeBack4AppClient` (tests) | `FakeCertificationStore` |
| `Back4AppSettings*Tests` (tests) | `SupabaseSettings*Tests` |

`BackendAuthenticationException`, `BackendRequestException`, `WriteResult`, `SyncAction` types and `SyncKey` keep their names.

### Settings

```csharp
public sealed record SupabaseSettings(Uri Url, string ApiKey, string Table)
{
    public const string UrlVariable = "SUPABASE_URL";
    public const string SecretKeyVariable = "SUPABASE_SECRET_KEY";
    public const string PublishableKeyVariable = "SUPABASE_PUBLISHABLE_KEY";
    public const string TableVariable = "SUPABASE_TABLE";
    public const string DefaultTable = "certifications";

    // For `sync`. Requires SUPABASE_URL and SUPABASE_SECRET_KEY.
    public static SupabaseSettings FromEnvironment(Func<string, string?> getVar);

    // For `linkedin-sync`. Requires SUPABASE_URL and SUPABASE_PUBLISHABLE_KEY.
    // Never reads SUPABASE_SECRET_KEY.
    public static SupabaseSettings FromEnvironmentReadOnly(Func<string, string?> getVar);

    public override string ToString();   // ApiKey shown as ***
}
```

Both factories throw `SyncConfigurationException` naming the variable when:

- `SUPABASE_URL` or the key variable is null, empty or whitespace.
- `SUPABASE_URL` is not an absolute HTTPS URL. A trailing slash and a trailing `/rest/v1` are accepted and normalized away.
- `SUPABASE_TABLE` is set and does not match `^[A-Za-z_][A-Za-z0-9_]{0,62}$`. The table name goes into a URL path, so the pattern also blocks path and query injection.

An unset or blank `SUPABASE_TABLE` becomes `certifications`.

### Client

```csharp
public interface ICertificationStore
{
    Task<IReadOnlyList<RemoteRecord>> GetByProviderAsync(string provider, CancellationToken ct);
    Task<IReadOnlyList<WriteResult>> WriteBatchAsync(IReadOnlyList<SyncAction> writes, CancellationToken ct);
}

public sealed class SupabaseClient : ICertificationStore
{
    public SupabaseClient(HttpClient http, SupabaseSettings settings,
        Func<TimeSpan, CancellationToken, Task>? delay = null);
}
```

`SupabaseClient` requests, with `{base}` = `{Url origin}/rest/v1` and `{table}` the configured table in the `api` schema. Every request carries `Accept-Profile: api`, and every write also carries `Content-Profile: api`:

| Operation | Request |
|---|---|
| Read | `GET {base}/{table}?select=id,source,source_certification_id,name,link,achieved_date,expiration&source=eq.<Source>&order=id&limit=1000&offset=<n>`. Pages repeat with `offset += rows returned` until a page is empty. The stop rule is "empty page", not "fewer than 1000 rows", because the project's PostgREST `max-rows` setting may be lower than 1000. |
| Create | `POST {base}/{table}` with a JSON object body and `Prefer: return=minimal`. |
| Update | `PATCH {base}/{table}?id=eq.<id>` with a JSON object body and `Prefer: return=representation`. An empty array in the response means the row does not exist and the write is reported as failed ("row not found"). |

Headers on every request: `apikey: <key>`, plus `Authorization: Bearer <key>` only when the key has three dot-separated base64url segments starting with `eyJ`. Query values are escaped with `Uri.EscapeDataString`.

`WriteBatchAsync` sends one request per action in order. A `BackendRequestException` for one action becomes a failed `WriteResult` for that action and the loop continues. A `BackendAuthenticationException` and cancellation propagate.

Retry and errors (same helper shape as today):

- 401 and 403 throw `BackendAuthenticationException`. No retry.
- 429, 500, 502, 503, 504 and `HttpRequestException` retry. Three attempts in total, delay `2^(attempt-1)` seconds, delay function injectable.
- Any other non-success status throws `BackendRequestException`.
- Error bodies from PostgREST are JSON `{ "code", "message", "details", "hint" }`. The message shown is `message (code <code>)`, or the raw body when it is not that shape. Every message is scrubbed of the API key.

The client holds only `SupabaseSettings`. The read-only instance created for `linkedin-sync` has the publishable key, so even a bug that called `WriteBatchAsync` would be rejected by Row Level Security.

### Record mapping

```csharp
public static class RecordMapper
{
    public static JsonObject ToCreatePayload(string provider, ManifestEntry entry);
    public static JsonObject ToUpdatePayload(ManifestEntry entry, RemoteRecord? remote = null);
    public static RemoteRecord FromJson(JsonObject row);
}
```

Column mapping:

| Column | Type | Source |
|---|---|---|
| `id` | `uuid`, primary key | generated by Postgres |
| `source` | `text`, not null | `SourceMap.For(provider)` (for example `Azure`) |
| `source_certification_id` | `text`, not null | `SyncKey.SourceId(entry)` |
| `name` | `text`, not null | `entry.Title` |
| `link` | `text`, null | `entry.ShareLink` |
| `achieved_date` | `date`, null | `entry.StartDate` as `yyyy-MM-dd` |
| `expiration` | `date`, null | `entry.ExpirationDate` as `yyyy-MM-dd` |
| `created_at` | `timestamptz`, default `now()` | generated by Postgres |

Rules, carried over from the Back4App mapper:

- **Create payload:** `source`, `source_certification_id` and `name` always. `link`, `achieved_date` and `expiration` only when the manifest has a value.
- **Update payload:** `name` always. `link`, `achieved_date` and `expiration` only when the manifest has a value that differs from the remote value. No key is ever sent as `null`, so a stored value is never cleared.
- **Read:** `FromJson` builds `RemoteRecord(Id, SyncKey = $"{source}:{source_certification_id}", Name, Link, AchievedDate, Expiration)`. A `date` string is parsed with `DateOnly.ParseExact("yyyy-MM-dd")`. A JSON `null` or a missing column is `null`. A row without `id`, `source` or `source_certification_id` throws `FormatException`.

### Unchanged components

`SyncPlanner`, `SyncPlan`, `Batcher`, `SyncRunner`, `SyncReporter`, `SyncKey`, `SourceMap`, `SyncExitCodes` and the exit codes (0 success, 1 failures, 3 configuration, 130 cancelled) change only by the renames above.

### Command wiring

- `Program.cs` builds `settings => new SupabaseClient(http, settings)` for `sync`. The `sync` command keeps `<provider>`, `--output` and `--dry-run`. The command description changes to "Sync a provider manifest to Supabase."
- `SyncCommand.RunAsync` calls `SupabaseSettings.FromEnvironment`. Redaction covers the API key.
- `linkedin-sync` (from the LinkedIn spec) calls `SupabaseSettings.FromEnvironmentReadOnly`, creates `new SupabaseClient(http, settings)` and calls only `GetByProviderAsync`. A `BackendAuthenticationException` prints: "Supabase rejected the request. Check SUPABASE_PUBLISHABLE_KEY and that the api.certifications table has a select policy for the anon role." It exits with code 3 before the browser opens.

### LinkedIn spec deltas

Only these statements of `back4app-linkedin-sync` change. Everything else in it stays.

| Back4App wording | Supabase replacement |
|---|---|
| `Back4AppSettings.FromEnvironmentReadOnly`, `BACK4APP_APP_ID`, `BACK4APP_REST_API_KEY` | `SupabaseSettings.FromEnvironmentReadOnly`, `SUPABASE_URL`, `SUPABASE_PUBLISHABLE_KEY` |
| `BACK4APP_MASTER_KEY` is ignored | `SUPABASE_SECRET_KEY` is ignored |
| `Back4AppClient.GetByProviderAsync` | `SupabaseClient.GetByProviderAsync` |
| 401 or 403: "class must allow read access for the REST API key" | 401 or 403: "table needs a select policy for the anon role" |
| `X-Parse-REST-API-Key` header and no `X-Parse-Master-Key` header | `apikey` header and no secret key sent |

### Database setup
The tool does not create the table. Another component manages `api.certifications` and its Row Level Security policies. The expected columns are `id`, `source`, `source_certification_id`, `name`, `link`, `achieved_date`, `expiration` and `created_at`, with a unique key on `source` and `source_certification_id`. The `api` schema must be exposed in the Supabase API settings. Read access for the publishable key depends on a select policy set by that component.
## Data Models

- `SupabaseSettings(Url, ApiKey, Table)`, immutable, `ToString` hides the key.
- `RemoteRecord(Id, SyncKey, Name, Link, AchievedDate, Expiration)`. `Id` is the row `uuid` as a string.
- `CreateAction`, `UpdateAction(SyncKey, Id, Entry, Remote)`, `UnchangedAction`, `SyncPlan`, `SyncReport`, `WriteResult`: as today.

## Error Handling

| Situation | Behavior | Exit code |
|---|---|---|
| `SUPABASE_URL` or key variable missing or blank | Error naming the variable, no network | 3 |
| `SUPABASE_URL` not absolute HTTPS | Error, no network | 3 |
| `SUPABASE_TABLE` not a valid identifier | Error, no network | 3 |
| Manifest missing or invalid JSON | Error naming the path | 3 |
| Empty manifest | Message | 0 |
| Duplicate sync key | Error naming the key, no writes | 3 |
| HTTP 401 or 403 | Authentication error, no retry (for `linkedin-sync` the select-policy hint) | 3 |
| HTTP 429, 5xx, network error | Retry, 3 attempts in total, then that write is a failed entry | 1 at end |
| Other HTTP error such as 400, 404 or 409 | That write is a failed entry with the PostgREST message, others continue | 1 at end |
| Update matches no row | That write is a failed entry ("row not found") | 1 at end |
| Unexpected read response | `FormatException`, message printed | 1 |
| Ctrl+C | Cancellation token stops further requests | 130 |

The API key is redacted from every message by the existing redaction code, extended to the new key.

## Testing Strategy

Tests are in `tests/CertDownloader.Tests` with xUnit and FsCheck.Xunit. Property tests run at least 100 iterations (`MaxTest = 100`) and carry the comment `// Feature: supabase-migration, Property N: <title>`. The existing Back4App property tests for the planner, idempotence, failure isolation, dry run and redaction are renamed and re-tagged to the matching properties below. No test touches the network.

| Area | Strategy |
|---|---|
| Settings validation, key headers, mapping, paging, planner, idempotence, failure isolation, dry run, redaction | Property-based tests (Properties 1 to 12) |
| Default table, status handling (401, 403, 429, 5xx, 400, 409), retry count, one request per write, row not found, exit codes, duplicate keys, `sync` parsing, `linkedin-sync` wiring and select-policy message | Example tests with a fake `HttpMessageHandler` or `FakeCertificationStore` |
| SQL migration | Example test that reads the file and checks the table, unique constraint, RLS statement and absence of write policies |
| No leftover Back4App references | Repository search in review and the build |
| README | Manual review |
| Real Supabase project | Manual smoke run: apply the SQL, run `sync microsoft`, run it again and see no changes, then `sync microsoft --dry-run` |

Requirement coverage: 1.1 to 1.6 (Property 1, examples), 2.1 to 2.4 (Properties 2, 7), 3.1 to 3.5 (migration example test), 4.1 to 4.3 (Properties 5, 6, 7), 5.1 to 5.7 (Properties 3, 4, 10, 11, examples), 6.1 to 6.5 (Properties 8, 9, examples), 7.1 to 7.4 (Property 12, examples), 8.1 to 8.3 (examples), 9.1 to 9.3 (review, examples), 10.1 (review).

## Correctness Properties

A property is a statement that holds for all valid inputs. Each is implemented by one property-based test.

### Property 1: Write-settings validation

*For any* environment, `SupabaseSettings.FromEnvironment` throws `SyncConfigurationException` iff `SUPABASE_URL` is blank or not an absolute HTTPS URL, or `SUPABASE_SECRET_KEY` is blank, or `SUPABASE_TABLE` is set to a non-blank string that is not a valid identifier. Otherwise it returns settings with the supplied URL and key and the supplied table, or `certifications` when the table is unset or blank.

**Validates: Requirements 1.2, 1.3, 1.4, 1.5, 1.6**

### Property 2: Read-only settings never carry the secret key

*For any* environment, `FromEnvironmentReadOnly` throws iff `SUPABASE_URL` or `SUPABASE_PUBLISHABLE_KEY` is invalid by the same rules, and otherwise returns settings whose key equals `SUPABASE_PUBLISHABLE_KEY`, whatever `SUPABASE_SECRET_KEY` holds.

**Validates: Requirements 2.1, 2.2, 2.3**

### Property 3: Create payload shape

*For any* provider and manifest entry, `ToCreatePayload` contains `source`, `source_certification_id` and `name` equal to the entry's values. It contains `link`, `achieved_date` and `expiration` iff the entry has the matching value, dates are formatted `yyyy-MM-dd`, and no value is JSON `null`.

**Validates: Requirements 5.1, 5.3**

### Property 4: Update payload never clears a value

*For any* manifest entry and remote record, `ToUpdatePayload` contains `name`. It contains `link`, `achieved_date` or `expiration` iff the entry has that value and it differs from the remote value. Dates are formatted `yyyy-MM-dd`, and no value is JSON `null`.

**Validates: Requirements 5.2, 5.3**

### Property 5: Row mapping round trip

*For any* manifest entry, a row built from `ToCreatePayload` plus a generated `id`, parsed with `RecordMapper.FromJson`, yields a record whose `SyncKey` is `<Source>:<SourceCertificationId>`, whose `Name`, `Link`, `AchievedDate` and `Expiration` equal the entry's, and whose `Id` is the generated id. A missing or `null` optional column reads as `null`.

**Validates: Requirements 4.2**

### Property 6: Paged read returns every row

*For any* set of rows for a provider and any server page cap between 1 and 1000, `GetByProviderAsync` against a fake paging server returns exactly that set, and only rows of the requested source.

**Validates: Requirements 4.1**

### Property 7: Request headers and methods follow the key rule

*For any* API key string and any read or write call, every request carries `apikey` equal to the key, carries `Authorization: Bearer <key>` iff the key is JWT-shaped, and carries no other credential header. *For any* read through a client built from read-only settings, every request uses the GET method.

**Validates: Requirements 2.4, 4.3**

### Property 8: Plan classifies every entry correctly

*For any* provider, manifest entries with distinct sync keys and remote records, the plan has exactly one action per entry. The action is Create when no remote record has the key, Update when one has it and an entry value that is present differs (a missing manifest value never counts as a difference), and Unchanged otherwise. No action refers to a remote record without a manifest entry.

**Validates: Requirements 6.1, 6.3**

### Property 9: Sync is idempotent

*For any* manifest with distinct sync keys and any initial remote state, after one run against a fake store that applies writes successfully, a second run reports zero creates and zero updates, and the store state is unchanged by the second run.

**Validates: Requirements 6.2**

### Property 10: Failures are isolated per write

*For any* manifest and any subset of writes that the fake store fails, the runner reports exactly the failed sync keys, applies every other write, and the exit code is 1 iff the subset is non-empty.

**Validates: Requirements 5.4**

### Property 11: Dry run performs no writes

*For any* manifest and remote state, a dry run issues zero write calls and reports counts equal to the number of Create, Update and Unchanged actions in the plan.

**Validates: Requirements 5.5**

### Property 12: Secrets never appear in output

*For any* API key and any run outcome (success, per-entry failure, HTTP error body that echoes the key), all reporter output and all exception messages shown to the user contain no occurrence of the key.

**Validates: Requirements 7.4**
