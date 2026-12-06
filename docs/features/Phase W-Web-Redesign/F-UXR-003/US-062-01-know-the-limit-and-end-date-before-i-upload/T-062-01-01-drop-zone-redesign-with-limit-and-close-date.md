# T-062-01-01 — Drop zone redesign with limit and close date

**Feature:** F-UXR-003 — Landing Page | **Story:** US-062-01 — Know the limit and end date before I upload | **Status:** done (2026-12-06, PR #877) | **Estimate:** 5

---

## Context to read

- Story `US-062-01` (acceptance criteria and edge cases), feature `F-UXR-003-landing-page.md`
- Mockup `docs/design/web-redesign/Main.dc.html` and `docs/design/web-redesign/pd.css`
- `docs/AGENT.md`, `docs/UI-Reference.md`

## Instructions

1. New layout from the mockup.
2. Limit and retention from the same source as the pre-check; add retention to the client limits if missing.
3. Drag, paste, skip and toast behaviour unchanged.
4. Update tests and E2E selectors.

## Blocked by

- [ ] US-061-03
- [ ] US-061-04

## Exit check

- [ ] The instructions above are done and the acceptance criteria of US-062-01 they touch have tests
- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green
