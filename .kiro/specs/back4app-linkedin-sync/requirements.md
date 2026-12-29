# Requirements Document

## Introduction

This feature keeps the user's LinkedIn certifications in step with the certifications stored in Supabase. The LinkedIn Sync Tool reads the records from the Supabase table that `CertDownloader.Sync` already populates, then drives a browser session in which the user is logged in to LinkedIn. For each record it either adds a new certification through LinkedIn's "Add license or certification" form, or edits the existing LinkedIn entry when the Supabase record has changed since the last sync. The main case for editing is a renewal, where the expiration date was extended.

LinkedIn offers no public API for writing certifications to a personal profile, so the tool uses browser automation with Playwright. Automating the LinkedIn web interface may conflict with LinkedIn's terms of service, and the interface can change without notice. The tool therefore runs only on the user's explicit command, acts only on the user's own profile, never handles the LinkedIn password, and runs at a deliberately low pace.

Scope:

- Supabase to LinkedIn, one direction. Supabase is read only and wins every conflict.
- Operations: add a missing certification, edit a certification the tool added or adopted earlier. The tool never deletes a LinkedIn entry.
- Fields synced: name, issuing organization, issue date, expiration date, credential URL.
- A value that is absent in Supabase never clears a value on LinkedIn.

## Glossary

- **LinkedIn_Sync_Tool**: The console command that reads certifications from Supabase and adds or edits them on the LinkedIn profile.
- **Supabase**: The hosted Postgres database, reached through its REST API (PostgREST), that stores the certification records.
- **Certification_Record**: A row of the Supabase table with the fields `Source`, `SourceCertificationId`, `Name`, `Link`, `AchievedDate` and `Expiration` (columns `source`, `source_certification_id`, `name`, `link`, `achieved_date`, `expiration`).
- **Supabase_Settings**: The environment variables `SUPABASE_URL`, `SUPABASE_PUBLISHABLE_KEY` and `SUPABASE_TABLE` that configure the read-only access of `linkedin-sync`.
- **Secret_Key**: The Supabase secret key in `SUPABASE_SECRET_KEY`, which bypasses Row Level Security and which `CertDownloader.Sync` uses for writes.
- **Browser_Session**: A Playwright-controlled Chromium window with a persistent profile directory in which the user is logged in to LinkedIn.
- **Profile_Directory**: The local directory that stores the Browser_Session cookies and state between runs.
- **Sync_Key**: The string `Source:SourceCertificationId` that uniquely identifies a Certification_Record.
- **Synced_Snapshot**: The values of name, Issuing_Organization, issue month and year, expiration month and year, and credential URL that the tool last wrote to, or confirmed on, LinkedIn for one Sync_Key.
- **Sync_Ledger**: A local JSON file that stores, for each Sync_Key already present on LinkedIn, its Synced_Snapshot and the time of the last successful write.
- **Issuing_Organization**: The organization name that LinkedIn shows as the issuer of a certification, derived from the `Source` field through a configurable mapping.
- **Add_Form**: LinkedIn's "Add license or certification" dialog on the user's own profile.
- **Edit_Form**: LinkedIn's edit dialog for one existing certification entry on the user's own profile.
- **Profile_Entry**: One certification as listed in the licenses and certifications section of the user's LinkedIn profile.
- **Pending_Add**: A Certification_Record whose Sync_Key is not in the Sync_Ledger and that has no matching Profile_Entry.
- **Pending_Update**: A Certification_Record whose Sync_Key is in the Sync_Ledger and whose synced field values differ from its Synced_Snapshot.
- **Changed_Field**: A synced field for which the Certification_Record has a value that differs from the Synced_Snapshot.
- **Adoption**: Recording an existing Profile_Entry, which matches a Certification_Record by name and Issuing_Organization, in the Sync_Ledger without adding a new entry.
- **Dry_Run**: An invocation with `--dry-run` that computes and prints the plan without opening the Browser_Session or changing the Sync_Ledger.
- **Pacing_Delay**: The wait the tool inserts between two consecutive LinkedIn write operations.

## Requirements

### Requirement 1: Read certifications from Supabase

**User Story:** As a certification holder, I want the tool to read my certifications from Supabase, so that LinkedIn is filled from the same data I already keep.

#### Acceptance Criteria

1. WHEN the user runs the `linkedin-sync` command for a provider, THE LinkedIn_Sync_Tool SHALL fetch every Certification_Record of that provider from Supabase.
2. THE LinkedIn_Sync_Tool SHALL read the Supabase connection values from the Supabase_Settings.
3. IF a required Supabase_Settings value is missing or invalid, THEN THE LinkedIn_Sync_Tool SHALL print the name of the offending variable and exit with a non-zero code before opening the Browser_Session.
4. IF the Supabase request fails after the configured retries, THEN THE LinkedIn_Sync_Tool SHALL print the failure reason and exit with a non-zero code before opening the Browser_Session.
5. THE LinkedIn_Sync_Tool SHALL send only read requests to Supabase.
6. THE LinkedIn_Sync_Tool SHALL authenticate to Supabase with the publishable key only, sent in the `apikey` header.
7. THE LinkedIn_Sync_Tool SHALL NOT require, read or send the Secret_Key, and SHALL ignore `SUPABASE_SECRET_KEY` when it is set.
8. IF Supabase rejects a read request with HTTP 401 or 403, THEN THE LinkedIn_Sync_Tool SHALL print that the table needs a select policy for the `anon` role and exit with a non-zero code before opening the Browser_Session.
9. THE LinkedIn_Sync_Tool SHALL NOT print the Supabase keys in any output.

### Requirement 2: Plan additions and updates

**User Story:** As a certification holder, I want the tool to work out which certifications are new and which changed, so that LinkedIn gets only the necessary writes.

#### Acceptance Criteria

1. THE LinkedIn_Sync_Tool SHALL compute the Sync_Key of each Certification_Record as `Source:SourceCertificationId`.
2. WHEN a Certification_Record has a Sync_Key that is not in the Sync_Ledger, THE LinkedIn_Sync_Tool SHALL classify it as a candidate for a Pending_Add.
3. WHEN a Certification_Record has a Sync_Key that is in the Sync_Ledger and at least one Changed_Field, THE LinkedIn_Sync_Tool SHALL classify it as a Pending_Update.
4. WHEN a Certification_Record has a Sync_Key that is in the Sync_Ledger and no Changed_Field, THE LinkedIn_Sync_Tool SHALL classify it as unchanged and perform no LinkedIn write for it.
5. WHEN the Sync_Ledger file does not exist, THE LinkedIn_Sync_Tool SHALL treat every Certification_Record as a candidate for a Pending_Add.
6. IF the Sync_Ledger file exists but cannot be parsed, THEN THE LinkedIn_Sync_Tool SHALL print the file path and exit with a non-zero code without modifying the file.
7. WHEN the user runs the command twice with unchanged Supabase data and every first-run write succeeded, THE LinkedIn_Sync_Tool SHALL perform no LinkedIn write on the second run.
8. WHERE the user passes `--force <Sync_Key>`, THE LinkedIn_Sync_Tool SHALL treat the Certification_Record with that Sync_Key as a Pending_Update for all synced fields, even when it has no Changed_Field.
9. WHERE the user passes `--limit <n>`, THE LinkedIn_Sync_Tool SHALL perform at most `n` LinkedIn write operations in that run.

### Requirement 3: Detect changes between Supabase and the Synced_Snapshot

**User Story:** As a certification holder, I want a renewed or corrected certification in Supabase to be recognized, so that LinkedIn shows the current dates.

#### Acceptance Criteria

1. THE LinkedIn_Sync_Tool SHALL compare issue and expiration dates by UTC calendar month and year, because LinkedIn stores no day.
2. WHEN the `Expiration` month and year of a Certification_Record differ from the Synced_Snapshot, THE LinkedIn_Sync_Tool SHALL report the expiration date as a Changed_Field.
3. WHEN the `Expiration` of a Certification_Record changes only in the day of the month, THE LinkedIn_Sync_Tool SHALL NOT report a Changed_Field for it.
4. WHEN the `Name`, `Link` or `AchievedDate` of a Certification_Record differs from the Synced_Snapshot, THE LinkedIn_Sync_Tool SHALL report that field as a Changed_Field.
5. WHEN the Synced_Snapshot has an expiration date and the Certification_Record has no `Expiration`, THE LinkedIn_Sync_Tool SHALL NOT report a Changed_Field and SHALL NOT clear the expiration date on LinkedIn.
6. WHEN the Synced_Snapshot has no expiration date and the Certification_Record has an `Expiration`, THE LinkedIn_Sync_Tool SHALL report the expiration date as a Changed_Field.

### Requirement 4: Preview with Dry_Run

**User Story:** As a cautious user, I want to see what would change before anything touches LinkedIn, so that I can check the data first.

#### Acceptance Criteria

1. WHEN the user passes `--dry-run`, THE LinkedIn_Sync_Tool SHALL print, for each candidate Pending_Add, the Sync_Key, name, Issuing_Organization, issue date, expiration date and credential URL that it would enter.
2. WHEN the user passes `--dry-run`, THE LinkedIn_Sync_Tool SHALL print, for each Pending_Update, the Sync_Key and each Changed_Field with its Synced_Snapshot value and its new value.
3. WHEN the user passes `--dry-run`, THE LinkedIn_Sync_Tool SHALL print the number of candidate Pending_Adds, Pending_Updates and unchanged records.
4. WHILE a Dry_Run is in progress, THE LinkedIn_Sync_Tool SHALL NOT open the Browser_Session.
5. WHILE a Dry_Run is in progress, THE LinkedIn_Sync_Tool SHALL NOT write to the Sync_Ledger.

### Requirement 5: Authenticate through the user's own login

**User Story:** As a certification holder, I want to log in to LinkedIn myself, so that my password never passes through this tool.

#### Acceptance Criteria

1. WHEN the tool starts a non-dry run that has at least one Pending_Add or Pending_Update, THE LinkedIn_Sync_Tool SHALL open the Browser_Session as a visible (non-headless) window using the Profile_Directory.
2. IF the Browser_Session is not logged in to LinkedIn, THEN THE LinkedIn_Sync_Tool SHALL pause and ask the user to log in manually in the open window.
3. WHEN the user completes the login, THE LinkedIn_Sync_Tool SHALL continue without a restart.
4. IF the user does not complete the login within 5 minutes, THEN THE LinkedIn_Sync_Tool SHALL close the Browser_Session and exit with a non-zero code.
5. THE LinkedIn_Sync_Tool SHALL NOT read, store, log or accept as an argument a LinkedIn password.
6. THE LinkedIn_Sync_Tool SHALL store the Profile_Directory under the user's local application data folder, outside the repository.
7. IF LinkedIn shows a CAPTCHA, a security checkpoint or a verification challenge, THEN THE LinkedIn_Sync_Tool SHALL pause and wait for the user to resolve it in the open window.

### Requirement 6: Add missing certifications

**User Story:** As a certification holder, I want certifications that are not on LinkedIn yet to be added with the correct details, so that LinkedIn shows what Supabase holds.

#### Acceptance Criteria

1. WHEN the Browser_Session is logged in, THE LinkedIn_Sync_Tool SHALL read the Profile_Entry list of the user's own profile before the first write.
2. WHEN a candidate Pending_Add has a Profile_Entry with the same name and Issuing_Organization, THE LinkedIn_Sync_Tool SHALL perform an Adoption and SHALL NOT open the Add_Form for it.
3. WHEN a candidate Pending_Add has no matching Profile_Entry, THE LinkedIn_Sync_Tool SHALL open the Add_Form of the logged-in user's own profile for it.
4. THE LinkedIn_Sync_Tool SHALL enter the `Name` value as the certification name.
5. THE LinkedIn_Sync_Tool SHALL enter the Issuing_Organization as the issuing organization.
6. WHERE the Certification_Record has an `AchievedDate`, THE LinkedIn_Sync_Tool SHALL enter its month and year as the issue date.
7. WHERE the Certification_Record has an `Expiration`, THE LinkedIn_Sync_Tool SHALL enter its month and year as the expiration date and leave "This credential does not expire" unchecked.
8. WHERE the Certification_Record has no `Expiration`, THE LinkedIn_Sync_Tool SHALL check "This credential does not expire".
9. WHERE the Certification_Record has a `Link`, THE LinkedIn_Sync_Tool SHALL enter it as the credential URL.
10. WHEN the Add_Form is filled, THE LinkedIn_Sync_Tool SHALL save it and confirm that LinkedIn shows the saved Profile_Entry.
11. IF the Issuing_Organization suggestion list in the Add_Form offers no entry that matches the Issuing_Organization, THEN THE LinkedIn_Sync_Tool SHALL enter the Issuing_Organization as free text.
12. WHEN an Adoption is performed and the Certification_Record has at least one Changed_Field against the adopted Synced_Snapshot, THE LinkedIn_Sync_Tool SHALL treat it as a Pending_Update in the same run.

### Requirement 7: Update existing certifications

**User Story:** As a certification holder, I want an existing LinkedIn entry edited when its Supabase record changed, so that a renewed certification shows its new expiration date without a duplicate.

#### Acceptance Criteria

1. WHEN a Pending_Update exists, THE LinkedIn_Sync_Tool SHALL locate its Profile_Entry by the name and Issuing_Organization stored in its Synced_Snapshot.
2. WHEN the Profile_Entry is located, THE LinkedIn_Sync_Tool SHALL open its Edit_Form.
3. THE LinkedIn_Sync_Tool SHALL change in the Edit_Form only the Changed_Fields, and SHALL leave every other field of the Edit_Form as it was.
4. WHEN the expiration date is a Changed_Field and the Edit_Form has "This credential does not expire" checked, THE LinkedIn_Sync_Tool SHALL uncheck it before entering the expiration month and year.
5. WHEN the Edit_Form is changed, THE LinkedIn_Sync_Tool SHALL save it and confirm that LinkedIn shows the new values in the Profile_Entry.
6. IF the Profile_Entry of a Pending_Update cannot be located, THEN THE LinkedIn_Sync_Tool SHALL mark the record as failed with the reason "profile entry not found" and SHALL NOT add a new entry for it.
7. IF the Profile_Entry of a Pending_Update was edited on LinkedIn by the user so that it no longer matches the Synced_Snapshot, THEN THE LinkedIn_Sync_Tool SHALL overwrite the Changed_Fields with the Supabase values.
8. THE LinkedIn_Sync_Tool SHALL edit only Profile_Entries whose Sync_Key is in the Sync_Ledger.
9. THE LinkedIn_Sync_Tool SHALL NOT delete any Profile_Entry.

### Requirement 8: Record progress in the Sync_Ledger

**User Story:** As a user, I want successful writes remembered, so that an interrupted run can be resumed without duplicates and changes can be detected later.

#### Acceptance Criteria

1. WHEN LinkedIn confirms a saved addition, THE LinkedIn_Sync_Tool SHALL store the Sync_Key, the Synced_Snapshot and a UTC timestamp in the Sync_Ledger before processing the next record.
2. WHEN LinkedIn confirms a saved edit, THE LinkedIn_Sync_Tool SHALL replace the Synced_Snapshot of that Sync_Key in the Sync_Ledger with the saved values and update the timestamp before processing the next record.
3. WHEN an Adoption is performed, THE LinkedIn_Sync_Tool SHALL store the Sync_Key with a Synced_Snapshot built from the values shown on the matching Profile_Entry.
4. IF a write fails, THEN THE LinkedIn_Sync_Tool SHALL leave the Sync_Ledger entry of that Sync_Key unchanged.
5. THE LinkedIn_Sync_Tool SHALL write the Sync_Ledger so that an interruption leaves the file valid JSON.
6. THE LinkedIn_Sync_Tool SHALL store the Sync_Ledger in a location configurable with `--ledger <path>`, with a default under the user's local application data folder.
7. WHEN a run is interrupted by the user (Ctrl+C), THE LinkedIn_Sync_Tool SHALL close the Browser_Session and keep every Sync_Ledger entry recorded up to that point.

### Requirement 9: Handle failures without data damage

**User Story:** As a user, I want a failure on one certification not to stop or corrupt the rest, so that I can fix and re-run.

#### Acceptance Criteria

1. IF filling or saving the Add_Form or Edit_Form for a record fails, THEN THE LinkedIn_Sync_Tool SHALL close the form without saving, record the Sync_Key and the reason as failed, and continue with the next record.
2. IF a page element required by the Add_Form or Edit_Form is not found within 30 seconds, THEN THE LinkedIn_Sync_Tool SHALL treat the write as failed and save a screenshot of the page to the output directory.
3. IF three consecutive writes fail, THEN THE LinkedIn_Sync_Tool SHALL stop processing, close the Browser_Session and exit with a non-zero code.
4. IF LinkedIn shows a rate-limit or "unusual activity" warning, THEN THE LinkedIn_Sync_Tool SHALL stop processing, close the Browser_Session and exit with a non-zero code.
5. WHEN a run ends, THE LinkedIn_Sync_Tool SHALL print the number of certifications added, updated, adopted, unchanged and failed, and the Sync_Key of each failed one.
6. WHEN every planned write succeeded or none was planned, THE LinkedIn_Sync_Tool SHALL exit with code 0.
7. IF at least one write failed, THEN THE LinkedIn_Sync_Tool SHALL exit with a non-zero code.

### Requirement 10: Pace the automation and limit its reach

**User Story:** As a LinkedIn user, I want the tool to behave gently and stay on my own profile, so that my account is not flagged and nothing unintended is changed.

#### Acceptance Criteria

1. THE LinkedIn_Sync_Tool SHALL wait a Pacing_Delay of at least 5 seconds between two consecutive LinkedIn write operations.
2. THE LinkedIn_Sync_Tool SHALL run only when the user starts it explicitly, and SHALL NOT schedule itself or run in the background.
3. THE LinkedIn_Sync_Tool SHALL perform write operations sequentially, with one Add_Form or Edit_Form open at a time.
4. THE LinkedIn_Sync_Tool SHALL navigate only to pages of linkedin.com that belong to the logged-in user's own profile and its certification forms.
5. THE LinkedIn_Sync_Tool SHALL NOT send messages, connection requests or any other LinkedIn action outside the Add_Form and Edit_Form.
6. THE LinkedIn_Sync_Tool SHALL print, before the first write, a notice that automating LinkedIn may conflict with its terms of service.

### Requirement 11: Configure the Issuing_Organization mapping

**User Story:** As a user, I want to control the issuer name shown on LinkedIn, so that certifications link to the right company page.

#### Acceptance Criteria

1. THE LinkedIn_Sync_Tool SHALL map the `Source` value `Azure`, which `CertDownloader.Sync` stores for the `microsoft` provider, to the Issuing_Organization `Microsoft` by default.
2. WHERE the user supplies a mapping file with `--issuer-map <path>`, THE LinkedIn_Sync_Tool SHALL use the Issuing_Organization from that file for each `Source` it lists.
3. IF a `Source` value has no mapping, THEN THE LinkedIn_Sync_Tool SHALL mark the affected records as failed with the reason "no issuing organization mapped" without opening a form for them.
4. IF the mapping file cannot be read or parsed, THEN THE LinkedIn_Sync_Tool SHALL print the file path and exit with a non-zero code before opening the Browser_Session.

### Requirement 12: Command-line integration

**User Story:** As a developer of this repository, I want the feature to fit the existing tools, so that it is easy to find and run.

#### Acceptance Criteria

1. THE LinkedIn_Sync_Tool SHALL be invoked as `linkedin-sync <provider>` from the existing `CertDownloader.Sync` console project.
2. THE LinkedIn_Sync_Tool SHALL NOT change the behavior of the existing `sync` command.
3. WHEN the user runs the tool with an unknown argument or without a provider, THE LinkedIn_Sync_Tool SHALL print usage text and exit with a non-zero code.
4. THE LinkedIn_Sync_Tool SHALL document the command, its options and the terms-of-service notice in the repository README.
