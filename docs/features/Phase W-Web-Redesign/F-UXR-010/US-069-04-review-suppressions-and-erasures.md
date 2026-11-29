# US-069-04 — Review suppressions and erasures

**Feature:** F-UXR-010 — Admin Console | **Status:** pending

---

**Story:** As an operator, I want both lists in the shared style, so that I can answer requests quickly.
**Actor:** operator.
**Mockup:** `docs/design/web-redesign/AdminLists.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [ ] US-069-01

## Acceptance criteria

```gherkin
# AC-069-4.1
Given suppressions
  Then I can remove an address with confirmation text

# AC-069-4.2
Given erasures
  Then pending, swept and lagging are text and color, and export works
```

## Edge cases

- **EC-069-4.1:** Email masking rules unchanged.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/features/admin/AdminSuppressionsPage.tsx`
- `src/wa.web/src/features/admin/AdminErasuresPage.tsx`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-069-04-01 — Suppressions and erasures screens (estimate 3)

## Links

- Feature: `F-UXR-010-admin-console.md` (FR-069-4)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
