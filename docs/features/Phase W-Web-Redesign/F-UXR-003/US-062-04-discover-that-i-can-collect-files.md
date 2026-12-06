# US-062-04 — Discover that I can collect files

**Feature:** F-UXR-003 — Landing Page | **Status:** done (2026-12-06)

---

**Story:** As a person who needs files from others, I want Collect explained on the landing page, so that I know it exists.
**Actor:** person who needs files from others.
**Mockup:** `docs/design/web-redesign/Main.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [x] D-36 (confirmed 2026-12-05; was "D-36 (was proposed D-31)"): allow content below the landing drop zone (UI-Reference 5.1 updated)

## Acceptance criteria

```gherkin
# AC-062-4.1
Given feature.collect is on
  Then the Collect section shows with its call to action

# AC-062-4.2
Given feature.collect is off
  Then the section and its header link are absent

# AC-062-4.3
When a guest activates it
  Then they sign in first; a Free user sees the plan requirement
```

## Edge cases

- **EC-062-4.1:** The gate state must reach guests without a new environment variable.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/features/landing/`
- `src/wa.web/src/core/features/`
- `src/wa.web/src/core/i18n/locales/*.json`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-062-04-01 — Gated Collect section (estimate 2)

## Links

- Feature: `F-UXR-003-landing-page.md` (FR-062-4)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
