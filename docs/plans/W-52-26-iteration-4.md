# Iteration W-52-26, fourth batch: rest of Albums, then Sign

**Planned:** 2026-12-22, added to the current iteration W-52-26 after the first three batches were done.
**Source of truth:** the board's Iteration field (@ProtoDrop, project 2). The Ready column, top to bottom, is the order. This file explains it.
**Process:** `start task <n>` runs one task from plan to merge (architect, coder, reviewer), one task at a time.

22 tasks: 9 for Albums, 13 for Sign. Goal: Albums complete, then a PDF that can be sent, signed and downloaded.

The iteration ends on 25 December. The owner chose to put everything in it. If time runs out, stop after a finished task and move the rest to the next iteration. `feature.albums` and `feature.sign` are off, so a partly built feature is not visible to users.

## Order

| # | Issue | Task | Waits on |
|---|---|---|---|
| 1 | #408 | T-036-02 Browse the album as a grid (includes thumbnails) | - |
| 2 | #410 | T-036-03 See one image full-bleed | #408 |
| 3 | #412 | T-036-04 Close my album to new uploads | - |
| 4 | #399 | T-035-01 Invite people to my album by email | #408 |
| 5 | #401 | T-035-02 Share a link that never expires | - |
| 6 | #403 | T-035-03 Have an invite that looks like me | #399 |
| 7 | #415 | T-037-01 Browse my album on a phone | #408 |
| 8 | #417 | T-037-02 See a photo full-screen on a phone | #410 |
| 9 | #419 | T-037-03 Download a photo from my phone | #417 |
| 10 | #461 | T-030-01 Send a document for signature | - |
| 11 | #463 | T-030-02 Choose who signs in what order | #461 |
| 12 | #479 | T-032-01 Prove who signed and when (audit table) | #461 |
| 13 | #481 | T-032-02 Trust that the log can't be quietly edited | #479 |
| 14 | #476 | T-031-04 Know whose turn it is | #463 |
| 15 | #470 | T-031-01 Sign by drawing, typing, or uploading | #476, #479 |
| 16 | #472 | T-031-02 Be sure of the moment I agreed | #470 |
| 17 | #474 | T-031-03 Decline when the document isn't right | #476, #479 |
| 18 | #467 | T-030-04 Void a document in flight | #476, #479 |
| 19 | #483 | T-032-03 Know exactly what data we keep | #470 |
| 20 | #486 | T-033-01 Get the signed document | #470 |
| 21 | #490 | T-033-03 Trust the final is the real one | #486 |
| 22 | #488 | T-033-02 Get the final document without asking | #486 |

Why this order:

- The grid (#408) comes first because an invite should open an album that shows its photos, and the lightbox and phone views build on it.
- The audit table (#479) comes before signing (#470): the signature and its audit entry are written in one transaction.
- The turn state and the signing link (#476) come before the actions that use them: sign, decline and void.
- The integrity check (#490) comes before the email (#488), so no email points to a final PDF that has not been checked against the signatures.

## Decisions taken for this batch

Logged in `docs/Open-Decisions-and-Constants.md` Parts 1, 2 and 3, and added to the affected issues.

- **D-39 (owner, 2026-12-22), album thumbnails:** made in the uploader's browser, at most 100 KB each. No new package.
- **D-40 (owner, 2026-12-22), Sign basics:** Pro and Business; signers one after another; PDF files only; PDFsharp and pdfjs-dist approved; signing link valid until used or voided; document and audit log deleted 90 days after the document ends; the final PDF is reached through a ProtoDrop page.

The Album specs call their decisions "D-23" and the Sign specs "D-22". Those numbers belong to other decisions. D-38, D-39 and D-40 win over the spec text.

## Watch points for the plans

- **#408:** the largest Albums task. It adds the guest grid, the items endpoint and the thumbnail step in the finished upload path (#406). A thumbnail comes from a guest's browser, so the server must check its size and type and must not trust it. Decide whether thumbnails count toward the album cap and the storage quota; escalate if that needs a new rule.
- **#412:** the owner can still upload after closing; contributors cannot.
- **#399:** use the existing suppression and per-send email limits. No new limit value.
- **#461:** new `Document` and `DocumentRecipient` tables (migration and ADR note). The plan gate and `feature.sign` apply to every route.
- **#476:** the spec proposes to reuse `AuthToken` with a new purpose for the signing link. The owner decided how long the link works, not how it is stored. The Architect escalates if the design needs another security rule.
- **#470:** load pdfjs-dist only on pages that show a document; the landing budget is 300,000 bytes. The uploaded signature image comes from a guest: check type and size (1 MB).
- **#479, #481:** store the IP address only as a hash.
- **#486:** contains the final PDF function and the 90-day clean-up, which no other story covers. If the plan is too large, split the clean-up into its own task. A separate function app or other new Azure resource needs an escalation.
- **#488:** the page behind the email button needs a personal link for each party; the 7-day storage link in the spec is not used.

## Nightly

The last result is still the 2026-12-22 02:30 run on `e0932464`: 66 of 660 failed. The fix for the container timeouts (#951) was merged after that run. Read the next result before starting #408; if it is not `passed`, report it to the owner first.

## After this batch

- **Word files:** T-030-03 (#465) stays in Backlog. It needs a decision about the converter.
- **Enterprise:** F-ENT-001 to F-ENT-006 (Phase 3) are the only features left without a plan.
- **Launch:** turning on `feature.collect`, `feature.albums` and `feature.sign` is the owner's decision.
- **Owner reviews still pending:** the manual accessibility rows (T-070-01-01) and the locale review (T-070-02-01).
