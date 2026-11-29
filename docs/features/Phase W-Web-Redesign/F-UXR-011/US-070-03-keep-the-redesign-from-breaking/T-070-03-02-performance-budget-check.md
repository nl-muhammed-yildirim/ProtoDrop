# T-070-03-02 — Performance budget check

**Feature:** F-UXR-011 — Redesign Release Quality | **Story:** US-070-03 — Keep the redesign from breaking | **Status:** pending | **Estimate:** 2

---

## Context to read

- Story `US-070-03` (acceptance criteria and edge cases), feature `F-UXR-011-redesign-release-quality.md`
- Mockup `docs/design/web-redesign/Main.dc.html` and `docs/design/web-redesign/pd.css`
- `docs/AGENT.md`, `docs/UI-Reference.md`

## Instructions

1. Measure bundle and font against TA-8.4.
2. Record before and after.

## Blocked by

- [ ] F-UXR-002 to F-UXR-010
- [ ] T-070-03-01

## Exit check

- [ ] The instructions above are done and the acceptance criteria of US-070-03 they touch have tests
- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green
