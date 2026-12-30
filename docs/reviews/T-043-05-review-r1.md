# T-043-05 review round 1 — PR #1012 (issue #1007)

**Verdict:** FAIL (1 major, 4 minor). Reviewed HEAD ee146235.

## Findings
1. **[major]** `docs/REPO-FACTS.md:42` — API surface count still "62 route+method mappings"; #67-71 not counted; issue scope names REPO-FACTS counts. Fix: recount `.Map*` calls (90 by grep) and state method. **Fixed.**
2. **[minor]** `docs/03-technical-architecture.md` rows 67, 69 — 6 cells vs 5-column header; Errors cell dropped on render. Fix: merge into Emits cell. **Fixed** (rows 67, 69, 70, 71).
3. **[minor]** TA-4.2 rows 67-71 Emits column — org-audit actions listed without label. Fix: label "audit `...`". **Fixed.**
4. **[minor]** TA-4.2 rows 70, 71 — omit 400 VALIDATION (`ArchiveWorkspaceHandler.cs:31`, `AssignWorkspaceMemberHandler.cs:31`). **Fixed.**
5. **[minor]** `docs/Open-Decisions-and-Constants.md` #540 row — "69 (workspace delete)" misquotes plan. Fix: "69, workspace delete". **Fixed.**

## AC coverage
- TA-3.2 OrgMember.WorkspaceId vs migration: PASS.
- ADR-025 vs T-043-03-plan lines 9/13/222: PASS.
- TA-4.2 #67-71 vs OrganizationEndpoints.cs: PASS after fixes 2-4.
- Row 14 vs MyTransferEndpoints.cs:64-70: PASS.
- REPO-FACTS routes: PASS. Counts: FAIL before fix 1.
- Part 3 append-only, owner/plan/OPEN split: PASS.
- WORKSPACE_DISABLED not added to closed list: PASS.

## Gates
gate.py: no gate needed (docs-only). git diff --check clean. CI on PR head: lint-dotnet and web were pending at review time.
