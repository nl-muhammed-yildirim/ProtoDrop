# US-068-04 — Contribute files without confusion

**Feature:** F-UXR-009 — Collect Pages | **Status:** done (2026-12-14)

---

**Story:** As a contributor, I want to drop files first and see exactly what is required, so that I finish in one visit.
**Actor:** contributor.
**Mockup:** `docs/design/web-redesign/CollectGuest.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [x] US-061-03
- [x] US-064-01

## Acceptance criteria

```gherkin
# AC-068-4.1
Given the page
  Then the request, due date when known, drop zone and required fields are in that order

# AC-068-4.2
When I send
  Then I see confirmation and whether the collector was notified

# AC-068-4.3
Given a closed collection
  Then it says so and takes no files
```

> **AC-068-4.2 note (owner decision 2026-12-14):** no collector email exists yet (FR-029-7), so the confirmation makes no claim about a notification. It says "Your files were delivered to {CollectorName}.", or "Your files were delivered." without a name. The "notified" sentence may return when that email ships.

## Edge cases

- **EC-068-4.1:** Email error appears on blur, not while typing.
- **EC-068-4.2:** Page works without name and due date.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/features/collections/CollectPage.tsx`
- `src/wa.web/src/features/collections/SubmissionConfirmation.tsx`

## Definition of done

- [x] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [x] Test gate in docs/AGENT.md section 4 green (no integration run: no server code changed)

## Tasks

- T-068-04-01 — Contributor page redesign (estimate 5)

## Links

- Feature: `F-UXR-009-collect-pages.md` (FR-068-4)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
