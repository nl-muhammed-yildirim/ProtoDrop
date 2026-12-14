# T-068-04-01 — Contributor page redesign

**Feature:** F-UXR-009 — Collect Pages | **Story:** US-068-04 — Contribute files without confusion | **Status:** done (2026-12-14) | **Estimate:** 5

---

## Context to read

- Story `US-068-04` (acceptance criteria and edge cases), feature `F-UXR-009-collect-pages.md`
- Mockup `docs/design/web-redesign/CollectGuest.dc.html` and `docs/design/web-redesign/pd.css`
- `docs/AGENT.md`, `docs/UI-Reference.md`

## Instructions

1. Layout and copy.
2. Submission logic unchanged.
3. Tests for required modes, errors and closed.

## Blocked by

- [x] US-061-03
- [x] US-064-01

## Exit check

- [x] The instructions above are done and the acceptance criteria of US-068-04 they touch have tests
- [x] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [x] Test gate in docs/AGENT.md section 4 green (no integration run: no server code changed)
