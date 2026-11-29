# US-067-01 — Sign in with the least effort

**Feature:** F-UXR-008 — Account Pages | **Status:** pending

---

**Story:** As a returning user, I want the emailed link first and the password second, so that I do not need to remember anything.
**Actor:** returning user.
**Mockup:** `docs/design/web-redesign/SignIn.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [ ] US-061-03

## Acceptance criteria

```gherkin
# AC-067-1.1
Given I open sign in
  Then email plus 'Email me a sign-in link' come first and password sign-in is below

# AC-067-1.2
When I ask for a link
  Then I see where it went and can resend after the cooldown

# AC-067-1.3
Then no response reveals whether an account exists
```

## Edge cases

- **EC-067-1.1:** Sign up and forgot password keep their rules.
- **EC-067-1.2:** Autofill and password managers work.
- **EC-067-1.3:** Submitting with Enter does the action next to the focused field.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/features/auth/AuthPage.tsx`
- `src/wa.web/src/core/i18n/locales/*.json`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-067-01-01 — Sign-in and sign-up redesign (estimate 5)

## Links

- Feature: `F-UXR-008-account-pages.md` (FR-067-1)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
