# T-028-01 review — round 1

**PR:** #901 · **Head:** 87e7680 · **Reviewer:** Opus 5.5 · **Date:** 2026-12-11
**Verdict:** PASS with 3 minor findings → Coder fix round (house rule: merge only on zero findings).

## Findings (fix every one; no scope beyond these)

1. **[minor] `tests/wa.api.integration/CollectionDueTimerIntegrationTests.cs:55`** — the seed sets `AppUser.CreatedAtUtc` from `DateTime.UtcNow`, while the rest of the file uses the fixed `T0`.
   **Done:** `CreatedAtUtc = T0.AddDays(-10)` (or another `T0`-based value). No `DateTime.UtcNow` left in the file.
2. **[minor] `tests/wa.api.integration/CollectionDueTimerIntegrationTests.cs:111`** — AC-028-5 ("two hosts at once") is only shown by two sequential runs, which exercises the JobRun claim. The row-level conditional UPDATE guard on real SQL is not exercised.
   **Done:** add an integration test that runs two `RunAsync` calls (two handler instances / scopes, so two store calls) concurrently with `Task.WhenAll` against the same seeded due collections, and asserts that each due collection is flipped exactly once (exactly one `collection.status_changed` event per due collection in total, and the rows are `PastDue`). Keep the existing sequential test.
3. **[minor] `src/wa.web/src/features/collections/CollectPage.tsx:8`** — the new `formatDate` import sits between the upload imports.
   **Done:** move it next to the `core/i18n` import (line 4). Lint still passes.

## AC coverage (round 1)

| ID | Code | Test |
|---|---|---|
| AC-028-1 (dashboard) | CollectionEndpoints.cs:85; CollectionDashboardPage.tsx:256-265 | CollectionDashboardPage.test.tsx:125; CreateCollectionEndpointTests.cs:260; CollectionDueTimerIntegrationTests.cs:92 |
| Contributor line, drop zone active | publicCollection.ts:36; CollectPage.tsx:146 | CollectPage.test.tsx:129; publicCollection.test.ts:53 |
| FR-028-5 | CollectionLifecycle.IsPastDue; CollectionDueStore.cs:50; dueDate.ts:19 | CollectionLifecycleTests; timer integration D; dueDate.test.ts; CollectionDashboardPage.test.tsx:138 |
| Re-open → Open chip, no banner | collectionEntries.ts:88-95 | CollectionDashboardPage.test.tsx:150; collectionEntries.test.ts:98 |
| FR-028-6 / AC-028-5 | MarkCollectionsPastDueHandler.cs:38-89; CollectionDueStore.cs | CollectionDueTimerIntegrationTests.cs:111; MarkCollectionsPastDueHandlerTests |
| EC-028-1 | CollectionLifecycle.cs:17-36 | CollectionLifecycleTests (DueGraceDays_IsSeven_D29, GraceEndsAtUtc) |
| EC-028-2 | stateless scan | CollectionDueTimerIntegrationTests.cs:123 |
| EC-028-4 | grace derived from DueAtUtc per read | CreateCollectionEndpointTests.cs:260 |
| TA-5.3 event | EventType.cs:94-95; handler:57-73 | EnvelopeShapeTests (17); MarkCollectionsPastDueHandlerTests:27; EmailAudienceClassificationTests:65 |

## Gates (round 1)

verify_plan --done CLEAN · domain 327/327 · application 1095/1095 · workers 126/126 · integration (collection filter) 93/93 · dotnet format clean · web lint pass · vitest 1648/1650 (`landingMobile.test.ts` broken on develop by ffef326; `lintRule.test.ts` timeout under load, passes alone) · build pass · theme-tokens, contrast (+selftest), telemetry-pii (+selftest) PASS.

Design fidelity: no mockup covers past-due; matches the story UI notes. 20 screenshots in `docs/reviews/screens/T-028-01/`.

## Out of scope (follow-ups, not for this fix round)

- `landingMobile.test.ts` `.dz-landing` min-height contract broken by develop ffef326.
- `UnlockEndpointTests` (7) expect the transfer view without `expiresAt` — failing on develop.
- `lintRule.test.ts` flaky under load.
- Docs close-out: TA-5.3 row `collection.status_changed`, TA-6.3 sub-step, TA-4.2 #27/#30 `graceEndsAt` + f-expire HTTP `pastDue` key, REPO-FACTS event count 17.
- T-028-03 must handle re-open with a past due date.
