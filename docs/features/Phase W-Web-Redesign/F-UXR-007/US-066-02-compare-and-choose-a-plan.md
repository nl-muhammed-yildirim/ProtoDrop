# US-066-02 — Compare and choose a plan

**Feature:** F-UXR-007 — Plans & Upgrade | **Status:** done (2026-12-10)

---

**Story:** As a signed-in user, I want a comparison with monthly and annual prices, so that I upgrade with confidence.
**Actor:** signed-in user.
**Mockup:** `docs/design/web-redesign/Plan.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [ ] US-061-03
- [ ] US-066-01

## Acceptance criteria

```gherkin
# AC-066-2.1
Given I open my plan
  Then I see usage and a comparison with my plan marked

# AC-066-2.2
When I switch Monthly or Annual
  Then every price follows

# AC-066-2.3
When I choose a plan
  Then checkout opens for exactly that plan and interval
```

## Edge cases

- **EC-066-2.1:** Today checkout offers one next tier: choosing Business from Free must be verified server-side before the button ships.
- **EC-066-2.2:** Paid users get Manage billing instead of a second checkout.
- **EC-066-2.3:** Checkout failure keeps the selection.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/features/billing/PlanPage.tsx`
- `src/wa.web/src/core/i18n/locales/*.json`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-066-02-01 — Plan comparison page (estimate 5)

## Links

- Feature: `F-UXR-007-plans-upgrade.md` (FR-066-2)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
