# US-061-02 — See a consistent headline typeface

**Feature:** F-UXR-002 — Visual Foundation | **Status:** pending

---

**Story:** As a visitor, I want headings in one distinct typeface, so that the product feels deliberate.
**Actor:** visitor.
**Mockup:** `docs/design/web-redesign/Main.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

Nothing.

## Acceptance criteria

```gherkin
# AC-061-2.1
Given any page
  Then headings use self-hosted Schibsted Grotesk and body text uses the system stack

# AC-061-2.2
Then no request leaves for a font host

# AC-061-2.3
Given the font has not loaded
  Then text is visible (font-display swap)

# AC-061-2.4
Then Turkish and German characters render in the heading face
```

## Edge cases

- **EC-061-2.1:** The OFL licence file ships next to the font.
- **EC-061-2.2:** Record the byte size against the TA-8.4 budget.
- **EC-061-2.3:** CSP font-src stays 'self'.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/public/fonts/`
- `src/wa.web/src/index.css`
- `docs/UI-Reference.md`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-061-02-01 — Self-host the heading font and define the type scale (estimate 2)

## Links

- Feature: `F-UXR-002-visual-foundation.md` (FR-061-2)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
