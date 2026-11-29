# US-070-02 — Read the redesign in my language

**Feature:** F-UXR-011 — Redesign Release Quality | **Status:** pending

---

**Story:** As a speaker of one of 8 languages, I want complete, natural copy, so that the product feels made for me.
**Actor:** speaker of one of 8 languages.
**Mockup:** `docs/design/web-redesign/Main.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [ ] F-UXR-002 to F-UXR-010

## Acceptance criteria

```gherkin
# AC-070-2.1
Given any locale
  Then no key is missing and no English fallback shows on redesigned pages

# AC-070-2.2
Given German and Turkish
  Then no label is cut off at 390 px

# AC-070-2.3
Then copy follows UI-Reference section 7: calm and without exclamation points
```

## Edge cases

- **EC-070-2.1:** Plural forms per language.
- **EC-070-2.2:** Terms are the same for one action across the whole flow.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/core/i18n/locales/*.json`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-070-02-01 — Translation and length review for 8 locales (estimate 3)

## Links

- Feature: `F-UXR-011-redesign-release-quality.md` (FR-070-2)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
