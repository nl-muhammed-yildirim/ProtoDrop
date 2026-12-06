# T-063-01-02 — Client: read the expiry

**Feature:** F-UXR-004 — Recipient Page | **Story:** US-063-01 — Provide the close date to the recipient page | **Status:** done (2026-12-06) | **Estimate:** 1

---

## Context to read

- Story `US-063-01` (acceptance criteria and edge cases), feature `F-UXR-004-recipient-page.md`
- Mockup `docs/design/web-redesign/Recipient.dc.html` and `docs/design/web-redesign/pd.css`
- `docs/AGENT.md`, `docs/UI-Reference.md`

## Instructions

1. Store field, null when absent.
2. Store tests.

## Blocked by

- [x] D-32 (confirmed 2026-12-05): add the expiry instant to the public transfer response
- [ ] T-063-01-01

## Exit check

- [ ] The instructions above are done and the acceptance criteria of US-063-01 they touch have tests
- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green
