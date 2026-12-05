# Iteration W-50-26 (2026-12-05 to 2026-12-11): web redesign first

**Replanned:** 2026-12-05, from scratch, owner rule "front-end design changes have priority".
**Source of truth:** the board's Iteration field (@ProtoDrop, project 2). This file explains the order.
**Process:** `start task <n>` (Architect plans, item to Ready) → Hermes codes → `review task <n>` with the **design-fidelity gate** (screenshots at 1280 and 375 px, light and dark, next to the mockup, posted on the PR).

Already done: F-UXR-001 navigation (all 4 stories), US-061-01 palette and contrast, US-061-02 heading font.

Decisions confirmed today (Part 3 of `docs/Open-Decisions-and-Constants.md`): D-32 expiry on the public response, D-33 public plan catalogue, D-35 details during upload, D-36 landing content below the drop zone (the specs called it "proposed D-31").

## Wave A: foundation (critical path, start first)

Every page task below needs these. Nothing blocks them.

| Issue | Task | Mockup |
|---|---|---|
| #756 | T-061-03-01 Shared button, field and chip styles | `States.dc.html`, `pd.css` |
| #758 | T-061-04-01 Day count logic | none (logic) |
| #759 | T-061-04-02 DayStrip component (after #758) | `Main.dc.html`, `LinkReady.dc.html` |
| #774 | T-063-01-01 API: expiry on the active public response (D-32) | none (API) |
| #806 | T-066-01-01 Public plan catalogue query and endpoint (D-33) | none (API) |

The two API tasks start in parallel with the styles so the recipient page and plan page are not waiting on the back end.

## Wave B: screens (after #756 and #759)

| Area | Issues, in order | Mockups |
|---|---|---|
| Recipient (the signature screen) | #775 client expiry → #777 desktop → #779 phone; #781 password and terminal → #782 app errors | `Recipient`, `RecipientMobile`, `States` |
| Send flow | #785 upload list, #787 details form, #789 link ready → #791 re-send | `Upload`, `LinkReady` |
| My files | #797 rows → #799 toolbar and empty, #801 downloads and delete, #803 collections and storage | `Files` |
| Landing | #762 drop zone with limit and close date; #764 lifecycle and preview; #768 Collect section; #770 FAQ → #771 footer; #766 plan table (after #806) | `Main`, `LandingMobile` |
| Plans | #808 plan comparison page (after #806) | `Plan` |

25 tasks plus their 21 stories. Order inside a wave follows the "Blocked by" lists in the task files.

## Next iterations

- **W-51-26:** D-35 details during upload (#793 spec → #794), account pages (#811, #813, #815), collect pages (#818, #820, #824; #822 waits on D-34, still open), back-end carry-over T-028-01/02/03 (#447, #449, #451) and T-029-03 (#458, was In progress with no branch).
- **W-52-26:** admin console (#827 → #829, #831, #832, #834), then F-UXR-011 release quality (#837, #839, #841 → #842) once F-UXR-002 to F-UXR-010 are done.
