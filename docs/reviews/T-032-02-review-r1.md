# T-032-02 review round 1 — PR #970

**Verdict:** FAIL (3 minor findings). ACs met; all scoped gates green; file boundary clean; no migration.
**Reviewed sha:** ab84799d (diff origin/develop...HEAD, commits 80407524 + ab84799d).
**CI at review:** pass — iac, contrast-check, docker, docker-web, k6-inspect, lint-web, pii-check, theme-check; pending — web, lint-dotnet, unit; skipping — integration.

## Findings (fix every one; no scope beyond these)

1. **minor — `tests/wa.domain.unit/Documents/AuditEntryAppendOnlyGuardTests.cs:9-11` (`RawSqlNever`)**
   Misses two UPDATE forms against AuditEntry:
   - alias form: `UPDATE a SET a.ActorEmail = NULL FROM dbo.AuditEntry a`
   - `UPDATE TOP (n) dbo.AuditEntry`
   Done when: the regex flags both forms, and both appear as `"never"` samples in the classifier theory.

2. **minor — `tests/wa.domain.unit/Documents/AuditEntryAppendOnlyGuardTests.cs:14-16` (`RawSqlDelete`)**
   Misses `DELETE TOP (100) FROM dbo.AuditEntry` (form the #486 batch purge is likely to use). `(?:\s+\w+)?` consumes `TOP`, then `(100)` breaks the match.
   Done when: an optional `TOP\s*\(\s*\w+\s*\)` is allowed, and `DELETE TOP (100) FROM dbo.AuditEntry` appears as a `"delete"` sample. Live src/ must still classify as none, and `SanctionedDeleteSites` stays empty.

3. **minor — `tests/wa.domain.unit/Documents/AuditEntryAppendOnlyGuardTests.cs:18-24` (`EfNever`/`EfDelete`)**
   Only matches calls chained directly off `Set<AuditEntry>()` in one statement. Misses `var q = db.Set<AuditEntry>(); … q.ExecuteUpdateAsync(…)` and any `DbSet<AuditEntry>` property with `.ExecuteUpdate`. `ExecuteUpdate` bypasses the change tracker, so `PropertySaveBehavior.Throw` does not catch it.
   Done when: in any file that mentions `AuditEntry`, `\bExecuteUpdate(Async)?\b` is flagged as "never" (add samples), and the rule is listed in plan §4 as covered. Keep `db.Remove(var)` as the only accepted gap.

## AC coverage
| AC | Test | Status |
|---|---|---|
| AC1 / HP1 no update/delete endpoint | DocumentEndpointTests.cs:353; AuditEntryReadOnlyModelTests.cs:12,22; AuditEntryAppendOnlyGuardTests.cs:29 | covered (guard gaps = findings 1–3) |
| AC2 / HP2 rollback leaves no Signed row | DocumentEndpointTests.cs:382, :404 | covered |
| Scope guard / D-40 | no retention job, footer, flow, package, env var, limit or migration | covered |

## Gates (reviewer run)
- wa.domain.unit 411/411; wa.application.unit 1395/1395; wa.api.integration DocumentEndpointTests 13/13 (filtered); has-pending-model-changes: none; verify_plan --done CLEAN.

## Coder instructions
Fix findings 1–3 in `AuditEntryAppendOnlyGuardTests.cs` (and plan §4 text for finding 3 only). One commit `fix: T-032-02 review round 1 — guard regex gaps`. Rerun: `dotnet test tests/wa.domain.unit`, `dotnet test tests/wa.application.unit`, `dotnet test tests/wa.api.integration --filter FullyQualifiedName~DocumentEndpointTests`, `dotnet ef migrations has-pending-model-changes`.
