# T-040-04 review, round 1 — PR #988 (head a12b6c67)

**Verdict:** PASS with 2 minor findings (no blocker, no major). Not a zero-finding PASS, so a fix round runs before merge.

**Scope checked:** FILES FOR CODER boundary, verify_plan --done, AC-040-5, US-040-04 AC1 and AC2, EC-040-1, resolution order, migration AddTransferWorkspace, member removal re-home guard, telemetry, golden rules, out-of-scope items.

## Findings

1. **minor** — `src/wa.infrastructure/Persistence/EntityConfigurations/TransferConfiguration.cs:497` cites ADR-024, which had no row in `docs/03-technical-architecture.md` TA-17. Done: ADR-024 row exists in TA-17 and the TA-3.2 line for `Transfer.WorkspaceId` exists (docs only, no code change).
2. **minor** — `src/wa.application/UseCases/Transfers/SendTransferHandler.cs:231-233`: `storage_bytes_active` now reports the workspace meter for org-attributed sends and the personal meter otherwise, and this was undocumented. Done: the ADR-024 row states this meaning change (docs only, no code change).

## Open question (not a finding, not in this PR)

`ResendTransferHandler.cs:65,84` still checks the personal plan through `GetAsync` (FR-020-6, "session user's current plan"). An org member cannot resend an org-attributed transfer larger than their personal limit. Needs an owner decision or a follow-up task.

## AC coverage

| ID | Code | Test |
|---|---|---|
| AC-040-5 | `SendTransferHandler.cs:78-79,136`; `FinalizeTransferHandler.cs:299-312,130` | `OrgPlanAttributionTests.cs:230` |
| US-040-04 AC1 | `CreateDraftHandler.cs:39-41`; `PlanContextAccessor.cs:55-70` | `OrgPlanAttributionTests.cs:203,230`; `PlanContextAccessorTests.cs:207` |
| US-040-04 AC2 | `personal` flag in handlers; `TransferWriteEndpoints.cs:48,102`; `StorageMeter.cs:24` | `OrgPlanAttributionTests.cs:211,245,256,309` |
| EC-040-1 | `WorkspacePlanStore.cs:19-27` | `OrgPlanAttributionTests.cs:271,334,343` |

## Gates

- Local gate at a12b6c67 (coder): domain 513/513, application 1646/1646, workers 166/166, integration 61/61 (six classes), format pass, telemetry PII pass.
- CI at a12b6c67 (reviewer): pass on contrast-check, docker, docker-web, iac, k6-inspect, lint-web, pii-check, theme-check. lint-dotnet, unit and web were still pending. integration skipped on develop PRs.
