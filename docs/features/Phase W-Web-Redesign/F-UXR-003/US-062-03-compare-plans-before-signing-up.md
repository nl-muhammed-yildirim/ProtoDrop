# US-062-03 — Compare plans before signing up

**Feature:** F-UXR-003 — Landing Page | **Status:** done (2026-12-10)

---

**Story:** As a visitor, I want prices and limits on the landing page, so that I can decide without an account.
**Actor:** visitor.
**Mockup:** `docs/design/web-redesign/Main.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [x] D-36 (confirmed 2026-12-05; was "D-36 (was proposed D-31)"): allow content below the landing drop zone (UI-Reference 5.1 updated)
- [ ] US-066-01

## Acceptance criteria

```gherkin
# AC-062-3.1
Given I open Plans
  Then I see Free, Pro and Business with price and limits from the server

# AC-062-3.2
When I choose Pro as a guest
  Then I sign in first and land on the plan page

# AC-062-3.3
At 390 px the table scrolls inside its own box
```

## Edge cases

- **EC-062-3.1:** Prices unavailable: hide amounts, keep limits.
- **EC-062-3.2:** Collect row follows feature.collect.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/features/landing/`
- `src/wa.web/src/features/billing/`
- `src/wa.web/src/core/i18n/locales/*.json`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-062-03-01 — Landing plan table (estimate 3)

## Links

- Feature: `F-UXR-003-landing-page.md` (FR-062-3)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
