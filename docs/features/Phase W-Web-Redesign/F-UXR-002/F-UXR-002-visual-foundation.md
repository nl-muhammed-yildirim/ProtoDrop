# F-UXR-002 — Visual Foundation

**Priority:** P0 | **Phase:** W — Web redesign
**Spec source:** `docs/design/WEB-REDESIGN-proposal.md` | **Architecture:** TA-8 (web client), TA-4.2 (API changes where a story names one)
**Status:** pending

---

## Description

One accessible set of colors, type, controls and the day strip that every page reuses.

## Functional requirements

| ID | Requirement |
|---|---|
| FR-061-1 | Read every button and label comfortably (US-061-01): As a person with low vision, I want all text and buttons to meet WCAG AA, so that I can use the product in either theme. Binding detail: AC-061-1.* and EC-061-1.*. |
| FR-061-2 | See a consistent headline typeface (US-061-02): As a visitor, I want headings in one distinct typeface, so that the product feels deliberate. Binding detail: AC-061-2.* and EC-061-2.*. |
| FR-061-3 | Use consistent buttons, fields and status chips (US-061-03): As a user, I want the same control to look and behave the same everywhere, so that I learn it once. Binding detail: AC-061-3.* and EC-061-3.*. |
| FR-061-4 | See a transfer's lifetime at a glance (US-061-04): As a sender or recipient, I want a strip with one cell per day, so that I see how long a link has left. Binding detail: AC-061-4.* and EC-061-4.*. |

## Acceptance criteria

- **AC-061-1.1:** Given either theme, then every text pair in check-contrast.mjs is at least 4.5:1 and the white-text exceptions are gone
- **AC-061-1.2:** Given dark theme, then primary buttons use dark text on the light accent
- **AC-061-1.3:** Given input borders, then they are at least 3:1 against their surface
- **AC-061-1.4:** UI-Reference section 1 lists the same values as tokens.css
- **AC-061-2.1:** Given any page, then headings use self-hosted Schibsted Grotesk and body text uses the system stack
- **AC-061-2.2:** Then no request leaves for a font host
- **AC-061-2.3:** Given the font has not loaded, then text is visible (font-display swap)
- **AC-061-2.4:** Then Turkish and German characters render in the heading face
- **AC-061-3.1:** Given any primary, secondary, quiet or danger button, then it uses the shared style in all four states
- **AC-061-3.2:** Given any field, then label, helper and error share one layout and the error is linked with aria-describedby
- **AC-061-3.3:** Given any status chip, then it has text as well as color
- **AC-061-4.1:** Given a start and an expiry, then the strip shows past, remaining and last day, and a text date says the same
- **AC-061-4.2:** Given more than 14 days, then the strip is proportional and not one cell per day
- **AC-061-4.3:** Then the strip is aria-hidden and the text carries the meaning

## Edge cases

| ID | Case / rule |
|---|---|
| EC-061-1.1 | check-theme-tokens.mjs must stay green; new tokens exist in all three scopes |
| EC-061-1.2 | The organization logo still reads on both surfaces |
| EC-061-2.1 | The OFL licence file ships next to the font |
| EC-061-2.2 | Record the byte size against the TA-8.4 budget |
| EC-061-2.3 | CSP font-src stays 'self' |
| EC-061-3.1 | check-tap-targets.mjs stays green |
| EC-061-3.2 | prefers-reduced-motion removes transitions |
| EC-061-3.3 | No page is restyled here beyond shared controls |
| EC-061-4.1 | Expired: all cells are past |
| EC-061-4.2 | Less than one day left: only the last cell remains |
| EC-061-4.3 | Daylight-saving changes do not add or drop a day; days are counted in the viewer's time zone |
| EC-061-4.4 | Re-render when a day boundary passes while the page is open |

## Decisions needed before planning

- [x] D-30 (confirmed 2026-11-29): change brand accent D-10 from #4185F4 to #1F5FD6 light / #8FB4FF dark

## Rules

- No new npm or NuGet package. Limits and prices are never literals (golden rule 2).
- The mockup is the visual target; the specs win where they differ. Copy must be true for the person reading it.
- Definition of done per story:
  - Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
  - Test gate in docs/AGENT.md section 4 green

## User stories

| ID | Story | File |
|---|---|---|
| US-061-01 | Read every button and label comfortably | `US-061-01-read-every-button-and-label-comfortably.md` |
| US-061-02 | See a consistent headline typeface | `US-061-02-see-a-consistent-headline-typeface.md` |
| US-061-03 | Use consistent buttons, fields and status chips | `US-061-03-use-consistent-buttons-fields-and-status-chips.md` |
| US-061-04 | See a transfer's lifetime at a glance | `US-061-04-see-a-transfer-s-lifetime-at-a-glance.md` |
