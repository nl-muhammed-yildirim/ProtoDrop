# T-064-03-01 — Link ready screen

**Feature:** F-UXR-005 — Send Flow | **Story:** US-064-03 — Leave with a link I trust | **Status:** done (2026-12-09) | **Estimate:** 3

---

## Context to read

- Story `US-064-03` (acceptance criteria and edge cases), feature `F-UXR-005-send-flow.md`
- Mockup `docs/design/web-redesign/LinkReady.dc.html` and `docs/design/web-redesign/pd.css`
- `docs/AGENT.md`, `docs/UI-Reference.md`

## Instructions

1. Use expiresAt already in the send response.
2. Copy and View as recipient.
3. Tests for sent, link only, scheduled, guest.

## Blocked by

- [ ] US-061-04

## Exit check

- [ ] The instructions above are done and the acceptance criteria of US-064-03 they touch have tests
- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green
