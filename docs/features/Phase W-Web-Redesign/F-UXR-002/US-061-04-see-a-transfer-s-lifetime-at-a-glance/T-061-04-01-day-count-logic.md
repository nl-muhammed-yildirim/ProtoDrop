# T-061-04-01 — Day count logic

**Feature:** F-UXR-002 — Visual Foundation | **Story:** US-061-04 — See a transfer's lifetime at a glance | **Status:** done (2026-12-05) | **Estimate:** 2

---

## Context to read

- Story `US-061-04` (acceptance criteria and edge cases), feature `F-UXR-002-visual-foundation.md`
- Mockup `docs/design/web-redesign/Recipient.dc.html` and `docs/design/web-redesign/pd.css`
- `docs/AGENT.md`, `docs/UI-Reference.md`

## Instructions

1. Pure function: start, end and now to cells.
2. Unit tests for expiry, DST, long plans and under one day.

## Blocked by

- [ ] US-061-01

## Exit check

- [ ] The instructions above are done and the acceptance criteria of US-061-04 they touch have tests
- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green
