# T-064-01-01 — Upload list redesign

**Feature:** F-UXR-005 — Send Flow | **Story:** US-064-01 — Follow my upload and fix failures | **Status:** done (2026-12-09) | **Estimate:** 5

---

## Context to read

- Story `US-064-01` (acceptance criteria and edge cases), feature `F-UXR-005-send-flow.md`
- Mockup `docs/design/web-redesign/Upload.dc.html` and `docs/design/web-redesign/pd.css`
- `docs/AGENT.md`, `docs/UI-Reference.md`

## Instructions

1. Rows, totals and failure state from the mockup.
2. Engine and finalize behaviour unchanged.
3. StagingRows is shared with the contributor page: verify both.

## Blocked by

- [ ] US-061-03

## Exit check

- [ ] The instructions above are done and the acceptance criteria of US-064-01 they touch have tests
- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green
