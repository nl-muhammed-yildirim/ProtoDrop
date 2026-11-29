# US-060-01 — Reach My files and home from every page

**Feature:** F-UXR-001 — Navigation & Page Identity | **Status:** pending

---

**Story:** As a signed-in user, I want My files, New transfer and the home link in the top bar, so that I never have to type an address.
**Actor:** signed-in user.
**Mockup:** `docs/design/web-redesign/Files.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

Nothing.

## Acceptance criteria

```gherkin
# AC-060-1.1
Given I am signed in
  When I open any page
  Then the top bar links to My files and New transfer

# AC-060-1.2
Given I am on any page
  When I activate the ProtoDrop wordmark
  Then I am on /

# AC-060-1.3
Given I am a guest
  Then My files is absent and Sign in is shown

# AC-060-1.4
Given I am on /files
  Then its link has aria-current=page
```

## Edge cases

- **EC-060-1.1:** At 390 px the bar does not overflow and every target is at least 44 px.
- **EC-060-1.2:** Navigation uses pushState + popstate like the rest of the app; modified clicks open a new tab.
- **EC-060-1.3:** Navigating away while an upload runs must not silently lose the transfer: keep today's behaviour and record it in the plan.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/core/TopBar.tsx`
- `src/wa.web/src/App.tsx`
- `src/wa.web/src/index.css`
- `src/wa.web/src/core/i18n/locales/*.json`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-060-01-01 — Top bar links, home link and current-page state (estimate 3)
- T-060-01-02 — E2E: reach My files and home without typing a URL (estimate 1)

## Links

- Feature: `F-UXR-001-navigation-page-identity.md` (FR-060-1)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
