# Iteration W-51-26 (2026-12-12 to 2026-12-18): finish the redesign screens, close Due Date & Grace

**Planned:** 2026-12-10, after W-50-26 closed with all 46 items done.
**Source of truth:** the board's Iteration field (@ProtoDrop, project 2). This file explains the order.
**Process:** `start task <n>` (Architect plans, item to Ready) → Hermes codes → `review task <n>` with the **design-fidelity gate** (screenshots at 1280 and 375 px, light and dark, next to the mockup, posted on the PR). The two chores run the Claude-only pipeline (architect → coder → reviewer), not Hermes.

Already done: F-UXR-001 navigation, F-UXR-002 visual foundation (US-061-01 to US-061-04), the W-50 screens (recipient, send flow, My files, landing, plans), T-029-03.

Board cleanup at planning time: stories and features whose tasks were all closed were set Done and closed (US-060-01 to 04 and F-UXR-001, US-061-01/02, F-COL-001/002/003 with their stories, US-029-01/02/03).

18 tasks (16 plus 2 chores) and their 14 stories; T-068-03-01 (#822) is not in the iteration until D-34 is decided.

## Wave A: start now, nothing blocks these

| Issue | Task | Mockup |
|---|---|---|
| #447 → #449 → #451 | T-028-01 past-due banner, T-028-02 late submissions in the grace window, T-028-03 auto-close after grace (D-29: 7 days; `dueAt` and initial PastDue are on develop) | none (spec: `features/Phase 2-Collect-Sign-Albums/F-COL-004/`) |
| #793 | T-064-05-01 Spec: upload and details state machine (D-35) | none (spec) |
| #811 | T-067-01-01 Sign-in and sign-up redesign | `SignIn` |
| #813 | T-067-02-01 Profile layout and recipient preview | `Profile` |
| #815 | T-067-03-01 Redeem and unsubscribe pages | `States` |
| #818 | T-068-01-01 Create page with live preview | `CollectNew` |
| #827 | T-069-01-01 Admin shell and overview | `AdminOverview` |
| #862 | CHORE-landing-sas-unknown (Claude pipeline; reproduce first) | none |
| #863 | CHORE-finalize-idempotency (Claude pipeline; reproduce first; schema change needs a DECISION) | none |

## Wave B: after their Wave A task

| Issue | Task | Waits on | Mockup |
|---|---|---|---|
| #794 | T-064-05-02 Implement details during upload | #793 | `Upload` |
| #820 | T-068-02-01 Submissions dashboard redesign | #449 (late flag lands on the dashboard first) | `CollectBoard` |
| #824 | T-068-04-01 Contributor page redesign | #447 (past-due banner is on the same page) | `CollectGuest` |
| #829 | T-069-02-01 Admin transfers redesign | #827 | `AdminTransfers` |
| #831 → #832 | T-069-03-01 Users screen → T-069-03-02 Flags screen | #827 | `AdminLists` |
| #834 | T-069-04-01 Suppressions and erasures screens | #827 | `AdminLists` |

T-028 and the collect redesign touch the same dashboard and contributor-page files: run each pair in sequence, never in parallel.

## Open decision

- **D-34** (blocks T-068-03-01, #822): expose the collector display name and due date on the public collection response. Recommended: option A, both (display name only, never the email; null when unset; PII convention tests). Once confirmed, log it in Part 3 of `docs/Open-Decisions-and-Constants.md` and add #822 (and US-068-03, #821) to this iteration.

## End of iteration

When every task is done: F-COL-004, F-COL-005, F-UXR-005, F-UXR-008, F-UXR-009 and F-UXR-010 with their stories to Done and closed where all children are closed.

## Next iteration

- **W-52-26:** F-UXR-011 release quality (#837, #839, #841 → #842) once F-UXR-002 to F-UXR-010 are done, plus anything that slips from W-51 (including #822 if D-34 is late).
