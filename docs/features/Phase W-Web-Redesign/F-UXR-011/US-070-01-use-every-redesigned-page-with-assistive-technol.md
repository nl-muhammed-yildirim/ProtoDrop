# US-070-01 — Use every redesigned page with assistive technology

**Feature:** F-UXR-011 — Redesign Release Quality | **Status:** pending

---

**Story:** As a keyboard or screen-reader user, I want every page to work, so that the redesign excludes nobody.
**Actor:** keyboard or screen-reader user.
**Mockup:** `docs/design/web-redesign/Main.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [ ] F-UXR-002 to F-UXR-010

## Acceptance criteria

```gherkin
# AC-070-1.1
Given each page in both themes
  Then a keyboard pass and a WCAG 2.1 AA audit find no violations

# AC-070-1.2
At 200% zoom and 390 px nothing is cut off

# AC-070-1.3
With reduced motion nothing animates
```

## Edge cases

- **EC-070-1.1:** Findings become fix tasks; they are not waived in this story.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/e2e/`
- `docs/QA-SCRIPTS.md`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-070-01-01 — Accessibility audit and report (estimate 3)

## Links

- Feature: `F-UXR-011-redesign-release-quality.md` (FR-070-1)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
