# US-064-01 — Follow my upload and fix failures

**Feature:** F-UXR-005 — Send Flow | **Status:** pending

---

**Story:** As a sender, I want total and per-file progress with clear failures, so that I know what is happening.
**Actor:** sender.
**Mockup:** `docs/design/web-redesign/Upload.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [ ] US-061-03

## Acceptance criteria

```gherkin
# AC-064-1.1
Given files upload
  Then I see total progress, bytes, and a bar per file

# AC-064-1.2
Given one file fails
  Then only that row shows the problem and Retry

# AC-064-1.3
When I add more files before sending
  Then they join the same list
```

## Edge cases

- **EC-064-1.1:** Limit messages name the limit and the fix.
- **EC-064-1.2:** Progress announcements keep the existing throttle.
- **EC-064-1.3:** Remove is unavailable for a file while today's engine cannot cancel it.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/features/landing/StagingList.tsx`
- `src/wa.web/src/features/landing/StagingRows.tsx`
- `src/wa.web/src/index.css`
- `src/wa.web/src/core/i18n/locales/*.json`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-064-01-01 — Upload list redesign (estimate 5)

## Links

- Feature: `F-UXR-005-send-flow.md` (FR-064-1)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
