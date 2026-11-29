# US-064-02 — Describe my transfer clearly

**Feature:** F-UXR-005 — Send Flow | **Status:** pending

---

**Story:** As a sender, I want a clear form for recipients, name, note, password and time, so that I send it right the first time.
**Actor:** sender.
**Mockup:** `docs/design/web-redesign/Upload.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [ ] US-061-03

## Acceptance criteria

```gherkin
# AC-064-2.1
Given the form
  Then every field has a label, helper and linked error

# AC-064-2.2
Given a Free plan
  Then scheduling is visible, unavailable, and links to plans

# AC-064-2.3
Then the helper states the recipient limit from my plan and the note counter follows the limit
```

## Edge cases

- **EC-064-2.1:** Paste with commas, spaces and new lines still parses.
- **EC-064-2.2:** First invalid field receives focus on submit.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/features/sender/LinkScreen.tsx`
- `src/wa.web/src/features/sender/ScheduleControl.tsx`
- `src/wa.web/src/core/i18n/locales/*.json`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-064-02-01 — Details form redesign (estimate 5)

## Links

- Feature: `F-UXR-005-send-flow.md` (FR-064-2)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
