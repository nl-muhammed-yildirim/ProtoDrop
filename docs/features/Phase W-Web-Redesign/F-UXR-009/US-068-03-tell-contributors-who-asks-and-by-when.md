# US-068-03 — Tell contributors who asks and by when

**Feature:** F-UXR-009 — Collect Pages | **Status:** done (2026-12-13)

---

**Story:** As a contributor, I want to see who is asking and the due date, so that I trust the page.
**Actor:** contributor.
**Mockup:** `docs/design/web-redesign/CollectGuest.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [x] D-34 (confirmed 2026-12-10): expose collector display name and due date on the public collection response (PII review)

## Acceptance criteria

```gherkin
# AC-068-3.1
Given an open collection
  Then the public response carries the collector display name and due date when set

# AC-068-3.2
Then no email address is exposed

# AC-068-3.3
Given a deleted owner account
  Then the name is absent and the page still works
```

## Edge cases

- **EC-068-3.1:** Collector name is PII: follow F-XCT-005 and keep it out of telemetry.
- **EC-068-3.2:** Overlaps US-028-01 past-due text: one source for the due date.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.application/UseCases/Collections/`
- `src/wa.api/Endpoints/`
- `src/wa.web/src/features/collections/publicCollection.ts`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-068-03-01 — Public collection: collector name and due date (estimate 3)

## Links

- Feature: `F-UXR-009-collect-pages.md` (FR-068-3)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
