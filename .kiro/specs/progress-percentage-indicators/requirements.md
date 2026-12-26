# Requirements Document

## Introduction

The `list` and `download` commands print nothing while they work. Opening the credentials page, paging through the certification list and downloading each PDF can take minutes, so the user cannot tell whether the tool is running or stuck. This feature adds percentage progress output to both commands.

Listing does not know the number of certifications or pages in advance. The page count is read from the pagination control when available; otherwise the list phase shows the page number and running certification count without a percentage. Downloading knows the total once the list is read, so it reports a true percentage.

## Glossary

- **CLI**: The CertDownloader.Cli console application.
- **Progress_Reporter**: The CLI component that renders progress lines to the console.
- **Progress_Update**: A record carrying a phase, a completed count, an optional total, and a message.
- **Orchestrator**: The `DownloadOrchestrator` class that lists and downloads certifications.
- **Provider**: An `ICertificationProvider` implementation, for example the Microsoft provider.
- **List_Phase**: The part of a run that reads the certification list.
- **Download_Phase**: The part of a run that downloads one PDF per certification.
- **Interactive_Console**: A console whose standard error is not redirected.
- **Percentage**: Completed count divided by total, times 100, rounded down to a whole number from 0 to 100.

## Requirements

### Requirement 1: Progress updates from the Orchestrator and Provider

**User Story:** As a developer, I want the core library to emit structured progress updates, so that any front end can display them.

#### Acceptance Criteria

1. WHEN the Orchestrator starts the List_Phase, THE Orchestrator SHALL publish a Progress_Update with phase List and a completed count of 0.
2. WHEN the Provider finishes reading a page of the certification list, THE Provider SHALL publish a Progress_Update with the page number and the number of certifications read so far.
3. WHERE the pagination control exposes a total page count, THE Provider SHALL include that total in each List_Phase Progress_Update.
4. IF the pagination control does not expose a total page count, THEN THE Provider SHALL publish List_Phase Progress_Updates without a total.
5. WHEN the List_Phase finishes, THE Orchestrator SHALL publish a Progress_Update with phase Download, a completed count of 0 and a total equal to the number of listed certifications.
6. WHEN the Orchestrator finishes a certification by downloading it, skipping it or recording its failure, THE Orchestrator SHALL publish a Progress_Update with the completed count increased by 1.
7. WHEN the Orchestrator begins downloading a certification, THE Orchestrator SHALL publish a Progress_Update whose message contains the certification title.
8. WHERE no progress receiver is supplied, THE Orchestrator SHALL run exactly as it did before this feature.

### Requirement 2: Percentage display

**User Story:** As a user, I want to see a percentage while certifications download, so that I know how much work remains.

#### Acceptance Criteria

1. WHILE a Progress_Update has a total greater than 0, THE Progress_Reporter SHALL display the Percentage with the completed count and the total, for example `[ 42%] 5/12`.
2. WHILE a Progress_Update has no total, THE Progress_Reporter SHALL display the page number and certifications read so far without a Percentage.
3. WHEN the Download_Phase completes, THE Progress_Reporter SHALL display 100%.
4. IF the total is 0, THEN THE Progress_Reporter SHALL display no Percentage and SHALL NOT divide by zero.
5. THE Progress_Reporter SHALL never display a Percentage below 0 or above 100.
6. WHEN the Progress_Reporter displays a Download_Phase update, THE Progress_Reporter SHALL include the title of the certification being processed.

### Requirement 3: Console behavior

**User Story:** As a user, I want progress that does not break piped output or logs, so that I can script the CLI.

#### Acceptance Criteria

1. THE Progress_Reporter SHALL write progress to standard error.
2. WHILE the console is an Interactive_Console, THE Progress_Reporter SHALL redraw progress on a single line.
3. WHILE the console is not an Interactive_Console, THE Progress_Reporter SHALL write each progress update as a new line.
4. WHILE the console is not an Interactive_Console, THE Progress_Reporter SHALL write a Download_Phase line only when the Percentage has increased by at least 10 points since the last written line or the phase has finished.
5. WHEN the Progress_Reporter finishes a phase, THE Progress_Reporter SHALL end the progress line with a line break before any other output is written.
6. IF the run fails or is cancelled, THEN THE Progress_Reporter SHALL end the progress line with a line break before the error message is written.
7. WHERE the `--no-progress` option is supplied, THE CLI SHALL write no progress output.

### Requirement 4: Command integration

**User Story:** As a user, I want both `list` and `download` to show progress, so that neither looks hung.

#### Acceptance Criteria

1. WHEN the user runs the `download` command, THE CLI SHALL pass a Progress_Reporter to the Orchestrator.
2. WHEN the user runs the `list` command, THE CLI SHALL pass a Progress_Reporter to the Provider.
3. THE CLI SHALL keep the existing standard output of the `list` and `download` commands unchanged.
4. THE CLI SHALL keep the existing exit codes of the `list` and `download` commands unchanged.
5. IF an Orchestrator or Provider progress callback throws, THEN THE Orchestrator SHALL continue the run and SHALL NOT record a failure for the certification.
