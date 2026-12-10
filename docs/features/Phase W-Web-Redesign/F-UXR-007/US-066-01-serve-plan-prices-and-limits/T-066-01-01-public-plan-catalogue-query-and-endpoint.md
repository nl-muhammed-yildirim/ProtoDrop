# T-066-01-01 — Public plan catalogue query and endpoint

**Feature:** F-UXR-007 — Plans & Upgrade | **Story:** US-066-01 — Serve plan prices and limits | **Status:** done (2026-12-10) | **Estimate:** 5

---

## Context to read

- Story `US-066-01` (acceptance criteria and edge cases), feature `F-UXR-007-plans-upgrade.md`
- Mockup `docs/design/web-redesign/Plan.dc.html` and `docs/design/web-redesign/pd.css`
- `docs/AGENT.md`, `docs/UI-Reference.md`

## Instructions

1. MediatR query, handler and endpoint with XML docs.
2. Integration tests: shape, no Stripe ids, null price.
3. Document in TA-4.2.

## Blocked by

- [x] D-33 (confirmed 2026-12-05): expose plan limits and prices to the web client (read from Plan/Limits Registry)

## Exit check

- [ ] The instructions above are done and the acceptance criteria of US-066-01 they touch have tests
- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green
