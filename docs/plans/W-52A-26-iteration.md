# Iteration W-52A-26: finish Sign, start Enterprise

**Planned:** 2026-12-26. The iteration runs from 26 December 2026 to 1 January 2027.
**Source of truth:** the board's Iteration field (@ProtoDrop, project 2). The Ready column, top to bottom, is the order. This file explains it.
**Process:** `start task <n>` runs one task from plan to merge (architect, coder, reviewer), one task at a time.

11 tasks, 62 points: 5 for Sign (23), 4 for the organization (26), 2 for work sign-in (13).

Goal: a document can be read, signed, completed and downloaded. After that, a company can create its organization, invite its team and see what happened in it.

## Order

| # | Issue | Task | Points | Waits on |
|---|---|---|---|---|
| 1 | #486 | T-033-01 Get the signed document | 8 | - |
| 2 | #490 | T-033-03 Trust the final is the real one | 2 | #486 |
| 3 | #488 | T-033-02 Get the final document without asking | 5 | #486, #490 |
| 4 | #977 | T-031-01-02 See the document before I sign it (new) | 5 | - |
| 5 | #978 | T-033-01-02 Delete documents 90 days after they end (new) | 3 | #486 |
| 6 | #513 | T-040-01 Create our organization | 8 | - |
| 7 | #515 | T-040-02 Invite my team and manage their roles | 8 | #513 |
| 8 | #517 | T-040-03 Prove what happened in our org | 5 | #513 |
| 9 | #519 | T-040-04 Apply the org plan to my team's transfers | 5 | #515 |
| 10 | #493 | T-038-01 Connect Entra ID to my org | 5 | #517, test tenant |
| 11 | #495 | T-038-02 Sign in with my work account | 8 | #493, account rule |

Why this order:

- #486, #490 and #488 are the unfinished tasks of W-52-26. They keep their order: no email points to a final PDF that has not been checked against the signatures.
- #977 and #978 close two gaps found while planning. Signers cannot see the document they sign: T-031-01 shipped only the signature pad. Nothing deletes old documents yet: the clean-up was part of #486 and is now its own task.
- The organization comes before every other Enterprise feature, because sign-in, provisioning, regions, subdomains and workspaces all build on it and write to its audit log.
- Work sign-in is last, so it moves to the next iteration first if time runs out.

## Estimates

All open W-52-26 tasks had a placeholder of 1 point. The new numbers compare each task with the real size of merged pull requests:

| Points | Meaning | Examples |
|---|---|---|
| 2 | Small change, few files | T-032-02, T-037-02 |
| 3 | One slice through API and web | T-034-02, T-036-04 |
| 5 | Several parts, or a new job or email | T-032-01, T-035-01, T-036-02 |
| 8 | New tables, API and screens together | T-030-01, T-034-01, T-036-01 |

Stories and features show the sum of the tasks planned in this iteration.

Tasks finished per iteration, in points: W-50 82, W-51 43 or more, W-52 58 or more. The last number is too low, because 26 of its tasks counted as 1. 62 points is inside this range, but it is an estimate; the holidays can lower it.

## Decisions (owner, 2026-12-26)

Logged in `docs/Open-Decisions-and-Constants.md` and added to the issues.

- **D-41, regions and workspaces (#513, #519):** EU only: the region is stored on the organization and shown as text. The Workspace table is added with only the General workspace, one per organization; no workspace screens. No new Azure resource; the US region stays in F-ENT-004 and the workspace features in F-ENT-006.
- **D-42, invites (#515):** The link and the pending invite both end after 7 days (`ORG_INVITE_DAYS`); the 14-day expiry in the spec is replaced.
- **D-43, Entra sign-in (#493, #495):** Microsoft's OpenID Connect packages; sign-in state in a short-lived signed cookie, not in Key Vault; automated tests against a fake issuer plus one manual pass on an Entra test tenant from the owner. The plan of T-038-01 names the packages (with their ADR line) and the cookie settings. Not decided: what happens when the work email already has a ProtoDrop account (the spec creates a second account).

Still needed from the owner:

- Before #493: an Entra test tenant.
- Before #495: does a work sign-in create a second account when that email already has a ProtoDrop account, as the spec says?

## Watch points for the plans

- **#486:** a separate function app or another new Azure resource needs an escalation. PDFsharp needs its ADR line.
- **#488:** the page behind the email button needs a personal link for each party. The 7-day storage link in the spec is not used (D-40).
- **#977:** load pdfjs-dist only on pages that show a document. The read link follows decision D2 of 2026-12-25.
- **#978:** audit entries are protected against deletion, so the job needs its own approved exception in the guard.
- **#513:** three new tables or more, new error codes and new endpoints; each needs its ADR note. If the plan is too large, split the settings screen into its own task.
- **#515:** token purpose 4 must not work as a sign-in link. Today the magic-link endpoint does not check the purpose of a token.
- **#517:** the audit row is written in the same transaction as the change. #513 and #515 write their own rows; this task adds the screen, the filters and the export.
- **#495:** the largest security risk in the iteration. Matching accounts by email alone must not happen.

## Board clean-up of W-52-26

- Closed, because all their tasks are done: #471, #397, #404, #413, #477.
- Still open: #469 and #468 (F-SGN-002) until #977 is done; #459 (F-SGN-001) until Word files are supported (#465).

## Not in this iteration

- **#465 Word files:** needs a decision about the converter.
- **Rest of F-ENT-001, and F-ENT-002, 004, 005, 006:** they build on this iteration.
- **Launch:** turning on `feature.collect`, `feature.albums` and `feature.sign` is the owner's decision. Keep `feature.sign` off at least until #977 is done.
- **Owner reviews still pending:** the manual accessibility rows (T-070-01-01) and the locale review (T-070-02-01).

## Nightly

The run of 2026-12-26 02:30 on `9a7cdc04` passed: 789 of 789.

## If the week is short

Stop after a finished task and move the rest. First to move: #493 and #495, then #519. Tasks 1 to 5 stay, because they make Sign ready for launch.
