# US-027-02 plan — Download one person's files together (F-COL-003, T-044 slice 2)

## 1. Goal

The collection owner clicks a **Zip** ghost button on a dashboard row and gets one zip of exactly that entry's files, with their original names (`_1`/`_2` de-dup). The first request answers 202 while f-zip builds `collections/{cid}/entries/{eid}/all.zip`; the browser polls and then downloads it. Later requests get the cached zip at once. This runs through new endpoint 33 `GET /api/v1/collections/{id}/entries/{entryId}/download-all-url` (`GetEntryZipUrlQuery`) and a second f-zip HTTP trigger.

**Exit check:** these tests pass:
- `ZipBlobWriterTests`, `EntryZipFunctionTests` and the extended `WorkerServicesTests` (workers unit)
- `GetEntryZipUrlHandlerTests`, the extended `ZipHandOffTests` and `BlobSasMinterTest` (application unit)
- `CollectionEntryZipEndpointTests`, the new integration class, run with a FullyQualifiedName~CollectionEntryZipEndpointTests filter
- `entryZip.test.ts` and `CollectionDashboardPage.test.tsx` (vitest)

The full AGENT.md §4 gate must also pass. The integration project runs this class plus `FullyQualifiedName~Collection`, and the rest must compile.

## 2. Design & Decisions

No DECISION is needed. There is no new package, environment variable, Azure resource, schema change, limit value or ProblemCode. The blob path, the endpoint number and route, the query name, the f-zip source scope and the cap rule all come from the spec (FR-027-2, the F-COL-003 technical notes, the US-027-02 technical notes).

| Item | Resolution | Source |
|---|---|---|
| Endpoint | #33 `GET /api/v1/collections/{id}/entries/{entryId}/download-all-url`. It requires a cookie and the session user must own the collection. **200** `{ url }`: the zip exists, and `url` is a 30-min read SAS. **202** `{ pollAfterSec: 2 }`: the zip is being generated. Other answers: **422** `TRANSFER_SIZE_EXCEEDED` (over the owner plan's MAX_ZIP_SIZE), **503** `INTERNAL` (blob account down, the same shape as `PublicTransferEndpoints.cs:148`), **404** `NOT_FOUND`, **401** `UNAUTHENTICATED` (no cookie), **404** `FEATURE_DISABLED` (`.RequireFeature(FeatureGates.Collect)`). The wire shape is the same as #7 (TA-7.2 step 5) | F-COL-003 technical notes, TA-4.2 extension |
| 404 rules | Same as #30/#31. A foreign owner, an unknown collection, an unknown entry, an entry from another collection and a malformed id all give one 404 `NOT_FOUND`. **An entry with 0 files** (possible when the collection does not require files) also gives 404 `NOT_FOUND`: there is nothing to zip, and f-zip answers 404 for an empty file list too (`ZipFunction.cs:77-78`). The UI never offers Zip on such a row | TA-9.1, `CollectionEndpoints.cs:98-115` precedent |
| No plan gate | D-23 gates creation only. A downgraded owner can still zip existing entries, capped by their *current* plan | D-23 |
| Cap | Sum of the entry's `FileItem.SizeBytes` against `LimitsRecord.MaxZipSize` of the **owner's** plan. The owner's plan code comes from AppUser→Plan with no DeletedAtUtc predicate, the same rule as `UserPlanStore.cs` (EC-020-3). A null plan code resolves to `ILimitsProvider.GuestPlanCode`, as `OwnerPlanLimits.cs:34` does. The cap is checked **twice**. The API checks it first and answers 422 `TRANSFER_SIZE_EXCEEDED`, the code collections already use for owner-plan size (#28/#29), so the client never polls a zip that will never come. f-zip checks it again before streaming and answers 413, as TA-6.6 step 5 requires. (The transfer f-zip still uses the guest plan at `ZipFunction.cs:81`. That is out of scope and left unchanged) | US-027-02 edge cases, TA-6.6 #5 |
| Data port (both hosts) | A new port `ICollectionEntryZipSource.GetAsync(collectionId, entryId, ct)` returns `EntryZipSource(OwnerAppUserId, OwnerPlanCode?, Files)`. `Files` are `PublicFileItem` in `SortOrder` order. It returns null when the entry is not in that collection. The owner check is in the API handler (`OwnerAppUserId != request.OwnerId` → NotFound), because the worker has no session. One deep query serves both hosts. `ICollectionEntryStore` is **not** extended, so its two hand-rolled test stubs stay untouched | TA-2.3, golden rule 8 |
| SAS | A new narrow port `ICollectionZipSasMinter.MintCollectionEntryZip(collectionId, entryId)`, implemented by `DraftBlobSasMinter` → `BlobSasMinter`. This follows the `IExportSasMinter`/`IOrgLogoSasMinter` precedent (`DraftBlobSasMinter.cs:6`), so the `IBlobSasMinter` stubs in tests are untouched. It uses the **same values as the TA-3.6 "Recipient zip" row**: blob scope, `r`, 30 min (`RecipientTtl`), no `st`, and the same `ZipContentDisposition` (attachment;filename*=UTF-8''all.zip). FR-027-2 asks for the pattern "exactly as F-TRF-004", so no new TTL or permission is invented. That is why this is not an escalation. The filename stays all.zip: a person-named file would put PII into the signed `rscd` query (TA-9.4). Only the API mints. f-zip's response body is never read by the API (fire-and-forget, `GetDownloadAllUrlHandler.cs:93`), so the entry trigger answers a bare 200 and workers get no collections minter | TA-3.6, TA-9.4 |
| Blob path | `BlobPaths.CollectionEntryZip(cid, eid)` → `collections/{cid:N}/entries/{eid:N}/all.zip`, in the existing `collections` container. FR-027-2 names this path. A TA-3.5 row is added in the docs step. There is no lifecycle rule, the same as the entry files (TA-3.5 collections row) | TA-3.5, FR-027-2 |
| f-zip extension | A **second HTTP trigger** in the same f-zip function app: class `EntryZipFunction`, `[Function("ZipEntry")]`, POST, route `ZipHandOff.EntryRoute = "zip/collections/{collectionId}/entries/{entryId}"`. It uses the same `x-zip-sign` check, the same traceparent scope, and the same 404/413/500 behaviour and cleanup. It has 4 segments, so it cannot collide with `zip/{transferId}`, and Front Door's existing `api.{d}/zip/*` rule (TA-11.3) already covers it. It is a separate class, so `ZipFunction`'s constructor and its test fixtures do not change | TA-6.6, TA-6.2 |
| One zip engine | The streaming core moves out of `ZipFunction.Run` (`ZipFunction.cs:96-163`) into `ZipBlobWriter.WriteAsync(blobStore, zipPath, sources, logger, ct)`. That core is: temp file, ZipArchive in Create mode with `leaveOpen`, 4 MB copy buffer, `DeduplicateName` in source order, upload, temp-file delete in `finally`. Both triggers call it, so the de-dup and streaming are the same code, and the earlier untested generation path gains direct unit tests. `ZipFunction` keeps its own try/catch, telemetry, partial-blob delete and SAS. Its observable behaviour does not change | US-027-02 "same de-dup, same cap", codebase-design (one deep module, no copy) |
| Trigger from API | `GetEntryZipUrlHandler` copies the fire-and-forget `TriggerZipGeneration` of `GetDownloadAllUrlHandler.cs:103-128` with the entry URL: `Wa:ZipFunction:BaseUrl` + `Wa:Zip:SignKey` (existing keys) + traceparent forwarding. When BaseUrl is unset it logs and still answers 202, as transfers do. Keeping it a private copy, not a shared helper, keeps the transfer handler untouched | TA-13.1 (no new key) |
| Events / telemetry | f-zip emits `zip_generated` (`WaTelemetryReporter.ZipGenerated(sizeBytes, durationMs)`) on success and `zip_failed` on failure, the same as transfers. This is the reuse the story asks for. As for transfers, no zip.generated envelope is published: its TA-5.3 payload is `{ transferId, … }` and has no entry shape. The API mint emits **nothing**. `download_started` is the recipient metric (TA-4.2 #7), and counting collector zips in it would skew link-to-download data. There is no `DownloadEvent` row and no download cap for the owner | TA-5.3, TA-10.2 |
| Snapshot (EC-027-2) | Entries are immutable after finalize (FR-026-6), so the zip a cache hit serves always matches the entry | EC-027-2 |
| Single file (EC-027-1) | Zip is offered for **every** entry with `fileCount ≥ 1`, including a single file and a 0-byte file. This is unlike transfers, where `HasDownloadAll` requires 2 files (`GetPublicTransferHandler.cs:107`) | EC-027-1 |
| Concurrent polls | Every 202 poll re-posts the trigger, the same as transfers. f-zip's exists-check makes a late trigger cheap. A race between two generations writes the same bytes, and the last upload wins. This is parity with F-TRF-004 and is listed as a risk, not fixed here | TA-6.6 #2 |
| UI | A **Zip** ghost button (`au-ghost-btn cd-zip`, 44 px from `au-ghost-btn`) is the last button in the Actions cell, shown when `fileCount > 0`. Its `aria-label` is "Zip: submission from {name}". It deliberately does **not** carry `.cd-action`: the US-027-03 focus rule and tests key on `.cd-action` (`CollectionDashboardPage.tsx:96`). One zip runs at a time. While it runs, every Zip button is disabled (UI-Reference §4.5 disabled pattern: opacity 0.55, no pointer-events trick). The active one shows a `cd-spinner` + "Preparing zip…" and has `aria-busy`, and the polite `.cd-loading` region announces it once. Outcomes: **ready** → window.location.href = await toBrowserBlobUrl(url, AZURITE_LOOPBACK_ORIGIN) (the same navigation as `RecipientStore.ts:378-380`). **422** → `role="alert"` "This submission is too large to download as one zip." **Other failure or 3-min ceiling** → alert "Couldn't prepare the zip. Try again." Unmount aborts the in-flight fetch and the poll timer | US-027-02 UI notes, UI-Reference §4.5/§4.7 |
| Poll timings | Client: 2 s fallback interval, 180 s ceiling from the first 202, 30 s per-request timeout. These are the same UX timings as `RecipientStore.ts:38-42` ("UX timing, not a plan limit"). Server: `PollAfterSec = 2`, the same as `GetDownloadAllUrlHandler.cs:95` (TA-7.2 step 5) | TA-7.2 |

**Wire shape (endpoint 33).**
```
GET /api/v1/collections/{id}/entries/{entryId}/download-all-url      (cookie)
200 { "url": "<30-min read SAS, attachment all.zip>" }
202 { "pollAfterSec": 2 }
422 TRANSFER_SIZE_EXCEEDED · 503 INTERNAL · 404 NOT_FOUND (foreign/unknown/malformed/cross-collection/0 files)
404 FEATURE_DISABLED · 401 UNAUTHENTICATED
f-zip: POST api/zip/collections/{collectionId:n}/entries/{entryId:n}  x-zip-sign → 200 (no body) | 401 | 404 | 413 | 500
```

## 3. Implementation Plan

1. **Application contracts.** Each new file holds one type and has full XML docs.
   - `src/wa.application/Blob/BlobPaths.cs`: add `CollectionEntryZip(Guid collectionId, Guid entryId) => $"collections/{collectionId:N}/entries/{entryId:N}/all.zip"`, placed after `CollectionEntryFile`. Its doc cites the TA-3.5 collections row and US-027-02.
   - `src/wa.application/UseCases/Transfers/ZipHandOff.cs`:
     - Add `public const string EntryRoute = "zip/collections/{collectionId}/entries/{entryId}";`.
     - Add `BuildEntryTriggerUrl(string baseUrl, Guid collectionId, Guid entryId)`, which replaces both placeholders with `n`-form ids and uses the same `TrimEnd('/')` + `RoutePrefix` rule.
     - Update the class summary to say it also covers the entry trigger.
   - New `src/wa.application/Ports/ICollectionZipSasMinter.cs`: `Uri MintCollectionEntryZip(Guid collectionId, Guid entryId);`. Its doc says TA-3.6: blob, `r`, 30 min, attachment all.zip.
   - New `src/wa.application/UseCases/Collections/EntryZipSource.cs`: `public sealed record EntryZipSource(Guid OwnerAppUserId, string? OwnerPlanCode, IReadOnlyList<PublicFileItem> Files);`. It needs `using wa.application.UseCases.Transfers;`.
   - New `src/wa.application/UseCases/Collections/Interfaces/ICollectionEntryZipSource.cs`: `Task<EntryZipSource?> GetAsync(Guid collectionId, Guid entryId, CancellationToken ct);`. The doc says: null when the entry is not in that collection; files in SortOrder; no owner check, the caller decides.
   - New `GetEntryZipUrlQuery.cs`: `record GetEntryZipUrlQuery(Guid OwnerId, Guid CollectionId, Guid EntryId) : IRequest<EntryZipResult>`.
   - New `EntryZipState.cs`: `enum EntryZipState { Ok, Generating, NotFound, TooLarge, StorageUnavailable }`.
   - New `EntryZipResult.cs`: `record EntryZipResult(EntryZipState State, Uri? Url = null, int? PollAfterSec = null)`.
   - New `GetEntryZipUrlHandler.cs`, a `sealed partial` class with a primary constructor over `ICollectionEntryZipSource`, `ILimitsProvider`, `IBlobStore`, `ICollectionZipSasMinter`, `IConfiguration` and `ILogger<GetEntryZipUrlHandler>`. Its `Handle`:
     1. `src = await GetAsync(...)`. Null, a foreign owner, or `Files.Count == 0` → `NotFound`.
     2. `limits = await _limits.Resolve(src.OwnerPlanCode ?? ILimitsProvider.GuestPlanCode, ct)`. If `Files.Sum(SizeBytes) > limits.MaxZipSize` → `TooLarge`.
     3. `ExistsAsync(BlobPaths.CollectionEntryZip(..))`. A 503 `RequestFailedException` → `StorageUnavailable`, using the `GetDownloadAllUrlHandler.cs:65-73` idiom.
     4. Exists → `Ok(_minter.MintCollectionEntryZip(cid, eid))`.
     5. Otherwise `_ = Task.Run(() => TriggerAsync(...), CancellationToken.None)`, then `Generating(PollAfterSec)`, where `private const int PollAfterSec = 2;`.

     `TriggerAsync` is a copy of `GetDownloadAllUrlHandler.cs:103-128` that uses `ZipHandOff.BuildEntryTriggerUrl`. It has two `[LoggerMessage]` members, `private static partial void` with named `Message =`. They log the entry id only, never names or emails (the TA-9.4 / check-telemetry-pii R7 rule).

   Tests:
   - `tests/wa.application.unit/Transfers/ZipHandOffTests.cs`:
     - `BuildEntryTriggerUrl_AppendsApiPrefixAndNFormatIds` pins `http://h:8081/api/zip/collections/{n}/entries/{n}` and trims a trailing slash.
     - `EntryRoute_IsTemplate` pins the literal.
   - `tests/wa.application.unit/BlobSasMinterTest.cs`: `CollectionEntryZip_SAS_pins_r_scope_30min_window_no_st_and_attachment_rscd`. It mirrors the RecipientZip fact at `:96-115`: path `collections/{cid:N}/entries/{eid:N}/all.zip`, `sp=r`, `se = Now+30m`, no `st`, `rscd` all.zip, and the signature recomputed.
   - New `tests/wa.application.unit/Collections/GetEntryZipUrlHandlerTests.cs`. It uses hand stubs: a source that returns a configured `EntryZipSource?`; limits that record the plan code asked for and return `new LimitsRecord { MaxZipSize = cap }`; blobs with configurable `Exists` / throw-503 and a call count; a minter that counts mints. Config is `new ConfigurationBuilder().Build()` (BaseUrl unset, so the trigger only logs) with `NullLogger`. Facts:
     - `ZipExists_ReturnsOkWithMintedUrl_ForThatEntry`: **AC part 2, cache hit**. The minter gets the exact cid/eid, and ExistsAsync gets the `BlobPaths.CollectionEntryZip` path.
     - `ZipMissing_ReturnsGenerating2_NoMint`: **AC part 1**.
     - `ForeignOwner_NotFound_NoBlobCall`.
     - `UnknownEntry_NotFound`.
     - `ZeroFiles_NotFound`.
     - `SingleFile_IsZippable`: **EC-027-1**. One file, which may be 0 bytes, gives Generating.
     - `OverOwnerPlanCap_TooLarge_NoBlobCall`, with the cap resolved for plan code `"pro"`.
     - `NullPlanCode_ResolvesGuestPlan`.
     - `AtCapExactly_IsAllowed`: sum == MaxZipSize means not TooLarge.
     - `Blob503_StorageUnavailable`.

   Verify: `dotnet test tests/wa.application.unit`.
2. **Infrastructure.**
   - `src/wa.infrastructure/Blob/BlobSasMinter.cs`: add `MintCollectionEntryZip(Guid collectionId, Guid entryId) => Mint(BlobPaths.CollectionEntryZip(collectionId, entryId), "r", _now().Add(RecipientTtl), null, ZipContentDisposition)`, placed after `MintRecipientZip`.
   - `src/wa.infrastructure/Blob/DraftBlobSasMinter.cs`: implement `ICollectionZipSasMinter` by delegating, and add it to the class's interface list.
   - New `src/wa.infrastructure/Persistence/CollectionEntryZipSource.cs`, a primary-constructor `IDbContextFactory<WaDbContext>` class with a fresh context per call (`ZipFileSource.cs` idiom). It runs three steps:
     1. The owner: `CollectionEntry` where `Id == entryId && CollectionId == collectionId`, joined to `Collection` and projected to `new { c.OwnerAppUserId }`. Null → return null.
     2. The plan code: AppUser→Plan join, the same as `UserPlanStore.GetPlanCodeAsync` (no deleted predicate).
     3. The files: `FileItem` where `CollectionEntryId == entryId`, `OrderBy(SortOrder)`, projected to `new PublicFileItem(f.Id, f.OriginalName, f.SizeBytes)`.
   - `src/wa.api/ApiServices.cs`:
     - After `:121`, add `services.AddSingleton<ICollectionZipSasMinter>(sasMinter); // US-027-02: collector entry zip SAS (TA-3.6)`.
     - After the `ICollectionEntryStore` line (`:65`), register `ICollectionEntryZipSource` → `CollectionEntryZipSource` over the factory.
   - `src/wa.workers/WorkerServices.cs`: after `:71`, register `ICollectionEntryZipSource` → `CollectionEntryZipSource`. The minter is **not** added in workers.

   Verify: `dotnet build src/wa.slnx`.
3. **Workers.**
   - New `src/wa.workers/ZipBlobSource.cs`: `public sealed record ZipBlobSource(string BlobPath, string Name);`.
   - New `src/wa.workers/ZipBlobWriter.cs`, a `public static partial class`. `WriteAsync(IBlobStore blobStore, string zipPath, IReadOnlyList<ZipBlobSource> sources, ILogger logger, CancellationToken ct)` holds the body moved from `ZipFunction.cs:98-124` plus the temp-file `finally` from `:149-163`. The ct is passed to `DownloadAsync`/`CopyToAsync`/`UploadAsync`. `LogTempFileDeleteFailed` moves here. Exceptions propagate.
   - `src/wa.workers/ZipFunction.cs`:
     - Replace `:96-163` with: stopwatch + `try { await ZipBlobWriter.WriteAsync(_blobStore, zipPath, files.Select(f => new ZipBlobSource(BlobPaths.TransferFile(id, f.FileId), f.Name)).ToList(), _logger, default); stopwatch.Stop(); _telemetry.ZipGenerated(...); return CreateSuccessResponse(req, _sasMinter.MintRecipientZip(...)); } catch (Exception ex) { the existing catch body :134-147, unchanged }`.
     - Delete the now-unused `LogTempFileDeleteFailed` (`:230-231`) and the `System.IO.Compression` using if it becomes unused (TreatWarningsAsErrors).
     - Make `VerifySignature` (`:185`) and `CreateProblemResponse` (`:196`) `internal static` so `EntryZipFunction` reuses them.
   - New `src/wa.workers/EntryZipFunction.cs`, a `partial` class with a primary constructor over `IBlobStore`, `ICollectionEntryZipSource`, `ILimitsProvider`, `WaTelemetryReporter`, `IConfiguration` and `ILogger<EntryZipFunction>`. `[Function("ZipEntry")] Run(FunctionContext context, [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = ZipHandOff.EntryRoute)] HttpRequestData req, string collectionId, string entryId)` runs, in order:
     1. The traceparent scope (a copy of `ZipFunction.cs:59-61`).
     2. The sign check through `ZipFunction.VerifySignature` → 401 `UNAUTHENTICATED`.
     3. Both ids `Guid.TryParse`, else 404.
     4. `GetAsync`: null or 0 files → 404 "Entry not found.".
     5. The owner-plan limits: a sum over the cap → 413 `TRANSFER_SIZE_EXCEEDED`.
     6. `ExistsAsync(CollectionEntryZip)` → `req.CreateResponse(HttpStatusCode.OK)`.
     7. Otherwise stopwatch + `ZipBlobWriter.WriteAsync(.. BlobPaths.CollectionEntryFile(cid, eid, f.FileId) ..)` → `ZipGenerated` → 200. On an exception: log, `zip_failed`, best-effort delete of the partial zip, 500 `INTERNAL`.

     Its own `[LoggerMessage]`s log the entry id only.

   Tests:
   - New `tests/wa.workers.unit/HttpTriggerStubs.cs`: internal `TestHttpRequest`, which takes an optional `x-zip-sign` and `traceparent`, plus `TestHttpResponse`, `TestHttpCookies` and `TestFunctionContext`. They are copied from the private nested stubs in `ZipFunctionCorrelationTests.cs:120-216` and that file is left as is.
   - New `tests/wa.workers.unit/ZipBlobWriterTests.cs` uses an in-memory `IBlobStore` (a dictionary of path → bytes that records uploads):
     - `Writes_AllSources_InOrder_WithDedupNames`: a.pdf, a.pdf, b.txt give entries a.pdf, a_1.pdf, b.txt with byte-exact content.
     - `ZeroByteFile_IsAnEmptyEntry` (EC-027-1).
     - `DownloadFailure_Propagates_NoUpload`.
   - New `tests/wa.workers.unit/EntryZipFunctionTests.cs`:
     - The route facts: the same three as `ZipFunctionRouteTests.cs:24-50`, run against `EntryZipFunction.Run` and `ZipHandOff.EntryRoute`.
     - `MissingSign_401`.
     - `MalformedIds_404`.
     - `UnknownEntry_404`.
     - `ZeroFiles_404`.
     - `OverOwnerCap_413_LimitsResolvedForOwnerPlan`.
     - `ExistingZip_200_NoUpload`: **cache hit**.
     - `ThreeFiles_UploadsZipOfExactlyThoseFiles`: **AC-027-2**. The upload path is `BlobPaths.CollectionEntryZip`, the downloads are exactly the three `CollectionEntryFile` paths, and the archive entry names equal the three original names.
     - `GenerationFailure_500_DeletesPartial`.
   - `tests/wa.workers.unit/WorkerServicesTests.cs:64`: add `Assert.NotNull(sp.GetService<wa.application.UseCases.Collections.ICollectionEntryZipSource>());`.

   Verify: `dotnet test tests/wa.workers.unit`. The existing `ZipFunctionTests`, `ZipFunctionRouteTests` and `ZipFunctionCorrelationTests` must stay green.
4. **API**: `src/wa.api/Endpoints/CollectionEndpoints.cs`.
   - Map #33 right after #31 (snippet below).
   - Extend the class summary with "US-027-02: per-entry zip (TA-4.2 #33)".

   Verify: `dotnet build src/wa.slnx` and dotnet format src/wa.slnx (verify-no-changes mode).
5. **Integration**: new `tests/wa.api.integration/CollectionEntryZipEndpointTests.cs`.
   - Harness: copy the Azurite + SQL setup, `SeedUserAsync`, `SeedCollectionAsync`, `SeedEntryAsync`, the forged-cookie `Request` and `StartAsync(gateOn)` from `CollectionEntryStatusEndpointTests.cs:36-151`. The plain `TestFactory` needs no publisher override.
   - Add a `BlobServiceClient` and a `SeedEntryFilesAsync(collectionId, entryId, (name, size, sortOrder)[])` helper. It creates the `BlobRef` with `BlobPath = BlobPaths.CollectionEntryFile(..)` and the `FileItem` with `CollectionEntryId = entryId`, `TransferId = null`, `Id = fileId`, following `DownloadAllUrlEndpointTests.cs:420-452`.
   - Add an `UploadEntryZipAsync(cid, eid, bytes)` helper that uploads to `BlobPaths.CollectionEntryZip`, split into container and blob name the same way as `DownloadAllUrlEndpointTests.cs:458-467`.
   - Facts:
     - `ThreeFiles_FirstRequest202_ThenCachedZip200_StreamsExactBytes`: **AC-027-2**. The first GET gives 202 with body keys exactly `["pollAfterSec"]` and value 2. Upload the zip bytes. The second and third GETs give 200 with keys exactly `["url"]`. The SAS streams byte-exact (re-sign with the `StreamUrl` idiom, `DownloadAllUrlEndpointTests.cs:479-530`) with `Content-Disposition` attachment all.zip. This is the cache hit.
     - `ZipSource_ReturnsExactlyThatEntrysFiles_InSortOrder`: **AC-027-2 data half**. Seed entry A with 3 files and sibling entry B with 2 files in the same collection. `_factory.Services.GetRequiredService<ICollectionEntryZipSource>().GetAsync(cid, A)` returns exactly A's 3 names in SortOrder and the owner id.
     - `SingleFileEntry_IsZippable_202`: **EC-027-1**.
     - `ZeroFileEntry_NotFound`.
     - `OverOwnerPlanCap_422_TransferSizeExceeded`: Free owner. Read `ILimitsProvider.Resolve(Plan.DefaultCode)` from the factory, assert `!IsMaxZipSizeInfinite()` as a precondition, and seed one file of `MaxZipSize + 1` bytes (DB row only).
     - `ForeignUnknownMalformedAndCrossCollection_AllNotFound`.
     - `NoCookie_Unauthenticated`.
     - `GateOff_FeatureDisabled`.

   Verify: dotnet test tests/wa.api.integration with the filter FullyQualifiedName~CollectionEntryZipEndpointTests, then with FullyQualifiedName~Collection.
6. **Web.**
   - New `src/wa.web/src/features/collections/entryZip.ts`:
     - `entryZipUrl(id, entryId)` → `${API_BASE}/collections/${id}/entries/${entryId}/download-all-url`.
     - `pollEntryZip(id, entryId, { signal, onPreparing })` returns `Promise<EntryZipOutcome>`, where `EntryZipOutcome = { kind: 'ready'; url } | { kind: 'tooLarge' } | { kind: 'error' } | { kind: 'aborted' }`.
       - Each request is a GET with `credentials: 'include'`, a `traceparent` header and a 30 s timeout abort.
       - **200** → ready.
       - **202** → `onPreparing()` (first time only), then wait `pollAfterSec` (fallback 2) and loop. Give up with error 180 s after the first 202.
       - **Non-OK** → `parseProblem`; `code === 'TRANSFER_SIZE_EXCEEDED'` → tooLarge, else error.
       - **Network failure** → error.
       - An external abort → aborted, silent.
     - The constants are named and commented "UX timing, not a plan limit", as in `RecipientStore.ts:38-42`.
   - `src/wa.web/src/features/collections/CollectionDashboardPage.tsx`:
     - New state: `zipId: string | null` and `zipError: 'tooLarge' | 'failed' | null`, plus `zipAbort = useRef<AbortController | null>(null)`, with an unmount effect that aborts it.
     - `startZip(row)` does the following:
       1. Abort any previous zip, clear the error and set `zipId`.
       2. Call `pollEntryZip` with an `onPreparing` that sets `announce` to `zipPreparing`.
       3. On ready: window.location.href = await toBrowserBlobUrl(url, AZURITE_LOOPBACK_ORIGIN).
       4. On tooLarge or error: set `zipError`.
       5. Always clear `zipId` unless the zip was aborted.
     - Render the Zip button after the status actions in `.cd-actions` when `row.fileCount > 0` (snippet below). Add two alerts after the `statusError` alert.
     - Extend the component doc with US-027-02.
   - `src/wa.web/src/index.css`: after `.cd-action` (`:2474-2476`), add:
     - `.cd-zip { padding: 12px 12px; }`
     - `.cd-zip:disabled { opacity: 0.55; cursor: default; }`
     - `.cd-spinner`, copied from `recipient.css:150-169` (`rp-spinner`), with its own `cd-spin` keyframes inside `prefers-reduced-motion: no-preference`. Tokens only.
   - i18n, all 8 locales (`init.test.ts:52-55` pins key-set parity). Add five keys after `collect.dashboard.statusFailed` (`:349`): `collect.dashboard.actionZip` "Zip", `collect.dashboard.actionZipFor` "Zip: submission from {{name}}", `collect.dashboard.zipPreparing` "Preparing zip…", `collect.dashboard.zipTooLarge` "This submission is too large to download as one zip.", and `collect.dashboard.zipFailed` "Couldn't prepare the zip. Try again.". The other 7 locales get real translations in the tone of their neighbouring keys.

   Tests:
   - New `src/wa.web/src/features/collections/entryZip.test.ts`, using `vi.useFakeTimers()` and a stubbed `fetch`:
     - The URL shape plus credentials and traceparent.
     - 200 → ready.
     - 202 then 200 → `onPreparing` called once, then ready after `pollAfterSec`.
     - 202 without a body → 2 s fallback.
     - 422 `TRANSFER_SIZE_EXCEEDED` → tooLarge.
     - 404 and 500 → error.
     - 180 s of 202s → error.
     - An abort mid-wait → aborted, with no further fetch.
   - `CollectionDashboardPage.test.tsx`: a new `describe('… zip (US-027-02)')` with a method- and URL-aware fetch stub. GETs whose URL ends in `/download-all-url` are zip calls; everything else is a page call. Capture window.location through the `RecipientStore.test.ts:37-48` getter idiom. Facts:
     - `AC-027-2: Zip polls through 202 and navigates to the zip url`: fake timers, aria-busy and the spinner while preparing, and the polite region reads "Preparing zip…".
     - `EC-027-1: a one-file row offers Zip; a zero-file row does not`.
     - `Zip does not take part in status-action focus`: `actionTexts` is unchanged; `.cd-zip` is not `.cd-action`.
     - `every Zip button is disabled while one zip prepares`.
     - `422 shows the too-large alert`.
     - `a failure shows the zip alert and re-enables Zip`.
     - `unmount aborts the poll`: no fetch after unmount.

   The existing US-027-01/03 tests must stay green unchanged.

   Verify: `cd src/wa.web; npm run lint && npm run test:run && npm run build`.
7. **Docs, in the same `feat:` commit** (the REPO-FACTS rule):
   - `docs/REPO-FACTS.md` §2: add the route `/api/v1/collections/{id}/entries/{entryId}/download-all-url` (owner, feature.collect gate; 200 url / 202 poll) as GET, increase the mapping count by 1, and update the header "Last updated" line.
   - `docs/03-technical-architecture.md`:
     - TA-4.2: add row **33** after 31, with the wire shape from §2.
     - TA-4.2a: add `GetEntryZipUrlQuery` to the Collections row if there is one, otherwise note it under #33.
     - TA-3.5: add the row `collections/{collectionId:N}/entries/{entryId:N}/all.zip` (zip function, no lifecycle rule).
     - TA-3.6: add the row "Collector entry zip (F-COL-003) | Blob resource | `r`, attachment all.zip | 30 min".
     - TA-6.6: add a step-1 note on the second route `zip/collections/{collectionId}/entries/{entryId}` (owner-plan cap, the same steps 2–5).

   The full AGENT.md §4 gate runs last.

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `src/wa.application/Blob/BlobPaths.cs` | MODIFY | add `CollectionEntryZip(cid, eid)` |
| `src/wa.application/UseCases/Transfers/ZipHandOff.cs` | MODIFY | `EntryRoute` + `BuildEntryTriggerUrl` |
| `src/wa.application/Ports/ICollectionZipSasMinter.cs` | CREATE | narrow SAS port for entry zip |
| `src/wa.application/UseCases/Collections/EntryZipSource.cs` | CREATE | record (owner, plan code, files) |
| `src/wa.application/UseCases/Collections/Interfaces/ICollectionEntryZipSource.cs` | CREATE | data port used by API + f-zip |
| `src/wa.application/UseCases/Collections/GetEntryZipUrlQuery.cs` | CREATE | MediatR query |
| `src/wa.application/UseCases/Collections/EntryZipState.cs` | CREATE | outcome enum |
| `src/wa.application/UseCases/Collections/EntryZipResult.cs` | CREATE | outcome record |
| `src/wa.application/UseCases/Collections/GetEntryZipUrlHandler.cs` | CREATE | owner/cap/exists/mint/trigger |
| `src/wa.infrastructure/Blob/BlobSasMinter.cs` | MODIFY | `MintCollectionEntryZip` |
| `src/wa.infrastructure/Blob/DraftBlobSasMinter.cs` | MODIFY | implement `ICollectionZipSasMinter` |
| `src/wa.infrastructure/Persistence/CollectionEntryZipSource.cs` | CREATE | EF adapter for the port |
| `src/wa.api/ApiServices.cs` | MODIFY | register minter port + zip source |
| `src/wa.api/Endpoints/CollectionEndpoints.cs` | MODIFY | map endpoint #33 |
| `src/wa.workers/WorkerServices.cs` | MODIFY | register zip source |
| `src/wa.workers/ZipBlobSource.cs` | CREATE | (blob path, name) record |
| `src/wa.workers/ZipBlobWriter.cs` | CREATE | shared streaming zip core |
| `src/wa.workers/ZipFunction.cs` | MODIFY | use `ZipBlobWriter`; two helpers → internal |
| `src/wa.workers/EntryZipFunction.cs` | CREATE | `ZipEntry` HTTP trigger |
| `src/wa.web/src/features/collections/entryZip.ts` | CREATE | endpoint-33 client + poll loop |
| `src/wa.web/src/features/collections/CollectionDashboardPage.tsx` | MODIFY | Zip button, spinner, alerts |
| `src/wa.web/src/index.css` | MODIFY | `.cd-zip`, `.cd-spinner` |
| `src/wa.web/src/core/i18n/locales/en.json` | MODIFY | 5 keys |
| `src/wa.web/src/core/i18n/locales/de.json` | MODIFY | 5 keys |
| `src/wa.web/src/core/i18n/locales/es.json` | MODIFY | 5 keys |
| `src/wa.web/src/core/i18n/locales/fr.json` | MODIFY | 5 keys |
| `src/wa.web/src/core/i18n/locales/it.json` | MODIFY | 5 keys |
| `src/wa.web/src/core/i18n/locales/nl.json` | MODIFY | 5 keys |
| `src/wa.web/src/core/i18n/locales/pt.json` | MODIFY | 5 keys |
| `src/wa.web/src/core/i18n/locales/tr.json` | MODIFY | 5 keys |
| `tests/wa.application.unit/Transfers/ZipHandOffTests.cs` | MODIFY | entry URL + route facts |
| `tests/wa.application.unit/BlobSasMinterTest.cs` | MODIFY | entry-zip SAS fact |
| `tests/wa.application.unit/Collections/GetEntryZipUrlHandlerTests.cs` | CREATE | handler facts |
| `tests/wa.workers.unit/HttpTriggerStubs.cs` | CREATE | shared HttpRequestData stubs |
| `tests/wa.workers.unit/ZipBlobWriterTests.cs` | CREATE | streaming/de-dup facts |
| `tests/wa.workers.unit/EntryZipFunctionTests.cs` | CREATE | route + behaviour facts |
| `tests/wa.workers.unit/WorkerServicesTests.cs` | MODIFY | resolve the new port |
| `tests/wa.api.integration/CollectionEntryZipEndpointTests.cs` | CREATE | endpoint #33 facts |
| `src/wa.web/src/features/collections/entryZip.test.ts` | CREATE | poll-loop facts |
| `src/wa.web/src/features/collections/CollectionDashboardPage.test.tsx` | MODIFY | zip describe block |

Docs to update in the same commit: `docs/REPO-FACTS.md`, `docs/03-technical-architecture.md` (step 7).

**`src/wa.workers/ZipFunction.cs`.** The part that changes is the generation block. The shared core moves to `ZipBlobWriter`. Today it reads:
```csharp
// :96-131 (abridged — the temp-file/ZipArchive/upload body moves verbatim into ZipBlobWriter.WriteAsync)
var stopwatch = System.Diagnostics.Stopwatch.StartNew();
string? tempPath = null;
try
{
    tempPath = Path.GetTempFileName();
    using (var stream = new FileStream(tempPath, FileMode.Open, FileAccess.ReadWrite))
    using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
    { /* foreach file: DownloadAsync(BlobPaths.TransferFile(id, file.FileId)); CreateEntry(DeduplicateName(...)); CopyToAsync(.., 4 MB) */ }
    using (var uploadStream = new FileStream(tempPath, FileMode.Open)) { await _blobStore.UploadAsync(zipPath, uploadStream, default); }
    stopwatch.Stop();
    _telemetry.ZipGenerated(totalSize, stopwatch.ElapsedMilliseconds);
    var url = _sasMinter.MintRecipientZip(id.ToString("n"));
    return CreateSuccessResponse(req, url);
}
catch (Exception ex) { /* :134-147 keep as is */ }
finally { /* :149-163 temp delete → moves into ZipBlobWriter */ }
```
`VerifySignature` (`:185`) and `CreateProblemResponse` (`:196`) become `internal static`. `LogTempFileDeleteFailed` (`:230-231`) moves to `ZipBlobWriter`. `DeduplicateName` (`:170`) stays public, and `ZipFunctionTests` pins it.

**`src/wa.api/Endpoints/CollectionEndpoints.cs`.** Insert after `:115`. It needs `using wa.application.UseCases.Collections;`, which is already present.
```csharp
// TA-4.2 #33 (FR-027-2, US-027-02): owner-only per-entry zip; 200 {url} | 202 {pollAfterSec}; same 404 rules as #31; 0-file entry is NOT_FOUND.
endpoints.MapGet("/api/v1/collections/{id}/entries/{entryId}/download-all-url", async (string id, string entryId, HttpContext ctx, ISender sender, CancellationToken ct) =>
{
    if (ctx.Items[SessionMiddleware.SessionUserIdKey] is not Guid userId)
        return Results.Json(ProblemWriter.Build(401, ProblemCodes.Unauthenticated, ProblemCodes.TitleOf(ProblemCodes.Unauthenticated)), statusCode: 401);
    if (!Guid.TryParse(id, out var collectionId) || !Guid.TryParse(entryId, out var entryGuid))
        throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound));

    var r = await sender.Send(new GetEntryZipUrlQuery(userId, collectionId, entryGuid), ct);
    return r.State switch
    {
        EntryZipState.Ok => Results.Json(new { url = r.Url!.ToString() }, statusCode: 200),
        EntryZipState.Generating => Results.Json(new { pollAfterSec = r.PollAfterSec!.Value }, statusCode: 202),
        EntryZipState.TooLarge => throw new BusinessException(ProblemCodes.TransferSizeExceeded, "This submission is larger than the zip limit of the plan."),
        EntryZipState.StorageUnavailable => Results.Json(ProblemWriter.Build(503, ProblemCodes.Internal, "A required component is unreachable."), statusCode: 503),
        _ => throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound))
    };
}).RequireFeature(FeatureGates.Collect);
```

**`src/wa.infrastructure/Blob/BlobSasMinter.cs`.** Add after `MintRecipientZip` (`:119-125`) and reuse `ZipContentDisposition` (`:110`) and `RecipientTtl`:
```csharp
public Uri MintCollectionEntryZip(Guid collectionId, Guid entryId)
    => Mint(BlobPaths.CollectionEntryZip(collectionId, entryId), permissions: "r", expiresOn: _now().Add(RecipientTtl), startsOn: null, respContentDisposition: ZipContentDisposition);
```
`DraftBlobSasMinter.cs:6` becomes `: IBlobSasMinter, IExportSasMinter, IOrgLogoSasMinter, ICollectionZipSasMinter` plus a delegating member.

**`src/wa.api/ApiServices.cs`.** The registrations go at `:65` (entry store) and `:118-121` (the `sasMinter` local, which is already a `DraftBlobSasMinter`). **`src/wa.workers/WorkerServices.cs`.** The registration goes at `:70-71` (the `IZipFileSource` registration to mirror).

**`src/wa.web/src/features/collections/CollectionDashboardPage.tsx`.** The actions cell (`:224-237`) gains this after the `entryActions(...)` map:
```tsx
{row.fileCount > 0 && (
  <button type="button" className="au-ghost-btn cd-zip" disabled={zipId !== null}
    aria-busy={zipId === row.id} aria-label={i18n.t('collect.dashboard.actionZipFor', { name })}
    onClick={() => { void startZip(row) }}>
    {zipId === row.id
      ? <><span className="cd-spinner" aria-hidden="true" />{i18n.t('collect.dashboard.zipPreparing')}</>
      : i18n.t('collect.dashboard.actionZip')}
  </button>
)}
```
Imports to add: `pollEntryZip` from `./entryZip`, and `AZURITE_LOOPBACK_ORIGIN, toBrowserBlobUrl` from `../../core/blob/azuriteSas`. The focus effect (`:94-99`) is unchanged, because the Zip button is not `.cd-action`. The test helper `actionTexts` (`CollectionDashboardPage.test.tsx:215`) selects `.cd-action` only, so the existing assertions hold. The existing `stubApi` (`:189-201`) serves every GET as a page, so the new describe needs its own URL-aware stub.

**`src/wa.web/src/core/i18n/locales/*.json`.** Insert after line 349 (`collect.dashboard.statusFailed`) in each of the 8 files.

## 4. Open Questions / Risks

- **SAS for the owner (security-shaped, not escalated).** The new TA-3.6 row copies the existing "Recipient zip" values exactly (r, 30 min, attachment all.zip), because FR-027-2 asks for the pattern "exactly as F-TRF-004". If the orchestrator reads any new SAS purpose as needing sign-off under AGENT.md §7, raise it before the Coder starts. The plan has no other SAS dependency.
- **Concurrent triggers.** Every 202 poll re-posts to f-zip, as transfers do. Two runs can build the same entry zip at the same time; the last upload wins, and the bytes are the same because entries are immutable. A single-flight guard would be a cross-cutting F-TRF-004 change. It is out of scope.
- **Transfer f-zip cap uses the guest plan** (`ZipFunction.cs:81`). That is a pre-existing gap, and this task does not touch it. The entry trigger uses the owner's plan, as the story asks.
- **ZipFunction refactor.** The transfer generation path had no behavioural tests before this task. `ZipBlobWriterTests` now covers the moved code, and `ZipFunctionCorrelationTests` plus `DownloadAllUrlEndpointTests` must stay green. The integration tests never run real f-zip (there is no ProjectReference to wa.workers), so the end-to-end zip contents are proven in `EntryZipFunctionTests` and the data half in `CollectionEntryZipEndpointTests`.
- **No per-file download yet.** Endpoint #32 (single entry file) is a later story, so the too-large alert does not point to per-file downloads.
- **Entry deletion lifecycle.** F-COL-004 must delete `collections/{cid}/entries/{eid}/all.zip` together with the entry files. A TA-3.5 row note is added in the docs step so that task sees it.
