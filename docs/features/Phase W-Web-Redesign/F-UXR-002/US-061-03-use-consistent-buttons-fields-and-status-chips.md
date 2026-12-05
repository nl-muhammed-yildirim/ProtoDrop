# US-061-03 — Use consistent buttons, fields and status chips

**Feature:** F-UXR-002 — Visual Foundation | **Status:** done (2026-12-05)

---

**Story:** As a user, I want the same control to look and behave the same everywhere, so that I learn it once.
**Actor:** user.
**Mockup:** `docs/design/web-redesign/Upload.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [ ] US-061-01

## Acceptance criteria

```gherkin
# AC-061-3.1
Given any primary, secondary, quiet or danger button
  Then it uses the shared style in all four states

# AC-061-3.2
Given any field
  Then label, helper and error share one layout and the error is linked with aria-describedby

# AC-061-3.3
Given any status chip
  Then it has text as well as color
```

## Edge cases

- **EC-061-3.1:** check-tap-targets.mjs stays green.
- **EC-061-3.2:** prefers-reduced-motion removes transitions.
- **EC-061-3.3:** No page is restyled here beyond shared controls.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/index.css`
- `src/wa.web/src/core/ui/`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-061-03-01 — Shared button, field and chip styles (estimate 5)

## Links

- Feature: `F-UXR-002-visual-foundation.md` (FR-061-3)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
