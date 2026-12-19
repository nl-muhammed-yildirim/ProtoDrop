---
name: protodrop-start
description: Run a ProtoDrop board task end to end — find the GitHub Project (@ProtoDrop board) item by issue number or story/task id, read the issue, create the task branch from develop, Opus Architect plans it, Sonnet Coder implements it, open the PR, Opus Reviewer reviews it (Coder fix rounds), merge into develop on a clean PASS with green CI. Use when the user says "start task <n>", "start this task <n>", "plan task <n>", or "/protodrop-start <n>".
model: claude-haiku-5-5
argument-hint: "<issue number | US-xxx-yy | T-xxx-NN>"
---

# ProtoDrop start — take a board task from the queue to develop

Process rule (user, 2026-12-10): Claude Code runs every role; Hermes is retired. The board's `Ready` column is the implementation queue (top first). "Start task <n>" runs exactly these phases, in order:

| Phase | Who | Model |
|---|---|---|
| 1. Find the task on the board + read the issue, create the task branch from `develop` | you (this skill) | Haiku 5.5 |
| 2. Plan it for the Coder, save + commit the plan (on the task branch) | `architect` subagent | Opus 5.5 |
| 3. Verify the plan, link plan + branch in the issue | you (this skill) | Haiku 5.5 |
| 4. Implement the plan, per-task gate, `feat:` commit | `coder` subagent | Sonnet 5.5 |
| 5. Push, open the PR into `develop`, set `In review` | you (this skill) | Haiku 5.5 |
| 6. Review, fix rounds, merge | `/protodrop-review` flow (`reviewer` + `coder`) | Opus 5.5 / Sonnet 5.5 |

You do NOT plan, review, or write `src/`/`tests/` yourself. One task per invocation. Tooling (Bash, repo root `C:/Users/myild/source/repos/ProtoDrop`):

- `GH=/c/Users/myild/AppData/Local/hermes/tools/gh/bin/gh.exe` — this gh login has the `project` scope; repo `nl-muhammed-yildirim/ProtoDrop`.
- `python scripts/board-status.py get <n>` / `set <n> "<Status>"` / `list` — statuses (case-sensitive): `Backlog | Ready | In progress | In review | Done`.
- `python scripts/board-ready.py` — lists Ready items with the plan path it parses from the issue body.

## Phase 1 — find and read the task (Haiku)

1. Resolve the argument to an **issue number**:
   - number (`386`, `#386`) → use it;
   - story/task id (`US-024-03`, `T-024-03-01`) → `"$GH" issue list -R nl-muhammed-yildirim/ProtoDrop --state open --search "<id> in:title" --json number,title` and pick the board item. Several open issues with the same title (the board has duplicates, e.g. #386/#387) → list them and ask the user which one; don't guess.
2. `python scripts/board-status.py get <n>` — must be on the board. Status:
   - `Backlog` or `Ready` → continue (if the issue body already has a `**Plan:**` line, skip Phase 2 and use that plan);
   - `In review` → run the `/protodrop-review` flow instead;
   - `In progress` / `Done` → stop and tell the user.
   - Another item already `In progress` (`python scripts/board-status.py list`) → stop and ask: one task in flight at a time.
3. Read the issue in full: `"$GH" issue view <n> -R nl-muhammed-yildirim/ProtoDrop --json number,title,body,milestone,labels,url`. Capture title, milestone (= phase), feature id (`**Feature:** F-...` line), story id, AC/EC/FR ids, and the `## Links` section.
4. Find the local spec files (Glob under `docs/features/<Phase>/<feature-id>/`, phase dirs contain spaces): the feature spec `.md`, the user-story file for this story, and any `T-xxx-NN-*.md` task files in the story folder.
5. Plan path = `docs/plans/<story-or-task-id>-plan.md` (house naming, e.g. `docs/plans/US-024-03-plan.md`). If it already exists, tell the Architect to update it rather than start over.
6. `git status --short` + `git stash list`. Any uncommitted tracked change → stop and surface it to the user (switching branches would carry it along or fail). Untracked junk like `scripts/__pycache__/` is fine.
7. **Create the task branch from `develop`** — name `feature/<story-or-task-id>` (e.g. `feature/US-024-03`):
   ```bash
   git fetch origin develop
   git switch -c feature/<ID> origin/develop
   ```
   - Branch already exists locally → don't recreate: `git switch feature/<ID>`, then check `git merge-base --is-ancestor origin/develop HEAD`. Not based on the current develop → stop and ask the user (rebase or keep).
   - Verify: `git branch --show-current` = `feature/<ID>` and `git merge-base HEAD origin/develop` = `git rev-parse origin/develop`.
8. `python scripts/board-status.py set <n> "In progress"`, and the parent story too if it is still `Backlog` (story issue number from the issue's `**Story:**` line or a title search).

## Phase 2 — plan (spawn `architect`, Opus 5.5, wait for it)

One `Agent` call, `subagent_type: "architect"`. The child starts blank — the prompt carries everything:
- repo root; issue number + URL; story/task id; the **issue body verbatim**; milestone/phase; feature id;
- the task branch `feature/<ID>` (already checked out, cut from `origin/develop`) — "commit on this branch; don't switch branches";
- the local spec / story / task-file paths from step 4; AC/EC/FR ids; TA-* ids from the issue's Links;
- the plan path from step 5, and: "write the plan with a `### FILES FOR CODER` table, run `python scripts/verify_plan.py <plan>`, commit ONLY the plan as `docs: <ID> plan — <title>`, end with your JSON block";
- "the Coder is the `coder` subagent (Sonnet 5.5), which starts blank — make FILES FOR CODER and the ordered steps explicit enough to execute verbatim";
- anything the user said in this request.

## Phase 3 — verify and link the plan (Haiku)

Don't trust the self-report — check:
1. Plan file exists on disk; `python scripts/verify_plan.py <plan>` is clean or CREATE-only drift (one DRIFT line per CREATE file is expected at plan time; anything else → send back to the architect once with the output).
2. Still on `feature/<ID>`; `git log -1 --format=%s` starts with `docs:`; `git show --stat HEAD` lists only the plan file; `git log --oneline origin/develop..HEAD` shows only the plan commit.
3. Spot-check 2 cited `file:line` references against live source.
4. Architect returned `escalations` / `DECISION:` blocks → **STOP**: set the item back to `Backlog`, surface the DECISION blocks verbatim (`docs/AGENT.md` §8). Don't code on an open question.
5. Architect died / no plan twice → stop and tell the user (no orchestrator-written plans in this flow).

Then:
6. **Link the plan and branch in the issue body** (`board-ready.py` finds the plan by parsing the body): if the body has no `docs/plans/` path yet, append the lines ``**Plan:** `docs/plans/<ID>-plan.md` (commit <short-sha>)`` and ``**Branch:** `feature/<ID>` (from `develop`; PR targets `develop`)`` — fetch the body to a scratch file, append, `"$GH" issue edit <n> -R nl-muhammed-yildirim/ProtoDrop --body-file <file>`. Never rewrite the rest of the body.

## Phase 4 — implement (spawn `coder`, Sonnet 5.5, wait for it)

One `Agent` call, `subagent_type: "coder"`, with full context (it starts blank): repo root, issue # + URL, task id, branch `feature/<ID>` (checked out — "commit on this branch; don't switch branches"), the plan path ("the contract; FILES FOR CODER is the commit boundary"), AC/EC ids, the spec paths, and: "run `python scripts/gate.py` once before the commit, make one `feat: <ID> <one line>` commit, end with your JSON block". Then check: `git log --oneline origin/develop..HEAD` = plan commit + one `feat:` commit; `python scripts/verify_plan.py --done <plan>` clean. Coder died or gate red → one retry with the output; still failing → stop and tell the user.

## Phase 5 — PR and In review (Haiku)

1. Push: `git -c credential.helper= push "https://x-access-token:$("$GH" auth token)@github.com/nl-muhammed-yildirim/ProtoDrop.git" feature/<ID>` (verify with `git ls-remote origin feature/<ID>`).
2. `"$GH" pr create -R nl-muhammed-yildirim/ProtoDrop --base develop --head feature/<ID> --title "feat: <ID> <title>" --body-file <scratch>` — body: issue link (`Closes #<n>`), plan path, AC list, gate results.
3. `python scripts/board-status.py set <n> "In review"`.

## Phase 6 — review and merge

Run the `/protodrop-review <n>` flow (`.claude/skills/protodrop-review/SKILL.md`) in this session: Opus reviewer; any finding → Coder fix round on the same branch and re-review; clean PASS with green CI → merge into `develop`, task `Done`, issue closed, parent story `Done` once all its tasks are closed.

## Report (end of run)
1. **Task** — `#<n>` + story/task id + one-line scope + branch `feature/<ID>`.
2. **Plan** — path, commit sha, verify_plan result, design summary in 2–3 lines.
3. **Code + review** — `feat:` sha, gate results, PR #, review rounds and verdict, CI.
4. **Board** — task (and story) status now, merge sha; or where it stopped and why.

## Pitfalls
- `.claude/skills/protodrop-cycle/references/pitfalls.md` — verify_plan quirks, CRLF docs, git on this machine.
- MSYS path mangling: pass Windows paths to `gh --body-file` as `C:/...`, not `/c/...`, if gh complains.
