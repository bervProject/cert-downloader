# Requirements Document

## Introduction

Each certification has a start date (when it was earned or became valid) and, for some certifications, an expiration date. Many certifications, such as Microsoft Fundamentals, never expire, and some pages may show no date at all, so both values are optional.

This feature adds a start date and an expiration date to the Manifest, fills them in during `download`, and synchronizes them to Back4App through the existing `sync` command. Manifests written before this feature have no such fields and must keep loading. Existing entries are not updated unless the user runs `download --force`.

## Glossary

- **Downloader**: The `CertDownloader.Cli` `download` command together with `CertDownloader.Core` (`DownloadOrchestrator`, `ManifestStore`).
- **Sync_Tool**: The `CertDownloader.Sync` console application and its `sync` command.
- **Microsoft_Provider**: The `CertDownloader.Providers.Microsoft` implementation of `ICertificationProvider`.
- **Manifest**: The `manifest.json` file for one provider.
- **Manifest_Entry**: One element of the Manifest `Entries` list.
- **Start_Date**: The calendar date (no time of day) on which a certification was earned or became valid. Optional.
- **Expiration_Date**: The calendar date (no time of day) on which a certification expires. Optional. Absent for certifications that do not expire.
- **Validity_Dates**: The pair of Start_Date and Expiration_Date.
- **Remote_Record**: One object of the Certification class stored in Back4App.
- **Detail_Page**: The Microsoft Learn page of a single certification that the Microsoft_Provider opens to print the PDF.
- **Selector_Overrides**: The `providers.microsoft.selectors` section of `certdownloader.json`.
- **Sync_Plan**: The list of create, update and unchanged actions computed by the Sync_Tool.

## Requirements

### Requirement 1: Store Validity_Dates in the Manifest

**User Story:** As a user, I want the manifest to record when each certification started and when it expires, so that I can see its validity without opening the PDF.

#### Acceptance Criteria

1. THE Manifest_Entry SHALL have an optional `StartDate` field of type calendar date.
2. THE Manifest_Entry SHALL have an optional `ExpirationDate` field of type calendar date.
3. WHEN the Downloader saves a Manifest_Entry that has a Start_Date, THE Downloader SHALL write `StartDate` as an ISO 8601 date string in the form `yyyy-MM-dd`.
4. WHEN the Downloader saves a Manifest_Entry that has an Expiration_Date, THE Downloader SHALL write `ExpirationDate` as an ISO 8601 date string in the form `yyyy-MM-dd`.
5. WHEN the Downloader saves a Manifest_Entry that has no Start_Date, THE Downloader SHALL write `StartDate` as JSON `null`.
6. WHEN the Downloader saves a Manifest_Entry that has no Expiration_Date, THE Downloader SHALL write `ExpirationDate` as JSON `null`.
7. WHEN the Downloader loads a Manifest whose entries lack the `StartDate` and `ExpirationDate` fields, THE Downloader SHALL load each such entry with no Start_Date and no Expiration_Date.
8. WHEN the Downloader loads a Manifest and saves it again without changes, THE Downloader SHALL preserve the Validity_Dates of every entry.
9. THE Manifest_Entry SHALL keep the existing fields `CertificationId`, `Title`, `RelativePdfPath`, `Sha256`, `ShareLink` and `DownloadedAt` unchanged in name and meaning.

### Requirement 2: Read Validity_Dates from Microsoft Learn

**User Story:** As a user, I want the downloader to capture the dates shown on Microsoft Learn, so that I do not have to type them.

#### Acceptance Criteria

1. WHEN the Microsoft_Provider downloads a certification, THE Microsoft_Provider SHALL read the Start_Date from the Detail_Page using the `startDate` selector.
2. WHEN the Microsoft_Provider downloads a certification, THE Microsoft_Provider SHALL read the Expiration_Date from the Detail_Page using the `expirationDate` selector.
3. THE Microsoft_Provider SHALL accept the date formats that `MicrosoftListParser.ParseDate` accepts, including text prefixed by a label such as `Expires on:`.
4. WHERE the `startDate` selector is empty or matches no element, THE Microsoft_Provider SHALL use the `EarnedOn` date read from the certification list as the Start_Date.
5. IF neither the `startDate` selector nor the list provides a Start_Date, THEN THE Microsoft_Provider SHALL report no Start_Date.
6. IF the `expirationDate` selector is empty, matches no element, or matches text that is not a recognized date, THEN THE Microsoft_Provider SHALL report no Expiration_Date.
7. IF reading a date from the Detail_Page fails, THEN THE Microsoft_Provider SHALL complete the download and report no value for that date.
8. WHERE a value is set for `startDate` or `expirationDate` in the Selector_Overrides, THE Microsoft_Provider SHALL use that value instead of the default.
9. THE Microsoft_Provider SHALL ship with empty default values for the `startDate` and `expirationDate` selectors until the Detail_Page markup is observed.

### Requirement 3: Carry Validity_Dates through the download flow

**User Story:** As a user, I want the dates saved with each downloaded certification, so that the manifest is complete.

#### Acceptance Criteria

1. WHEN the Downloader completes a download for a certification, THE Downloader SHALL store the Start_Date and the Expiration_Date reported by the provider in the new Manifest_Entry.
2. WHEN the provider reports no Start_Date and the certification list has an `EarnedOn` date, THE Downloader SHALL store `EarnedOn` as the Start_Date.
3. WHEN the Downloader skips a certification because its Manifest_Entry already exists and `--force` is not given, THE Downloader SHALL leave that Manifest_Entry unchanged, including its Validity_Dates.
4. WHEN the user runs `download --force`, THE Downloader SHALL replace the Manifest_Entry of each re-downloaded certification with the Validity_Dates read in that run.
5. THE Downloader SHALL treat a missing date as a successful outcome and not as a failed download.

### Requirement 4: Synchronize Validity_Dates to Back4App

**User Story:** As a user, I want the dates stored in Back4App, so that I can query certifications by validity.

#### Acceptance Criteria

1. WHEN the Sync_Tool creates a Remote_Record for a Manifest_Entry that has a Start_Date, THE Sync_Tool SHALL include a `startDate` field as a Parse Date value.
2. WHEN the Sync_Tool creates a Remote_Record for a Manifest_Entry that has an Expiration_Date, THE Sync_Tool SHALL include an `expirationDate` field as a Parse Date value.
3. THE Sync_Tool SHALL encode a Start_Date or Expiration_Date as the Parse Date for 00:00:00.000 UTC of that calendar date.
4. WHEN the Sync_Tool creates a Remote_Record for a Manifest_Entry that has no Start_Date, THE Sync_Tool SHALL omit the `startDate` field.
5. WHEN the Sync_Tool creates a Remote_Record for a Manifest_Entry that has no Expiration_Date, THE Sync_Tool SHALL omit the `expirationDate` field.
6. WHEN the Sync_Tool updates a Remote_Record whose Manifest_Entry has no Start_Date, THE Sync_Tool SHALL delete the `startDate` field using the Parse `Delete` operation.
7. WHEN the Sync_Tool updates a Remote_Record whose Manifest_Entry has no Expiration_Date, THE Sync_Tool SHALL delete the `expirationDate` field using the Parse `Delete` operation.
8. WHEN the Sync_Tool updates a Remote_Record whose Manifest_Entry has a Start_Date or an Expiration_Date, THE Sync_Tool SHALL set the corresponding field to that date.
9. WHEN the Sync_Tool reads a Remote_Record, THE Sync_Tool SHALL read `startDate` and `expirationDate` as the calendar date of the stored UTC instant.
10. WHEN the Sync_Tool reads a Remote_Record that lacks `startDate` or `expirationDate`, or has that field set to null, THE Sync_Tool SHALL treat the value as absent.

### Requirement 5: Plan synchronization with Validity_Dates

**User Story:** As a user, I want the sync to rewrite only records whose dates changed, so that repeated runs stay idempotent.

#### Acceptance Criteria

1. WHEN a Manifest_Entry has a Remote_Record with the same sync key and the `StartDate` differs from the `startDate`, THE Sync_Tool SHALL add an update action for it to the Sync_Plan.
2. WHEN a Manifest_Entry has a Remote_Record with the same sync key and the `ExpirationDate` differs from the `expirationDate`, THE Sync_Tool SHALL add an update action for it to the Sync_Plan.
3. WHEN a Manifest_Entry has a Remote_Record with the same sync key and all compared fields, including both Validity_Dates, are equal, THE Sync_Tool SHALL add an unchanged action for it to the Sync_Plan.
4. THE Sync_Tool SHALL treat an absent date in the Manifest_Entry and an absent date in the Remote_Record as equal.
5. WHEN the Sync_Tool runs twice in a row against the same Manifest and the first run reported no failures, THE Sync_Tool SHALL report zero create actions and zero update actions on the second run.
6. WHEN the Manifest_Entry has no Validity_Dates and the Remote_Record has none, THE Sync_Tool SHALL add an unchanged action for it to the Sync_Plan, so that a manifest written before this feature causes no updates against records written before this feature.

### Requirement 6: Documentation

**User Story:** As a maintainer, I want the new fields documented, so that users know how to configure and query them.

#### Acceptance Criteria

1. THE repository README SHALL document the `StartDate` and `ExpirationDate` manifest fields and state that both are optional.
2. THE repository README SHALL document the `startDate` and `expirationDate` selector override keys.
3. THE repository README SHALL document the `startDate` and `expirationDate` fields of the Back4App Certification class and their Date type.
4. THE repository README SHALL state that existing manifest entries receive Validity_Dates only through new downloads or `download --force`.
