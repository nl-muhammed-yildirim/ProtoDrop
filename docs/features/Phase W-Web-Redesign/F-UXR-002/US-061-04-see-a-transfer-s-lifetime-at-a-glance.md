# US-061-04 — See a transfer's lifetime at a glance

**Feature:** F-UXR-002 — Visual Foundation | **Status:** pending

---

**Story:** As a sender or recipient, I want a strip with one cell per day, so that I see how long a link has left.
**Actor:** sender or recipient.
**Mockup:** `docs/design/web-redesign/Recipient.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [ ] US-061-01

## Acceptance criteria

```gherkin
# AC-061-4.1
Given a start and an expiry
  Then the strip shows past, remaining and last day, and a text date says the same

# AC-061-4.2
Given more than 14 days
  Then the strip is proportional and not one cell per day

# AC-061-4.3
Then the strip is aria-hidden and the text carries the meaning
```

## Edge cases

- **EC-061-4.1:** Expired: all cells are past.
- **EC-061-4.2:** Less than one day left: only the last cell remains.
- **EC-061-4.3:** Daylight-saving changes do not add or drop a day; days are counted in the viewer's time zone.
- **EC-061-4.4:** Re-render when a day boundary passes while the page is open.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/core/ui/`
- `src/wa.web/src/index.css`
- `src/wa.web/src/core/i18n/format.ts`
- `src/wa.web/src/core/i18n/locales/*.json`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-061-04-01 — Day count logic (estimate 2)
- T-061-04-02 — DayStrip component (estimate 2)

## Links

- Feature: `F-UXR-002-visual-foundation.md` (FR-061-4)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
