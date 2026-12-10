# F-UXR-007 — Plans & Upgrade

**Priority:** P1 | **Phase:** W — Web redesign
**Spec source:** `docs/design/WEB-REDESIGN-proposal.md` | **Architecture:** TA-8 (web client), TA-4.2 (API changes where a story names one)
**Status:** done (2026-12-10)

---

## Description

People see what each plan costs and gives before they pay.

## Functional requirements

| ID | Requirement |
|---|---|
| FR-066-1 | Serve plan prices and limits (US-066-01): As the web client, I want plans with prices and limits from the server, so that no number is typed into the UI. Binding detail: AC-066-1.* and EC-066-1.*. |
| FR-066-2 | Compare and choose a plan (US-066-02): As a signed-in user, I want a comparison with monthly and annual prices, so that I upgrade with confidence. Binding detail: AC-066-2.* and EC-066-2.*. |

## Acceptance criteria

- **AC-066-1.1:** Given the plans are requested, then Free, Pro and Business come back with limits and, when set, monthly and annual price and currency
- **AC-066-1.2:** Then prices are read through PlanPrice.Read and limits from the Limits Registry
- **AC-066-1.3:** Then the response holds no Stripe id and no user data
- **AC-066-2.1:** Given I open my plan, then I see usage and a comparison with my plan marked
- **AC-066-2.2:** When I switch Monthly or Annual, then every price follows
- **AC-066-2.3:** When I choose a plan, then checkout opens for exactly that plan and interval

## Edge cases

| ID | Case / rule |
|---|---|
| EC-066-1.1 | Plan without a price: amounts are null |
| EC-066-1.2 | Per-seat price, if set, is exposed and labelled |
| EC-066-1.3 | Cache policy and the endpoint number follow TA-4.2 |
| EC-066-2.1 | Today checkout offers one next tier: choosing Business from Free must be verified server-side before the button ships |
| EC-066-2.2 | Paid users get Manage billing instead of a second checkout |
| EC-066-2.3 | Checkout failure keeps the selection |

## Decisions needed before planning

- [x] D-33 (confirmed 2026-12-05): expose plan limits and prices to the web client (read from Plan/Limits Registry)

## Rules

- No new npm or NuGet package. Limits and prices are never literals (golden rule 2).
- The mockup is the visual target; the specs win where they differ. Copy must be true for the person reading it.
- Definition of done per story:
  - Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
  - Test gate in docs/AGENT.md section 4 green

## User stories

| ID | Story | File |
|---|---|---|
| US-066-01 | Serve plan prices and limits | `US-066-01-serve-plan-prices-and-limits.md` |
| US-066-02 | Compare and choose a plan | `US-066-02-compare-and-choose-a-plan.md` |
