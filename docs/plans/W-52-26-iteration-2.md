# Iteration W-52-26, second batch: audit fix, Collect launch blockers, collector email

**Planned:** 2026-12-21, added to the current iteration W-52-26 after its first 12 tasks were done (redesign finished, audit, copy review, journey E2E, performance budget).
**Source of truth:** the board's Iteration field (@ProtoDrop, project 2). The Ready column, top to bottom, is the order. This file explains it.
**Process:** `start task <n>` runs one task from plan to merge (architect, coder, reviewer), one task at a time.

5 tasks, 10 points. Goal: clear the open accessibility finding, and remove what blocks turning on `feature.collect`.

## Order

| # | Issue | Task | Points | Waits on |
|---|---|---|---|---|
| 1 | #944 | CHORE-schedulecontrol-flaky-test: ScheduleControl test throws after teardown | 1 | - |
| 2 | #941 | T-070-01-02 Error states render a page heading (audit A11Y-01, A11Y-02) | 1 | - |
| 3 | #942 | CHORE-collect-entry-cap: cap guest submissions per collection and rate-limit the draft | 3 | - |
| 4 | #943 | CHORE-collect-storage-quota: count collection files toward the owner's storage quota | 3 | #942 |
| 5 | #918 | CHORE-collector-new-submission-email: email the collector about new files | 2 | #943 |

Why this order:

- #944 first: the flaky web test makes `npm run test:run` exit 1 at random, which makes every later gate and review unreliable.
- #941 closes the only open finding of the accessibility audit (#837). The 4 red audit tests stay red until it lands (EC-070-1.1).
- #942, #943 and #918 all touch the guest finalize path of collections (`FinalizeSubmissionHandler` and the `collection.entry.created` event), so they run in sequence, never in parallel.

## Decision taken for this iteration

- **D-37 (owner, 2026-12-21):** `COLLECTION_MAX_ENTRIES` = 200 finalized entries per collection; the guest submission draft gets the existing 10/min-per-IP draft rule (no new limit value); collection files count toward the owner's `STORAGE_QUOTA`. Logged in `docs/Open-Decisions-and-Constants.md` Parts 1, 2 and 3.

## Watch points for the plans

- **#942:** a full collection needs a new problem code; the code list is closed (TA-4.1.3), so the plan adds it to the list and to `ProblemCodes` in one place. Two finalizes racing for the last slot must not both succeed. The collect page needs to know the collection is full; keep any new public field minimal.
- **#943:** the contributor must not see the owner's usage numbers in the over-quota message. Reuse `STORAGE_QUOTA_EXCEEDED`.
- **#918:** the open question in the issue (what the contributor confirmation may say about notifying the collector) is answered in the plan, or escalated as a DECISION.
- **#941:** web only; re-run `a11y-audit.spec.ts -g "resend-missing|admin-overview"`.

## Nightly

The 2026-12-21 nightly passed (654/654, on `be79d3ed`). Docker Desktop must be running at 02:30 for the run.

## After this iteration

- **`feature.collect` launch:** once #942 and #943 are merged, the owner decides when to turn on the global gate.
- **Next feature, open decisions first:** Albums (F-ALB-001…004) needs the plan gate (proposed Pro + Business), `AlbumItem` vs `FileItem.AlbumId`, and the thumbnail approach. Sign (F-SGN-001…004) needs the docx→PDF converter, the PDF merge library (both new packages, TA-17), the plan gate, `DOCUMENT_RETENTION_DAYS` and the sign token shape. The Sign and Album specs call these "D-22" and "D-23", numbers already used for other decisions; they get new numbers when decided.
- **Owner manual pass:** the S-W.1 manual accessibility rows in the audit report are still `pending (owner)`.
