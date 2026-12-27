# Requirements Document

## Introduction

CertDownloader writes one `manifest.json` per provider under the output directory. This feature adds a new .NET console project, `CertDownloader.Sync`, that reads that manifest and synchronizes its entries to a Back4App (Parse Server) database through the Parse REST API. Only metadata is synchronized (certification id, title, relative PDF path, SHA-256, share link, download time). PDF files are not uploaded. The sync is idempotent: running it twice with the same manifest makes no changes the second time.

## Glossary

- **Sync_Tool**: The new `CertDownloader.Sync` console application.
- **Manifest**: The `manifest.json` file for one provider, loaded with the existing `ManifestStore`.
- **Manifest_Entry**: One element of the Manifest `Entries` list (a `ManifestEntry` record).
- **Back4App_Client**: The component of the Sync_Tool that calls the Back4App Parse REST API over HTTPS.
- **Remote_Record**: One object of the Certification class stored in Back4App.
- **Certification_Class**: The Parse class in Back4App that holds Remote_Records. Default name `Certification`.
- **Sync_Key**: The string `<provider>:<CertificationId>` that uniquely identifies a Manifest_Entry across providers.
- **Sync_Plan**: The computed list of create, update and unchanged actions for one run.
- **Sync_Settings**: Back4App connection values (application id, REST API key, server URL, class name) read from environment variables.
- **Dry_Run**: A run with the `--dry-run` option, which computes and reports the Sync_Plan without writing to Back4App.

## Requirements

### Requirement 1: Load the manifest

**User Story:** As a user, I want the Sync_Tool to read the manifest that the downloader produced, so that I can sync without re-entering data.

#### Acceptance Criteria

1. WHEN the user runs the `sync` command with a provider name, THE Sync_Tool SHALL load the Manifest from `<output>/<provider>/manifest.json`.
2. WHERE the `--output` option is given, THE Sync_Tool SHALL use its value as the output directory instead of the `outputDirectory` value from `certdownloader.json`.
3. IF the Manifest file does not exist, THEN THE Sync_Tool SHALL print an error naming the expected path and exit with code 3.
4. IF the Manifest file is not valid JSON, THEN THE Sync_Tool SHALL print an error naming the file and exit with code 3.
5. WHEN the Manifest has zero entries, THE Sync_Tool SHALL report that there is nothing to sync and exit with code 0.

### Requirement 2: Back4App configuration

**User Story:** As a user, I want to supply Back4App credentials safely, so that secrets are not committed to the repository.

#### Acceptance Criteria

1. THE Sync_Tool SHALL read the application id from the `BACK4APP_APP_ID` environment variable.
2. THE Sync_Tool SHALL read the REST API key from the `BACK4APP_REST_API_KEY` environment variable.
3. WHERE the `BACK4APP_SERVER_URL` environment variable is set, THE Sync_Tool SHALL use its value as the Parse server URL.
4. WHERE the `BACK4APP_SERVER_URL` environment variable is not set, THE Sync_Tool SHALL use `https://parseapi.back4app.com`.
5. WHERE the `BACK4APP_CLASS_NAME` environment variable is set, THE Sync_Tool SHALL use its value as the Certification_Class name.
6. WHERE the `BACK4APP_CLASS_NAME` environment variable is not set, THE Sync_Tool SHALL use the class name `Certification`.
7. IF the application id or the REST API key is missing or blank, THEN THE Sync_Tool SHALL print an error naming the missing variable and exit with code 3 without making any network call.
8. IF the server URL is not an absolute HTTPS URL, THEN THE Sync_Tool SHALL print an error and exit with code 3 without making any network call.
9. THE Sync_Tool SHALL exclude the application id and the REST API key from all console output and log output.

### Requirement 3: Plan the synchronization

**User Story:** As a user, I want the tool to decide what needs to change, so that unchanged certifications are not rewritten.

#### Acceptance Criteria

1. WHEN a run starts, THE Back4App_Client SHALL fetch all Remote_Records whose `provider` field equals the provider name, page by page, until no more records are returned.
2. THE Sync_Tool SHALL compute the Sync_Key of each Manifest_Entry as the provider name, a colon, and the `CertificationId`.
3. WHEN a Manifest_Entry has no Remote_Record with the same Sync_Key, THE Sync_Tool SHALL add a create action for it to the Sync_Plan.
4. WHEN a Manifest_Entry has a Remote_Record with the same Sync_Key and any of `title`, `relativePdfPath`, `sha256`, `shareLink` or `downloadedAt` differs, THE Sync_Tool SHALL add an update action for it to the Sync_Plan.
5. WHEN a Manifest_Entry has a Remote_Record with the same Sync_Key and all of those fields are equal, THE Sync_Tool SHALL add an unchanged action for it to the Sync_Plan.
6. THE Sync_Tool SHALL treat a null `ShareLink` and a missing `shareLink` field as equal.
7. IF the Manifest contains two entries with the same Sync_Key, THEN THE Sync_Tool SHALL print an error naming the duplicate Sync_Key and exit with code 3 without writing to Back4App.
8. THE Sync_Tool SHALL leave Remote_Records that have no matching Manifest_Entry unchanged.

### Requirement 4: Write to Back4App

**User Story:** As a user, I want new and changed certifications written to Back4App, so that the database reflects my downloaded evidence.

#### Acceptance Criteria

1. WHEN the Sync_Plan contains a create action, THE Back4App_Client SHALL create a Remote_Record with the fields `syncKey`, `provider`, `certificationId`, `title`, `relativePdfPath`, `sha256`, `shareLink` and `downloadedAt`.
2. WHEN the Sync_Plan contains an update action, THE Back4App_Client SHALL update the existing Remote_Record identified by its `objectId` with the Manifest_Entry values.
3. THE Back4App_Client SHALL store `downloadedAt` as a Parse Date value.
4. WHEN the Manifest_Entry `ShareLink` is null, THE Back4App_Client SHALL omit the `shareLink` field on create and delete the field on update.
5. THE Back4App_Client SHALL group write actions into batch requests of at most 50 operations each.
6. THE Back4App_Client SHALL send the application id in the `X-Parse-Application-Id` header and the REST API key in the `X-Parse-REST-API-Key` header on every request.
7. WHILE a Dry_Run is active, THE Sync_Tool SHALL send no create, update or delete request to Back4App.
8. WHEN a Dry_Run completes, THE Sync_Tool SHALL print the number of create, update and unchanged actions.

### Requirement 5: Error handling and retries

**User Story:** As a user, I want the tool to survive transient failures and report real ones, so that I can trust the result.

#### Acceptance Criteria

1. IF a request returns HTTP status 429, 500, 502, 503 or 504, or fails with a network error, THEN THE Back4App_Client SHALL retry it with exponential backoff up to 3 attempts in total.
2. IF a request returns HTTP status 401 or 403, THEN THE Sync_Tool SHALL print an authentication error and exit with code 3 without retrying.
3. IF an individual operation in a batch response reports an error, THEN THE Sync_Tool SHALL record a failure for that Manifest_Entry and continue with the remaining operations.
4. WHEN a run completes with one or more failures, THE Sync_Tool SHALL print the failed Sync_Keys with their error messages and exit with code 1.
5. WHEN a run completes with no failures, THE Sync_Tool SHALL print the counts of created, updated and unchanged entries and exit with code 0.
6. WHEN the user cancels the run with Ctrl+C, THE Sync_Tool SHALL stop sending requests and exit with a non-zero code.

### Requirement 6: Idempotence

**User Story:** As a user, I want repeated runs to be safe, so that I can run the sync after every download.

#### Acceptance Criteria

1. WHEN the Sync_Tool is run twice in a row against the same Manifest and the first run reported no failures, THE Sync_Tool SHALL report zero create actions and zero update actions on the second run.
2. THE Sync_Tool SHALL create at most one Remote_Record per Sync_Key within a single run.

### Requirement 7: Project integration

**User Story:** As a maintainer, I want the new project to fit the existing solution, so that build, test and CI keep working.

#### Acceptance Criteria

1. THE Sync_Tool SHALL be a project named `CertDownloader.Sync` under `src/`, added to `CertDownloader.sln`.
2. THE Sync_Tool SHALL target the same .NET version as the existing projects, with nullable reference types and implicit usings enabled.
3. THE Sync_Tool SHALL reference `CertDownloader.Core` to reuse `ManifestStore` and `ManifestEntry`.
4. THE Sync_Tool SHALL NOT reference the Playwright-based provider projects.
5. THE Sync_Tool SHALL access Back4App through an interface so that tests can substitute a fake without network access.
6. THE repository README SHALL document the `sync` command, the environment variables, the Certification_Class fields and the exit codes.
