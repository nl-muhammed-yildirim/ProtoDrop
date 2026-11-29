# US-065-01 — Scan my transfers by remaining time

**Feature:** F-UXR-006 — My Files | **Status:** pending

---

**Story:** As an owner, I want each row to show name, people, status and days left, so that I see what needs attention.
**Actor:** owner.
**Mockup:** `docs/design/web-redesign/Files.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [ ] US-061-03
- [ ] US-061-04

## Acceptance criteria

```gherkin
# AC-065-1.1
Given I have transfers
  Then each row shows first file, count, size, recipients, downloads, day strip and status text

# AC-065-1.2
Given an active row
  Then Copy link is first; given expired within grace or limit reached
  Then Send again is first

# AC-065-1.3
At 1280 px columns align between rows; at 390 px rows stack without overflow
```

## Edge cases

- **EC-065-1.1:** Scheduled, expired and limit-reached rows keep their existing rules.
- **EC-065-1.2:** Send again is absent once files are deleted.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/features/files/FilesPage.tsx`
- `src/wa.web/src/index.css`
- `src/wa.web/src/core/i18n/locales/*.json`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-065-01-01 — Transfer rows redesign (estimate 5)

## Links

- Feature: `F-UXR-006-my-files.md` (FR-065-1)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
