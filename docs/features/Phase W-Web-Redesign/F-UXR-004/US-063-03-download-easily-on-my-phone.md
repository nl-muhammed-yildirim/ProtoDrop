# US-063-03 — Download easily on my phone

**Feature:** F-UXR-004 — Recipient Page | **Status:** done (2026-12-09)

---

**Story:** As a recipient on a phone, I want the download button always within reach, so that I do not have to scroll.
**Actor:** recipient on a phone.
**Mockup:** `docs/design/web-redesign/RecipientMobile.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [ ] US-063-02

## Acceptance criteria

```gherkin
# AC-063-3.1
At 390 px
  Then Download all is fixed at the bottom and never covers the last file or the ad slot

# AC-063-3.2
Then each file button is at least 44 px and has the file name in its accessible name
```

## Edge cases

- **EC-063-3.1:** Safe-area inset is respected.
- **EC-063-3.2:** With one file the fixed button downloads that file.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/features/recipient/RecipientPage.tsx`
- `src/wa.web/src/features/recipient/recipient.css`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-063-03-01 — Phone layout with fixed download action (estimate 3)

## Links

- Feature: `F-UXR-004-recipient-page.md` (FR-063-3)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
