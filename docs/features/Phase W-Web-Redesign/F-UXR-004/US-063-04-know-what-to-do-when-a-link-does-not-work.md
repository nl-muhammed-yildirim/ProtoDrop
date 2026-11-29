# US-063-04 — Know what to do when a link does not work

**Feature:** F-UXR-004 — Recipient Page | **Status:** pending

---

**Story:** As a recipient, I want password, closed, limit and error screens to say what happened and what to do next.
**Actor:** recipient.
**Mockup:** `docs/design/web-redesign/States.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [ ] US-061-03

## Acceptance criteria

```gherkin
# AC-063-4.1
Given each state (password, wrong password, expired, download limit, not found, rate limited, server error)
  Then the screen has one heading, one explanation and one action

# AC-063-4.2
Given an error with a correlation id
  Then the reference is shown

# AC-063-4.3
Then an unknown link and a deleted link stay indistinguishable
```

## Edge cases

- **EC-063-4.1:** Server-provided details still win over client copy where TA-4.1.3 says so.
- **EC-063-4.2:** Wrong password is announced and focus returns to the field.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/features/recipient/RecipientPage.tsx`
- `src/wa.web/src/features/errors/`
- `src/wa.web/src/core/i18n/locales/*.json`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-063-04-01 — Password and terminal screens (estimate 3)
- T-063-04-02 — App error screens (estimate 2)

## Links

- Feature: `F-UXR-004-recipient-page.md` (FR-063-4)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
