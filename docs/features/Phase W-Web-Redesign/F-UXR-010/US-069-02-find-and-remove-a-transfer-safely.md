# US-069-02 — Find and remove a transfer safely

**Feature:** F-UXR-010 — Admin Console | **Status:** pending

---

**Story:** As a SuperAdmin, I want search and a precise delete confirmation, so that I do not remove the wrong transfer.
**Actor:** SuperAdmin.
**Mockup:** `docs/design/web-redesign/AdminTransfers.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [ ] US-069-01

## Acceptance criteria

```gherkin
# AC-069-2.1
Given filters
  Then results and paging behave as today

# AC-069-2.2
When I force-delete
  Then the dialog names link id and size and the consequence

# AC-069-2.3
Given an Operator
  Then the action is disabled with the reason
```

## Edge cases

- **EC-069-2.1:** Size and date pairs stay both-or-neither.
- **EC-069-2.2:** Already deleted counts as success.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/features/admin/AdminTransfersPage.tsx`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-069-02-01 — Admin transfers redesign (estimate 3)

## Links

- Feature: `F-UXR-010-admin-console.md` (FR-069-2)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
