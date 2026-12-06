# US-062-02 — Understand what happens to my files

**Feature:** F-UXR-003 — Landing Page | **Status:** done (2026-12-06)

---

**Story:** As a cautious sender, I want the lifecycle and the recipient view explained, so that I trust the service.
**Actor:** cautious sender.
**Mockup:** `docs/design/web-redesign/Main.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [x] D-36 (confirmed 2026-12-05; was "D-36 (was proposed D-31)"): allow content below the landing drop zone (UI-Reference 5.1 updated)
- [ ] US-061-04

## Acceptance criteria

```gherkin
# AC-062-2.1
Given I scroll
  Then I see when the link works, closes and when files are deleted, matching RETENTION_DAYS and GRACE_DAYS

# AC-062-2.2
Then I see a preview of the download page built from text, with no real user data

# AC-062-2.3
Then every claim is true for a guest; account-only abilities say so
```

## Edge cases

- **EC-062-2.1:** Section is absent once files are staged.
- **EC-062-2.2:** No security claim that the product does not implement; the reviewer checks each sentence.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/features/landing/`
- `src/wa.web/src/core/i18n/locales/*.json`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-062-02-01 — Lifecycle and recipient preview sections (estimate 3)

## Links

- Feature: `F-UXR-003-landing-page.md` (FR-062-2)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
