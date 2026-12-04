# T-060-03-01 — Localized document titles per route

**Feature:** F-UXR-001 — Navigation & Page Identity | **Story:** US-060-03 — Recognise each page by its tab title | **Status:** done (2026-12-04) | **Estimate:** 2

---

## Context to read

- Story `US-060-03` (acceptance criteria and edge cases), feature `F-UXR-001-navigation-page-identity.md`
- Mockup `docs/design/web-redesign/Main.dc.html` and `docs/design/web-redesign/pd.css`
- `docs/AGENT.md`, `docs/UI-Reference.md`

## Instructions

1. Replace the static title in index.html.
2. One hook that maps route to i18n title key.
3. Tests per route, including the no-PII rule.

## Blocked by

Nothing outside this story.

## Exit check

- [x] The instructions above are done and the acceptance criteria of US-060-03 they touch have tests
- [x] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus (copy only: 8-locale key parity tested; no visible UI change, so theme/width/keyboard not applicable)
- [x] Test gate in docs/AGENT.md section 4 green
