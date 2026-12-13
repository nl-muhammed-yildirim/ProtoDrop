# US-068-01 — Create a collection and preview it

**Feature:** F-UXR-009 — Collect Pages | **Status:** done (2026-12-13)

---

**Story:** As a collector, I want a live preview while I create, so that I know what people will see.
**Actor:** collector.
**Mockup:** `docs/design/web-redesign/CollectNew.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [x] US-061-03

## Acceptance criteria

```gherkin
# AC-068-1.1
Given I type
  Then the preview updates

# AC-068-1.2
Given a due date
  Then the text states the last day for late files from DUE_GRACE_DAYS

# AC-068-1.3
Given created
  Then Copy link is the first action
```

## Edge cases

- **EC-068-1.1:** Free users see the plan requirement.
- **EC-068-1.2:** Counters follow the 80 and 500 caps.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/features/collections/CreateCollectionPage.tsx`
- `src/wa.web/src/features/collections/CollectLinkField.tsx`
- `src/wa.web/src/core/i18n/locales/*.json`

## Definition of done

- [x] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [x] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-068-01-01 — Create page with live preview (estimate 3)

## Links

- Feature: `F-UXR-009-collect-pages.md` (FR-068-1)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
