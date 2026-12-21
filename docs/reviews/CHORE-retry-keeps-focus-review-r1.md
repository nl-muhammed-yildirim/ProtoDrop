# CHORE-retry-keeps-focus — review round 1

**PR:** #936 · **Head reviewed:** d2b968a · **Plan:** docs/plans/CHORE-retry-keeps-focus-plan.md
**Verdict:** PASS with 1 minor finding (round 1 not clean, so fix round required before merge).

## Findings

### 1. [minor] No test for a retry that fails again before the next frame
- **Where:** src/wa.web/src/features/collections/CollectPage.test.tsx, `describe('focus')`, after the test "a Retry that fails again keeps focus on the page".
- **What is wrong:** only the delayed-failure path (stub fails 40 ms after click, check after 80 ms) is tested. The fast-failure path (row fails again before the next animation frame) is not. In that path the old Retry node is disconnected, focus is on body, and `retryFocusTarget` returns the row's own `.sl-remove` (StagingRows.tsx:10-11). That behaviour is correct but unproven.
- **Done looks like:** add one test in the same `describe('focus')` block. Stub `retry` so the row fails before `frame()` runs. Then assert: `.sl-retry` for that row is present again, and `document.activeElement` is the row's `.sl-remove` (not `document.body`).

## AC coverage (from reviewer)

| Done bullet | Code | Test |
|---|---|---|
| Retry on the only row | StagingRows.tsx:75-79, :18 | CollectPage.test.tsx "Retry on the only row hands focus to Send" |
| Retry on one of several rows | StagingRows.tsx:14-17 | CollectPage.test.tsx "…one of several rows…", "…last of several rows…" |
| Focus already moved by user | StagingRows.tsx:77 | CollectPage.test.tsx "Retry leaves focus alone when the contributor moved it"; StagingList.test.tsx:424-434 |
| Retry that fails again | StagingRows.tsx:75-79, :10-11 | CollectPage.test.tsx "a Retry that fails again keeps focus on the page" (delayed only; see finding 1) |
| Remove unchanged | StagingRows.tsx:90-96 | existing U-14 tests |
| Keyboard pass, both pages | n/a | NOT DONE (plan Step 5, owner-run before close) |

## Gates
- Local `python scripts/gate.py`: PASS (theme, contrast, PII, web lint, web tests 2034/2034, web build).
- CI on d2b968a: all pass except `web` (pending at review time; re-check before merge).
