# US-026-03 plan — Submit again when I have more files (F-COL-002, T-043 slice 3)

## 1. Goal

Show with tests that a second submission from the same person becomes its own `CollectionEntry`, with its own files, its own status and its own check against the owner's plan limit (FR-026-3/4, AC-026-2). Fix the two remaining UX gaps on "Send something else": the button styles (secondary / ghost) and focus after the reset. Name and email stay filled for the next submission.
**Exit check:** the new facts in `FinalizeSubmissionHandlerTests` and `CollectionSubmissionEndpointTests` (dotnet test on the integration project filtered to FullyQualifiedName~CollectionSubmissionEndpointTests, Docker running) and the new or changed vitest cases in `CollectPage.test.tsx` are green, plus the AGENT.md §4 per-task gate.

## 2. Design & Decisions

Most of the story already works (US-026-01/02). Each finalize creates a new entry (`FinalizeSubmissionHandler`, no lookup by sender). `CollectionEntry` has no unique index on (collection, sender). The only index is `IX_CollectionEntry_Collection (CollectionId, CreatedAtUtc)`, which is not unique (US-026-01 plan step 3). The size check (`SubmissionSize.Violation`) looks only at the declared files of the current draft. The integration fact `SamePersonTwice_TwoEntries` (`tests/wa.api.integration/CollectionSubmissionEndpointTests.cs:280`) and the unit fact `TwoFinalizes_TwoDistinctEntries_AC026_2` (`tests/wa.application.unit/Collections/FinalizeSubmissionHandlerTests.cs:63`) prove two rows exist. Nothing yet proves the rest of the AC, "independent status and files", or the FR-026-4 edge case "each entry counts separately". This plan adds those tests. **No production C# changes.**

No DECISION is needed for the story itself: there is no new limit, closed-set member, event field, column or PII store. The T-043 close-out question is in §5.

| Item | Decision | Source / why |
|---|---|---|
| No (collection, person) uniqueness | **Already true.** The behaviour is proven at runtime (the same name and email twice gives two rows). No schema fact is added: `SamePersonTwice` with an identical email already fails if anyone adds a unique index. | FR-026-3, TA-3.2 |
| Independent files | New assertions: each entry's `FileItem`s point only at that entry, and each blob path sits under `collections/{cid}/entries/{eid}/…` for its own entry. | AC (story), TA-3.5 |
| Independent status | Unit: finalize #1 while Open → Received; then the collection is closed; finalize #2 → Declined (EC-026-2 race); entry #1 stays Received. Integration: set entry #1 to Declined through the DbContext (the status endpoint is T-044); entry #2 is still Received. | AC (story), F-COL-005 owns transitions |
| Per-entry limit (FR-026-4) | Unit: owner limit 5 B, two submissions of 5 B each → both accepted (total 10 B > limit). Integration: after one real entry, a draft at exactly `limits.maxTransferSize` → 201. | FR-026-4 "per-submission" |
| One notification event per entry | Integration: two collection.entry.created envelopes, partition keys = the two entry ids (the input for T-046's per-entry collector email, FR-029-7). | TA-5.3 |
| "Send something else" keeps name and email | **Keep them** (today `CollectPage.tsx:80-81` clears them). The story is "submit more files later, even from the same person", and the button means the same person is going on in the same tab. The values live only in React state (no storage, no URL) and are gone on Done or when the page closes (the component unmounts), so nothing PII-shaped changes. Files, upload store, pending draft, inline errors and the problem line are still reset, so the next submission is fresh: new draft, new idempotency key, new entry. | US-026-03 goal; F-COL-002 description "zero-friction for the people sending". The "no data pre-fill" rule for the F-COL-005 `?resubmit` email link is a separate page load and is not affected. |
| Focus after "Send something else" | **Fix.** The clicked button unmounts, and the `[found]` effect (`CollectPage.tsx:62-64`) does not run again because `found` stays true, so focus falls to `<body>`. Make it `[found, collectorName]` and focus only while `collectorName === null`, so focus lands on the `.cp` section again (EC-016-3 precedent). | F-TRF-016 a11y, UI-Reference §4.5 |
| Button styles | Story UI notes: **Send something else = secondary**, **Done = ghost**. Today Done is `btn-primary` (`SubmissionConfirmation.tsx:24`) and `.cp-confirm-another` uses fg-muted token text (`index.css:1381-1394`), a mix of the two. Per UI-Reference §4.5: secondary = transparent, border token outline, fg token text; ghost = text only, fg-muted token → fg token on hover. Done loses `btn-primary` and gets its own `.cp-confirm-done` ghost rule (min-height 44px for the tap-target floor). The feature spec says the opposite ("Send something else" ghost). The story file is the more specific source, so it wins; see Open Questions. | US-026-03 UI notes, UI-Reference §4.5 |
| No merge / edit-previous | Nothing to build. Each submission is immutable (story UI notes). | US-026-03 |
| EC-029-1 resubmit after decline | Out of scope. It falls out of the same rule (each finalize = new entry). The `?resubmit` link is T-046. | F-COL-005 |

Onion: no domain, application, infrastructure or api changes. Tests only, plus web feature files (TA-8.x).

## 3. Implementation Plan

1. **Unit facts.** In `tests/wa.application.unit/Collections/FinalizeSubmissionHandlerTests.cs`, after `TwoFinalizes_TwoDistinctEntries_AC026_2`:
   - `SamePersonTwice_IndependentFilesAndStatus_US026_03`: `var f = new Fixture();` two drafts, files `a` (1 B) and `b` (2 B), both seeded. `r1 = f.Run(d1, "Bo", "bo@example.com", a)`. Then `f.Collection.Status = CollectionStatus.Closed;` and `r2 = f.Run(d2, "Bo", "bo@example.com", b)`. Assert: 2 entries with the same SenderName/SenderEmail; `r1.Status == Received`, `r2.Status == Declined`, and `f.Store.Entries[0].Status` is still `Received`. The FileItem for `a` has `CollectionEntryId == r1.EntryId` and the one for `b` has `r2.EntryId`. Each entry's `SizeBytes`/`FileCount` is 1/1 and 2/1. `f.Blobs.Copies` targets are `BlobPaths.CollectionEntryFile(f.Collection.Id, r1.EntryId, a.FileId)` and `…(r2.EntryId, b.FileId)`. `f.Events` has two envelopes with partition keys `r1.EntryId:N` and `r2.EntryId:N` (read the recording publisher's list the same way `Publishes_EntryCreated_ExactPayloadKeys_AndLogsCollectionSubmittedOnce` does, `:252-277`).
   - `TwoSubmissions_EachAtOwnerLimit_BothAccepted_FR026_4`: `new Fixture(new LimitsRecord { MaxTransferSize = 5, MaxSingleFile = 5 })`, two drafts with one 5 B file each → both results non-null, 2 entries, each `SizeBytes == 5`. The comment says the total of 10 B is over the limit, and that is allowed because the limit is per submission.
   Verify: dotnet test on tests/wa.application.unit filtered to FullyQualifiedName~FinalizeSubmissionHandlerTests.
2. **Integration facts.** In `tests/wa.api.integration/CollectionSubmissionEndpointTests.cs`, extend `SamePersonTwice_TwoEntries` (`:280-291`), keeping its name and the `// AC-026-2` comment plus ` / US-026-03`:
   - The FileItems of each entry (query `f.CollectionEntryId == id`) are 1 each, sizes 1 and 2 bytes (payloads `[1]` and `[2, 3]`; change the second payload to two bytes so the sizes differ). Each BlobRef path equals `BlobPaths.CollectionEntryFile(_collection.Id, entryId, file.Id)`.
   - `_factory!.Publisher.Published` has 2 envelopes of `EventType.CollectionEntryCreated` with partition keys = the two entry ids (`ToString("n")`).
   - Independent status: `await _db.Set<CollectionEntry>().Where(e => e.Id == firstId).ExecuteUpdateAsync(s => s.SetProperty(e => e.Status, CollectionEntryStatus.Declined));` then re-read with AsNoTracking: first Declined, second Received.
   New fact `EntriesCountSeparately_DraftAtOwnerMaxAfterAnEntry_Accepted() // FR-026-4, US-026-03`: `StartAsync()`; read `limits.maxTransferSize` from the public GET (pattern `OverOwnerLimit_Draft422_NamesLimit_NoEntry`, `:294-309`); `SubmitAsync("Bo", "bo@example.com", [1])` → 201; `DraftAsync(("big.bin", max))` → 201 (the existing entry is not counted against the limit).
   Verify: dotnet test on tests/wa.api.integration filtered to FullyQualifiedName~CollectionSubmissionEndpointTests (Docker running).
3. **Web: page.** `src/wa.web/src/features/collections/CollectPage.tsx`:
   - The focus effect `:62-64` becomes `useEffect(() => { if (found && collectorName === null) sectionRef.current?.focus() }, [found, collectorName])`. It stays above the early returns, so hook order does not change.
   - `sendAnother` `:77-85`: remove `setName('')` and `setEmail('')`. Update its comment to say that name and email stay for the same person (US-026-03) and that files, draft, errors and the problem line reset. Add one line to the component doc comment about US-026-03.
   `src/wa.web/src/features/collections/SubmissionConfirmation.tsx:24`: `className="cp-confirm-done"` (drop `btn-primary`). Update the doc comment: Send something else = secondary, Done = ghost (US-026-03).
   `src/wa.web/src/index.css`: `.cp-confirm-another` color becomes the fg token (the token its hover rule uses today), and remove its `:hover` color rule (the secondary look has no hover color change in §4.5; keep the rule and set its border colour to the fg-muted token if you want hover feedback). Add after it:
   a `.cp-confirm-done` rule with the same box as `.cp-confirm-another` (min-height 44px, padding 12px 24px, transparent background, radius-sm radius, fs-body font size, pointer cursor) but **no border** and text colour = the fg-muted token, plus a `.cp-confirm-done:hover` rule setting the text colour to the fg token (copy the exact var names from the current `.cp-confirm-another` rules; the tokens are defined in src/wa.web/src/styles/tokens.css).
4. **Web tests.** `src/wa.web/src/features/collections/CollectPage.test.tsx`:
   - Change `'Send something else -> an empty form; Done -> /'` (`:242-268`) to `'Send something else -> files cleared, name kept; Done -> /'`: after the click, expect `#cp-name` to be `'Bo'` (was `''`), `.sl-row` to be null, and `document.activeElement` to be `host.querySelector('section.cp')`. Drop the second `typeInto` for the name, which is now prefilled.
   - New `describe('CollectPage repeat submissions (US-026-03)')`:
     - `'a second submission mints a new draft and finalizes it with its own idempotency key (AC)'`: `stubFetch({ ...submitHandlers(), draft: [draftOf('d'.repeat(32)), draftOf('f'.repeat(32))] })` with a local `draftOf(id)` handler shaped like `submitHandlers().draft`. Submit once, click Send something else, `addFiles` b.txt, submit again. Assert: 2 URLs end in `/submissions/draft`; the finalize URLs contain `/draft/${'d'.repeat(32)}/finalize` and then `/draft/${'f'.repeat(32)}/finalize`; the `Idempotency-Key` headers of the two finalize inits are `submission-ddd…` and `submission-fff…`; the second finalize body has `senderName: 'Bo'` (kept) and exactly one file. The confirmation shows again.
     - `'after Send something else the upload store is empty and inline errors are gone'`: email required (GET handler with `requireEmail: true` and `limits: LIMITS`), submit valid, Send something else → `useUploadEngine.getState().files` has length 0, `#cp-email-error` is null, `.cp-problem` is null, and `#cp-email` keeps its value.
     - `'confirmation buttons: Send something else secondary, Done ghost (not primary)'`: after a submit, the Done button has class `cp-confirm-done` and NOT `btn-primary`; Send something else has `cp-confirm-another`.
   Verify: cd src/wa.web, then npm run lint, npm run test:run and npm run build; then from that folder: `node ../../scripts/check-theme-tokens.mjs`, `node ../../scripts/check-contrast.mjs`, `node ../../scripts/check-telemetry-pii.mjs`.
5. **Gate + commit.** AGENT.md §4: run the domain, application and workers unit projects, the step 2 filtered integration run, the dotnet format verify-no-changes check on src/wa.slnx, and the web gate. One commit: `feat: US-026-03 repeat submissions — independent entries proven, Send something else keeps sender`.

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `tests/wa.application.unit/Collections/FinalizeSubmissionHandlerTests.cs` | MODIFY | 2 new facts (step 1) |
| `tests/wa.api.integration/CollectionSubmissionEndpointTests.cs` | MODIFY | extend `SamePersonTwice_TwoEntries`; new `EntriesCountSeparately_DraftAtOwnerMaxAfterAnEntry_Accepted` |
| `src/wa.web/src/features/collections/CollectPage.tsx` | MODIFY | focus effect deps; `sendAnother` keeps name/email; docs |
| `src/wa.web/src/features/collections/SubmissionConfirmation.tsx` | MODIFY | Done → `cp-confirm-done` (ghost); doc comment |
| `src/wa.web/src/index.css` | MODIFY | `.cp-confirm-another` secondary (fg token text); new `.cp-confirm-done` ghost |
| `src/wa.web/src/features/collections/CollectPage.test.tsx` | MODIFY | updated Send-something-else test; US-026-03 describe block |

**`CollectPage.tsx:61-85`** (current):

```tsx
  const found = phase.kind === 'found'
  useEffect(() => { // EC-016-3 precedent: focus lands on the page, never <body>.
    if (found) sectionRef.current?.focus()
  }, [found])
  ...
  if (collectorName !== null) {
    const sendAnother = (): void => { // a fresh form, no reload (US-026-03 alt flow)
      useUploadEngine.getState().reset()
      resetPendingSubmission()
      setName('')
      setEmail('')
      setErrors({})
      setProblem(null)
      setCollectorName(null)
    }
```

`resetPendingSubmission()` plus `useUploadEngine.getState().reset()` is enough for a fresh draft. `submitToCollection` (`submission.ts:79-90`) sees `pending === null` and POSTs a new draft. Its key comes from the new draftId (`submissionKey`, `submission.ts:43-45`). Do not touch `submission.ts`.

**`SubmissionConfirmation.tsx:22-25`** (current):

```tsx
      <div className="cp-confirm-actions">
        <button type="button" className="cp-confirm-another" onClick={onSendAnother}>{i18n.t('collect.confirm.sendAnother')}</button>
        <button type="button" className="btn-primary cp-confirm-done" onClick={onDone}>{i18n.t('collect.confirm.done')}</button>
      </div>
```

**`index.css:1381-1394`** (current): `.cp-confirm-another` declares min-height 44px, padding 12px 24px, transparent background, text colour = fg-muted token, 1px solid border in the border token, radius-sm radius, fs-body font size, pointer cursor; its hover rule sets the text colour to the fg token. No test greps `btn-primary` on the confirmation (`grep cp-confirm src/wa.web/src/**/*.test.*` returns nothing). `e2e/` has no collection spec.

**Test helpers to reuse** (`CollectPage.test.tsx`): `stubFetch` (`:15-28`; an array handler is consumed in order, and the last entry repeats), `render`, `flush`, `typeInto` (`:174-180`), `fakeUploadDone` (`:182-186`), `submitHandlers` (`:188-192`), LIMITS (`:51`). The finalize init headers are a plain object: `(inits[i]!.headers as Record<string, string>)['Idempotency-Key']`.

**Unit fixture** (`FinalizeSubmissionHandlerTests.cs:409-437`): `Fixture(LimitsRecord?)`, `f.Collection` is mutable (Status), `f.Blobs.Seed(draft, file, size)`, `f.Blobs.Copies` is a list of (from, to) tuples, `f.Store.Entries` / `FileItems`, `f.Events` is a `RecordingPublisher`, `F(name, size)`.

## 4. Open Questions / Risks

- **Spec conflict on button styles.** F-COL-002 UI notes say "Send something else ghost, Done (plain)". The US-026-03 UI notes say "Send something else secondary, Done ghost". The plan follows the story (more specific, newer). Docs close-out should change the F-COL-002 UI-notes line to match.
- **Keeping name and email** is a UX choice that is easy to undo (two lines). The risk is a shared device: the next person who presses "Send something else" sees the previous name. That only happens inside the same tab right after a submission, and Done or closing the tab clears it.
- **Integration status flip by SQL.** There is no status endpoint until T-044 (endpoint 31). The fact edits the row directly. When T-044 lands, its own facts cover transitions through the API.

## 5. T-043 close-out (for the orchestrator, not the Coder)

After this story, every **build** item of T-043 is in place: endpoints 28/29, CollectionEntry + FileItem XOR migration, owner-plan limit, collection.entry.created, AC-026-1/2/3/5. **Two email items are not built, and T-043 should not be marked done without amending the backlog:**
1. **"collector notification"** (in the T-043 scope cell): the email is FR-029-7, template `collection_new_submission`, and the T-046 row already owns it (`docs/Milestone-Backlog.md:104`). T-043 only publishes the event (US-026-01 plan decision).
2. **AC-026-4 contributor confirmation email** ("names the collection and the submitter's files", FR-026-5 "F-COL-005 pipeline"): **no row owns it.** T-046 lists `collection_done/accepted/declined/new_submission`, which has no "submission received" template, and F-COL-005 (FR-029-1…7) has no confirmation-on-submit requirement. Adding a template name means changing a closed set, so it needs an owner decision (DECISION below; it does not block US-026-03).
Suggested close-out: mark T-043 done and add "collector notification email + AC-026-4 moved to T-046" to its row, or leave it `pending (email → T-046)` until the DECISION is answered.

```
DECISION: Who owns AC-026-4 (contributor "submission received" confirmation email), and under which template name?
CONTEXT: T-043 lists AC-026-4 and "collector notification"; only the collector email (FR-029-7, collection_new_submission) has an owner (T-046). No row or FR-029-* covers a contributor confirmation on submit, and a new template name is a closed-set change.
OPTIONS:
  A) Move AC-026-4 to T-046 with a new template collection_received (contributor, only when senderEmail is non-null, EC-026-1) — one email pipeline for all collection mail; T-043 can be marked done now with a note.
  B) Drop AC-026-4 from MVP (the on-screen confirmation is enough) — less email volume and suppression work; amend F-COL-002 FR-026-5/AC-026-4.
RECOMMEND: A — the spec already routes it through "the F-COL-005 pipeline", and T-046 builds that pipeline.
BLOCKS: T-043 close-out only (not US-026-03)
```
