---
name: protodrop-review
description: Review a ProtoDrop task whose PR is open (board item In review) — find its PR from feature/<ID> into develop, run the Opus reviewer, then either merge the PR (clean PASS, CI green) or run a Coder fix round for every finding and re-review. Use when the user says "review task <n>", "review PR <n>", "review <US-xxx-yy>", or "/protodrop-review <n>".
argument-hint: "<issue number | US-xxx-yy | PR #n>"
---

# ProtoDrop review — review the task PR, fix rounds, merge

Process rule (user, 2026-12-10): Claude Code runs every role; Hermes is retired. When an item is `In review`, Claude reviews its PR:
- **clean PASS (zero findings of any severity) and CI green** → merge the PR into `develop` and set the item `Done`;
- **anything found (blocker / major / minor)** → write the findings to a review file and run a `coder` subagent fix round on the same branch, then re-review. The item stays `In review` throughout.

You never write `src/` or `tests/` yourself; only the `coder` subagent does. Tooling (Bash, repo root `C:/Users/myild/source/repos/ProtoDrop`):
- `GH=/c/Users/myild/AppData/Local/hermes/tools/gh/bin/gh.exe` (has `repo` + `project` scope); repo `nl-muhammed-yildirim/ProtoDrop`.
- `python scripts/board-status.py get|set|list`.

## 1. Find the task and its PR
1. Resolve to the **issue number** (PR number given → read its body/branch to find the issue; story id → search titles like `protodrop-start` step 1).
2. `python scripts/board-status.py get <n>` must be `In review`. Otherwise stop and report (not coded yet, or already merged).
3. Read the issue body: `**Plan:**` path, `**Branch:**` `feature/<ID>`, any earlier `**Review:**` line (→ this is round N+1).
4. PR: `"$GH" pr list -R nl-muhammed-yildirim/ProtoDrop --head feature/<ID> --state open --json number,title,baseRefName,headRefOid,url`. Exactly one, base `develop` — otherwise stop and report.
5. Local checkout: `git status --short` clean of tracked changes (else stop), then `git fetch origin` → `git switch feature/<ID>` → `git merge --ff-only origin/feature/<ID>`. HEAD must equal the PR's `headRefOid`.

## 2. Review — spawn `reviewer` (Opus 5.5, wait for it)
The child starts blank. Prompt carries: repo root, issue # + PR # + URLs, story/task id, the issue body verbatim, plan path ("the contract"), diff range `origin/develop...HEAD` (list the commits: `git log --oneline origin/develop..HEAD`), AC/EC ids, and a **numbered checklist**:
1. file boundary vs the plan's FILES FOR CODER;
2. `python scripts/verify_plan.py --done <plan>`;
3..n. one item per AC/EC: wiring + a test that encodes it;
then golden rules (`docs/AGENT.md` §3), role gating / CSS tokens / reuse as relevant;
then, when the diff changes a screen in `src/wa.web` (always for `Phase W-Web-Redesign` tasks): **design fidelity** — the reviewer's check 7 (screenshots of every named state at 1280x800 and 375x812, light and dark, next to the task's mockup in `docs/design/web-redesign/`; unjustified visible deviation = major);
last: gates. CI on the PR head is the proof for lint, unit, web, theme, contrast and PII; the reviewer runs only the integration classes that cover the diff (`python scripts/gate.py --integration <Class> ...`), never the full suite, which runs nightly.
On a re-review (round ≥ 2) send a short prompt instead: the previous review file, the last reviewed sha, "review only `git diff <that sha>..HEAD`; verify every earlier finding is fixed; flag anything the fix broke". No full checklist, no repeat of passed items.
Ask for the usual PASS/FAIL + blocker/major/minor (`file:line`) + AC coverage table.

Also check the PR's CI yourself: `"$GH" pr checks <pr> -R nl-muhammed-yildirim/ProtoDrop`. A failing required check counts as a finding.

## 2b. Screenshots — always, PASS or FAIL
When the reviewer ran the design-fidelity check, commit its PNGs on `feature/<ID>`: `git add docs/reviews/screens/<ID>/` → `git commit -m "docs: <ID> review round <N> screenshots"` → push (3b step 2 recipe). Post a PR comment with a table per state — build vs mockup, 1280 and 375, light and dark — using `https://github.com/nl-muhammed-yildirim/ProtoDrop/blob/<pushed sha>/docs/reviews/screens/<ID>/<file>.png?raw=true` image links, so the owner sees the applied design on the PR. Do this before 3a/3b (the merge then carries the screenshots).

## 3a. Clean PASS → merge
Only when the verdict is PASS with **zero** findings and CI is green (or has no checks):
1. `"$GH" pr merge <pr> -R nl-muhammed-yildirim/ProtoDrop --merge` (merge commit, house style `Merge pull request #N from …`). Fallback if the API refuses: local `git switch develop && git merge --ff-only origin/develop && git merge --no-ff feature/<ID> -m "Merge pull request #<pr> from nl-muhammed-yildirim/feature/<ID>"` then push develop (step 3b recipe).
2. Verify: `"$GH" pr view <pr> --json state,mergeCommit` → `MERGED`; `git fetch origin` and `git merge-base --is-ancestor <headRefOid> origin/develop`.
3. `python scripts/board-status.py set <n> "Done"`; `"$GH" issue close <n> -R nl-muhammed-yildirim/ProtoDrop --comment "Merged in #<pr> after review PASS."`. If every task of the parent story is now closed, set the story `Done` and close it too. If the issue has a same-title duplicate still open, list it in the report (don't close it unasked).
4. `git switch develop && git merge --ff-only origin/develop`.

## 3b. Anything found → Coder fix round
1. Write `docs/reviews/<ID>-review-r<N>.md`: verdict, every finding as a numbered item (severity, `file:line`, what is wrong, what done looks like), the AC coverage table, gate results. The Coder executes this file verbatim — make each item unambiguous.
2. On `feature/<ID>`: `git add docs/reviews/<ID>-review-r<N>.md` → `git commit -m "docs: <ID> review round <N> — <k> findings"` → push the branch:
   `git -c credential.helper= push "https://x-access-token:$("$GH" auth token)@github.com/nl-muhammed-yildirim/ProtoDrop.git" feature/<ID>` (verify with `git ls-remote origin feature/<ID>`).
3. PR comment: `"$GH" pr comment <pr> -R nl-muhammed-yildirim/ProtoDrop --body-file <scratch>` — summary + findings list + path of the review file.
4. Issue body: replace (or add, after the `**Branch:**` line) the line ``**Review:** `docs/reviews/<ID>-review-r<N>.md` (round <N>)`` via `--body-file`; never touch the rest.
5. Spawn the `coder` subagent (Sonnet 5.5) for the fix round, with full context: repo root, issue # + PR #, branch `feature/<ID>` (checked out), plan path, the review file path ("fix **every** finding in it, no scope beyond the findings; the plan still applies"), and "per-task gate, one commit `fix: <ID> review round <N> — <one line>`". Check the commit, push it to the same branch (step 2 recipe) — the PR updates.
6. Go back to step 2 (review) as round N+1 with the previous review file.

## Stop and surface to the user
PR missing / several PRs / base not `develop`; HEAD ≠ PR head; merge conflict or refused merge; CI red for reasons outside the diff (prove with a run on `origin/develop`); a finding that is really a spec question (`DECISION:` format, `docs/AGENT.md` §8); round ≥ 3 with the same finding still open.

## Report
1. **Task** — `#<n>`, PR `#<pr>`, round N. 2. **Review** — verdict, findings by severity, AC coverage, gates, CI. 3. **Outcome** — merged (merge sha, board Done, issue closed, story status) or stopped (why, review file, PR comment).
