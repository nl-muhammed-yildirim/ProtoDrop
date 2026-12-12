# T-028-02 — review round 1

**Verdict:** PASS, zero findings (Opus reviewer, 2026-12-12). Graded on the merged change `1927f5f^1..1927f5f`: PR #902 was merged before this review finished.

| ID | Coverage |
|---|---|
| AC-028-2 / FR-028-2 | `CollectionSubmissionEndpointTests.PastDue_SubmissionThreeDaysAfterDue_AcceptedAndFlaggedLate`, `CollectionDashboardEndpointTests.PastDue_LateAndOnTimeEntries_FlaggedByDueDate`, `CollectionLifecycleTests.IsLate_*`, 2 chip cases in `CollectionDashboardPage.test.tsx` |
| Grace not reset | `FinalizeSubmissionHandlerTests.PastDue_LateSubmission_ReceivedAndDueUntouched_US028_02` + the submission test above |
| EC-028-4 | Partial: `CollectionLifecycleTests.IsLate_FollowsExtendedDueDate`; the `PastDue → Open` flip is deferred, no endpoint changes the due date (US-028-03 note) |

**Gates:** domain 333/333, application 1096/1096, api.integration 498/505 (all 7 failures in `UnlockEndpointTests`, recorded as already failing on develop; not re-run there), vitest 1652/1652, lint / build / format / tokens / contrast / PII pass. `wa.workers.unit` 126/126 from the Coder's run.

**Screens:** `docs/reviews/screens/T-028-02/` (Vite with mocked API data). The mockup has no late flag and no dark variant; the other mockup differences are older and belong to T-068-02-01, which should keep the `late` flag.
