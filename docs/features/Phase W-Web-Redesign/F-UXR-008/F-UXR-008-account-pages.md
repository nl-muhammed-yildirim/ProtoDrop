# F-UXR-008 — Account Pages

**Priority:** P2 | **Phase:** W — Web redesign
**Spec source:** `docs/design/WEB-REDESIGN-proposal.md` | **Architecture:** TA-8 (web client), TA-4.2 (API changes where a story names one)
**Status:** pending

---

## Description

Signing in and managing a profile take the fewest decisions.

## Functional requirements

| ID | Requirement |
|---|---|
| FR-067-1 | Sign in with the least effort (US-067-01): As a returning user, I want the emailed link first and the password second, so that I do not need to remember anything. Binding detail: AC-067-1.* and EC-067-1.*. |
| FR-067-2 | Manage my profile in clear groups (US-067-02): As an account owner, I want settings grouped with a preview of what recipients see, so that I change the right thing. Binding detail: AC-067-2.* and EC-067-2.*. |
| FR-067-3 | Finish email actions on clear pages (US-067-03): As a person coming from an email, I want sign-in-link and unsubscribe pages in the new design. Binding detail: AC-067-3.* and EC-067-3.*. |

## Acceptance criteria

- **AC-067-1.1:** Given I open sign in, then email plus 'Email me a sign-in link' come first and password sign-in is below
- **AC-067-1.2:** When I ask for a link, then I see where it went and can resend after the cooldown
- **AC-067-1.3:** Then no response reveals whether an account exists
- **AC-067-2.1:** Given my profile, then groups are: what recipients see, language and appearance, email, data, delete
- **AC-067-2.2:** Given branding is in my plan, then the preview follows name, organization and logo
- **AC-067-2.3:** Given it is not, then the lock explains it and links to plans
- **AC-067-3.1:** Given a valid link, then I see Signing you in and then the app
- **AC-067-3.2:** Given a used or expired link, then I can request a new one
- **AC-067-3.3:** Given unsubscribe, then the page says what will no longer arrive

## Edge cases

| ID | Case / rule |
|---|---|
| EC-067-1.1 | Sign up and forgot password keep their rules |
| EC-067-1.2 | Autofill and password managers work |
| EC-067-1.3 | Submitting with Enter does the action next to the focused field |
| EC-067-2.1 | Sections hidden by a feature gate leave no empty group |
| EC-067-2.2 | Delete keeps its confirmation and GDPR lines |
| EC-067-3.1 | The token never stays in the address bar or history |

## Decisions needed before planning

None.

## Rules

- No new npm or NuGet package. Limits and prices are never literals (golden rule 2).
- The mockup is the visual target; the specs win where they differ. Copy must be true for the person reading it.
- Definition of done per story:
  - Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
  - Test gate in docs/AGENT.md section 4 green

## User stories

| ID | Story | File |
|---|---|---|
| US-067-01 | Sign in with the least effort | `US-067-01-sign-in-with-the-least-effort.md` |
| US-067-02 | Manage my profile in clear groups | `US-067-02-manage-my-profile-in-clear-groups.md` |
| US-067-03 | Finish email actions on clear pages | `US-067-03-finish-email-actions-on-clear-pages.md` |
