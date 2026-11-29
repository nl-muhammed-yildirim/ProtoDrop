# T-070-01-01 — Accessibility audit and report

**Feature:** F-UXR-011 — Redesign Release Quality | **Story:** US-070-01 — Use every redesigned page with assistive technology | **Status:** pending | **Estimate:** 3

---

## Context to read

- Story `US-070-01` (acceptance criteria and edge cases), feature `F-UXR-011-redesign-release-quality.md`
- Mockup `docs/design/web-redesign/Main.dc.html` and `docs/design/web-redesign/pd.css`
- `docs/AGENT.md`, `docs/UI-Reference.md`

## Instructions

1. Audit every route with existing tools (no new package).
2. Report with page, criterion and severity.
3. Add the manual script to QA-SCRIPTS.md.

## Blocked by

- [ ] F-UXR-002 to F-UXR-010

## Exit check

- [ ] The instructions above are done and the acceptance criteria of US-070-01 they touch have tests
- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green
