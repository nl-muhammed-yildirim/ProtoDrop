# F-UXR-005 — Send Flow

**Priority:** P1 | **Phase:** W — Web redesign
**Spec source:** `docs/design/WEB-REDESIGN-proposal.md` | **Architecture:** TA-8 (web client), TA-4.2 (API changes where a story names one)
**Status:** pending

---

## Description

Senders see progress, describe the transfer, and leave with a link they trust.

## Functional requirements

| ID | Requirement |
|---|---|
| FR-064-1 | Follow my upload and fix failures (US-064-01): As a sender, I want total and per-file progress with clear failures, so that I know what is happening. Binding detail: AC-064-1.* and EC-064-1.*. |
| FR-064-2 | Describe my transfer clearly (US-064-02): As a sender, I want a clear form for recipients, name, note, password and time, so that I send it right the first time. Binding detail: AC-064-2.* and EC-064-2.*. |
| FR-064-3 | Leave with a link I trust (US-064-03): As a sender, I want a confirmation with the link and close date, so that I know it worked. Binding detail: AC-064-3.* and EC-064-3.*. |
| FR-064-4 | Send a transfer again in the same design (US-064-04): As a signed-in sender, I want re-send to look like sending, so that I do not learn a second screen. Binding detail: AC-064-4.* and EC-064-4.*. |
| FR-064-5 | Fill in details while files upload (US-064-05): As a sender of large files, I want to fill in details during upload, so that I do not wait for a progress bar. Binding detail: AC-064-5.* and EC-064-5.*. |

## Acceptance criteria

- **AC-064-1.1:** Given files upload, then I see total progress, bytes, and a bar per file
- **AC-064-1.2:** Given one file fails, then only that row shows the problem and Retry
- **AC-064-1.3:** When I add more files before sending, then they join the same list
- **AC-064-2.1:** Given the form, then every field has a label, helper and linked error
- **AC-064-2.2:** Given a Free plan, then scheduling is visible, unavailable, and links to plans
- **AC-064-2.3:** Then the helper states the recipient limit from my plan and the note counter follows the limit
- **AC-064-3.1:** Given I sent or chose link only, then the heading says which, with the link, Copy, day strip and close date
- **AC-064-3.2:** Given a scheduled send, then it says when emails go out and that the link already works
- **AC-064-3.3:** Given I am a guest, then I see one quiet invitation to create an account
- **AC-064-4.1:** Given files exist, then re-send shows the details form with the original values and file summary
- **AC-064-4.2:** Given files were deleted, then I am told and can upload again
- **AC-064-4.3:** Given loading fails, then I can retry
- **AC-064-5.1:** Given an upload runs, when I fill in details, then nothing is lost when it finishes
- **AC-064-5.2:** When I press Send early, then the transfer is sent once all files are done
- **AC-064-5.3:** Given a file fails, then Send does not happen until I retry or remove it

## Edge cases

| ID | Case / rule |
|---|---|
| EC-064-1.1 | Limit messages name the limit and the fix |
| EC-064-1.2 | Progress announcements keep the existing throttle |
| EC-064-1.3 | Remove is unavailable for a file while today's engine cannot cancel it |
| EC-064-2.1 | Paste with commas, spaces and new lines still parses |
| EC-064-2.2 | First invalid field receives focus on submit |
| EC-064-3.1 | Copy fallback keeps working without clipboard permission |
| EC-064-3.2 | Signed-in users never see the invitation |
| EC-064-4.1 | Password is never shown or pre-filled |
| EC-064-5.1 | Finalize stays idempotent |
| EC-064-5.2 | Limits errors at finalize keep what I typed |
| EC-064-5.3 | Navigating away warns while work is unsaved |

## Decisions needed before planning

- [x] D-35 (confirmed 2026-12-05): start uploading and fill in recipient details at the same time (flow change)

## FR-064-5 - upload and details state machine

Spec of T-064-05-01 (issue #793) for T-064-05-02 (issue #794). D-35 option A (2026-12-05) is the base: the upload and the details form run at the same time. **No code before the owner approves this section.** Rules marked "(choice n, owner approval pending)" depend on the five choices in 5.0; everything else is settled. Paths are relative to `src/wa.web/src/` unless they start with `src/`, `docs/`, `infra/` or `tests/`.

### 5.0 Choices

| # | Question | This spec is written for | If the owner picks B |
|---|---|---|---|
| 1 | When does the upload start? | A: at once when files are chosen. Cost: the P1 alert `docs/alerts/upload-success-low.json` must change first (5.7) | B: after a "Start upload" button. Add one state "Chosen" before Starting; U-01 fires on that button. The rest stays |
| 2 | Files added while the upload runs | A: they join the same upload; endpoint 1 gets an optional `draftId` (small server change) | B: no server change. Adding a file mints a new draft and every file starts again, after a confirm dialog. U-05 and U-13 change, 5.7 says "no server change" |
| 3 | Details after an early Send | A: locked; "Change details or files" turns the early Send off | B: fields stay open and the values at the end of the upload are sent. S-12 needs the validation of S-01 again; S-07 becomes "Cancel sending" |
| 4 | Chosen email time is past, or too close, when the upload ends | A: do not send; ask for a new time | B: send the emails at once. S-13 goes to Finalizing without `scheduledSendAt` |
| 5 | Going to another page of ProtoDrop during the upload | A: upload, form and early Send go on; no question asked | B: ask "Leave this transfer?" on every in-app navigation. L-2 changes |

Two more owner decisions belong to issue #863, which comes first (5.7): must every committed send have its event (this changes TA-4.1.7, at most once), and may the lock for one key add a column or table.

### 5.1 How it works today

| Step | When | Client | Server |
|---|---|---|---|
| Draft | press **Send.** in the list, not when files are chosen | `features/landing/StagingList.tsx:88` -> `sendTransfer.ts:38` -> `uploadToNewDraft` `:66` | `CreateDraftHandler`: checks size limits, returns `draftId` and one write URL per file, valid 2 h (`:72`). Stores nothing; a draft has no owner |
| Upload | directly after the draft | `core/upload/UploadEngine.ts:204` `start`, one file at a time, 5 tries per block | blobs at `staging/{draftId}/f/{fileId}`, removed about 24 h later (TA-3.5) |
| Finalize | when every row of the run is done | `sendTransfer.ts:103`, key `finalize-{draftId}` (`finalize.ts`, `finalizeKey`) | `FinalizeTransferHandler`: quota and active-transfer limits (signed-in only, `:87`), copies blobs, checks sizes, makes a Transfer with status Draft and the `linkId`. **The link is not public and no email is sent** (`src/wa.domain/TransferStatus.cs` `IsPublic`) |
| Details | only now: the form is inside `features/sender/LinkScreen.tsx` | React state of that component (`:102` on) | - |
| Send | press **Send transfer** | `LinkScreen.tsx:242`, new random key on each press (`:254`) | `SendTransferHandler`: size, active-transfer, schedule and recipient checks; stamps expiry = now + plan retention; status Active or Scheduled. **Now the link is public**; `transfer.created` starts the emails |

Facts that shape the design:

| Fact | Evidence | Consequence |
|---|---|---|
| Rows live in the engine store, the kept draft in module state, the finalize result in `useFinalize`; the typed details only in the component | files above | leaving the page after finalize loses the details; after a sent transfer, coming back shows the empty form again. Details and flow state must move to a store |
| A draft's file list is fixed when it is minted | `CreateDraftCommand(Files)` | adding a file today means a new draft and a full new upload (`sendTransfer.ts:61`, `:88`) -> choice 2 |
| `start()` goes on with a queued row that was removed | `UploadEngine.ts:210` loops over the list taken at the start | fix in #794: skip rows that are no longer staged |
| The engine cannot stop the file in flight | EC-064-1.3, `StagingRows.tsx:45` | with an automatic start a wrong large file must be stoppable: the engine gets an abort (the blob SDK accepts an `abortSignal`) |
| After finalize the files cannot change | the key replays the first result; `FileItem.Id` is the draft file id and the primary key | files are locked once the transfer exists |
| A transfer that is finalized but never sent stays as a row with status Draft for ever; its files go after 30 days | `ExpiryStore.cs:43` and `ExpiryDeletionStore.cs:43` read only sent statuses; `transfers-30d-safety-net` in `infra/bicep/modules/storage.bicep` | finalize only after the sender pressed Send, never in advance |
| The contributor page stages into the same engine through the same DropZone | `CollectPage.tsx:54`, `DropZone.tsx` `stageFiles` | region U listens to the landing's own add call, never to rows that appear in the engine |
| `ScheduleControl` reads the plan on every mount; a failed read counts as "not allowed" and switches to "send now" | `ScheduleControl.tsx:41`, `:52`; `schedule.ts` `loadSchedulingPlan` | the form mounts often here, so a scheduled transfer could go out at once. Permission and window move to the store (5.3) |
| Leaving `/` unmounts the DropZone, which stops a folder read and sets `reading` to 0 | `DropZone.tsx`, cleanup of the drop effect | S-32 |
| "Get a link without emailing" emails the typed recipients | `LinkScreen.tsx:301` passes the parsed recipients | false label; fixed here: link only always posts `emails: []` |
| There is no leave warning anywhere | no `beforeunload` in `src/wa.web/src` | 5.5 |

**Compare:** the contributor page keeps name and email in component state and sends with one request (`features/collections/submission.ts`). Its rule for an unknown outcome (a gateway answer without a Problem body) is the one this spec takes over. The page itself does not change.

**Files #794 touches**

| File | Change |
|---|---|
| `features/landing/sendFlow.ts` (new) | pure reducer for region S (5.2): `(state, event) -> { state, effects }`. No fetch, no React, no clock: `now` comes in with the event |
| `features/landing/sendFlowStore.ts` (new) | Zustand store: flow state, details, scheduling permission and window; runs the effects; follows only the rows that the landing added. Module-level, so it works while another page is shown. Replaces `finalizeState.ts` |
| `features/landing/uploadRun.ts` (new) | region U: mint, add, expiry, retry, upload again. Takes over the upload half of `sendTransfer.ts`; its finalize half becomes `finalizeRequest.ts`; then `sendTransfer.ts` is removed |
| `features/sender/sendRequest.ts` (new) | endpoint 3: body, key rule (5.6), answer -> outcome. Used by the landing flow and by re-send |
| `features/sender/DetailsForm.tsx`, `SentScreen.tsx` (new) | cut out of `LinkScreen.tsx` without markup changes |
| `features/landing/WaitingPanel.tsx` (new) | locked summary + status (5.4) |
| `features/sender/LinkScreen.tsx` | keeps only the re-send use: form + send + sent. Same look, same props from `ReSendScreen.tsx` |
| `features/landing/StagingList.tsx`, `StagingRows.tsx`, `DropZone.tsx` | two-column layout; optional props for Remove during upload and for hiding Remove; DropZone gets an optional add callback (the landing passes the flow's own), a compact form ("Add more files") and a closed form, and stays mounted on `/` because it owns the window drop and paste |
| `features/sender/ScheduleControl.tsx` | optional prop with permission and window from the store; without it (re-send) it reads the plan itself as today. Plan link: L-4 |
| `features/sender/ActiveTransfersLimit.tsx` | plan link: L-4 |
| `core/upload/UploadEngine.ts` | abort on remove, skip removed rows, add rows with their own URL to a running upload. `start`, `retry`, `requeueAll`, `reset` keep their contract for the contributor page |
| `App.tsx` | leave warning, session-change event, reset after the sent screen |
| `index.css`, 8 locale files, e2e specs | 5.4, 5.8 |
| `src/wa.application/UseCases/Transfers/CreateDraft*.cs`, `src/wa.api/Endpoints/TransferWriteEndpoints.cs` | choice 2 only |

**Keep:** `finalize.ts`, the block upload, the throttle, `recipients.ts`, `schedule.ts`, the details rules of US-064-02, the sent screen of US-064-03.

### 5.2 State model

Three regions run side by side.

**U - files** (computed from the rows the landing added, never stored twice). The first state that fits counts:

| State | Meaning |
|---|---|
| Empty | no row |
| OverLimit | the limit message of `planLimits.ts` stands |
| Uploading | a row is in flight, or queued with a valid URL |
| Starting | a draft request runs |
| NeedsYou | at least one row failed; there may also be rows without a URL |
| StartFailed | a row has no URL, because its draft request was refused or lost |
| Reading | every row is done, a dropped folder is still being read |
| Ready | every row is done under the current draft |

**D - details:** open, or locked. Locked exactly when S is Waiting, Finalizing, Sending or Unconfirmed. Details stay in the store until S-29, S-30 or S-31 resets the flow; no other event clears them. They are never written to browser storage (they hold a password and other people's addresses).

**S - sending**, with the memory `transfer`: `none`, `unknown` (a finalize outcome is not known; ends only with a usable 2xx or Upload again) or `made` (finalized, has a `linkId`)

| State | Meaning |
|---|---|
| Editing | form open, nothing promised. Can carry one notice; the next press clears it |
| Waiting | Send was pressed early: `intent` (email or link only) is stored and the files are not Ready |
| Finalizing | session check, then finalize |
| Sending | send request runs |
| Unconfirmed | the send outcome is not known |
| Sent | sent screen |

Files are changeable only while `transfer = none` and S is Editing or Waiting.

#### Transitions: files

Test name = id + last column, file `features/landing/uploadRun.test.ts`.

| Id | From | Trigger | Guard | To | Effects | Test title |
|---|---|---|---|---|---|---|
| U-01 | Empty | files added on the landing | under the limit | Starting | POST draft; form appears (choice 1, owner approval pending). Files staged on `/collect/...` start nothing here | files chosen start the upload |
| U-02 | any | file added or limits loaded | limit message stands | OverLimit | no new file starts; the one in flight goes on | over the limit starts nothing |
| U-03 | OverLimit | files removed or limits loaded | message gone | recomputed | rows without a URL: mint | back under the limit goes on |
| U-04 | Starting | draft 201 | rows still staged | Uploading | URLs are given by row id; a row removed meanwhile is skipped | urls follow their rows |
| U-05 | any but Empty, OverLimit | files added | under the limit | Starting, or Uploading goes on | mint for the new rows only, in the same draft (choice 2, owner approval pending). Never more than one draft request at a time: rows added meanwhile go into the next one | added files join, done files stay |
| U-06 | Starting, Uploading | draft refused, lost or unreadable | - | recomputed | notice by cause (5.4); the rows stay, without a URL | refused draft keeps the rows |
| U-07 | StartFailed, NeedsYou, Uploading | Try again, or files added or removed | under the limit, at least one row without a URL | Starting, or Uploading goes on | POST draft for the rows without a URL | try again starts the upload |
| U-08 | Uploading | a row is done | more rows queued | Uploading | next row | next file starts |
| U-09 | Uploading | last row done | no row failed, every row has a URL | Ready, or Reading | - | all done is ready |
| U-10 | Uploading | a row fails after 5 tries | more rows queued | Uploading | row shows the failure; next row | one failure does not stop the others |
| U-11 | Uploading | last moving row settles | at least one failed | NeedsYou | - | failed rows wait for the sender |
| U-12 | Uploading, NeedsYou | Retry on a row | its URL is still valid | Uploading | the row goes back to queued and takes its turn, so one file uploads at a time; it goes on after its last finished block | retry resumes in turn |
| U-13 | Uploading, NeedsYou | Retry, or the turn of a row | its URL has expired | Starting, or Uploading goes on | one draft request gives new URLs, in the same draft, to all queued and failed rows with an expired URL. These rows start at 0 bytes; done rows stay; failed rows still wait for Retry (choice 2, owner approval pending) | expired urls are renewed in one call |
| U-14 | any but Empty | Remove | another row is left | recomputed | abort if it is in flight; a removed row is never uploaded or finalized | remove stops that file only |
| U-15 | any but Empty | Remove | last row | Empty | abort; draft forgotten; details kept | removing the last file keeps the details |
| U-16 | any | Upload again | S is Editing | Starting | draft and `transfer` forgotten, `requeueAll`, new draft | upload again starts clean |
| U-17 | any | flow reset (S-29 to S-31), or the contributor page resets the engine | - | Empty | abort, draft forgotten | reset stops the upload |
| U-18 | Uploading | last moving row settles | none failed, a row has no URL (U-06) | StartFailed | - | refused added file stays visible |
| U-19 | Reading | folder read ends | no new rows | Ready | with new rows: U-05 | folder read holds ready back |

Ignored: Retry on a row that has not failed; an upload or draft result for a row or draft that is gone. Remove, Retry and adding are ignored while files are not changeable.

#### Transitions: sending

Test name = id + last column, file `features/landing/sendFlow.test.ts`. "Press" = either button.

| Id | From | Trigger | Guard | To | Effects | Test title |
|---|---|---|---|---|---|---|
| S-01 | Editing | press | a detail is invalid, or the emails are scheduled and the time, the window or the permission is missing | Editing | show errors, focus the first invalid field (EC-064-2.2). Link only does not check recipients or time | invalid details send nothing |
| S-02 | Editing | press | valid, U OverLimit, `transfer` none | Editing | focus the limit message | over the limit sends nothing |
| S-03 | Editing | press | valid, U Ready, `transfer` none | Finalizing | store intent, lock; build and store the finalize body now (S-22 and S-31 use the stored one); session check, finalize | ready files finalize at once |
| S-04 | Editing | press | valid, U Starting, Uploading or Reading, no row failed or refused | Waiting | store intent, lock (choice 3, owner approval pending) | early send waits |
| S-05 | Editing | press | valid, a row failed or a refused row has no URL | Waiting | store intent, lock, retry every failed row and ask for the missing URLs | send retries everything that stopped |
| S-06 | Editing | press | valid, `transfer` made | Sending | lock, send only | made transfer is not finalized again |
| S-07 | Waiting | Change details or files | - | Editing | drop intent; upload goes on | undo keeps files and details |
| S-08 | Waiting | U becomes Empty | - | Editing | drop intent | last file removed turns sending off |
| S-09 | Waiting | a file is added, or a dropped folder starts to be read | not from a folder read that already ran at the press: those files join and S stays Waiting | Editing | drop intent, notice "files added" | adding a file turns sending off |
| S-10 | Waiting | a row fails, or a draft request is refused | - | Waiting | no finalize; alert (AC-064-5.3) | a failed file blocks sending |
| S-11 | Waiting | Retry, Remove or Try again | a row is left | Waiting | if this makes U Ready, S-12 follows in the same step | fixed file resumes waiting |
| S-12 | Waiting | U becomes Ready | emails not scheduled, or time still in the window | Finalizing | build and store the finalize body as in S-03, session check, finalize (AC-064-5.2) | ready files send once |
| S-13 | Waiting | U becomes Ready | email time outside the window (`checkSchedule`) | Editing | no request; drop intent; time error; mode and time stay "schedule", never "send now" (choice 4, owner approval pending) | late schedule asks for a time |
| S-14 | Waiting | the session changes: sign in, sign out, other user | - | Editing | drop intent, notice "account changed" | account change turns sending off |
| S-15 | Waiting | U becomes OverLimit (plan limits loaded late) | - | Editing | drop intent, limit message | late limit turns sending off |
| S-16 | Finalizing | session check answers 401 | page was signed in | Editing | no finalize; `transfer` stays as it was; `App` drops the local session; notice "signed out" | lost session stops before finalize |
| S-17 | Finalizing | finalize 2xx with `id` and `linkId` | - | Sending | `transfer` made; send | finalize leads to send |
| S-18 | Finalizing | 409 `ACTIVE_TRANSFERS_EXCEEDED`, 507, 429, or a 4xx (not 408) without a Problem body | `transfer` none | Editing | notice by cause; draft kept, nothing uploads again | account limit keeps everything |
| S-19 | Finalizing | any other 4xx problem, or a readable 2xx without `linkId` | `transfer` none | Editing | notice "files not accepted" with Upload again | refused files offer upload again |
| S-20 | Finalizing | 5xx with a Problem body | `transfer` none | Editing | notice "link not made"; draft kept; Upload again offered | server error keeps the draft |
| S-21 | Finalizing | unknown outcome (5.6); with `transfer` unknown: every answer but a usable 2xx | - | Editing | `transfer` unknown; files locked, details open; notice, with the cause if the answer names one; Upload again offered | unknown finalize stays unknown |
| S-22 | Editing | press | valid, `transfer` unknown | Finalizing | session check, then same key, same body | unknown finalize is replayed |
| S-23 | Sending | 2xx | readable | Sent | copy the link only if link-only was pressed with U Ready: later the browser refuses | sent shows the outcome |
| S-24 | Sending | 409 active limit, 422 `SCHEDULE_OUT_OF_WINDOW`, 403, 400 | Problem body, no unknown send before | Editing | `transfer` stays made; notice or field error; details kept (EC-064-5.2) | refused send keeps the details |
| S-25 | Sending | 404, 422 `TRANSFER_SIZE_EXCEEDED`, any other 4xx problem | Problem body, no unknown send before | Editing | notice "not available", "too large" or "files not accepted"; Upload again offered | unsendable transfer offers upload again |
| S-26 | Sending | 429, or a 4xx (not 408) without a Problem body | no unknown send before | Editing | notice "wait a minute" | rate limit keeps everything |
| S-27 | Sending | any 5xx, 408, lost request, unreadable 2xx; after an unknown send: every answer but a readable 2xx | - | Unconfirmed | stays locked, also the key and body; the cause is added if the answer names one | unknown send stays locked |
| S-28 | Unconfirmed | Try again | - | Sending | same key, same body | unknown send repeats the same request |
| S-29 | Sent | Send again, or the path leaves `/` after the sent screen was shown | - | Editing, U Empty | reset files, details, transfer, keys | a new transfer starts empty |
| S-30 | Unconfirmed | Start a new transfer, confirmed in a dialog (5.4) | - | Editing, U Empty | reset as S-29 | unconfirmed can be left |
| S-31 | any but Sent | Leave in the dialog of L-3 | - | Editing, U Empty | reset as S-29. In Finalizing and Sending the stored intent first runs to its end, then the reset follows. The reset touches only landing rows, never those of the contributor page | leave clears after the request |
| S-32 | Editing, Waiting | the page is left while a dropped folder is read | - | Editing | drop intent, notice "folder not added". This event comes before `reading` drops to 0 | cut off folder turns sending off |

On a press the guards are read in this order: S-01, S-06, S-22, S-02, S-03, S-05, S-04.

Ignored on purpose:

| Event | In | Why |
|---|---|---|
| press (double click) | Waiting, Finalizing, Sending, Unconfirmed, Sent | the first press already moved the state in the same tick |
| Change details or files | Finalizing and later | the request may already be done; the button is gone |
| files dropped or pasted | Finalizing, Sending, Unconfirmed, and Editing with `transfer` unknown or made | not staged; toast "Files cannot be added now." The drop is still cancelled, so the browser does not open the file |
| session change | Finalizing, Sending, Unconfirmed | the request runs with its cookie; the server decides (S-24, S-25) |
| engine reset by the contributor page | Finalizing, Sending | the stored intent and transfer are enough to finish (S-31) |
| component unmount and mount | all but S-29, S-32 | state is in the store |
| `offline` / `online` | all | no own state: the rows or the request fail and S-10, S-21 or S-27 apply |

### 5.3 Open behaviours, answered

| Case | Rule |
|---|---|
| What exactly is sent after an early Send | the values on the screen at the press. They are locked, shown as a summary, and sent unchanged (choice 3, owner approval pending) |
| Undo | one button, "Change details or files", until finalize starts (S-07) |
| Add files after an early Send | the button is hidden; drop and paste still work and turn the early Send off (S-09), so nothing goes out that the sender did not look at. Only a folder dropped before the press still joins |
| Remove files after an early Send | Remove shows only on failed rows; the rest needs "Change details or files" first. Removing the last failed file lets the transfer go, as AC-064-5.3 says, and the text says so before |
| Remove the last file | upload stops, back to the first screen; typed details come back with the next file (U-15) |
| "Get a link without emailing" pressed early | same wait, other text. At the end the sent screen shows the link. Recipients and time stay in the form but are not sent |
| Send with no recipients | unchanged: the result is a link only, and the texts say so |
| Schedule | checked at the press, again when the files are ready (S-13) and by the server (S-24) |
| Scheduling permission and window | read once per session into the store (`loadSchedulingPlan` must tell "failed" from "not allowed"); read again only after a session change or, when the form opens or a button is pressed, after a failed read. A failed read changes neither mode nor time. If a read says "not allowed" while "Schedule" is chosen: 403 notice, and S-01 stops the main button until the sender chooses again; "Get a link without emailing" still works, because it sends no time. A press without a known window shows the notice "plan not checked" (S-01). While "Schedule" is chosen the When choice and the time field stay visible, whatever the read says |
| Guest and signed in | same flow. Guests have no active-transfer or quota check and cannot schedule; plan-gated options work as in US-064-02. Plan reads happen while the upload runs and never block it |
| Signed in, session lost during a long upload | before finalize a signed-in page reads `GET /api/v1/billing/plan`. Only 401 stops (S-16); any other answer goes on. Without this check the transfer would silently become a guest transfer. `/auth/me` is not used: it allows 5 calls a minute (`src/wa.api/ApiServices.cs`) |
| Lost connection | after about 8 s of tries a file fails and needs Retry. One press on the main button retries everything that stopped (S-05). No automatic retry in this story |
| Reload or closed tab | files and details are gone: the browser does not give files back to a page. Hence the warning (5.5). Leftovers: staging blobs, removed after about 24 h |
| Tab left open for more than a day | the staged blobs may be gone; finalize answers 5xx; Upload again repairs it (S-20) |
| Send keeps failing without a clear answer | the panel stays, with Try again, Open the link and Start a new transfer (S-30) |
| Two tabs | two independent transfers. No shared state, different drafts and keys. A sign-out in one tab is found in the other by S-16 |

### 5.4 Screens

**Desktop (1280 px):** two equal columns, gap 40 px, from 1000 px window width. Left: files. Right: sheet with the form, or the waiting panel in its place. **Phone (390 px):** one column: heading and progress, file list, Add more files, close date, form, buttons. The sticky Send bar of today goes: the main button belongs to the form. When Waiting starts, the panel takes the place of the form and is scrolled into view with its focus. No horizontal scroll; buttons at least 44 px high and full width on the phone. The sent screen stays one card. The explanation bands below stay hidden while files are staged, as today.

**Left column**

| State | h1 | Under it |
|---|---|---|
| Starting, Uploading | Uploading {{count}} files / Uploading 1 file | "{{done}} of {{total}}" left, percent right, total bar; "You can fill in the details while this runs. Keep this tab open." (the first sentence only in Editing) |
| Ready | Your files are uploaded | total line; "Nothing is sent until you press a button." (only in Editing) |
| NeedsYou | Some files did not upload | progress line; "Retry them or remove them." |
| OverLimit | These files are too large to send | today's limit message (alert) |
| StartFailed | The upload did not start (if other files are done: Some files did not upload) | cause + **Try again** |
| Reading | Adding your folder | total line; "Your files are still being read." |

Cause texts: "Check your connection and try again." (lost, 5xx, other) / "These files are over the {{limit}} limit of your plan. Remove files to go on." (422; the plan is read again first, then the limit comes from `getPlanLimits()`) / "Too many tries. Wait a minute, then try again." (429 or a 4xx without a Problem body). If a draft request is refused while other rows upload or have failed, the cause and Try again stand under the list and the h1 does not change.

Rows as today, with Remove also on the row in flight. Then **Add more files** (secondary) and the day strip with the lead line "If you send today:" (the strip itself says the close date). The strip is hidden once S leaves Editing. With `transfer` unknown or made, Add and Remove give way to: "These files are fixed now. To change them, upload again." and **Upload again** (quiet).

**Right column, Editing:** h2 "Who is it for?", fields of US-064-02, then the buttons. They are never disabled.

| Files | Main button | Second button |
|---|---|---|
| Starting, Uploading, Reading, OverLimit | Send transfer when upload finishes | Get a link without emailing |
| Ready | Send transfer | Get a link without emailing |
| a row failed | Retry failed files and send | Get a link without emailing |
| StartFailed | Try again and send | Get a link without emailing |
| `transfer` unknown | Try again | Get a link without emailing |

First "When" option: "As soon as the upload finishes" while the files are not Ready, "Send now" when they are. Below the time field, while not Ready: "The upload must finish at least {{minMinutes}} minutes before this time. If it does not, we ask you for a new time." The number comes from `scheduleWindow` of the plan read (choice 4, owner approval pending).

**Right column, locked** (one panel element for all rows, so focus can stay in it): heading, one text, the summary (To, Your name, Your email, Note, Password: Set / None, When; empty optional rows left out; for link only no To and no When), then the button.

| State | h2 | Text | Button |
|---|---|---|---|
| Waiting, emails now | Not sent yet | When the upload finishes, we send your transfer to {{count}} people. Keep this tab open. | Change details or files |
| Waiting, scheduled | Not scheduled yet | When the upload finishes, we schedule the emails for {{date}}, {{time}}. Keep this tab open. | same |
| Waiting, link only or no recipients | Your link is not ready yet | When the upload finishes, your link appears here. Keep this tab open. | same |
| Waiting, a row failed (alert) | as above | {{count}} files did not upload. Retry or remove them. Then the rest happens by itself. | same |
| Waiting, StartFailed (alert) | as above | The upload did not start. + cause | Try again; same |
| Finalizing, Sending | Finishing your transfer | Keep this tab open for a moment. | none |
| Unconfirmed (alert) | We could not confirm your transfer | It may already be sent. Try again: it is never sent twice. After 429 or another 4xx also: Wait a minute before you try again. | Try again; link "Open the link" (new tab); Start a new transfer (quiet) |

Dialog of "Start a new transfer" (`ConfirmDialog`): "Start a new transfer? The last one may already be sent. Its files and details are removed from this page." **Cancel** / **Start new**.

**Notices in Editing** (alert above the buttons; details are always kept):

| Cause | Text |
|---|---|
| files added (S-09) | You added files, so this transfer is no longer sent by itself. Check it and press the button again. |
| account changed (S-14) | Your account changed, so this transfer is no longer sent by itself. Check it and press the button again. |
| folder not added (S-32) | You left the page while a folder was being read, so its files were not added. Add the folder again, then press the button. |
| signed out (S-16) | You were signed out. Sign in again to keep this transfer in My files, or send it without an account. |
| active limit (409) | today's `ActiveTransfersLimit` with its Upgrade link |
| storage limit (507) | This transfer does not fit in your storage. Delete a transfer in My files or upgrade, then press the button again. |
| rate limit (S-18, S-26) | Too many tries. Wait a minute, then press the button again. |
| files not accepted (S-19, S-25) | The uploaded files could not be used. Upload them again. + **Upload again** |
| link not made (S-20, S-21) | The files are uploaded, but your link is not ready. Try again. If this keeps failing, upload the files again. + **Upload again** |
| schedule not allowed (403, or the plan read says so) | Your plan does not include scheduled emails. Choose to send now, then press the button again. |
| plan not checked (S-01, the read failed or still runs) | We could not check if your plan includes scheduled emails. Press the button again, or choose to send now. |
| details refused (400) | The server did not accept the details. Check the number of recipients and press the button again. (focus: recipients) |
| schedule window (S-13, S-24) | today's field error; focus: the time field |
| not available (404) | This upload belongs to another account. Sign in to that account, or upload the files again. + **Upload again** |
| too large (422) | These files are over the {{limit}} limit of your plan. Upload again to change the files. + **Upload again** |

Every new text goes into all 8 locale files (en, de, es, fr, it, nl, pt, tr), counts with the existing `_one` / `_other` pattern. No text claims more than is known: "sent" appears only after a 2xx.

**Differences from the mockup** (`Upload.dc.html`)

| Mockup | Here | Why |
|---|---|---|
| main button disabled during the upload | enabled | AC-064-5.2: Send can be pressed early; EC-064-2.2 |
| "Get a link without emailing" goes straight to the link page | waits for the upload | there is no link before the files are there |
| no waiting, failure or unknown state drawn | panel and notices above | needed by AC-064-5.2, AC-064-5.3, EC-064-5.1, EC-064-5.2 |
| no "Your email" field | kept | decided in T-064-02-01 (D7) |
| "If you send today, the link closes on 6 December." | lead line + `DayStrip` text | one component writes all close dates (US-061-04) |
| failed row has only Retry | Retry and Remove | AC-064-5.3 |

**Focus and announcements.** Focus moves only when the focused element disappears, after a press, or when the page changes its main content; it never falls to `body`. The live region of EC-064-1.2 (0, 25, 50, 75, 100 %) and the failure announcements stay as they are; the visible progress line gets no live role.

| Transition | Focus | Announced |
|---|---|---|
| U-01 | the new h1 (`tabIndex -1`) | throttle starts |
| U-05 | stays on Add more files | - |
| U-06, U-07 | stays; Try again hands over to the h1 when it disappears | cause is an alert |
| U-09, U-11, U-18, U-19 | stays | "Your files are uploaded" / failure text of today |
| U-12, U-13 | the Remove button of that row (Retry disappears); in Waiting the panel heading | - |
| U-14 | next Remove, else the main button | - |
| U-15, S-08 | Choose files | - |
| U-16 | h1 | - |
| S-01, S-02, S-24 with a field | the field, or the limit message; without permission or window the When choice | linked error |
| S-03 to S-06, S-22 | panel heading | heading, then text, read by the focus |
| S-07 | h2 "Who is it for?" | - |
| S-09, S-13 to S-16, S-32, S-18 to S-21, S-24 to S-26 | the main button (S-13: the time field) if focus was in the panel or on `body`, else stays | notice is an alert |
| S-10 | stays | alert text |
| S-11 with Remove | next failed row, else panel heading | - |
| S-12, S-17 | panel heading if its button had focus, else stays | "Finishing your transfer" (polite) |
| S-23 | Copy, as today; its section carries the outcome as name | by the focus |
| S-27 / S-28 | Try again / panel heading | alert / - |
| S-29 with Send again, S-30 | Choose files | - |
| S-31 | the page that opens; Stay gives focus back to where it was | - |
| back on `/` from another page | h1 of the current state | - |

### 5.5 Leave warning (EC-064-5.3)

The app has no router: `App.tsx` reads the path, and pages change it with `pushState` plus a `popstate` event. Nothing can be blocked there, but nothing has to be lost either.

| Id | Case | Rule |
|---|---|---|
| L-1 | close, reload, another site, or any link that loads a new document | `beforeunload` warning while the landing has a file and S is not Sent, and always in Finalizing, Sending and Unconfirmed. Not in Empty or Sent, and not for files of the contributor page. The browser writes the text; it shows it only after the user has clicked or typed in the page, and phones may skip it. The listener exists only while it is needed |
| L-2 | another page of ProtoDrop (top bar, Back, Forward) | no question: the upload, the details and an early Send go on, and coming back shows the current state (choice 5, owner approval pending). If something fails meanwhile the sender sees it on return |
| L-3 | Back or Forward to a contributor page (`/collect/...`) | that page empties the shared upload store on mount (`CollectPage.tsx:59`), so here files would be lost. When L-1 would warn, `App`'s `popstate` handler puts the path of the page that is shown back (`/`, or for example `/files`), leaves that page in place, and asks with the existing `ConfirmDialog`. Editing, Waiting: "Leave this transfer? The upload stops and your files and details are lost." Finalizing, Sending, Unconfirmed: "Leave this transfer? It may still be sent, but you will not see the result here." **Stay** / **Leave** (S-31) |
| L-4 | plan and sign-in links inside the flow (`ScheduleControl`, `ActiveTransfersLimit`) | today they load a new document and would stop the upload. A plain click now navigates in the app; other clicks stay native (`isPlainLeftClick`) |
| L-5 | a folder is still being read when the page is left | its files are not added, as today. An early Send is turned off and the notice says so on return (S-32). L-1 covers the files already staged |

### 5.6 Idempotency (EC-064-5.1)

| Call | Key | New key when | A repeat does |
|---|---|---|---|
| draft | none | - | makes another empty draft; harmless |
| finalize | `finalize-{draftId}` | never for a draft; "Upload again" has a new draft | replays the stored 2xx for 24 h. Errors are not stored, so the request really runs again |
| send | random UUID, kept in the flow with its body and transfer id | the body or the transfer differs from the last attempt. Today: every press | same key and body: replay of the stored 2xx |

**Unknown outcome.** Finalize: the request was lost, a 2xx could not be read, or a 5xx/408 came without a Problem body (a gateway spoke for the API). A 5xx with a Problem body means nothing was stored, but only while no earlier attempt with this key is unknown: the repeat of a committed finalize can fail on the primary key and also answer such a 5xx. Send: the same, plus **every** 5xx, because the handler saves the transfer before it publishes the event (`SendTransferHandler.cs:185`, `:188`). **Unknown ends only with a usable 2xx**, or when the sender chooses Upload again (finalize) or Start a new transfer (send); a 429, a limit or a session answer on a repeat does not end it. In both cases the same request can be repeated, and what could change its body is locked: the files (S-21), or everything (S-27).

Double press: the reducer moves to Waiting, Finalizing or Sending in the same tick, so the second press is ignored. Two finalize or send requests of one flow never run at the same time, except when a lost request still runs on the server: see #863.

### 5.7 Server impact

| Question | Answer |
|---|---|
| Server change | **one, only with choice 2 A** (owner approval pending): request field `draftId` (optional string) on `POST /api/v1/transfers/draft`. With it the API mints URLs for the listed files in that draft and answers as today with the same `draftId`. New file ids always, so nothing existing can be overwritten or read. No `upload_started` event for such a call. An unreadable value is 400 `VALIDATION`. Read it as text and parse it: the wire form has no dashes and the JSON reader does not accept that form for a GUID |
| Limits with choice 2 A | per file and for the listed files at mint; the whole transfer in the browser and at send (`SendTransferHandler.cs:81`) |
| Schema, package, environment variable, limit value, Problem code, telemetry name | no |
| New public response field | no |
| Lifetime of upload URLs (2 h) | unchanged |
| Rate limit | Front Door allows 10 calls a minute per address to paths with `/transfers/draft` (`infra/bicep/modules/frontdoor.bicep`), finalize included. U-05 and U-13 put all waiting rows into one call, one call at a time; a block has no Problem body (S-18, U-06) |
| `upload_started` count | goes up, because an upload now starts before Send (choice 1). The "upload success" alert compares it with `upload_completed` (`docs/alerts/README.md`), in the same 15 minutes and fires below 99 %. Every upload that is left, or sent later than that, would raise this P1 alert: its rule must change before #794 goes live |
| Copy of large files: **existing problem, not part of #794** | finalize copies with `SyncCopyFromUriAsync` (`AzureBlobStore.CopyAsync`). Azure answers 409 when the source is over 256 MiB (Microsoft Learn, "Copy Blob From URL"); Azurite may not enforce it. Check on staging, and fix before #794 goes live: senders of large files are its users |

**#863 goes before #794.** Read in the code, not run:

| Claim | Verdict |
|---|---|
| A client that disconnects leaves no replay | true: `IdempotencyMiddleware.cs:88` saves with `RequestAborted`. For send that is the only copy: a repeat meets a transfer that is no longer a draft and gets 500 every time (`SendTransferHandler.cs:72`), although the emails went out. If the cut comes between save and publish, the link is live and **no email is ever sent** |
| No lock for two requests with one key | true: check, run, save. Two sends could both read Draft and both publish, so emails could go twice. Of two finalizes the second fails on the primary key |
| The stored finalize result can lack `linkId` | true: the handler stores `TransferId`, `LinkId` (default names, `FinalizeTransferHandler.cs:178`) in the same row that the middleware replays as it is. The client needs `id` and `linkId` |

This flow makes it worse: finalize and send now run at the end of a long upload that nobody watches, on a laptop that may sleep or lose its network. S-22, S-28 and the sentence "it is never sent twice" are only true after #863. What #794 needs from it: (a) after a committed finalize or send, the same key gives the same 2xx in the wire form, also if the client was gone; (b) a committed send always has its event; (c) a second request with a running key does not run the handler again: it waits for the first result, or gets a 5xx that the client treats as unknown, never a refusal. The text of #863 names only finalize and must be widened to send. (b) changes TA-4.1.7 (at most once) and (c) may need a schema change: both need an owner DECISION in #863.

**#862 is closed by #794, not done first.** The claim is true (`sendTransfer.ts:135` to `:137`). With an upload that starts before the form is filled in, finalize after the 2 h URL lifetime becomes normal, so the case gets more common. The damage is a full new upload and an unsent leftover transfer, not a second email. #794 removes that code: no failure drops a draft by itself, only the sender does with Upload again (S-19 to S-21). Doing #862 before would fix lines that go away.

### 5.8 Tests for #794

1. **One unit test per transition id**: `describe('T-064-05-02')`, test name `U-05 added files join, done files stay` and so on, files as named in 5.2. U tests use the real engine with a stubbed blob client; S tests call the pure reducer. `features/landing/sendFlowStore.test.ts` covers the wiring: effects in order, double press = one finalize and one send, the flow finishes while the list is unmounted; files staged on `/collect/...` cause no draft, upload or warning; scheduling: a failed read keeps mode and time, a read "not allowed" stops the press, a new mount does not read again, a press after a failed read does.

   Extra cases under their ids: U-13 with 20 expired rows = one draft request; U-06 + U-18: A uploads, B is refused, A finishes; S-21 with `transfer` unknown and a 5xx problem, 429, 409 and S-16 = still unknown; S-27 after an unknown send and 429, 409, 422 = still locked; S-09 with a folder read that ran at the press = still Waiting; S-31 in Sending = reset only after the answer.
2. **Other files**

| File | Cases |
|---|---|
| `features/sender/sendRequest.test.ts` | link only posts `emails: []` with recipients typed; same body = same key; changed body = new key; each answer -> outcome of S-23 to S-27. Re-send maps them to its texts of today: active limit, schedule window, and "Sending failed. Please try again." for all others, also 410 `FILES_GONE` |
| `features/landing/finalizeRequest.test.ts` | each answer -> outcome of S-17 to S-21; 5xx without a Problem body after the URL lifetime keeps the draft (#862) |
| `features/landing/StagingList.test.tsx` | heading, buttons and panel per state of 5.4; focus table; removing the row in flight |
| `core/upload/UploadEngine.test.ts` | abort on remove; a removed queued row is not uploaded; rows added to a running upload; one file at a time |
| `App.test.tsx` | L-1 on and off per state; L-2 keeps rows and details; L-3 dialog with both texts, Stay and Leave, and Stay from `/files` keeps `/files`; S-29 after the sent screen |
| `ScheduleControl.test.tsx`, `ActiveTransfersLimit.test.tsx` | L-4 plain and modified click; with the store prop no own plan read; without it as today |
| choice 2 A: `tests/wa.application.unit/Transfers/CreateDraftHandlerTests.cs`, cases in `tests/wa.api.integration/FinalizeEndpointTests.cs` | same draft id, new file ids, limits, no event; finalize of files from two mint calls; bad `draftId` = 400 |

3. **Acceptance criteria**

| AC / EC | Tests |
|---|---|
| AC-064-5.1 | U-09, S-07, App L-2, store scheduling cases, E2E |
| AC-064-5.2 | S-04, S-12, S-17, S-23, S-32, E2E |
| AC-064-5.3 | S-10, S-11, S-05, U-18, E2E |
| EC-064-5.1 | S-21, S-22, S-27, S-28, `sendRequest` key cases, store double press |
| EC-064-5.2 | S-18, S-24, S-25 |
| EC-064-5.3 | App L-1, L-3, S-31, S-32 |

4. **E2E** `src/wa.web/e2e/send-flow.spec.ts`: choose two files; the blob route fails for the first; the upload starts without a press; type name and note; press "Get a link without emailing"; the panel waits and the failed row is marked; no finalize request was made; open the route, press Retry; the sent screen shows; exactly one finalize and one send, and the send body holds the typed name and note. Run at 1280 px and 390 px.
5. **Existing tests whose facts change**

| File | Fact |
|---|---|
| `features/landing/StagingList.test.tsx` | the Send. button and its disabled states, the finalize-error view, paths 1 to 6 (upload starts on Send), "expired SAS: every row again", "changed selection after an unknown finalize: new draft", LinkScreen shown after finalize, EC-064-1.3 (Remove hidden on the row in flight) for the landing |
| `features/sender/LinkScreen.test.tsx` | guest and link-only cases of the landing move to the new components; link only with too many or invalid recipients no longer blocks; the key is kept for the same body. Re-send cases stay |
| `features/landing/DropZone.test.tsx`, `DropZone.drag.test.tsx`, `App.test.tsx` | drop zone while files are staged |
| `features/landing/landingMobile.test.ts` | pins the sticky `.sl-footer`, which goes |
| `e2e/staging.spec.ts` | an over-limit selection still causes no blob traffic, but the test finds it through a disabled `.sl-send`; the failed-row test clicks `.sl-send` before it arms the failure |
| `e2e/` `ariaLive`, `focusRing`, `keyboard`, `mobile`, `remote/guest-loop` specs | `.sl-send`, then "Your link is ready", then the form |

`ReSendScreen.test.tsx`, `CollectPage.test.tsx`, `submission.test.ts` and `e2e/remote/my-files.spec.ts` must pass unchanged.

6. **Docs with #794:** UI-Reference 4.1, 4.2, 5.1, 5.2; TA-7.1 steps 1, 3 and 5; TA-8.3; TA-4.2 #1 (choice 2 A); `docs/alerts/` (choice 1 A); `docs/QA-SCRIPTS.md` (step "Send. button enabled").

### 5.9 Not in this story

| Item | Note |
|---|---|
| One file that needs more than 2 h to upload | fails when its URL expires and starts again at 0, as today. Needs longer or renewable URLs: an owner decision (security) |
| Automatic retry when the connection is back | follow-up |
| Upload status in the top bar on other pages | follow-up to choice 5 |
| Going on after a reload | not possible without keeping files in the browser |
| Removing transfers that were finalized but never sent | existing gap: no job removes the row; its files go after 30 days. This flow makes them rarer (finalize only after Send) |
| Plan-based recipient limit for paid plans | open from T-064-02-01: the plan read has no `maxEmails` |
| Contributor page and re-send screen | no new behaviour; re-send gets the kept send key and the link-only fix |

## Rules

- No new npm or NuGet package. Limits and prices are never literals (golden rule 2).
- The mockup is the visual target; the specs win where they differ. Copy must be true for the person reading it.
- Definition of done per story:
  - Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
  - Test gate in docs/AGENT.md section 4 green

## User stories

| ID | Story | File |
|---|---|---|
| US-064-01 | Follow my upload and fix failures | `US-064-01-follow-my-upload-and-fix-failures.md` |
| US-064-02 | Describe my transfer clearly | `US-064-02-describe-my-transfer-clearly.md` |
| US-064-03 | Leave with a link I trust | `US-064-03-leave-with-a-link-i-trust.md` |
| US-064-04 | Send a transfer again in the same design | `US-064-04-send-a-transfer-again-in-the-same-design.md` |
| US-064-05 | Fill in details while files upload | `US-064-05-fill-in-details-while-files-upload.md` |
