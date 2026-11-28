# US-026-01 plan — Send my files to a collection without an account (F-COL-002, T-043 slice 1)

## 1. Goal

A guest on `/collect/{linkId}` stages files with the landing-page upload UX, presses **Send**, and the SPA runs draft → per-file staging SAS → finalize against two new anonymous endpoints (28/29). Finalize copies the blobs into the new `collections` container, creates one `CollectionEntry` (Status=Received) plus its `FileItem`s/`BlobRef`s (FileItem generalized: `TransferId` XOR `CollectionEntryId`), emits collection.entry.created, and the page shows "Your files are in." + "{CollectorName} has been notified." with **Send something else** / **Done**.
**Exit check:** the new `CollectionSubmissionEndpointTests` integration facts (AC-026-1 entry + files, AC-026-2 two entries, AC-026-3 over-limit draft 422, AC-026-5 PastDue accepted, EC-026-4 draft-only leaves no row, `Schema_FileItemParentCheck`), the new handler unit tests, the vitest cases in `submission.test.ts` / `CollectPage.test.tsx` green, plus the full AGENT.md §4 gate (integration project filtered to FullyQualifiedName~Collection per task; full suite at feature end).

## 2. Design & Decisions

No DECISION is needed — every item the orchestrator flagged is either pinned by the spec or kept out of scope:

| Flagged item | Resolution | Source |
|---|---|---|
| FileItem generalization shape | **Pinned:** nullable `CollectionEntryId` on `FileItem`, XOR with `TransferId`, migration + ADR note | FR-026-6, F-COL-002 technical notes |
| CollectionEntry columns | **Pinned:** `Id, CollectionId, SenderName?, SenderEmail?, SizeBytes, FileCount, Status (Received/Accepted/Declined/Done), CreatedAtUtc, DoneAtUtc?` | FR-026-6 |
| Collector notification email | **Event only here.** collection.entry.created is published; the `collection_new_submission` template + fan-out is T-046's row (`docs/Milestone-Backlog.md:104`). f-email ignores unknown types (`src/wa.workers/EmailEnvelopeDispatcher.cs:57-66` `_ => null`) | Backlog T-046, FR-026-5 "F-COL-005 pipeline" |
| PastDue-in-grace, DUE_GRACE_DAYS | **No constant needed.** Accept while `Status` is Open or PastDue; only `Closed` refuses. The grace window is enforced by T-045's timer moving PastDue → Closed | AC-026-5, F-COL-004 / T-045 |
| COLLECTION_MAX_ENTRIES (200, proposed) | **Not implemented** — not in FR-026-*, no AC; adding a cap is a limit decision → Open Questions | AGENT.md §7 |
| Anonymous-upload abuse / rate limit | **Same posture as transfer draft 1** (anonymous, no rate rule — only `*:/api/v1/auth/*` is limited, `src/wa.api/ApiServices.cs:124`). No new security control; risk recorded | TA-9.5 |
| Contributor confirmation email (AC-026-4) | T-046 (F-COL-005) — not US-026-01 | Backlog T-046 |

**Server shape (TA-2.3 onion, TA-4.2a one request per endpoint).**
- Domain: new `CollectionEntry` (+ `CollectionEntryStatus` byte constants, the `CollectionStatus` precedent `src/wa.domain/CollectionStatus.cs`). `FileItem.TransferId` becomes `Guid?`, new `Guid? CollectionEntryId`, plus `bool HasSingleParent` (the XOR rule, unit-tested; the spec test plan asks for "FileItem XOR validation"). `LinkId.IsWellFormed(string?)` moves the private check out of `GetPublicCollectionHandler` (`src/wa.application/UseCases/Collections/GetPublicCollectionHandler.cs:27-33`) so three handlers share it.
- Application (`UseCases/Collections/`): `CreateSubmissionDraftCommand`/`Handler` (endpoint 28) and `FinalizeSubmissionCommand`/`Handler` (endpoint 29). New port `ISubmissionStore` (separate from `ICollectionStore` so the three hand-rolled `ICollectionStore` stubs in tests stay untouched) and `IOwnerPlanLimits` (+ `OwnerPlanLimits` impl = `IUserPlanStore.GetPlanCodeAsync(owner) ?? GuestPlanCode` → `ILimitsProvider.Resolve`, the same two calls `PlanContextAccessor.ResolveAsync` makes, `src/wa.application/Limits/PlanContextAccessor.cs:46-56`). Limit = **owner's** plan, never the session's (FR-026-4): the guest has no plan context worth reading.
- Size rule: new internal `SubmissionSize.Violation(sizes, limits)` returns a `TransferSizeExceededException` (reused — same 422 `TRANSFER_SIZE_EXCEEDED` wording as transfers, `src/wa.application/UseCases/Transfers/TransferSizeExceededException.cs`) or null; strict `>` like `CreateDraftHandler.cs:37-44`. Called at draft **and again at finalize** (the draft is stateless — no row — so finalize re-checks the declared sizes after the ±0 blob-size check). `CreateDraftHandler` is not touched.
- Draft is stateless like transfer draft 1: mints one staging `cwr` SAS per file via `IBlobSasMinter.MintDraftUpload` (TA-3.6, 2 h → `ExpiresInSec = 7200`, reusing `CreateDraftResult`/`DraftFile` so `UploadEngine.start(draft)` takes the response unchanged). Staging path `staging/{draftId}/f/{fileId}` keeps the 24 h lifecycle → **EC-026-4 / FR-026-7 for free**: no entry row exists until finalize.
- Finalize order (mirrors `FinalizeTransferHandler.cs:100-185`): link well-formed + target found (else null → 404) → zero files while `RequireFiles` → 400 field `files` → sender fields normalized (trim; empty → null; email lowercased; > `CollectionEntry.SenderNameMaxLength` 100 / `SenderEmailMaxLength` 320 → 400 field) → owner-limit re-check → server-side `CopyAsync` staging → `collections/{cid}/entries/{eid}/files/{fileId}` + `GetSizeAsync` ±0 → one transaction (entry + BlobRefs RefCount=1 + FileItems with `Id = draft fileId`, `TransferId = null`) → publish event → telemetry. Column widths 100/320 copy `Transfer.SenderName`/`SenderEmail` (TA-3.2); they are schema widths, not Limits Registry values.
- **EC-026-2:** `Status == Closed` at finalize → entry is still created, with `Status = Declined` (documented race). No reason column exists in FR-026-6; "closed" is derivable from the collection. Draft on a `Closed` collection is refused: `CollectionClosedException` → **403 FORBIDDEN** "This collection is closed." (closed code list unchanged, TA-4.1.3).
- Idempotency: `IdempotencyMiddleware.IsProtectedPath` (`src/wa.api/Middleware/IdempotencyMiddleware.cs:101-111`) gains the submission-finalize path; the client sends `Idempotency-Key: submission-{draftId}` (EC-002-1 precedent `finalize.ts:44-46`). No handler-level key row (the middleware is generic).
- Event (TA-5.3 extension, 15th member): `EventType.CollectionEntryCreated` wire collection.entry.created, partition = entryId, payload exactly `{ collectionId, entryId, senderEmail, sizeBytes, fileCount }` — `senderEmail` is an R8-allowed key (`scripts/check-telemetry-pii.mjs:81`); **no sender name in the payload**.
- Telemetry (TA-10.2 extension): `collection_submitted` via a new reporter method with `sizeBytes`, `durationMs` (blob-copy stopwatch, as `upload_completed`), `retries`. **`collectionId` is left out**: it is not in the PII guard's SERVER_PROPS (`scripts/check-telemetry-pii.mjs:73`) and widening that set is a reviewed PII-shaped change → Open Questions.
- Blob layout (TA-3.5 addition, spec-pinned): new container `collections` (`BlobPaths.CollectionsContainer`, `BlobPaths.CollectionEntryFile`). **No lifecycle rule** (avatars precedent): the 30-day `transfers` safety net must not delete collection files, and a collections retention rule would be a new decision. Bootstrap + the `infra/bicep/modules/storage.bicep` container list get the name.
- Public GET 27 gains `limits: { maxTransferSize, maxSingleFile }` of the owner's plan — the client pre-check needs it (AC-026-3 "before upload starts") and the guest has no other source. Exposes the owner's plan size, not PII.
- `collectorName` = owner `AppUser.DisplayName`, returned **only** in the finalize 201 (only someone who just submitted sees it; spec text "{CollectorName} has been notified.").
- FileItem blast radius: every LINQ `ids.Contains(f.TransferId)` no longer compiles. Recipe (EF-translatable, no CS8629): `f.TransferId != null && ids.Contains(f.TransferId.Value)`. Equality filters `f.TransferId == id` compile unchanged. `UQ_FileItem_T_B` gets an explicit filter `[TransferId] IS NOT NULL`. CHECK constraint must be real T-SQL (the spec's `(a IS NULL) <> (b IS NULL)` is pseudo-SQL): `([TransferId] IS NOT NULL AND [CollectionEntryId] IS NULL) OR ([TransferId] IS NULL AND [CollectionEntryId] IS NOT NULL)`.
- Privacy: `CollectionEntry.SenderName`/`SenderEmail` carry `[Pii]`; `ErasureScope` (`src/wa.domain/Privacy/ErasureScope.cs`) gets 2 rows, disposition `Retained` ("collection entries are not purged yet; F-COL-003/005 own the entry lifecycle; scrub is a follow-up") → 17 columns.

**Web shape (TA-8.3 UploadEngine reuse, UI-Reference §4.1/§4.2).**
- `CollectPage` keeps its loading/notFound/error phases; the found phase becomes a `<form>` (native `required` on required inputs — server-side required-field validation is US-026-02) + `DropZone` (new optional `titleAs` prop so the page keeps one `<h1>`) + `StagingRows` (rows markup extracted verbatim from `StagingList.tsx:188-234`, so both surfaces stay identical) + the limit message (`checkLimits`/`limitMessage` against the **owner's** `limits` from GET 27, not `getPlanLimits()`) + Send.
- Orchestration lives in `submission.ts` (`submitToCollection`), not the component: draft → `start()` (skipped for zero files) → all rows done → finalize. Outcomes: `submitted` / `tooLarge` (422) / `closed` (403) / `notFound` / `uploadIncomplete` / `error`. No `credentials` (guest, like `publicCollection.ts:20`).
- The upload store is global: `CollectPage` calls `useUploadEngine.getState().reset()` on mount and unmount so landing files never leak in. **Send something else** = reset store + clear fields → fresh form (no reload, US-026-03 alt flow ready); **Done** → `/`.
- Dashboard half of AC-026-1 ("collector's dashboard shows my files"): the dashboard is T-044/US-027-01. Covered here at the data level (integration fact asserts the entry's FileItems + blobs at the collections path); the UI half is T-044's exit check.

**Slicing.** One plan, one `feat:` commit. Server steps 1–7 compile and test on their own; web steps 8–10 only read the new wire shapes. If the Coder's diff gets too large, split into two commits at the step 7/8 boundary — still one task.

## 3. Implementation Plan

1. **Domain** — `CollectionEntry.cs`, `CollectionEntryStatus.cs` (Received 0, Accepted 1, Declined 2, Done 3); `FileItem.cs`: `Guid? TransferId`, `Guid? CollectionEntryId`, `HasSingleParent`; `LinkId.IsWellFormed`; `EventType.CollectionEntryCreated`; `TelemetryEvents.CollectionSubmitted = "collection_submitted"` added to `Events`; `ErasureScope` +2 rows (summary "All 17").
   Tests: `tests/wa.domain.unit/Collections/CollectionEntryTests.cs` (status bytes 0..3; `HasSingleParent` true/true/false/false for T-only, CE-only, both, neither), `LinkIdTests` +`IsWellFormed` theory (reuse the 5 malformed inputs of `GetPublicCollectionHandlerTests.cs:47-52` + a valid one), `EnvelopeShapeTests` 15 members, `TelemetryEventsTests` +`collection_submitted` and 35 fields, `ErasureScopeTests` 17.
   Verify: `dotnet test tests/wa.domain.unit`.
2. **Compile-fix the FileItem blast radius** — apply the recipe at `ExpiryDeletionStore.cs:58,103`, `OverviewStore.cs:85`, `TransferStore.cs:47`, `DataExportJobStore.cs:91` (+ select `TransferId = f.TransferId!.Value` at :93 so the lookup key stays `Guid`), `AdminUserStore.cs:55` (`.Contains(f.TransferId)` inside a subquery → `f.TransferId != null && ….Contains(f.TransferId.Value)`). The build is the oracle: any further CS1503/CS8629 site gets the same recipe and is listed in the commit body.
   Verify: `dotnet build src/wa.slnx`.
3. **Persistence** — `CollectionEntryConfiguration` (table `CollectionEntry`, `PK_CollectionEntry`, `FK_CollectionEntry_Collection` NO ACTION, `SenderName NVARCHAR(100) NULL`, `SenderEmail VARCHAR(320) NULL`, `SizeBytes BIGINT`, `FileCount INT`, `Status TINYINT` comment "0 Received,1 Accepted,2 Declined,3 Done", datetime2 columns, `IX_CollectionEntry_Collection (CollectionId, CreatedAtUtc)`); `FileItemConfiguration`: `TransferId` optional, `FK_FileItem_CE` → CollectionEntry NO ACTION, `UQ_FileItem_T_B` `.HasFilter("[TransferId] IS NOT NULL")`, `IX_FileItem_CE (CollectionEntryId, SortOrder)`, check constraint `CK_FileItem_Parent` via `b.ToTable("FileItem", t => t.HasCheckConstraint(...))`.
   Migration: name AddCollectionEntry, generated with the AGENT.md §5.3 migrations-add command. **Read Up AND Down**; delete any `UpdateData` on `Plan` (stale 10 GB Pro designer — pitfalls "EF migrations"). Up must: create `CollectionEntry`, alter `FileItem.TransferId` to NULL, add `CollectionEntryId`, FK, filtered unique index, new index, check. Down reverses (Down will fail if collection FileItems exist — acceptable, note in a comment).
   `SubmissionStore` (`ISubmissionStore`): `FindTargetAsync(linkId)` → `SubmissionTarget(Collection, OwnerDisplayName)` (join AppUser, AsNoTracking); `SaveEntryAsync(entry, blobRefs, fileItems)` in one transaction (pattern `TransferStore.SaveFinalizeAsync`, `TransferStore.cs:216-242`, without the idempotency row).
   Verify: `dotnet build src/wa.slnx`.
4. **Blob** — `BlobPaths.CollectionsContainer = "collections"`, `CollectionEntryFile(collectionId, entryId, fileId)` → `collections/{collectionId:N}/entries/{entryId:N}/files/{fileId:N}`; bootstrap list (`BlobContainerBootstrap.cs:43`) + XML summary; `infra/bicep/modules/storage.bicep:47` container array + header comment (no lifecycle rule).
5. **Application** — `IOwnerPlanLimits` + `OwnerPlanLimits`; `ISubmissionStore`, `SubmissionTarget`; `SubmissionSize`; `CollectionClosedException`; `CollectionValidationException` + `ForFilesRequired()` ("files"), `ForSenderNameTooLong()` ("senderName"), `ForSenderEmailTooLong()` ("senderEmail"); `CreateSubmissionDraftRequest`, `CreateSubmissionDraftCommand(LinkId, Files)` → `CreateDraftResult?`; `FinalizeSubmissionCommand(LinkId, DraftId, SenderName, SenderEmail, Files: IReadOnlyList<FinalizeFile>)` → `FinalizeSubmissionResult?(EntryId, Status, FileCount, SizeBytes, CollectorName)`; `GetPublicCollectionHandler` takes `IOwnerPlanLimits`, result gains `MaxTransferSize`, `MaxSingleFile`; `WaTelemetryReporter.CollectionSubmitted(sizeBytes, durationMs, retries)` (template `"collection_submitted {sizeBytes} bytes in {durationMs} ms after {retries} retries"`, `UploadCompleted` precedent `WaTelemetryReporter.cs:39`).
   Tests (tests/wa.application.unit/Collections/, hand-rolled stubs, `ManualTimeProvider`):
   - `CreateSubmissionDraftHandlerTests`: owner-plan limits used — guest session irrelevant, 6 GB declared against a Pro-like stub passes, over owner max → `TransferSizeExceededException` (**AC-026-3 server**); single-file over → throws; exactly-at-limit passes; Closed → `CollectionClosedException`; PastDue → draft returned (**AC-026-5**); malformed link → null, no store call; unknown → null; one SAS per file, `ExpiresInSec == 7200`; zero files → draft with no files.
   - `FinalizeSubmissionHandlerTests`: 2 files → copy source `BlobPaths.StagingFile(draftId, fileId)`, destination `BlobPaths.CollectionEntryFile(...)`; saved entry `Status == Received`, `FileCount 2`, `SizeBytes` sum; FileItems `TransferId == null`, `CollectionEntryId == entry.Id`, `Id == draft fileId`, `HasSingleParent`; BlobRefs `RefCount 1` at the collections path (**AC-026-1**); two finalizes → two distinct entries (**AC-026-2**); size mismatch → `BlobSizeMismatchException`, nothing saved; total over owner limit → throws, nothing copied; zero files + RequireFiles → validation "files"; zero files + !RequireFiles → entry with `FileCount 0` (files-off alt flow); Closed → `Status == Declined` (**EC-026-2**); sender name trimmed / blank → null, email lowercased, 101-char name → validation; event type + payload key set exactly `collectionId, entryId, senderEmail, sizeBytes, fileCount`; result `CollectorName` = owner display name; `collection_submitted` logged once.
   - `GetPublicCollectionHandlerTests`: constructor + new fact "returns owner limits".
   - `OwnerPlanLimitsTests`: owner code resolved; missing user row → guest code.
   Verify: `dotnet test tests/wa.application.unit`.
6. **API** — `CollectionEndpoints.cs`: endpoint 28 `POST /api/v1/public/collections/{linkId}/submissions/draft` (body `CreateSubmissionDraftRequest`; null → 404 NOT_FOUND; `TransferSizeExceededException` → `BusinessException(TransferSizeExceeded)`; `CollectionClosedException` → `Forbidden`; 201 body identical to `TransferWriteEndpoints.cs:33`). Endpoint 29 `POST …/submissions/draft/{draftId}/finalize` (JsonDocument parse like `TransferWriteEndpoints.cs:40-51` plus `senderName`/`senderEmail`; `JsonException`/`KeyNotFoundException`/`FormatException`/`InvalidOperationException` from parsing → 400 VALIDATION; null → 404; maps size/closed/validation(field)/`BlobSizeMismatchException` → VALIDATION; 201 `{ entryId (n), status ("received"|"declined"), fileCount, sizeBytes, collectorName }`). Both `.RequireFeature(FeatureGates.Collect)`. GET 27 adds `limits`. `IdempotencyMiddleware.IsProtectedPath` + submission finalize. `ApiServices.cs` (next to :63): register `ISubmissionStore` → `SubmissionStore`, `IOwnerPlanLimits` → `OwnerPlanLimits` (singletons).
7. **Integration + workers tests** — `EmailAudienceClassificationTests.cs:57` add `[EventType.CollectionEntryCreated] = None` (tripwire; email ships in T-046). `CreateCollectionEndpointTests.cs:216` key set gains `"limits"` (stale fact). New `tests/wa.api.integration/CollectionSubmissionEndpointTests.cs` (Azurite + SQL per fact, gate row on before host build, Pro owner seeded, containers `staging` + `collections` created; reuse the `FinalizeAccountLimitsTests` setup + `BlobSasIntegrationTest` SAS-PUT-over-HTTP accommodation):
   `GuestSubmitsTwoFiles_EntryReceived_FilesUnderCollectionsPath` (AC-026-1), `SamePersonTwice_TwoEntries` (AC-026-2), `OverOwnerLimit_Draft422_NamesLimit_NoEntry` (AC-026-3; detail contains the formatted limit), `GuestBelowOwnerButAboveFree_DraftAccepted` (FR-026-4 owner plan), `PastDue_Accepted` (AC-026-5; set Status=1 in DB), `Closed_Draft403` , `DraftOnly_NoEntryRow` (EC-026-4), `GateOff_404FeatureDisabled`, `FinalizeReplay_SameKey_OneEntry` (idempotency), `Schema_FileItemParentCheck` (raw INSERT with both parents null fails), `PublicGet_ExposesOwnerLimits`.
   Verify: `dotnet test tests/wa.workers.unit`; integration tests filtered to FullyQualifiedName~Collection (Docker running); the AGENT.md §4 dotnet format verify.
8. **Web: shared pieces** — `StagingRows.tsx` (props `{ files, overFileIds }`, store actions read inside; markup + focus hand-off exactly as `StagingList.tsx:188-234`); `StagingList.tsx` renders `<StagingRows …/>` in place of the `<ul>`; `DropZone` optional `titleAs?: 'h1' | 'h2'` (default `'h1'`). Existing `StagingList.test.tsx` / `DropZone.test.tsx` must stay green unchanged.
9. **Web: collection submission** — `publicCollection.ts` found outcome gains `limits: PlanLimits` (from dto.limits; missing/invalid → `getPlanLimits()` fallback). `submission.ts`: DRAFT_PATH/FINALIZE_PATH builders, `buildSubmissionPayload(minted, fields)`, `submissionKey(draftId)` = `` `submission-${draftId}` ``, `submitToCollection(linkId, fields)` (re-sign upload URLs with `toBrowserBlobUrl` as `StagingList.tsx:56-61`). `SubmissionConfirmation.tsx`: single card, `<h1>` "Your files are in.", line "{collectorName} has been notified.", ghost **Send something else**, primary **Done**. `CollectPage.tsx`: controlled name/email inputs (keep ids `cp-name`/`cp-email`), `<DropZone titleAs="h2" />`, `<StagingRows>` when files exist, owner-limit message, Send (`btn-primary sl-send cp-submit`, disabled while sending or a limit message stands; `type="submit"` so native `required` blocks empty required fields), inline closed/error line, confirmation phase; store reset on mount/unmount; focus moves to the confirmation heading.
   i18n (all 8 locale files, key-parity test `core/i18n/init.test.ts:52-55`): collect.guest.send "Send", collect.guest.closed "This collection is closed.", collect.guest.sendFailed "Something went wrong. Try again.", collect.confirm.title "Your files are in.", collect.confirm.notified "{{collectorName}} has been notified.", collect.confirm.sendAnother "Send something else", collect.confirm.done "Done". No exclamation marks.
   CSS: `.cp-submit`, `.cp-confirm*` in `src/wa.web/src/index.css` next to `.cp*` (`src/wa.web/src/index.css:1283`) using existing tokens only.
10. **Web tests** — `submission.test.ts`: payload shape; key format; 422 → `tooLarge`, 403 → `closed`, 404 → `notFound`; zero files skips `start()` and still finalizes; finalize carries `Idempotency-Key`, no `credentials`. `publicCollection.test.ts`: limits read + fallback. `CollectPage.test.tsx`: a staged file over the owner limit shows the limit message and disables Send (**AC-026-3 client**); successful submit renders "Your files are in." and "Ana has been notified." (**US-026-01 AC 2**); Send something else → empty form; Done → `/`. Existing CollectPage facts must still pass (extend the fetch stub for the new URLs).
    Verify: `cd src/wa.web && npm run lint && npm run test:run && npm run build`; repo root `node scripts/check-theme-tokens.mjs`, `node scripts/check-contrast.mjs`, `node scripts/check-telemetry-pii.mjs && node scripts/check-telemetry-pii.mjs selftest`.

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `src/wa.domain/CollectionEntry.cs` | CREATE | Entity per FR-026-6, `[Pii]` SenderName/SenderEmail, `SenderNameMaxLength = 100`, `SenderEmailMaxLength = 320` |
| `src/wa.domain/CollectionEntryStatus.cs` | CREATE | Byte constants Received 0 / Accepted 1 / Declined 2 / Done 3 |
| `src/wa.domain/FileItem.cs` | MODIFY | `Guid? TransferId`, `Guid? CollectionEntryId`, `HasSingleParent`; summary "transfer or collection entry" |
| `src/wa.domain/ValueObjects/LinkId.cs` | MODIFY | `public static bool IsWellFormed(string? value)` |
| `src/wa.domain/EventType.cs` | MODIFY | 15th member `CollectionEntryCreated` = collection.entry.created |
| `src/wa.domain/Telemetry/TelemetryEvents.cs` | MODIFY | `CollectionSubmitted`, append to `Events` |
| `src/wa.domain/Privacy/ErasureScope.cs` | MODIFY | +2 CollectionEntry rows (Retained), "All 17" |
| `src/wa.application/Blob/BlobPaths.cs` | MODIFY | `CollectionsContainer`, `CollectionEntryFile(...)` |
| `src/wa.application/Telemetry/WaTelemetryReporter.cs` | MODIFY | `CollectionSubmitted(long sizeBytes, long durationMs, int retries)` |
| `src/wa.application/UseCases/Collections/Interfaces/ISubmissionStore.cs` | CREATE | `FindTargetAsync`, `SaveEntryAsync` |
| `src/wa.application/UseCases/Collections/Interfaces/IOwnerPlanLimits.cs` | CREATE | `Task<LimitsRecord> ForOwnerAsync(Guid ownerAppUserId, CancellationToken ct)` |
| `src/wa.application/UseCases/Collections/OwnerPlanLimits.cs` | CREATE | `IUserPlanStore` + `ILimitsProvider` impl |
| `src/wa.application/UseCases/Collections/SubmissionTarget.cs` | CREATE | `record SubmissionTarget(Collection Collection, string OwnerDisplayName)` |
| `src/wa.application/UseCases/Collections/SubmissionSize.cs` | CREATE | internal static `Violation(IReadOnlyList<long> sizes, LimitsRecord limits)` |
| `src/wa.application/UseCases/Collections/CollectionClosedException.cs` | CREATE | "This collection is closed." |
| `src/wa.application/UseCases/Collections/CollectionValidationException.cs` | MODIFY | `ForFilesRequired`, `ForSenderNameTooLong`, `ForSenderEmailTooLong`; Field doc lists new fields |
| `src/wa.application/UseCases/Collections/CreateSubmissionDraftRequest.cs` | CREATE | Body DTO `{ List<CreateDraftFile>? Files }` |
| `src/wa.application/UseCases/Collections/CreateSubmissionDraftCommand.cs` | CREATE | `(string LinkId, IReadOnlyList<CreateDraftFile> Files) : IRequest<CreateDraftResult?>` |
| `src/wa.application/UseCases/Collections/CreateSubmissionDraftHandler.cs` | CREATE | Endpoint 28 logic |
| `src/wa.application/UseCases/Collections/FinalizeSubmissionCommand.cs` | CREATE | Endpoint 29 request |
| `src/wa.application/UseCases/Collections/FinalizeSubmissionResult.cs` | CREATE | `(Guid EntryId, byte Status, int FileCount, long SizeBytes, string CollectorName)` |
| `src/wa.application/UseCases/Collections/FinalizeSubmissionHandler.cs` | CREATE | Endpoint 29 logic (copy, tx save, event, telemetry) |
| `src/wa.application/UseCases/Collections/GetPublicCollectionHandler.cs` | MODIFY | Inject `IOwnerPlanLimits`, use `LinkId.IsWellFormed`, fill limits |
| `src/wa.application/UseCases/Collections/GetPublicCollectionResult.cs` | MODIFY | + `long MaxTransferSize, long MaxSingleFile` |
| `src/wa.infrastructure/Persistence/EntityConfigurations/CollectionEntryConfiguration.cs` | CREATE | Table mapping per step 3 |
| `src/wa.infrastructure/Persistence/EntityConfigurations/FileItemConfiguration.cs` | MODIFY | Optional TransferId, CE FK/index, filtered UQ, CK_FileItem_Parent |
| `src/wa.infrastructure/Persistence/SubmissionStore.cs` | CREATE | `ISubmissionStore` over `IDbContextFactory<WaDbContext>` |
| `src/wa.infrastructure/Persistence/Migrations/20261128160000_AddCollectionEntry.cs` | CREATE | Generated (timestamp is whatever `dotnet ef` emits) + Designer + snapshot update; strip Plan UpdateData |
| `src/wa.infrastructure/Persistence/ExpiryDeletionStore.cs` | MODIFY | Nullable recipe at :58, :103 |
| `src/wa.infrastructure/Persistence/OverviewStore.cs` | MODIFY | Recipe at :85 |
| `src/wa.infrastructure/Persistence/TransferStore.cs` | MODIFY | Recipe at :47 |
| `src/wa.infrastructure/Persistence/DataExportJobStore.cs` | MODIFY | Recipe at :91, `.Value` select at :93 |
| `src/wa.infrastructure/Persistence/AdminUserStore.cs` | MODIFY | Recipe at :55 |
| `src/wa.infrastructure/Blob/BlobContainerBootstrap.cs` | MODIFY | Add `BlobPaths.CollectionsContainer` to :43 list + summary |
| `infra/bicep/modules/storage.bicep` | MODIFY | `'collections'` in the :47 container array; header comment (no lifecycle rule) |
| `src/wa.api/Endpoints/CollectionEndpoints.cs` | MODIFY | Endpoints 28/29, GET 27 `limits` |
| `src/wa.api/Middleware/IdempotencyMiddleware.cs` | MODIFY | Protect submission finalize path |
| `src/wa.api/ApiServices.cs` | MODIFY | Register `ISubmissionStore`, `IOwnerPlanLimits` |
| `tests/wa.domain.unit/Collections/CollectionEntryTests.cs` | CREATE | Status bytes + `HasSingleParent` |
| `tests/wa.domain.unit/ValueObjects/LinkIdTests.cs` | MODIFY | `IsWellFormed` theory |
| `tests/wa.domain.unit/Events/EnvelopeShapeTests.cs` | MODIFY | 15th member |
| `tests/wa.domain.unit/Telemetry/TelemetryEventsTests.cs` | MODIFY | `collection_submitted`, 35 |
| `tests/wa.application.unit/Privacy/ErasureScopeTests.cs` | MODIFY | 17 columns |
| `tests/wa.application.unit/Collections/CreateSubmissionDraftHandlerTests.cs` | CREATE | Step 5 facts |
| `tests/wa.application.unit/Collections/FinalizeSubmissionHandlerTests.cs` | CREATE | Step 5 facts |
| `tests/wa.application.unit/Collections/OwnerPlanLimitsTests.cs` | CREATE | Owner code / missing user |
| `tests/wa.application.unit/Collections/GetPublicCollectionHandlerTests.cs` | MODIFY | New ctor arg + limits fact |
| `tests/wa.workers.unit/Email/EmailAudienceClassificationTests.cs` | MODIFY | `CollectionEntryCreated = None` |
| `tests/wa.api.integration/CreateCollectionEndpointTests.cs` | MODIFY | Public GET key set + `limits` |
| `tests/wa.api.integration/CollectionSubmissionEndpointTests.cs` | CREATE | Step 7 facts |
| `src/wa.web/src/features/landing/StagingRows.tsx` | CREATE | Extracted rows |
| `src/wa.web/src/features/landing/StagingList.tsx` | MODIFY | Use `StagingRows` |
| `src/wa.web/src/features/landing/DropZone.tsx` | MODIFY | Optional `titleAs` |
| `src/wa.web/src/features/collections/publicCollection.ts` | MODIFY | `limits` in found outcome |
| `src/wa.web/src/features/collections/publicCollection.test.ts` | MODIFY | Limits + fallback |
| `src/wa.web/src/features/collections/submission.ts` | CREATE | Wire + orchestration |
| `src/wa.web/src/features/collections/submission.test.ts` | CREATE | Step 10 |
| `src/wa.web/src/features/collections/SubmissionConfirmation.tsx` | CREATE | Confirmation card |
| `src/wa.web/src/features/collections/CollectPage.tsx` | MODIFY | Form + upload + confirmation |
| `src/wa.web/src/features/collections/CollectPage.test.tsx` | MODIFY | Step 10 facts |
| `src/wa.web/src/index.css` | MODIFY | `.cp-submit`, `.cp-confirm*` |
| `src/wa.web/src/core/i18n/locales/en.json` | MODIFY | 7 keys (step 9) |
| `src/wa.web/src/core/i18n/locales/de.json` | MODIFY | Same 7 keys, translated |
| `src/wa.web/src/core/i18n/locales/es.json` | MODIFY | Same |
| `src/wa.web/src/core/i18n/locales/fr.json` | MODIFY | Same |
| `src/wa.web/src/core/i18n/locales/it.json` | MODIFY | Same |
| `src/wa.web/src/core/i18n/locales/nl.json` | MODIFY | Same |
| `src/wa.web/src/core/i18n/locales/pt.json` | MODIFY | Same |
| `src/wa.web/src/core/i18n/locales/tr.json` | MODIFY | Same |

**Existing code the Coder changes (discovery result).**

`src/wa.domain/FileItem.cs:9-13` — becomes nullable; the XOR helper sits next to it:
```csharp
    /// <summary>The transfer the file belongs to.</summary>
    public Guid TransferId { get; set; }
    /// <summary>The ref-counted blob holding the bytes; several files can share one blob.</summary>
    public Guid BlobRefId { get; set; }
```

`src/wa.infrastructure/Persistence/EntityConfigurations/FileItemConfiguration.cs:17-39` — FK `FK_FileItem_T` stays (now optional); `UQ_FileItem_T_B` at :33 gets `.HasFilter("[TransferId] IS NOT NULL")`; add the CE FK, `IX_FileItem_CE`, and the check constraint. The automatic FK index is suppressed globally (comment at :29-30), so `IX_FileItem_CE` must be declared explicitly.

Blast-radius sites (shape before the fix):
```csharp
// ExpiryDeletionStore.cs:58 and :103
.Where(f => transferIds.Contains(f.TransferId))
// OverviewStore.cs:85 / TransferStore.cs:47
.Where(f => activeIds.Contains(f.TransferId))
// DataExportJobStore.cs:91-93, lookup at :103
.Where(f => ids.Contains(f.TransferId))
.Select(f => new { f.TransferId, f.OriginalName, f.SizeBytes })
// AdminUserStore.cs:51-55 (subquery)
.Where(f => db.Set<Transfer>()....Select(t => t.Id).Contains(f.TransferId))
```

`src/wa.application/UseCases/Collections/GetPublicCollectionHandler.cs:16-33` — `Handle` + private `IsWellFormed` (moves to `LinkId.IsWellFormed`, same body over `LinkId.Length`/`LinkId.Charset`, `LinkId.cs:13-16`). The primary constructor gains `IOwnerPlanLimits limits`; limits resolve only after a row is found (no store/limits call for malformed links — existing fact `MalformedLink_ReturnsNull_WithoutStoreCall` keeps `Calls == 0`).

`src/wa.api/Endpoints/CollectionEndpoints.cs:51-65` — GET 27 anonymous body; add `limits = new { maxTransferSize = r.MaxTransferSize, maxSingleFile = r.MaxSingleFile }`. New endpoints go after it; `StatusWire` (:73-74) stays for collections; entry status wire is a separate private helper (`received`/`accepted`/`declined`/`done`).

`src/wa.api/Middleware/IdempotencyMiddleware.cs:101-111` — add before `return false;`:
`path.StartsWith("/api/v1/public/collections/", Ordinal) && path.Contains("/submissions/draft/", Ordinal) && path.EndsWith("/finalize", Ordinal)`; update the summary ("three paths").

`src/wa.domain/EventType.cs:70-74` — last member `CollectionCreated`; append the 15th with the same doc style and update the class summary count.

`src/wa.domain/Telemetry/TelemetryEvents.cs:64` (`CollectionCreated`) and the `Events` array :84-90 — append `CollectionSubmitted`.

`src/wa.application/UseCases/Transfers/FinalizeTransferHandler.cs:100-164` — the copy-then-size-check loop and the BlobRef/FileItem construction the new finalize mirrors (read-only reference; do not edit). `TransferSizeExceededException`'s constructor is `internal` — callable from the new `wa.application` code.

`src/wa.web/src/features/landing/StagingList.tsx:188-234` — the `<ul className="sl-list">…</ul>` block moves into `StagingRows`; it reads check.overFileIds, `retryFile`, `removeFile` and focuses `.sl-send` as the fallback — keep the `sl-send` class on the collect page's Send so that fallback works there too.

`src/wa.web/src/features/landing/DropZone.tsx:58` signature and `:119` `<h1 className="dz-title">` — render `titleAs` (default `'h1'`).

`src/wa.web/src/features/collections/publicCollection.ts:13-24` — found outcome + dto cast; add `limits`.

`src/wa.web/src/features/collections/CollectPage.tsx:50-76` — the found-phase card; fields become controlled; keep `cp-name`/`cp-email` ids and the Required/Optional marks (US-025-03 facts depend on them).

## 4. Open Questions / Risks

- **Storage abuse (risk, owner call later):** anyone with the link can create unlimited entries, each up to the owner's MAX_TRANSFER_SIZE, and collection bytes are not counted in the owner's storage quota (FR-007-4 sums transfers only). No entry cap (COLLECTION_MAX_ENTRIES proposed, undecided) and no rate rule. Recommend deciding a cap and/or counting entries in the quota before the feature.collect launch flip.
- **`collection_submitted` without `collectionId`:** the spec names the property, but adding it means widening the PII guard's SERVER_PROPS. Owner may approve later; the event name and the other three properties match the spec.
- **403 FORBIDDEN for "collection closed" at draft** — semantically loose (the guest is not authenticated). The alternative is a new closed-list code (architecture change). Kept FORBIDDEN; the closed banner itself is T-045.
- **"{CollectorName} has been notified."** is shown before the notification email exists (T-046). The gate stays off until the Phase 2a launch, so no real user sees it.
- **Dashboard half of AC-026-1** is proven at the data level only; the UI proof is T-044.
- **Erasure / export:** collection entries are not in account deletion or the GDPR export yet (ErasureScope `Retained` rows say so). `FileItem.OriginalName`'s `TransferHardDelete` disposition is now only true for transfer files — follow-up for F-COL-003/005.
- **Migration Down** fails once collection FileItems exist (TransferId cannot go back to NOT NULL). Acceptable for a forward-only prod; noted in the migration.
- **Docs close-out (orchestrator):** TA-3.2 DDL (CollectionEntry + FileItem), TA-3.5 `collections` row, TA-4.2 rows 28/29 + 27 `limits`, TA-5.3 row, TA-10.2 list, ADR note for the FileItem generalization in `Open-Decisions-and-Constants.md` Part 3, REPO-FACTS (endpoints 47, event + telemetry counts).
- US-026-02 slots into `FinalizeSubmissionHandler` (required name/email + "Anonymous" fallback + email format) and `CollectPage` inline validation; US-026-03 needs no server change (each finalize is a new entry) — only the "Send something else" path already built here.
