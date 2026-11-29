# US-064-03 — Leave with a link I trust

**Feature:** F-UXR-005 — Send Flow | **Status:** pending

---

**Story:** As a sender, I want a confirmation with the link and close date, so that I know it worked.
**Actor:** sender.
**Mockup:** `docs/design/web-redesign/LinkReady.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [ ] US-061-04

## Acceptance criteria

```gherkin
# AC-064-3.1
Given I sent or chose link only
  Then the heading says which, with the link, Copy, day strip and close date

# AC-064-3.2
Given a scheduled send
  Then it says when emails go out and that the link already works

# AC-064-3.3
Given I am a guest
  Then I see one quiet invitation to create an account
```

## Edge cases

- **EC-064-3.1:** Copy fallback keeps working without clipboard permission.
- **EC-064-3.2:** Signed-in users never see the invitation.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/features/sender/LinkScreen.tsx`
- `src/wa.web/src/core/i18n/locales/*.json`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-064-03-01 — Link ready screen (estimate 3)

## Links

- Feature: `F-UXR-005-send-flow.md` (FR-064-3)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
