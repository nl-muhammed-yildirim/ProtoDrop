# T-061-03-01 — Shared button, field and chip styles

**Feature:** F-UXR-002 — Visual Foundation | **Story:** US-061-03 — Use consistent buttons, fields and status chips | **Status:** done (2026-12-05) | **Estimate:** 5

---

## Context to read

- Story `US-061-03` (acceptance criteria and edge cases), feature `F-UXR-002-visual-foundation.md`
- Mockup `docs/design/web-redesign/Upload.dc.html` and `docs/design/web-redesign/pd.css`
- `docs/AGENT.md`, `docs/UI-Reference.md`

## Instructions

1. Define shared classes from the mockup stylesheet.
2. Point existing classes at them without changing markup semantics.
3. Update touchTargets tests.

## Blocked by

- [ ] US-061-01

## Exit check

- [ ] The instructions above are done and the acceptance criteria of US-061-03 they touch have tests
- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green
