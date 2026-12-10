# US-066-01 — Serve plan prices and limits

**Feature:** F-UXR-007 — Plans & Upgrade | **Status:** done (2026-12-10)

---

**Story:** As the web client, I want plans with prices and limits from the server, so that no number is typed into the UI.
**Actor:** web client.
**Mockup:** `docs/design/web-redesign/Plan.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [x] D-33 (confirmed 2026-12-05): expose plan limits and prices to the web client (read from Plan/Limits Registry)

## Acceptance criteria

```gherkin
# AC-066-1.1
Given the plans are requested
  Then Free, Pro and Business come back with limits and
  When set, monthly and annual price and currency

# AC-066-1.2
Then prices are read through PlanPrice.Read and limits from the Limits Registry

# AC-066-1.3
Then the response holds no Stripe id and no user data
```

## Edge cases

- **EC-066-1.1:** Plan without a price: amounts are null.
- **EC-066-1.2:** Per-seat price, if set, is exposed and labelled.
- **EC-066-1.3:** Cache policy and the endpoint number follow TA-4.2.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.application/UseCases/Billing/`
- `src/wa.api/Endpoints/`
- `docs/03-technical-architecture.md`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-066-01-01 — Public plan catalogue query and endpoint (estimate 5)

## Links

- Feature: `F-UXR-007-plans-upgrade.md` (FR-066-1)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
