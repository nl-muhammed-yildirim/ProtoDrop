# T-068-03-01 — Public collection: collector name and due date

**Feature:** F-UXR-009 — Collect Pages | **Story:** US-068-03 — Tell contributors who asks and by when | **Status:** pending | **Estimate:** 3

---

## Context to read

- Story `US-068-03` (acceptance criteria and edge cases), feature `F-UXR-009-collect-pages.md`
- Mockup `docs/design/web-redesign/CollectGuest.dc.html` and `docs/design/web-redesign/pd.css`
- `docs/AGENT.md`, `docs/UI-Reference.md`

## Instructions

1. Query, wire fields and tests.
2. PII convention tests green.
3. Client parsing with null fallback.

## Blocked by

- [x] D-34 (confirmed 2026-12-10): expose collector display name and due date on the public collection response (PII review)

## Exit check

- [ ] The instructions above are done and the acceptance criteria of US-068-03 they touch have tests
- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green
