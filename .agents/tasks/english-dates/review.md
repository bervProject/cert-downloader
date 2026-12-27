# Review: english-dates

Verdict: APPROVED. No blockers.

Evidence:
- Locale = en-US set on the only context creation (PlaywrightBrowserSessionFactory.cs:56).
- ToEnglishUrl rewrites the locale segment before the detail GotoAsync (Download.cs:160). The regex needs a hyphenated locale followed by '/', so /credentials/... is unchanged. DeriveId is unchanged and tested against both URLs.
- Selector defaults match the spec; the existing default test was updated.
- ParseDate cuts at '(' and at ' at ' before label stripping, so time colons are not read as the label separator. English only, returns DateOnly. Tests cover the required strings.
- README updated.
- Coder recorded build 0 warnings/0 errors and 204 tests passed (commit 9cf8eed). Not rerun.
