# US-067-03 — Finish email actions on clear pages

**Feature:** F-UXR-008 — Account Pages | **Status:** pending

---

**Story:** As a person coming from an email, I want sign-in-link and unsubscribe pages in the new design.
**Actor:** person coming from an email.
**Mockup:** `docs/design/web-redesign/States.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [ ] US-061-03

## Acceptance criteria

```gherkin
# AC-067-3.1
Given a valid link
  Then I see Signing you in and then the app

# AC-067-3.2
Given a used or expired link
  Then I can request a new one

# AC-067-3.3
Given unsubscribe
  Then the page says what will no longer arrive
```

## Edge cases

- **EC-067-3.1:** The token never stays in the address bar or history.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/features/auth/MagicLinkRedeemPage.tsx`
- `src/wa.web/src/features/unsubscribe/UnsubscribePage.tsx`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-067-03-01 — Redeem and unsubscribe pages (estimate 2)

## Links

- Feature: `F-UXR-008-account-pages.md` (FR-067-3)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
