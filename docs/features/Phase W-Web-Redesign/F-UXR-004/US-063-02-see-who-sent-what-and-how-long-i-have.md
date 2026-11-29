# US-063-02 — See who sent what and how long I have

**Feature:** F-UXR-004 — Recipient Page | **Status:** pending

---

**Story:** As a recipient, I want sender, note, files and time left on one screen, so that I can download with confidence.
**Actor:** recipient.
**Mockup:** `docs/design/web-redesign/Recipient.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [ ] US-061-03
- [ ] US-061-04
- [ ] US-063-01

## Acceptance criteria

```gherkin
# AC-063-2.1
Given an active transfer
  Then I see the sender headline, organization, note, day strip with date, and each file with size

# AC-063-2.2
Given two or more files within the zip limit
  Then Download all shows the total size and is the only primary button

# AC-063-2.3
Given the zip limit is exceeded
  Then Download all is absent and the existing note explains it

# AC-063-2.4
When I download
  Then preparing, failure and growth prompt behave as before
```

## Edge cases

- **EC-063-2.1:** Missing sender name, note, logo or expiry each leave no gap.
- **EC-063-2.2:** File names of 255 characters do not break the layout.
- **EC-063-2.3:** The ad slot collapses when empty or off.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/features/recipient/RecipientPage.tsx`
- `src/wa.web/src/features/recipient/recipient.css`
- `src/wa.web/src/features/recipient/ads/`
- `src/wa.web/src/core/i18n/locales/*.json`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-063-02-01 — Recipient page redesign, desktop (estimate 5)

## Links

- Feature: `F-UXR-004-recipient-page.md` (FR-063-2)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
