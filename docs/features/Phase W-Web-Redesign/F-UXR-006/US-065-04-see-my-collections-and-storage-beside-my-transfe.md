# US-065-04 — See my collections and storage beside my transfers

**Feature:** F-UXR-006 — My Files | **Status:** pending

---

**Story:** As an owner, I want collections and used storage on this page, so that it is my overview.
**Actor:** owner.
**Mockup:** `docs/design/web-redesign/Files.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [ ] US-065-01

## Acceptance criteria

```gherkin
# AC-065-4.1
Given collections are enabled for me
  Then the section lists them with the new row style

# AC-065-4.2
Then used and allowed storage is shown with a link to the plan

# AC-065-4.3
Given usage cannot load
  Then the page still works without it
```

## Edge cases

- **EC-065-4.1:** Only data the API already provides is shown; a missing list endpoint belongs to F-COL-001.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/features/files/FilesPage.tsx`
- `src/wa.web/src/features/billing/`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-065-04-01 — Collections section and storage line (estimate 3)

## Links

- Feature: `F-UXR-006-my-files.md` (FR-065-4)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
