# T-061-02-01 — Self-host the heading font and define the type scale

**Feature:** F-UXR-002 — Visual Foundation | **Story:** US-061-02 — See a consistent headline typeface | **Status:** pending | **Estimate:** 2

---

## Context to read

- Story `US-061-02` (acceptance criteria and edge cases), feature `F-UXR-002-visual-foundation.md`
- Mockup `docs/design/web-redesign/Main.dc.html` and `docs/design/web-redesign/pd.css`
- `docs/AGENT.md`, `docs/UI-Reference.md`

## Instructions

1. Add woff2 subset for Latin and Latin Extended with licence.
2. font-face with swap and heading styles.
3. Update UI-Reference section 2.

## Blocked by

Nothing outside this story.

## Exit check

- [ ] The instructions above are done and the acceptance criteria of US-061-02 they touch have tests
- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green
