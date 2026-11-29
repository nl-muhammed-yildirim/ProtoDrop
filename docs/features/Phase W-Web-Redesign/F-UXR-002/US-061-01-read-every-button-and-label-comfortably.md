# US-061-01 — Read every button and label comfortably

**Feature:** F-UXR-002 — Visual Foundation | **Status:** pending

---

**Story:** As a person with low vision, I want all text and buttons to meet WCAG AA, so that I can use the product in either theme.
**Actor:** person with low vision.
**Mockup:** `docs/design/web-redesign/Main.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [x] D-30 (confirmed 2026-11-29): change brand accent D-10 from #4185F4 to #1F5FD6 light / #8FB4FF dark

## Acceptance criteria

```gherkin
# AC-061-1.1
Given either theme
  Then every text pair in check-contrast.mjs is at least 4.5:1 and the white-text exceptions are gone

# AC-061-1.2
Given dark theme
  Then primary buttons use dark text on the light accent

# AC-061-1.3
Given input borders
  Then they are at least 3:1 against their surface

# AC-061-1.4
UI-Reference section 1 lists the same values as tokens.css
```

## Edge cases

- **EC-061-1.1:** check-theme-tokens.mjs must stay green; new tokens exist in all three scopes.
- **EC-061-1.2:** The organization logo still reads on both surfaces.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/styles/tokens.css`
- `src/wa.web/src/index.css`
- `scripts/check-contrast.mjs`
- `scripts/check-theme-tokens.mjs`
- `docs/UI-Reference.md`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-061-01-01 — New palette tokens and button text token (estimate 3)
- T-061-01-02 — Contrast gate without exceptions (estimate 2)

## Links

- Feature: `F-UXR-002-visual-foundation.md` (FR-061-1)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
