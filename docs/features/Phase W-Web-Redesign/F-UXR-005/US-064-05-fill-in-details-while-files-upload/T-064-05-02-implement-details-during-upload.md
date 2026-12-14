# T-064-05-02 — Implement details during upload

**Feature:** F-UXR-005 — Send Flow | **Story:** US-064-05 — Fill in details while files upload | **Status:** pending | **Estimate:** 8

---

## Context to read

- Story `US-064-05` (acceptance criteria and edge cases), feature `F-UXR-005-send-flow.md`
- Mockup `docs/design/web-redesign/Upload.dc.html` and `docs/design/web-redesign/pd.css`
- `docs/AGENT.md`, `docs/UI-Reference.md`

## Instructions

1. Build to the approved spec.
2. Unit tests per transition and one E2E with a failed file.

## Blocked by

- [x] D-35 (confirmed 2026-12-05): start uploading and fill in recipient details at the same time (flow change)
- [ ] US-064-01
- [ ] US-064-02
- [x] T-064-05-01 (spec approved 2026-12-14)
- [ ] Issue #863, widened from finalize to send (spec 5.7)

## Exit check

- [ ] The instructions above are done and the acceptance criteria of US-064-05 they touch have tests
- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green
