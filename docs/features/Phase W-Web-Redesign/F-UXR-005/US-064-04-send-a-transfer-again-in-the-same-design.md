# US-064-04 — Send a transfer again in the same design

**Feature:** F-UXR-005 — Send Flow | **Status:** pending

---

**Story:** As a signed-in sender, I want re-send to look like sending, so that I do not learn a second screen.
**Actor:** signed-in sender.
**Mockup:** `docs/design/web-redesign/Upload.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [ ] US-064-02
- [ ] US-064-03

## Acceptance criteria

```gherkin
# AC-064-4.1
Given files exist
  Then re-send shows the details form with the original values and file summary

# AC-064-4.2
Given files were deleted
  Then I am told and can upload again

# AC-064-4.3
Given loading fails
  Then I can retry
```

## Edge cases

- **EC-064-4.1:** Password is never shown or pre-filled.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/features/sender/ReSendScreen.tsx`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-064-04-01 — Re-send screen redesign (estimate 2)

## Links

- Feature: `F-UXR-005-send-flow.md` (FR-064-4)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
