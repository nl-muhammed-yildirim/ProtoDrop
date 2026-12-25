# T-032-02 review round 2 — PR #970

**Verdict:** FAIL (2 minor, 1 nit). Round-1 findings 1–3 verified fixed; no regression in live src/.
**Reviewed sha:** 2d2e0a40 (diff 83d87ade..2d2e0a40).
**CI:** not green at review (k6-inspect pass; the rest pending).

## Findings (fix every one; no scope beyond these)

1. **minor — `tests/wa.domain.unit/Documents/AuditEntryAppendOnlyGuardTests.cs:9-10,15`** (`RawSqlNever`, `RawSqlDelete`)
   `TOP\s*\(\s*\w+\s*\)` only matches a literal number. These classify as none but must be "never"/"delete":
   - `DELETE TOP (@batch) FROM dbo.AuditEntry`
   - `DELETE TOP ({batch}) FROM dbo.AuditEntry` (interpolated)
   - `UPDATE TOP (@n) dbo.AuditEntry SET ...`
   - `DELETE TOP (10) PERCENT FROM dbo.AuditEntry`
   Done when: both regexes use `TOP\s*\(\s*[^)]+\)(?:\s+PERCENT)?`, and each form above is a sample with the right class. Live src/ must still classify as none.

2. **minor — `tests/wa.domain.unit/Documents/AuditEntryAppendOnlyGuardTests.cs:25-27`** (`EfDelete`)
   `ExecuteDelete(Async)` through a variable is missed: `var q = db.Set<AuditEntry>(); q.Where(...).ExecuteDeleteAsync(ct)` classifies none. Round-1 fix covered only `ExecuteUpdate`.
   Done when: in any file that mentions `AuditEntry`, a bare `\bExecuteDelete(?:Async)?\b` is flagged as "delete" unless the file is in `SanctionedDeleteSites`; add a "delete" sample for the variable form and a "none" sample for `ExecuteDeleteAsync` on `Set<Document>()` with no AuditEntry in the text. Update plan §4 to list it. Keep `db.Remove(var)` as the only accepted gap.

3. **nit — `tests/wa.domain.unit/Documents/AuditEntryAppendOnlyGuardTests.cs:10`** (alias branch)
   Misses AuditEntry reached through a JOIN: `UPDATE a SET a.ActorEmail = NULL FROM dbo.Document d JOIN dbo.AuditEntry a ON a.DocumentId = d.Id`.
   Done when: the alias branch also matches `JOIN\s+(dbo\.)?AuditEntry`, with this sample as a "never" case.

## AC coverage
| AC | Test | Status |
|---|---|---|
| AC1 / HP1 no update/delete endpoint | DocumentEndpointTests.cs:353; AuditEntryReadOnlyModelTests.cs:12,22; AuditEntryAppendOnlyGuardTests.cs (NoAuditEntryUpdateOrDelete_InBackendSource, Classify_Samples) | covered (guard gaps = findings 1–3) |
| AC2 / HP2 rollback leaves no Signed row | DocumentEndpointTests.cs:382, :404 | covered |
| Scope guard / D-40 | no retention job, package, env var, limit or migration | covered |

## Gates (reviewer run, 2d2e0a40)
- wa.domain.unit 416/416; wa.application.unit 1395/1395; DocumentEndpointTests 13/13; has-pending-model-changes: none; verify_plan --done CLEAN.

## Coder instructions
Fix findings 1–3 in `AuditEntryAppendOnlyGuardTests.cs`, and update plan §4 for finding 2. One commit `fix: T-032-02 review round 2 — guard TOP/ExecuteDelete/JOIN gaps`. Gate: `dotnet test tests/wa.domain.unit`, `dotnet test tests/wa.application.unit`, `dotnet test tests/wa.api.integration --filter FullyQualifiedName~DocumentEndpointTests`, `dotnet ef migrations has-pending-model-changes`, `python scripts/verify_plan.py --done docs/plans/T-032-02-plan.md`.
