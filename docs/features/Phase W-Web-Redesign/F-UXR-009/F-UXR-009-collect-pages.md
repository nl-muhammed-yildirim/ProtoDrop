# F-UXR-009 — Collect Pages

**Priority:** P2 | **Phase:** W — Web redesign
**Spec source:** `docs/design/WEB-REDESIGN-proposal.md` | **Architecture:** TA-8 (web client), TA-4.2 (API changes where a story names one)
**Status:** done (2026-12-14)

---

## Description

Collectors and contributors share one clear view of what is asked and when.

## Functional requirements

| ID | Requirement |
|---|---|
| FR-068-1 | Create a collection and preview it (US-068-01): As a collector, I want a live preview while I create, so that I know what people will see. Binding detail: AC-068-1.* and EC-068-1.*. |
| FR-068-2 | Answer submissions quickly (US-068-02): As a collector, I want the next action first on every row, so that I can work through the list. Binding detail: AC-068-2.* and EC-068-2.*. |
| FR-068-3 | Tell contributors who asks and by when (US-068-03): As a contributor, I want to see who is asking and the due date, so that I trust the page. Binding detail: AC-068-3.* and EC-068-3.*. |
| FR-068-4 | Contribute files without confusion (US-068-04): As a contributor, I want to drop files first and see exactly what is required, so that I finish in one visit. Binding detail: AC-068-4.* and EC-068-4.*. |

## Acceptance criteria

- **AC-068-1.1:** Given I type, then the preview updates
- **AC-068-1.2:** Given a due date, then the text states the last day for late files from DUE_GRACE_DAYS
- **AC-068-1.3:** Given created, then Copy link is the first action
- **AC-068-2.1:** Given a received row, then Accept and Decline show; given accepted, then Mark done; given done, then no action
- **AC-068-2.2:** Given due dates are available, then the strip shows open, due and close
- **AC-068-2.3:** Given none yet, then Copy link is the main action
- **AC-068-3.1:** Given an open collection, then the public response carries the collector display name and due date when set
- **AC-068-3.2:** Then no email address is exposed
- **AC-068-3.3:** Given a deleted owner account, then the name is absent and the page still works
- **AC-068-4.1:** Given the page, then the request, due date when known, drop zone and required fields are in that order
- **AC-068-4.2:** When I send, then I see confirmation and whether the collector was notified (until the FR-029-7 email ships: the files were delivered, with no claim about a notification; owner decision 2026-12-14)
- **AC-068-4.3:** Given a closed collection, then it says so and takes no files

## Edge cases

| ID | Case / rule |
|---|---|
| EC-068-1.1 | Free users see the plan requirement |
| EC-068-1.2 | Counters follow the 80 and 500 caps |
| EC-068-2.1 | Anonymous rows have distinguishable accessible names |
| EC-068-2.2 | Status conflict and resync behaviour from US-027-03 stays |
| EC-068-3.1 | Collector name is PII: follow F-XCT-005 and keep it out of telemetry |
| EC-068-3.2 | Overlaps US-028-01 past-due text: one source for the due date |
| EC-068-4.1 | Email error appears on blur, not while typing |
| EC-068-4.2 | Page works without name and due date |

## Decisions needed before planning

- [x] D-34 (confirmed 2026-12-10): expose collector display name and due date on the public collection response (PII review)

## Rules

- No new npm or NuGet package. Limits and prices are never literals (golden rule 2).
- The mockup is the visual target; the specs win where they differ. Copy must be true for the person reading it.
- Definition of done per story:
  - Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
  - Test gate in docs/AGENT.md section 4 green

## User stories

| ID | Story | File |
|---|---|---|
| US-068-01 | Create a collection and preview it | `US-068-01-create-a-collection-and-preview-it.md` |
| US-068-02 | Answer submissions quickly | `US-068-02-answer-submissions-quickly.md` |
| US-068-03 | Tell contributors who asks and by when | `US-068-03-tell-contributors-who-asks-and-by-when.md` |
| US-068-04 | Contribute files without confusion | `US-068-04-contribute-files-without-confusion.md` |
