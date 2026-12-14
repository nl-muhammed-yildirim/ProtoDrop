# US-068-02 — Answer submissions quickly

**Feature:** F-UXR-009 — Collect Pages | **Status:** done (2026-12-14)

---

**Story:** As a collector, I want the next action first on every row, so that I can work through the list.
**Actor:** collector.
**Mockup:** `docs/design/web-redesign/CollectBoard.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [x] US-061-03
- [x] US-061-04

## Acceptance criteria

```gherkin
# AC-068-2.1
Given a received row
  Then Accept and Decline show; given accepted
  Then Mark done; given done
  Then no action

# AC-068-2.2
Given due dates are available
  Then the strip shows open, due and close

# AC-068-2.3
Given none yet
  Then Copy link is the main action
```

## Edge cases

- **EC-068-2.1:** Anonymous rows have distinguishable accessible names.
- **EC-068-2.2:** Status conflict and resync behaviour from US-027-03 stays.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/features/collections/CollectionDashboardPage.tsx`
- `src/wa.web/src/features/collections/DoneConfirmDialog.tsx`

## Definition of done

- [x] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [x] Test gate in docs/AGENT.md section 4 green (integration: the four affected test classes; the full suite is left to the nightly run, owner decision 2026-12-14)

## Tasks

- T-068-02-01 — Submissions dashboard redesign (estimate 5)

## Links

- Feature: `F-UXR-009-collect-pages.md` (FR-068-2)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
