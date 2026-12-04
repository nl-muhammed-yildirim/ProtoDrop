# US-060-04 — Skip the sign-in form when already signed in

**Feature:** F-UXR-001 — Navigation & Page Identity | **Status:** done (2026-12-04)

---

**Story:** As a signed-in user, I want /account to take me to my profile, so that I am not asked to sign in twice.
**Actor:** signed-in user.
**Mockup:** `docs/design/web-redesign/SignIn.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

Nothing.

## Acceptance criteria

```gherkin
# AC-060-4.1
Given I am signed in
  When I open /account
  Then I land on /account/profile with replaceState

# AC-060-4.2
Given I am a guest
  When I open /account
  Then I see the sign-in page
```

## Edge cases

- **EC-060-4.1:** The magic-link route /auth?ml= keeps redeeming regardless of session.
- **EC-060-4.2:** Back does not bounce between the two addresses.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/App.tsx`
- `src/wa.web/src/features/auth/authRoute.ts`

## Definition of done

- [x] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus (no copy or visual change: route redirect only, so locale parity, theme, width and keyboard not applicable)
- [x] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-060-04-01 — Redirect /account for signed-in users (estimate 1)

## Links

- Feature: `F-UXR-001-navigation-page-identity.md` (FR-060-4)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
