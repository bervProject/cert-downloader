# Requirements Document

## Introduction

Cert Downloader is a .NET command-line tool that downloads certification evidence (certificate PDFs and shareable links) from websites that require authentication. Because sites such as Microsoft Learn use MFA, the user signs in once in a visible browser and the tool reuses that saved session. Microsoft is the first provider. Other providers, such as AWS, are added later.

## Glossary

- **Cert_Downloader**: The command-line application described in this document.
- **Provider**: A module that knows how to sign in to, list, and download evidence from one certification site, for example Microsoft.
- **Provider_Registry**: The component that finds a Provider by name.
- **Orchestrator**: The component that runs a Provider, applies naming, validation, retries, and updates the Manifest.
- **Browser_Profile**: A dedicated Chromium user data directory, one per Provider, that stores the signed-in session.
- **Certification**: One earned credential listed by a Provider, with a stable id and a title.
- **Evidence**: The certificate PDF and, when available, the shareable link of a Certification.
- **Manifest**: The JSON file `manifest.json` in the provider output folder that records downloaded Evidence.
- **Output_Directory**: The configured root folder where Evidence is saved.
- **Sanitizer**: The component that converts a Certification title into a filesystem-safe name.
- **PDF_Validator**: The component that checks that downloaded content is a PDF.
- **Configuration_File**: The `certdownloader.json` file that holds settings.

## Requirements

### Requirement 1: Persistent Browser Session

**User Story:** As a certification holder, I want to sign in once in a real browser and reuse the session, so that I can automate downloads without giving the tool my password.

#### Acceptance Criteria

1. THE Cert_Downloader SHALL store the signed-in session of each Provider in a separate Browser_Profile directory.
2. WHEN the user runs the login command for a Provider, THE Cert_Downloader SHALL open a visible browser using that Provider's Browser_Profile and wait for the user to finish signing in.
3. IF a Provider reports that the session is not signed in, THEN THE Orchestrator SHALL stop without downloading and return the login-required result with exit code 2.
4. THE Cert_Downloader SHALL NOT request, store, or log the user's password, cookies, or tokens.

### Requirement 2: Provider Extensibility

**User Story:** As a user, I want support for multiple certification sites, so that I can add AWS later without rewriting the tool.

#### Acceptance Criteria

1. WHEN a Provider returns a list of Certifications with distinct ids and the Manifest is empty, THE Orchestrator SHALL request the download of each Certification exactly once.
2. WHEN the user names a Provider that is not registered, THE Provider_Registry SHALL report an unknown-provider error that lists the registered Providers, and THE Cert_Downloader SHALL exit with code 3.
3. THE Cert_Downloader SHALL define one Provider contract with operations to check authentication, sign in interactively, list Certifications, and download Evidence.

### Requirement 3: Microsoft Provider

**User Story:** As a Microsoft certification holder, I want my Microsoft certificate PDFs and shareable links downloaded, so that I keep my evidence offline.

#### Acceptance Criteria

1. WHEN the user runs the download command for the Microsoft Provider with a valid session, THE Microsoft Provider SHALL list the Certifications shown on the Microsoft Learn credentials page.
2. WHEN the Microsoft Provider downloads a Certification, THE Microsoft Provider SHALL save the certificate PDF to the target path chosen by the Orchestrator.
3. WHERE the Microsoft Learn page offers a shareable link for a Certification, THE Microsoft Provider SHALL capture that link as part of the Evidence.
4. WHEN the user runs the explore command for a Provider, THE Cert_Downloader SHALL open the Provider page in a visible browser with the Playwright inspector so that page selectors can be captured.
5. WHEN the user runs the list command for a Provider, THE Cert_Downloader SHALL print the Certifications without downloading any file.

### Requirement 4: Output Naming and Layout

**User Story:** As a user, I want predictable, safe file names and folders, so that the evidence is easy to find and never overwritten by accident.

#### Acceptance Criteria

1. THE Sanitizer SHALL return, for any title, a non-empty name of at most 100 characters that contains no invalid file name character, does not end with a space or dot, and is not a Windows reserved device name.
2. WHEN two Certifications of the same Provider have distinct ids, THE Cert_Downloader SHALL assign them distinct relative paths, including when their titles are identical.
3. THE Cert_Downloader SHALL save each certificate PDF under the Output_Directory in a folder named after the Provider and a folder named after the Certification.

### Requirement 5: Manifest and Idempotence

**User Story:** As a user, I want a record of what was downloaded and no repeated work, so that I can run the tool regularly.

#### Acceptance Criteria

1. WHEN the Orchestrator downloads a Certification successfully, THE Orchestrator SHALL add a Manifest entry with the certification id, title, relative PDF path, SHA-256 hash, shareable link, and download time.
2. WHEN a Certification already has a Manifest entry and the force option is not set, THE Orchestrator SHALL skip that Certification and leave the Manifest entry unchanged.
3. WHERE the force option is set, THE Orchestrator SHALL download every Certification again and replace its Manifest entry.
4. THE Cert_Downloader SHALL write the Manifest by creating a temporary file and moving it into place so that a crash cannot leave a partial Manifest.

### Requirement 6: Failure Handling and Validation

**User Story:** As a user, I want failures handled gracefully, so that one broken item does not stop the whole run.

#### Acceptance Criteria

1. IF a Certification fails permanently, THEN THE Orchestrator SHALL continue with the remaining Certifications, report the failed ids with reasons, and create no Manifest entry for the failed Certification.
2. IF a download attempt fails with a transient error, THEN THE Orchestrator SHALL retry it with exponential backoff up to the configured maximum number of attempts.
3. WHEN a download finishes, THE PDF_Validator SHALL accept the content if and only if it begins with the bytes `%PDF-`.
4. IF the downloaded content is not a PDF, THEN THE Orchestrator SHALL delete the file and treat the Certification as failed.
5. IF a page selector is not found, THEN THE Provider SHALL save a screenshot and an HTML snapshot to a diagnostics folder under the provider output folder and include the selector name in the failure reason.
6. IF one or more Certifications failed, THEN THE Cert_Downloader SHALL exit with code 1 after the run completes.

### Requirement 7: Configuration and Safe Defaults

**User Story:** As a user, I want simple configuration and safe defaults, so that I can adapt the tool and keep secrets out of source control.

#### Acceptance Criteria

1. THE Cert_Downloader SHALL read the Output_Directory, profiles directory, headless mode, navigation timeout, maximum attempts, and per-provider URLs and selector overrides from the Configuration_File.
2. WHERE the headed option is passed to the download command, THE Cert_Downloader SHALL run the browser visibly regardless of the configured headless mode.
3. THE Cert_Downloader SHALL provide a `.gitignore` that excludes Browser_Profile directories and the Output_Directory.
