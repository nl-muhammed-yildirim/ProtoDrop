# Iteration W-52-26 (2026-12-19 to 2026-12-25): finish the redesign and check its quality

**Planned:** 2026-12-20. W-51-26 closed with 12 of its 19 tasks done; the other 7 moved here.
**Source of truth:** the board's Iteration field (@ProtoDrop, project 2). The Ready column, top to bottom, is the order. This file explains it.
**Process:** `start task <n>` runs one task from plan to merge (architect, coder, reviewer), one task at a time. Screens pass the design-fidelity gate: screenshots at 1280 and 375 px, light and dark, next to the mockup, on the PR.

12 tasks, 35 points plus one unestimated chore. The feature work is web only: no schema change and no new API field is expected.

## Order

| # | Issue | Task | Points | Waits on | Mockup |
|---|---|---|---|---|---|
| 1 | #813 | T-067-02-01 Profile layout and recipient preview | 5 | - | `Profile` |
| 2 | #815 | T-067-03-01 Redeem and unsubscribe pages | 2 | - | `States` |
| 3 | #827 | T-069-01-01 Admin shell and overview | 3 | - | `AdminOverview` |
| 4 | #829 | T-069-02-01 Admin transfers redesign | 3 | #827 | `AdminTransfers` |
| 5 | #831 | T-069-03-01 Users screen | 3 | #827 | `AdminLists` |
| 6 | #832 | T-069-03-02 Flags screen | 3 | #831 | `AdminLists` |
| 7 | #834 | T-069-04-01 Suppressions and erasures screens | 3 | #827 | `AdminLists` |
| 8 | #920 | CHORE-retry-keeps-focus | - | - | none |
| 9 | #837 | T-070-01-01 Accessibility audit and report | 3 | #813 to #834, #920 | none |
| 10 | #839 | T-070-02-01 Translation and length review for 8 locales | 3 | #813 to #834 | none |
| 11 | #841 | T-070-03-01 Journey E2E at two widths | 5 | #837, #839 | none |
| 12 | #842 | T-070-03-02 Performance budget check | 2 | #841 | none |

Why this order:

- #827 builds the admin shell and the shared table style that the four admin screens after it use.
- #920 is a known keyboard bug, so it is fixed before the audit instead of being reported by it.
- The audit and the copy review can still change pages, so the E2E assertions come after them.
- Every screen task edits the same 8 locale files, so the tasks run in sequence, never in parallel.

## Watch points for the plans

- **#827:** use only the fields in today's overview response (EC-069-1.1). It has the pending, failed and dead-letter counts, the last delivery and the recent transfers.
- **#815:** the expired-link page must offer a new link, but an invalid token does not tell the page which address to use. The plan says where the address comes from, without revealing whether an account exists.
- **#837:** no accessibility package is installed and none may be added. Findings become their own fix tasks (EC-070-1.1) and are not waived.
- **#839:** ends with a review list for native speakers, which is the owner's to hand out.
- **#842:** the budget is TA-8.4: `index.html` plus JS under 300 KB gzipped.

## Decisions

- **Journey E2E in CI (#841)** confirmed 2026-12-20 (option A): the journeys are tagged `@staging` and run in `cd-staging.yml` after a staging deploy. No Playwright job on PRs into develop. Logged in Part 3 of `docs/Open-Decisions-and-Constants.md`; unblocks #841.

## Risk: the nightly integration run

The run of 2026-12-19 stopped after 240 minutes with 88 failures: 87 cancelled calls and 1 SQL Server connection timeout. None is a failed assertion, which points to Docker on the local machine, not to the code. The four nights before it passed (654 of 654 on 2026-12-18). Docker was not running when this plan was written, and the run needs it. A green run on the current develop is still missing.

## If the week is short

Cut from the bottom: #842, then #841, move to W-52A-26 first. #813 to #834 stay, because they complete F-UXR-008 and F-UXR-010.

## End of iteration

When every task is done: F-UXR-008, F-UXR-010 and F-UXR-011 with their stories to Done and closed where all children are closed.

## Next iteration

- **W-52A-26:** fix tasks from the audit (#837), #918 (email the collector about new files), anything that slips.
- Before `feature.collect` is turned on: the entry cap and storage quota decision of 2026-11-28 is still open and blocks launch.
