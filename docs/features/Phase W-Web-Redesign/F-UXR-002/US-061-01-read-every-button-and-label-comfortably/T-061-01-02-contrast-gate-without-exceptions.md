# T-061-01-02 — Contrast gate without exceptions

**Feature:** F-UXR-002 — Visual Foundation | **Story:** US-061-01 — Read every button and label comfortably | **Status:** pending | **Estimate:** 2

---

## Context to read

- Story `US-061-01` (acceptance criteria and edge cases), feature `F-UXR-002-visual-foundation.md`
- Mockup `docs/design/web-redesign/Main.dc.html` and `docs/design/web-redesign/pd.css`
- `docs/AGENT.md`, `docs/UI-Reference.md`

## Instructions

1. Move accent, danger, success and warning pairs to the gate tier.
2. Remove the white-text exceptions.
3. Prove the gate fails on a bad value.

## Blocked by

- [x] D-30 (confirmed 2026-11-29): change brand accent D-10 from #4185F4 to #1F5FD6 light / #8FB4FF dark
- [ ] T-061-01-01

## Exit check

- [ ] The instructions above are done and the acceptance criteria of US-061-01 they touch have tests
- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green
