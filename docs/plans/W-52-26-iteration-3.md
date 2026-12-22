# Iteration W-52-26, third batch: nightly stability, Albums core

**Planned:** 2026-12-22, added to the current iteration W-52-26 after the first two batches were done.
**Source of truth:** the board's Iteration field (@ProtoDrop, project 2). The Ready column, top to bottom, is the order. This file explains it.
**Process:** `start task <n>` runs one task from plan to merge (architect, coder, reviewer), one task at a time.

5 tasks, 18 points (estimates). Goal: a nightly run that can be trusted again, and albums that can be created, protected and filled.

## Order

| # | Issue | Task | Points | Waits on |
|---|---|---|---|---|
| 1 | #951 | CHORE-nightly-container-stability: nightly integration run fails on Docker timeouts | 3 | - |
| 2 | #392 | T-034-01 Create a shared album | 5 | - |
| 3 | #394 | T-034-02 Protect my album with a password | 3 | #392 |
| 4 | #406 | T-036-01 Let someone else add to my album (owner and contributor upload) | 5 | #394 |
| 5 | #396 | T-034-03 Cap my album's size | 2 | #406 |

Why this order:

- #951 first: the nightly did not pass on 3 of the last 4 nights, so regressions on `develop` can hide behind the container errors.
- #396 comes last although it belongs to the create feature: the cap is checked in the album draft and finalize path, and #406 adds that path.
- If the iteration runs out of time, stop after a finished task. `feature.albums` is off, so a partly built feature is not visible to users.

## Decision taken for this batch

- **D-38 (owner, 2026-12-22):** albums on Pro and Business; an unlocked album stays open through a signed 7-day token (transfer unlock mechanism, no new cookie); contributor links are valid for 30 days. Logged in `docs/Open-Decisions-and-Constants.md` Parts 1, 2 and 3. The Album specs still say "D-23" and "12 h cookie"; D-38 wins.

## Watch points for the plans

- **#951:** the cause is likely but not proven: test classes that start new containers for every test. Confirm it first. Tests and tooling only.
- **#392:** new `Album` table (migration and ADR note) and endpoints 39 and 40.
- **#394:** a token for one album must not open another album or a transfer.
- **#406:** largest task. New `AlbumItem` and `ContributorToken` tables. The invite email needs a new template. Follow the collection draft and finalize path, including its rate rule and storage metering.
- **#396:** two finalizes racing for the last bytes must not both pass the cap. When the plan quota is hit first, the plan error wins.

## Nightly

The 2026-12-22 run failed: 66 of 660, on `e0932464` (before #943 and #918 were merged). 65 errors are cancelled operations and 1 is a SQL login timeout; none is a product assertion. #943 and #918 have not been in a nightly run yet.

## After this batch

- **Albums:** grid (#408), lightbox (#410), close (#412), sharing (#399, #401, #403) and mobile (#415, #417, #419). The grid and mobile stories need the thumbnail decision first (generated on upload; an image library is a new package, TA-17).
- **`feature.collect` launch:** its blockers #942 and #943 are merged. Turning it on is the owner's decision.
- **Owner reviews still pending:** the manual accessibility rows (T-070-01-01) and the locale review (T-070-02-01).
