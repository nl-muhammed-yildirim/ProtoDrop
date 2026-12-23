# T-036-04 review round 2 — PR #960 @ 14747293

**Verdict:** PASS on round-1 findings (both fixed). One new minor finding, docs only. Merge held: zero findings required.

## Round 1 status
1. Fixed: TA-5.3 album.status_changed row, TA-4.2 PATCH row #35, REPO-FACTS endpoint row.
2. Fixed: US-036-04-close-album.md says 403 FORBIDDEN.

## Findings

1. **minor** — `docs/03-technical-architecture.md:557` (TA-4.2 #35) says `400 VALIDATION_FAILED`. The closed problem code is `VALIDATION` (`src/wa.domain/Errors/ProblemCodes.cs:10`, used the same way in TA rows #32 and #39). Done means: change `VALIDATION_FAILED` to `VALIDATION` in that row. Only that word.

## Gates
verify_plan.py --done CLEAN. Integration not re-run: no code changed since 18616929. CI at review: pending, none failed.
