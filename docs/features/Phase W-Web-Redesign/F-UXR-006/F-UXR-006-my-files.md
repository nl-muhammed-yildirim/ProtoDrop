# F-UXR-006 — My Files

**Priority:** P1 | **Phase:** W — Web redesign
**Spec source:** `docs/design/WEB-REDESIGN-proposal.md` | **Architecture:** TA-8 (web client), TA-4.2 (API changes where a story names one)
**Status:** pending

---

## Description

Owners see the state and remaining life of every transfer and act on it in one step.

## Functional requirements

| ID | Requirement |
|---|---|
| FR-065-1 | Scan my transfers by remaining time (US-065-01): As an owner, I want each row to show name, people, status and days left, so that I see what needs attention. Binding detail: AC-065-1.* and EC-065-1.*. |
| FR-065-2 | Filter, search and start from empty (US-065-02): As an owner, I want filters, search and a helpful empty page, so that I find or start quickly. Binding detail: AC-065-2.* and EC-065-2.*. |
| FR-065-3 | Understand downloads and delete safely (US-065-03): As an owner, I want download details and a clear delete confirmation in the new design. Binding detail: AC-065-3.* and EC-065-3.*. |
| FR-065-4 | See my collections and storage beside my transfers (US-065-04): As an owner, I want collections and used storage on this page, so that it is my overview. Binding detail: AC-065-4.* and EC-065-4.*. |

## Acceptance criteria

- **AC-065-1.1:** Given I have transfers, then each row shows first file, count, size, recipients, downloads, day strip and status text
- **AC-065-1.2:** Given an active row, then Copy link is first; given expired within grace or limit reached, then Send again is first
- **AC-065-1.3:** At 1280 px columns align between rows; at 390 px rows stack without overflow
- **AC-065-2.1:** Given filters and search, then they behave as today in the new layout
- **AC-065-2.2:** Given no transfers, then I see what will appear here and Choose files
- **AC-065-2.3:** Given no match, then the query is repeated and Clear search is offered
- **AC-065-3.1:** Given Pro, then Downloads opens the statistics under the row
- **AC-065-3.2:** Given Free, then it explains what Pro adds and links to plans
- **AC-065-3.3:** When I delete, then the dialog names file count and size, and the toast confirms
- **AC-065-4.1:** Given collections are enabled for me, then the section lists them with the new row style
- **AC-065-4.2:** Then used and allowed storage is shown with a link to the plan
- **AC-065-4.3:** Given usage cannot load, then the page still works without it

## Edge cases

| ID | Case / rule |
|---|---|
| EC-065-1.1 | Scheduled, expired and limit-reached rows keep their existing rules |
| EC-065-1.2 | Send again is absent once files are deleted |
| EC-065-2.1 | Paging keeps filter and query |
| EC-065-3.1 | Focus trap and focus return stay |
| EC-065-3.2 | A failed delete stays in the dialog with the reason |
| EC-065-4.1 | Only data the API already provides is shown; a missing list endpoint belongs to F-COL-001 |

## Decisions needed before planning

None.

## Rules

- No new npm or NuGet package. Limits and prices are never literals (golden rule 2).
- The mockup is the visual target; the specs win where they differ. Copy must be true for the person reading it.
- Definition of done per story:
  - Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
  - Test gate in docs/AGENT.md section 4 green

## User stories

| ID | Story | File |
|---|---|---|
| US-065-01 | Scan my transfers by remaining time | `US-065-01-scan-my-transfers-by-remaining-time.md` |
| US-065-02 | Filter, search and start from empty | `US-065-02-filter-search-and-start-from-empty.md` |
| US-065-03 | Understand downloads and delete safely | `US-065-03-understand-downloads-and-delete-safely.md` |
| US-065-04 | See my collections and storage beside my transfers | `US-065-04-see-my-collections-and-storage-beside-my-transfe.md` |
