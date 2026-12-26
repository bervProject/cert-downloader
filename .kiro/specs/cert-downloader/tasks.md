# Implementation Plan: Cert Downloader

## Overview

Build a .NET solution with a pure Core library, a Microsoft provider using Playwright, a CLI, and a test project (xUnit + FsCheck). Core logic is built and tested first, then the Microsoft provider and CLI are wired on top.

## Tasks

- [x] 1. Scaffold solution and configuration
  - [x] 1.1 Create `CertDownloader.sln` with projects `CertDownloader.Core`, `CertDownloader.Providers.Microsoft`, `CertDownloader.Cli`, and `CertDownloader.Tests` (xUnit, FsCheck.Xunit)
    - Add the `Microsoft.Playwright` and `System.CommandLine` packages
    - _Requirements: 2.3_
  - [x] 1.2 Add `.gitignore` excluding `output/`, browser profile directories, and build folders
    - _Requirements: 7.3_
  - [x] 1.3 Implement `Configuration_File` loading (`certdownloader.json`) with defaults
    - _Requirements: 7.1_

- [x] 2. Implement Core models and pure logic
  - [x] 2.1 Implement `Certification`, `DownloadedEvidence`, `ICertificationProvider`, `ProviderRegistry`, and `UnknownProviderException`
    - _Requirements: 2.2, 2.3_
  - [x] 2.2 Implement `FileNameSanitizer` and `PathBuilder`
    - _Requirements: 4.1, 4.2, 4.3_
  - [x] 2.3 Write property test for sanitized names
    - **Property 1: Sanitized names are filesystem-safe**
    - **Validates: Requirements 4.1**
  - [x] 2.4 Write property test for path uniqueness
    - **Property 2: Distinct certifications get distinct paths**
    - **Validates: Requirements 4.2**
  - [x] 2.5 Implement `PdfValidator`
    - _Requirements: 6.3_
  - [x] 2.6 Write property test for PDF validation
    - **Property 7: PDF validation by signature**
    - **Validates: Requirements 6.3**
  - [x] 2.7 Implement `Manifest`, `ManifestEntry`, and `ManifestStore` with atomic write
    - _Requirements: 5.1, 5.4_
  - [x] 2.8 Write property test for manifest round trip
    - **Property 3: Manifest round trip**
    - **Validates: Requirements 5.1**

- [x] 3. Checkpoint - Core logic
  - Ensure all tests pass, ask the user if questions arise.

- [x] 4. Implement the Orchestrator
  - [x] 4.1 Implement `DownloadOrchestrator` with authentication check, skip logic, force option, SHA-256 hashing, PDF validation, and manifest update
    - Return `NeedsLogin` when the Provider is not authenticated
    - Delete non-PDF files and record the item as failed
    - _Requirements: 1.3, 2.1, 5.1, 5.2, 5.3, 6.1, 6.4_
  - [x] 4.2 Add retry with exponential backoff for transient errors and failure isolation
    - _Requirements: 6.1, 6.2_
  - [x] 4.3 Write property test for one download per certification
    - **Property 6: Orchestrator processes each certification once**
    - **Validates: Requirements 2.1**
  - [x] 4.4 Write property test for idempotent re-runs
    - **Property 4: Re-running is idempotent**
    - **Validates: Requirements 5.2**
  - [x] 4.5 Write property test for failure isolation
    - **Property 5: Failures are isolated**
    - **Validates: Requirements 6.1**
  - [x] 4.6 Write example tests for force option, needs-login result, and retry behavior with a fake provider
    - _Requirements: 1.3, 5.3, 6.2_

- [x] 5. Implement browser session and Microsoft provider
  - [x] 5.1 Implement `IBrowserSessionFactory` using Playwright persistent context with one profile directory per provider and a headed override
    - Never log cookies or tokens
    - _Requirements: 1.1, 1.2, 1.4, 7.2_
  - [x] 5.2 Implement `MicrosoftProvider.IsAuthenticatedAsync` and `LoginInteractiveAsync`
    - _Requirements: 1.2, 1.3_
  - [x] 5.3 Implement `MicrosoftSelectors` with config overrides and a diagnostics helper that saves a screenshot and HTML snapshot on selector failure
    - _Requirements: 6.5, 7.1_
  - [x] 5.4 Implement `MicrosoftProvider.ListAsync` for the Learn credentials page
    - _Requirements: 3.1_
  - [x] 5.5 Implement `MicrosoftProvider.DownloadAsync` to save the certificate PDF and capture the shareable link
    - _Requirements: 3.2, 3.3_
  - [x] 5.6 Write parsing tests against saved HTML fixtures once the page has been explored
    - _Requirements: 3.1, 3.3_

- [x] 6. Implement the CLI
  - [x] 6.1 Implement `login`, `download`, `list`, and `explore` commands with `--output`, `--force`, and `--headed` options
    - _Requirements: 1.2, 3.4, 3.5, 7.2_
  - [x] 6.2 Implement exit codes (0 success, 1 failures, 2 login required, 3 configuration or unknown provider) and the run summary output
    - _Requirements: 1.3, 2.2, 6.6_
  - [x] 6.3 Register providers in the Provider_Registry and wire dependency injection
    - _Requirements: 2.2, 2.3_

- [x] 7. Checkpoint - Full build
  - Ensure all tests pass, ask the user if questions arise.

- [ ] 8. Explore and verify against the real Microsoft page
  - [x] 8.1 Run `explore microsoft`, capture the real selectors with the user, and update `MicrosoftSelectors` and the fixtures
    - _Requirements: 3.1, 3.3, 3.4_
  - [~] 8.2 Run `login microsoft` then `download microsoft` manually and confirm PDFs, shareable links, and the manifest
    - _Requirements: 1.2, 3.2, 5.1_

- [x] 9. Write a README with setup, login, download, and how to add a new provider such as AWS
  - _Requirements: 2.3_

## Notes

- Tasks marked `*` are optional and can be skipped for a faster first version.
- Task 8 needs a real Microsoft account and MFA, so the user performs the sign-in.
- Microsoft page selectors are unconfirmed until task 8.1.

## Task Dependency Graph

```json
{
  "waves": [
    { "id": 0, "tasks": ["1.1"] },
    { "id": 1, "tasks": ["1.2", "1.3", "2.1"] },
    { "id": 2, "tasks": ["2.2", "2.5", "2.7"] },
    { "id": 3, "tasks": ["2.3", "2.4", "2.6", "2.8"] },
    { "id": 4, "tasks": ["3"] },
    { "id": 5, "tasks": ["4.1", "5.1"] },
    { "id": 6, "tasks": ["4.2", "5.2", "5.3"] },
    { "id": 7, "tasks": ["4.3", "4.4", "4.5", "4.6", "5.4", "5.5"] },
    { "id": 8, "tasks": ["5.6", "6.1", "6.2", "6.3"] },
    { "id": 9, "tasks": ["7"] },
    { "id": 10, "tasks": ["8.1"] },
    { "id": 11, "tasks": ["8.2", "9"] }
  ]
}
```
