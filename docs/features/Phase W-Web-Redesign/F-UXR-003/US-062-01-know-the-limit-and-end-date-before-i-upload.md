# US-062-01 — Know the limit and end date before I upload

**Feature:** F-UXR-003 — Landing Page | **Status:** done (2026-12-06)

---

**Story:** As a first-time sender, I want the drop zone to state the size limit and when the link closes, so that I know what I get.
**Actor:** first-time sender.
**Mockup:** `docs/design/web-redesign/Main.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [ ] US-061-03
- [ ] US-061-04

## Acceptance criteria

```gherkin
# AC-062-1.1
Given I open /
  Then the drop zone shows the size limit from my plan limits and the calculated close date with the day strip

# AC-062-1.2
When the limit changes in the registry
  Then the text changes without a deploy

# AC-062-1.3
Given I use the keyboard
  Then Choose files is the first action in the page content
```

## Edge cases

- **EC-062-1.1:** No limit value is a literal in code or in a locale file.
- **EC-062-1.2:** If limits cannot be loaded, show the guest defaults the client already holds.
- **EC-062-1.3:** The drop zone stays the whole first screen at 390 px.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/features/landing/DropZone.tsx`
- `src/wa.web/src/core/config/`
- `src/wa.web/src/index.css`
- `src/wa.web/src/core/i18n/locales/*.json`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-062-01-01 — Drop zone redesign with limit and close date (estimate 5)

## Links

- Feature: `F-UXR-003-landing-page.md` (FR-062-1)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
