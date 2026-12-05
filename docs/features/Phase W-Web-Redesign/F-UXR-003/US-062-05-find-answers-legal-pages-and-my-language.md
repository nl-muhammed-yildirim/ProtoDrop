# US-062-05 — Find answers, legal pages and my language

**Feature:** F-UXR-003 — Landing Page | **Status:** pending

---

**Story:** As a visitor, I want a FAQ and a footer, so that I can check the basics before sending.
**Actor:** visitor.
**Mockup:** `docs/design/web-redesign/Main.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [x] D-36 (confirmed 2026-12-05; was "D-36 (was proposed D-31)"): allow content below the landing drop zone (UI-Reference 5.1 updated)

## Acceptance criteria

```gherkin
# AC-062-5.1
Given I scroll to the end
  Then I see the FAQ, privacy and terms links and a language picker

# AC-062-5.2
When a guest picks a language
  Then the page changes and the choice survives reload

# AC-062-5.3
Then no placeholder text is visible in any language
```

## Edge cases

- **EC-062-5.1:** Blocked content: storage region, privacy page and terms page must come from the owner; leave the item out rather than invent it.
- **EC-062-5.2:** Storage for the guest language choice follows the existing client storage rules.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/features/landing/`
- `src/wa.web/src/core/i18n/`
- `src/wa.web/src/App.tsx`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-062-05-01 — FAQ section (estimate 2)
- T-062-05-02 — Footer with guest language picker (estimate 3)

## Links

- Feature: `F-UXR-003-landing-page.md` (FR-062-5)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
