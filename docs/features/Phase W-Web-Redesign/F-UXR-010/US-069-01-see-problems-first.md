# US-069-01 — See problems first

**Feature:** F-UXR-010 — Admin Console | **Status:** pending

---

**Story:** As an operator, I want failures above totals, so that I act before users notice.
**Actor:** operator.
**Mockup:** `docs/design/web-redesign/AdminOverview.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [ ] US-061-03

## Acceptance criteria

```gherkin
# AC-069-1.1
Given failed or dead-letter items
  Then Needs attention lists them above totals

# AC-069-1.2
Given none
  Then it says everything is delivered

# AC-069-1.3
Then the navigation marks the current screen and stacks at 390 px
```

## Edge cases

- **EC-069-1.1:** Only fields in today's overview response are used.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/features/admin/AdminShell.tsx`
- `src/wa.web/src/features/admin/AdminOverviewPage.tsx`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-069-01-01 — Admin shell and overview (estimate 3)

## Links

- Feature: `F-UXR-010-admin-console.md` (FR-069-1)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
