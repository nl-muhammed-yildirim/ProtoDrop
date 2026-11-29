# F-UXR-011 — Redesign Release Quality

**Priority:** P1 | **Phase:** W — Web redesign
**Spec source:** `docs/design/WEB-REDESIGN-proposal.md` | **Architecture:** TA-8 (web client), TA-4.2 (API changes where a story names one)
**Status:** pending

---

## Description

The finished redesign is accessible, translated and protected from regressions.

## Functional requirements

| ID | Requirement |
|---|---|
| FR-070-1 | Use every redesigned page with assistive technology (US-070-01): As a keyboard or screen-reader user, I want every page to work, so that the redesign excludes nobody. Binding detail: AC-070-1.* and EC-070-1.*. |
| FR-070-2 | Read the redesign in my language (US-070-02): As a speaker of one of 8 languages, I want complete, natural copy, so that the product feels made for me. Binding detail: AC-070-2.* and EC-070-2.*. |
| FR-070-3 | Keep the redesign from breaking (US-070-03): As the team, I want end-to-end checks for the main journeys, so that later work does not undo this. Binding detail: AC-070-3.* and EC-070-3.*. |

## Acceptance criteria

- **AC-070-1.1:** Given each page in both themes, then a keyboard pass and a WCAG 2.1 AA audit find no violations
- **AC-070-1.2:** At 200% zoom and 390 px nothing is cut off
- **AC-070-1.3:** With reduced motion nothing animates
- **AC-070-2.1:** Given any locale, then no key is missing and no English fallback shows on redesigned pages
- **AC-070-2.2:** Given German and Turkish, then no label is cut off at 390 px
- **AC-070-2.3:** Then copy follows UI-Reference section 7: calm and without exclamation points
- **AC-070-3.1:** Given CI, then send, receive, sign in, My files and plan journeys run at 390 px and 1280 px
- **AC-070-3.2:** Then the landing bundle and font stay within the TA-8.4 budget

## Edge cases

| ID | Case / rule |
|---|---|
| EC-070-1.1 | Findings become fix tasks; they are not waived in this story |
| EC-070-2.1 | Plural forms per language |
| EC-070-2.2 | Terms are the same for one action across the whole flow |
| EC-070-3.1 | No screenshot comparison unless it is stable in CI; assert layout facts instead |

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
| US-070-01 | Use every redesigned page with assistive technology | `US-070-01-use-every-redesigned-page-with-assistive-technol.md` |
| US-070-02 | Read the redesign in my language | `US-070-02-read-the-redesign-in-my-language.md` |
| US-070-03 | Keep the redesign from breaking | `US-070-03-keep-the-redesign-from-breaking.md` |
