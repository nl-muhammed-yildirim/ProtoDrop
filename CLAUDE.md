# ProtoDrop — Claude Code

@docs/AGENT.md

## Agent pipeline

| Role | Where | Model | Job |
|---|---|---|---|
| Orchestrator | main session (`.claude/settings.json` default model) + `/protodrop-cycle` skill | Haiku 5.5 | Picks the CURRENT task, runs plan → develop → review, verifies, does docs close-out. Never writes `src/` or `tests/`. |
| Architect | `.claude/agents/architect.md` | Opus 5.5 | CodeGraph/grep grounding → `docs/plans/<T>-plan.md` with `### FILES FOR CODER`, verify_plan.py, `docs:` plan commit. |
| Coder | `.claude/agents/coder.md` | Sonnet 5.5 | Implements the committed plan, per-task gate, one `feat:` commit (fix rounds: `fix:`). |
| Reviewer | `.claude/agents/reviewer.md` | Opus 5.5 | Read-only PASS/FAIL with blocker/major/minor findings + AC coverage. |
| PO | `.claude/agents/po.md` | Sonnet 5.5 | Docs-only task-file generation for a feature. |

### Current process (user rule 2026-12-10): Claude does every role; Hermes is retired

The board's **Ready** column is the implementation queue, top to bottom (order set at iteration planning). There is no Hermes, watchdog or hand-off any more.

"**Start task <n>**" (issue number on the @ProtoDrop board, or a `US-xxx-yy` / `T-xxx-NN` id; item in `Backlog` or `Ready`) → run the `/protodrop-start <n>` skill, which takes the task all the way to `develop`:
1. **Haiku 5.5** — find the item on the board, read the issue in full, locate its spec/story files, create the task branch `feature/<ID>` from `origin/develop`, set the task (and its parent story) `In progress`.
2. **Architect (Opus 5.5)** — `docs/plans/<ID>-plan.md` (FILES FOR CODER, verify_plan.py, `docs:` plan commit on the task branch); link plan + branch in the issue body.
3. **Coder (Sonnet 5.5)** — implements the plan, per-task gate, one `feat:` commit; push, PR `feature/<ID>` → `develop`, board `In review`.
4. **Reviewer (Opus 5.5)** — the `/protodrop-review` flow. Any finding → a Coder fix round (`fix:` commit on the same branch) and re-review. Clean PASS + CI green → merge, task `Done`, issue closed; story `Done` once all its tasks are closed.

"**Review task <n>**" (item in `In review`) → `/protodrop-review <n>` on its own: same review, fix rounds go to the `coder` subagent, merge on a clean PASS with CI green.

The full Claude-only cycle below (`/protodrop-cycle`) is used only when the user asks for it.

Run a full Claude cycle: `/protodrop-cycle next` (or a task id, or `feature-end`).

- Role separation: only the `coder` subagent writes `src/` and `tests/`. The orchestrator edits docs/config and makes `docs:` commits; any other code edit goes through a Coder fix round unless the user explicitly authorizes it.
- One task at a time, one subagent at a time (the pipeline is sequential). Every spawn carries full context — subagents start blank.
- Escalations use the `DECISION:` format (`docs/AGENT.md` §8) and stop the cycle.
- Repo traps and machine quirks: `.claude/skills/protodrop-cycle/references/pitfalls.md`.
