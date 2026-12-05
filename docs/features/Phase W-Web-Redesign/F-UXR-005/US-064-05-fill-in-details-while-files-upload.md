# US-064-05 — Fill in details while files upload

**Feature:** F-UXR-005 — Send Flow | **Status:** pending

---

**Story:** As a sender of large files, I want to fill in details during upload, so that I do not wait for a progress bar.
**Actor:** sender of large files.
**Mockup:** `docs/design/web-redesign/Upload.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [x] D-35 (confirmed 2026-12-05): start uploading and fill in recipient details at the same time (flow change)
- [ ] US-064-01
- [ ] US-064-02

## Acceptance criteria

```gherkin
# AC-064-5.1
Given an upload runs
  When I fill in details
  Then nothing is lost when it finishes

# AC-064-5.2
When I press Send early
  Then the transfer is sent once all files are done

# AC-064-5.3
Given a file fails
  Then Send does not happen until I retry or remove it
```

## Edge cases

- **EC-064-5.1:** Finalize stays idempotent.
- **EC-064-5.2:** Limits errors at finalize keep what I typed.
- **EC-064-5.3:** Navigating away warns while work is unsaved.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/features/landing/StagingList.tsx`
- `src/wa.web/src/features/landing/finalizeState.ts`
- `src/wa.web/src/features/sender/LinkScreen.tsx`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-064-05-01 — Spec: upload and details state machine (estimate 2)
- T-064-05-02 — Implement details during upload (estimate 8)

## Links

- Feature: `F-UXR-005-send-flow.md` (FR-064-5)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
