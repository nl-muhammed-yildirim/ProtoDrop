# US-065-03 — Understand downloads and delete safely

**Feature:** F-UXR-006 — My Files | **Status:** pending

---

**Story:** As an owner, I want download details and a clear delete confirmation in the new design.
**Actor:** owner.
**Mockup:** `docs/design/web-redesign/Files.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [ ] US-065-01

## Acceptance criteria

```gherkin
# AC-065-3.1
Given Pro
  Then Downloads opens the statistics under the row

# AC-065-3.2
Given Free
  Then it explains what Pro adds and links to plans

# AC-065-3.3
When I delete
  Then the dialog names file count and size, and the toast confirms
```

## Edge cases

- **EC-065-3.1:** Focus trap and focus return stay.
- **EC-065-3.2:** A failed delete stays in the dialog with the reason.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/features/files/DownloadsPanel.tsx`
- `src/wa.web/src/features/files/FilesPage.tsx`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-065-03-01 — Downloads panel and delete dialog (estimate 3)

## Links

- Feature: `F-UXR-006-my-files.md` (FR-065-3)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
