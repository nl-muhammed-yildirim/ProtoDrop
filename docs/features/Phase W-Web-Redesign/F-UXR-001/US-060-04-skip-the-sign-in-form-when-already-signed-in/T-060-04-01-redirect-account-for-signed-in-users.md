# T-060-04-01 — Redirect /account for signed-in users

**Feature:** F-UXR-001 — Navigation & Page Identity | **Story:** US-060-04 — Skip the sign-in form when already signed in | **Status:** done (2026-12-04) | **Estimate:** 1

---

## Context to read

- Story `US-060-04` (acceptance criteria and edge cases), feature `F-UXR-001-navigation-page-identity.md`
- Mockup `docs/design/web-redesign/SignIn.dc.html` and `docs/design/web-redesign/pd.css`
- `docs/AGENT.md`, `docs/UI-Reference.md`

## Instructions

1. Redirect with replaceState.
2. Tests for signed-in, guest and Back.

## Blocked by

Nothing outside this story.

## Exit check

- [x] The instructions above are done and the acceptance criteria of US-060-04 they touch have tests
- [x] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus (no copy or visual change: route redirect only, so locale parity, theme, width and keyboard not applicable)
- [x] Test gate in docs/AGENT.md section 4 green
