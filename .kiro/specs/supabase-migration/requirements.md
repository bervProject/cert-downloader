# Requirements Document

## Introduction

This feature replaces Back4App (Parse Server) with Supabase as the backend of `CertDownloader.Sync`. It covers the `sync` command, which writes manifest entries to the backend, and the `linkedin-sync` command, which reads the same records to update LinkedIn. Existing Back4App data is not copied. Running `sync` repopulates the Supabase table.

## Glossary

- **Sync_Tool**: The `sync` command of the `CertDownloader.Sync` console project. It writes manifest entries to the Supabase_Table.
- **LinkedIn_Sync_Tool**: The `linkedin-sync` command of the `CertDownloader.Sync` console project. It reads records from the Supabase_Table and never writes to it.
- **Supabase_Table**: The Postgres table that holds one row per certification. Its name defaults to `certifications`.
- **Supabase_Client**: The component that sends HTTPS requests to the Supabase REST API (PostgREST) for the Supabase_Table.
- **Write_Settings**: The settings of the Sync_Tool, read from environment variables `SUPABASE_URL`, `SUPABASE_SECRET_KEY` and `SUPABASE_TABLE`.
- **Read_Only_Settings**: The settings of the LinkedIn_Sync_Tool, read from environment variables `SUPABASE_URL`, `SUPABASE_PUBLISHABLE_KEY` and `SUPABASE_TABLE`.
- **Secret_Key**: A Supabase API key that bypasses Row Level Security. It is the value of `SUPABASE_SECRET_KEY`.
- **Publishable_Key**: A Supabase API key that is subject to Row Level Security. It is the value of `SUPABASE_PUBLISHABLE_KEY`.
- **JWT_Shaped_Key**: An API key made of three dot-separated segments that starts with `eyJ`, such as a legacy `anon` or `service_role` key.
- **Record_Mapper**: The component that converts manifest entries to Supabase_Table row payloads and rows to Remote_Records.
- **Remote_Record**: A row of the Supabase_Table as read by the Supabase_Client: Id, Sync_Key, Name, Link, AchievedDate and Expiration.
- **Sync_Key**: The text `<Source>:<SourceCertificationId>` that identifies a certification.
- **Manifest**: The file `<output>/<provider>/manifest.json` that lists downloaded certifications.
- **Sync_Planner**: The component that classifies each Manifest entry as Create, Update or Unchanged.
- **Sync_Runner**: The component that runs the plan, applies the writes and builds the Sync_Report.
- **Sync_Report**: The counts of created, updated and unchanged entries and the list of failed Sync_Keys.
- **Reporter**: The component that prints the Sync_Report and error messages.
- **Test_Suite**: The xUnit and FsCheck tests in `tests/CertDownloader.Tests`.
- **README**: The file `README.md` at the repository root.
- **Api_Schema**: The Postgres schema `api`, which holds the certifications table and is exposed through the Supabase API.

## Requirements

### Requirement 1: Sync settings

**User Story:** As a user running the sync, I want it configured through environment variables, so that no credentials are stored in the repository.

#### Acceptance Criteria

1. WHEN the Sync_Tool starts, THE Sync_Tool SHALL read the Write_Settings from the environment variables `SUPABASE_URL`, `SUPABASE_SECRET_KEY` and `SUPABASE_TABLE`.
2. IF `SUPABASE_URL` is missing or blank, THEN THE Sync_Tool SHALL print an error naming `SUPABASE_URL` and exit with code 3 before sending any request.
3. IF `SUPABASE_SECRET_KEY` is missing or blank, THEN THE Sync_Tool SHALL print an error naming `SUPABASE_SECRET_KEY` and exit with code 3 before sending any request.
4. IF `SUPABASE_URL` is not an absolute HTTPS URL, THEN THE Sync_Tool SHALL print an error naming `SUPABASE_URL` and exit with code 3 before sending any request.
5. WHERE `SUPABASE_TABLE` is missing or blank, THE Sync_Tool SHALL use the table name `certifications`.
6. IF `SUPABASE_TABLE` is not a Postgres identifier of 1 to 63 characters made of letters, digits and underscores that does not start with a digit, THEN THE Sync_Tool SHALL print an error naming `SUPABASE_TABLE` and exit with code 3 before sending any request.

### Requirement 2: Read-only settings for the LinkedIn sync

**User Story:** As a user running the LinkedIn sync, I want it to hold only a read-only key, so that it cannot change my data.

#### Acceptance Criteria

1. WHEN the LinkedIn_Sync_Tool starts, THE LinkedIn_Sync_Tool SHALL read the Read_Only_Settings from the environment variables `SUPABASE_URL`, `SUPABASE_PUBLISHABLE_KEY` and `SUPABASE_TABLE`, and SHALL apply the validation rules of requirements 1.2, 1.4, 1.5 and 1.6 to `SUPABASE_URL` and `SUPABASE_TABLE`.
2. IF `SUPABASE_PUBLISHABLE_KEY` is missing or blank, THEN THE LinkedIn_Sync_Tool SHALL print an error naming `SUPABASE_PUBLISHABLE_KEY` and exit with code 3 before sending any request.
3. THE LinkedIn_Sync_Tool SHALL ignore the environment variable `SUPABASE_SECRET_KEY` and SHALL NOT send its value in any request.
4. THE LinkedIn_Sync_Tool SHALL send only HTTP GET requests to Supabase.

### Requirement 3: Database schema

**User Story:** As a user, I want the tool to use the table that another component manages, so that the tool does not create or alter database objects.

#### Acceptance Criteria

1. THE SupabaseClient SHALL send the header Accept-Profile: api on every request and the header Content-Profile: api on every write.
2. THE tool SHALL NOT create, alter or drop any database object, and THE repository SHALL NOT contain a SQL migration for the certifications table.
3. THE README SHALL state that the table is managed by another component and lives in the Api_Schema.

### Requirement 4: Reading records

**User Story:** As a user, I want the existing records of a provider read from Supabase, so that the sync can decide what to create or update.

#### Acceptance Criteria

1. WHEN the Supabase_Client reads the records of a provider, THE Supabase_Client SHALL request pages of at most 1000 rows filtered by the provider's Source and SHALL continue until a page is empty, so that every matching row is returned.
2. WHEN the Supabase_Client reads a row, THE Record_Mapper SHALL produce a Remote_Record whose Sync_Key is `<source>:<source_certification_id>` and whose Name, Link, AchievedDate and Expiration come from the columns `name`, `link`, `achieved_date` and `expiration`, with a null or missing optional column read as no value.
3. THE Supabase_Client SHALL send the header `apikey` with the API key on every request, and SHALL send the header `Authorization: Bearer <key>` only when the API key is a JWT_Shaped_Key.

### Requirement 5: Writing records

**User Story:** As a user, I want manifest entries written to Supabase, so that the table matches what I downloaded.

#### Acceptance Criteria

1. WHEN the Sync_Planner marks an entry as Create, THE Record_Mapper SHALL build a payload with `source`, `source_certification_id` and `name`, and with `link`, `achieved_date` and `expiration` only for the values the entry has.
2. WHEN the Sync_Planner marks an entry as Update, THE Record_Mapper SHALL build a payload with `name`, and with `link`, `achieved_date` or `expiration` only when the entry has that value and it differs from the Remote_Record value, and SHALL NOT include any field with a null value.
3. THE Record_Mapper SHALL format `achieved_date` and `expiration` as `yyyy-MM-dd`.
4. IF a write fails, THEN THE Sync_Runner SHALL record that Sync_Key as failed and SHALL continue with the remaining writes.
5. WHILE the dry-run option is set, THE Sync_Runner SHALL send no write request and SHALL report the number of planned creates, updates and unchanged entries.
6. WHEN the Sync_Runner applies the writes of a batch, THE Supabase_Client SHALL send one request per write in plan order, a POST for a create and a PATCH filtered by row id for an update.
7. IF an update request matches no row, THEN THE Supabase_Client SHALL report that write as failed with the reason "row not found".

### Requirement 6: Preserved sync behavior

**User Story:** As a user, I want the sync to behave as it did with Back4App, so that I can rerun it safely.

#### Acceptance Criteria

1. THE Sync_Planner SHALL classify each Manifest entry as Create when no Remote_Record has its Sync_Key, as Update when a Remote_Record has its Sync_Key and an entry value that is present differs, and as Unchanged otherwise.
2. WHEN the Sync_Tool runs twice in a row against the same Manifest and every write succeeds, THE Sync_Runner SHALL report zero creates and zero updates on the second run.
3. THE Sync_Planner SHALL produce no action for a Remote_Record that has no Manifest entry.
4. WHEN a sync finishes, THE Reporter SHALL print the counts of created, updated and unchanged entries and the failed Sync_Keys with their messages, and THE Sync_Tool SHALL exit with code 0 when no write failed and with code 1 otherwise.
5. IF two Manifest entries have the same Sync_Key, THEN THE Sync_Tool SHALL print an error naming the Sync_Key, send no write request and exit with code 3.

### Requirement 7: Error handling

**User Story:** As a user, I want clear handling of network and permission errors, so that I know what to fix.

#### Acceptance Criteria

1. IF Supabase answers with HTTP 401 or 403, THEN THE Supabase_Client SHALL fail without retrying and THE Sync_Tool SHALL print an authentication error and exit with code 3.
2. IF Supabase answers with HTTP 429, 500, 502, 503 or 504, or a network error occurs, THEN THE Supabase_Client SHALL retry the request with exponential backoff up to 3 attempts in total.
3. IF Supabase answers with any other non-success status, THEN THE Supabase_Client SHALL fail that request without retrying and report the message from the response body.
4. THE Reporter SHALL NOT print the API key in any message, including error messages that contain response bodies.

### Requirement 8: LinkedIn sync reads from Supabase

**User Story:** As a user running the LinkedIn sync, I want it to read from Supabase, so that it works after the migration.

#### Acceptance Criteria

1. WHEN the LinkedIn_Sync_Tool fetches certification records, THE LinkedIn_Sync_Tool SHALL read them through the Supabase_Client using the Read_Only_Settings.
2. IF Supabase answers a read with HTTP 401 or 403, THEN THE LinkedIn_Sync_Tool SHALL print a message that the table needs a select policy for the `anon` role, SHALL exit with code 3 and SHALL NOT open the browser.
3. THE LinkedIn_Sync_Tool SHALL keep the Sync_Key format, the issuer mapping, the ledger and the change detection rules of the `back4app-linkedin-sync` specification.

### Requirement 9: Back4App removal

**User Story:** As a maintainer, I want Back4App removed, so that the code has one backend.

#### Acceptance Criteria

1. THE Sync_Tool SHALL contain no Back4App types, no `BACK4APP_` environment variables and no Parse REST API calls.
2. THE Sync_Tool SHALL keep the `sync` command arguments `<provider>`, `--output` and `--dry-run`.
3. WHEN `dotnet test` runs on the solution, THE Test_Suite SHALL pass with its tests renamed to the Supabase types.

### Requirement 10: Documentation

**User Story:** As a new user, I want the README to explain the Supabase setup, so that I can configure the sync without guessing.

#### Acceptance Criteria

1. THE README SHALL describe that the table is managed by another component in the Api_Schema, which environment variables each command needs, the difference between the Secret_Key and the Publishable_Key, and that read access depends on the policies of that component.
