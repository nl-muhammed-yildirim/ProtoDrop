# T-060-01-01 — Top bar links, home link and current-page state

**Feature:** F-UXR-001 — Navigation & Page Identity | **Story:** US-060-01 — Reach My files and home from every page | **Status:** pending | **Estimate:** 3

---

## Context to read

- Story `US-060-01` (acceptance criteria and edge cases), feature `F-UXR-001-navigation-page-identity.md`
- Mockup `docs/design/web-redesign/Files.dc.html` and `docs/design/web-redesign/pd.css`
- `docs/AGENT.md`, `docs/UI-Reference.md`

## Instructions

1. Render the wordmark as a link to /.
2. Add My files and New transfer links for signed-in users.
3. Mark the current route with aria-current.
4. Add strings to all 8 locales.
5. Component tests for guest, signed-in and current route.

## Blocked by

Nothing outside this story.

## Exit check

- [ ] The instructions above are done and the acceptance criteria of US-060-01 they touch have tests
- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green
