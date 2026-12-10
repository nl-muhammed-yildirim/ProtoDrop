# Rules

> **Runtime:** ProtoDrop is built with **Claude Code** only (user rule 2026-12-10: the Hermes + local Ollama pipeline is retired). Follow `CLAUDE.md`, `docs/AGENT.md`, `.claude/agents/*.md` and the `protodrop-start` / `protodrop-review` / `protodrop-cycle` skills. This file keeps the rules that hold for any agent working in the repo.

## Agent pipeline (Architect → Coder → Reviewer)

Roles and models are in `CLAUDE.md`. Cycle per task: **architect (plan) → coder (develop) → reviewer (review)**; any review finding routes back to the coder as a fix round; only a clean PASS with green CI merges the PR into `develop`.

## C# code style (enforced by the build since 2026-11-25)
- One top-level type per file, file named after the type; interfaces in `wa.application/Ports/` or `<Area>/Interfaces/` (namespace unchanged).
- Every public/internal type and member in `src/` needs meaningful XML docs (`<summary>`, `<param>`, `<returns>`, …). Missing/malformed docs (CS1591 etc.) are **build errors** via `src/Directory.Build.props`. Full rule: `docs/AGENT.md` §3 rule 10.
- **Zero warnings** (`TreatWarningsAsErrors` in src + tests, analyzers `10.0-recommended`, code style enforced): run `dotnet format src/wa.slnx` before committing. Use injected `TimeProvider`, never `DateTime.UtcNow`. Logging = `[LoggerMessage] private static partial void LogX(ILogger logger, …)`. Primary constructors keep `private readonly` fields. New endpoints go in `src/wa.api/Endpoints/`, DI in `src/wa.api/ApiServices.cs`. Full rule: `docs/AGENT.md` §3 rule 11.

## Role separation (director vs writer)
- **Only the Coder writes code and tests**: every file under `src/`, `tests/` (source + unit/integration/e2e tests) is written by a Coder subagent — never by the Orchestrator.
- The Orchestrator is director + checker: it may edit docs (`docs/`, plans, PROGRESS, backlog), settings/config (`.claude/`, docker-compose, launchSettings.json), and plan markdown; it verifies diffs against the plan, runs gates, and makes the `docs:` commits.
- When a code/test edit must land outside a normal Coder run (reviewer minor fix, dead-child leftover), dispatch a short **Coder fix round** with the exact edits listed in its context — not an Orchestrator edit, unless the user explicitly authorizes one.

## Board workflow (@ProtoDrop Projects v2 board)

Statuses (case-sensitive): **Backlog | Ready | In progress | In review | Done**. Tooling: `scripts/board-status.py` (`get <n>` / `set <n> "<status>"` / `list`; mutations use option IDs, never names) and `scripts/board-ready.py` (lists Ready items with their plan path).

- **Ready** = the implementation queue for the current iteration, in board order, top first (set at iteration planning). Take the top item unless the user names another.
- **In progress** = set when a task starts (and its parent story), before planning.
- **In review** = set once the `feat:` commit is pushed and the PR `feature/<ID>` → `develop` exists.
- **Done** = set when the PR is merged; close the issue. A story is Done once all its tasks are closed; a feature once all its stories are.
- One task in flight at a time. If an item is already `In progress` and it isn't yours, don't start another.

## Extension
- Before Codegraph extension execution, run auto compaction beforehand.
