# US-060-03 — Recognise each page by its tab title

**Feature:** F-UXR-001 — Navigation & Page Identity | **Status:** done (2026-12-04)

---

**Story:** As a person with many tabs, I want each page to have a real title, so that I can find ProtoDrop again.
**Actor:** person with many tabs.
**Mockup:** `docs/design/web-redesign/Main.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

Nothing.

## Acceptance criteria

```gherkin
# AC-060-3.1
Given any page
  Then the tab title is '{page} - ProtoDrop' in my language and never 'wa.web'

# AC-060-3.2
When I navigate inside the app
  Then the title changes

# AC-060-3.3
Given a recipient page
  Then the title contains no file name, sender name or email
```

## Edge cases

- **EC-060-3.1:** Language switch updates the title without reload.
- **EC-060-3.2:** 404 and error screens have their own title.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/App.tsx`
- `src/wa.web/src/core/`
- `src/wa.web/src/core/i18n/locales/*.json`
- `src/wa.web/index.html`

## Definition of done

- [x] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus (copy only: 8-locale key parity tested; no visible UI change, so theme/width/keyboard not applicable)
- [x] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-060-03-01 — Localized document titles per route (estimate 2)

## Links

- Feature: `F-UXR-001-navigation-page-identity.md` (FR-060-3)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
