# US-069-03 — Manage users and flags

**Feature:** F-UXR-010 — Admin Console | **Status:** pending

---

**Story:** As a SuperAdmin, I want users and flags in the same table and form style.
**Actor:** SuperAdmin.
**Mockup:** `docs/design/web-redesign/AdminLists.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [ ] US-069-01

## Acceptance criteria

```gherkin
# AC-069-3.1
Given users
  Then plan change and force-delete work as today

# AC-069-3.2
Given a flag
  Then the form shows key, value and its effect before saving
```

## Edge cases

- **EC-069-3.1:** Failed plan change reverts the select.
- **EC-069-3.2:** Operator restrictions unchanged.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/features/admin/AdminUsersPage.tsx`
- `src/wa.web/src/features/admin/AdminFlagsPage.tsx`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-069-03-01 — Users screen (estimate 3)
- T-069-03-02 — Flags screen (estimate 3)

## Links

- Feature: `F-UXR-010-admin-console.md` (FR-069-3)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
