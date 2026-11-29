# US-060-02 — Use a complete account menu

**Feature:** F-UXR-001 — Navigation & Page Identity | **Status:** done (2026-11-29)

---

**Story:** As a signed-in user, I want Profile, Plan and billing, theme and Sign out in one menu, so that I can manage my account from anywhere.
**Actor:** signed-in user.
**Mockup:** `docs/design/web-redesign/Profile.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

Nothing.

## Acceptance criteria

```gherkin
# AC-060-2.1
Given I am signed in
  When I open the avatar menu
  Then I see my name, Profile, Plan and billing, theme and Sign out

# AC-060-2.2
When I press Escape or click outside
  Then the menu closes and focus returns to the avatar

# AC-060-2.3
Given I have an admin role
  Then the menu also links to Admin
```

## Edge cases

- **EC-060-2.1:** The menu must not put a select inside role=menu; use a pattern that passes axe.
- **EC-060-2.2:** Role comes from /auth/me; unknown role means no Admin link.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/core/TopBar.tsx`
- `src/wa.web/src/index.css`
- `src/wa.web/src/core/i18n/locales/*.json`

## Definition of done

- [x] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [x] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-060-02-01 — Account menu content, keyboard and focus behaviour (estimate 3)

## Links

- Feature: `F-UXR-001-navigation-page-identity.md` (FR-060-2)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
