# F-UXR-001 — Navigation & Page Identity

**Priority:** P0 | **Phase:** W — Web redesign
**Spec source:** `docs/design/WEB-REDESIGN-proposal.md` | **Architecture:** TA-8 (web client), TA-4.2 (API changes where a story names one)
**Status:** pending

---

## Description

Signed-in people can reach every page, get home from anywhere, and recognise the browser tab.

## Functional requirements

| ID | Requirement |
|---|---|
| FR-060-1 | Reach My files and home from every page (US-060-01): As a signed-in user, I want My files, New transfer and the home link in the top bar, so that I never have to type an address. Binding detail: AC-060-1.* and EC-060-1.*. |
| FR-060-2 | Use a complete account menu (US-060-02): As a signed-in user, I want Profile, Plan and billing, theme and Sign out in one menu, so that I can manage my account from anywhere. Binding detail: AC-060-2.* and EC-060-2.*. |
| FR-060-3 | Recognise each page by its tab title (US-060-03): As a person with many tabs, I want each page to have a real title, so that I can find ProtoDrop again. Binding detail: AC-060-3.* and EC-060-3.*. |
| FR-060-4 | Skip the sign-in form when already signed in (US-060-04): As a signed-in user, I want /account to take me to my profile, so that I am not asked to sign in twice. Binding detail: AC-060-4.* and EC-060-4.*. |

## Acceptance criteria

- **AC-060-1.1:** Given I am signed in, when I open any page, then the top bar links to My files and New transfer
- **AC-060-1.2:** Given I am on any page, when I activate the ProtoDrop wordmark, then I am on /
- **AC-060-1.3:** Given I am a guest, then My files is absent and Sign in is shown
- **AC-060-1.4:** Given I am on /files, then its link has aria-current=page
- **AC-060-2.1:** Given I am signed in, when I open the avatar menu, then I see my name, Profile, Plan and billing, theme and Sign out
- **AC-060-2.2:** When I press Escape or click outside, then the menu closes and focus returns to the avatar
- **AC-060-2.3:** Given I have an admin role, then the menu also links to Admin
- **AC-060-3.1:** Given any page, then the tab title is '{page} - ProtoDrop' in my language and never 'wa.web'
- **AC-060-3.2:** When I navigate inside the app, then the title changes
- **AC-060-3.3:** Given a recipient page, then the title contains no file name, sender name or email
- **AC-060-4.1:** Given I am signed in, when I open /account, then I land on /account/profile with replaceState
- **AC-060-4.2:** Given I am a guest, when I open /account, then I see the sign-in page

## Edge cases

| ID | Case / rule |
|---|---|
| EC-060-1.1 | At 390 px the bar does not overflow and every target is at least 44 px |
| EC-060-1.2 | Navigation uses pushState + popstate like the rest of the app; modified clicks open a new tab |
| EC-060-1.3 | Navigating away while an upload runs must not silently lose the transfer: keep today's behaviour and record it in the plan |
| EC-060-2.1 | The menu must not put a select inside role=menu; use a pattern that passes axe |
| EC-060-2.2 | Role comes from /auth/me; unknown role means no Admin link |
| EC-060-3.1 | Language switch updates the title without reload |
| EC-060-3.2 | 404 and error screens have their own title |
| EC-060-4.1 | The magic-link route /auth?ml= keeps redeeming regardless of session |
| EC-060-4.2 | Back does not bounce between the two addresses |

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
| US-060-01 | Reach My files and home from every page | `US-060-01-reach-my-files-and-home-from-every-page.md` |
| US-060-02 | Use a complete account menu | `US-060-02-use-a-complete-account-menu.md` |
| US-060-03 | Recognise each page by its tab title | `US-060-03-recognise-each-page-by-its-tab-title.md` |
| US-060-04 | Skip the sign-in form when already signed in | `US-060-04-skip-the-sign-in-form-when-already-signed-in.md` |
