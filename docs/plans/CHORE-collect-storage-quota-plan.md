# CHORE-collect-storage-quota — Count collection files toward the owner's storage quota

Issue #943 · Feature F-COL-002 (FR-026-4/6), US-026-01 · Decision D-37 (2026-12-21, `docs/Open-Decisions-and-Constants.md` Part 1 row D-37, Part 3 2026-12-21 row: "collection files count toward the owner's STORAGE_QUOTA") · launch blocker for the global gate feature.collect.

## 1. Goal

Files stored by collection entries count on the owner's single storage meter (the transfer finalize quota check, the guest submission finalize, and GET /api/v1/billing/plan), so a guest finalize over the owner's quota gets 507 `STORAGE_QUOTA_EXCEEDED` with a message that carries no usage numbers, and released collection blobs leave the meter. Exit check: the tests in §3 green, the four integration classes in step 6 green once on the final code, `python scripts/gate.py` green.

## 2. Design & Decisions

**D1 — One meter: widen `TransferStore.GetActiveStorageBytesAsync`; no port signature change.** The meter has one source today: `ITransferStore.GetActiveStorageBytesAsync` (src/wa.application/UseCases/Transfers/Interfaces/ITransferStore.cs:28). It feeds the transfer quota check (src/wa.application/UseCases/Transfers/FinalizeTransferHandler.cs:83), the plan usage (src/wa.application/UseCases/Billing/GetPlanUsageHandler.cs:33) and the storage telemetry (src/wa.application/UseCases/Transfers/SendTransferHandler.cs:224). `ResendMeterNoDoubleCountTests` pins it as the single source. The adapter (src/wa.infrastructure/Persistence/TransferStore.cs:30) adds the owner's collection blobs to the same SUM. All three callers then see collection bytes, with no handler change and no change to the 11 hand-rolled `ITransferStore` stubs in tests/wa.application.unit (the signature stays). TA-2.3: the query stays in wa.infrastructure/Persistence. TA-3.4: STORAGE_QUOTA is read from the owner's LimitsRecord, no literal.

**D2 — Counting rule for collection blobs.** A BlobRef counts when (a) a FileItem with `CollectionEntryId` points at it, (b) that entry belongs to a Collection with `OwnerAppUserId = @ownerId`, and (c) `BlobRef.RefCount > 0`. Every entry status counts. A Declined entry keeps its files (EC-026-2), so its files count too. Transfer blobs and collection blobs never share a BlobRef (FinalizeSubmissionHandler.cs:133 always mints a new one), so the two branches are OR-ed in one SUM with no double count. No collection-file delete exists today (no route or job deletes entries; F-COL-004 US-028-03 says "closed ≠ deleted"). Rule (c) plus rule (a) cover both transfer delete idioms, so a later delete frees the bytes the same way as transfer files: the owner/admin delete decrements `RefCount` to 0 (ITransferStore.cs:62-71), and expiry deletes the FileItem rows (IExpiryDeletionStore.cs:23). The transfer branch is left exactly as it is. Indexes exist for every hop: `IX_Collection_Owner` (CollectionConfiguration.cs:41), `IX_CollectionEntry_Collection` (CollectionEntryConfiguration.cs:32), `IX_FileItem_CE` (FileItemConfiguration.cs:52). No migration.

**D3 — Guest finalize checks the owner's quota before any blob moves.** `FinalizeSubmissionHandler` already resolves the owner's limits (FinalizeSubmissionHandler.cs:75) and computes `totalBytes` (line 80). After line 80 it reads `ITransferStore.GetActiveStorageBytesAsync(collection.OwnerAppUserId)` and throws the existing `StorageQuotaExceededException` (src/wa.application/UseCases/Transfers/StorageQuotaExceededException.cs:17, `internal` ctor, same assembly) when `used + totalBytes > limits.StorageQuota`. That is the same strict comparison as FinalizeTransferHandler.cs:84, so exactly-at-quota passes. The check runs before the copy loop, so nothing is copied and nothing needs cleanup. The handler takes `ITransferStore` (already a singleton, used by DI-resolved handlers). The alternative was a new `ISubmissionStore` member. It would fork the meter query, which the "same meter" scope forbids. The draft step is unchanged: the transfer draft does not check quota either, and the issue scopes the check to finalize.

**D4 — The contributor never sees the owner's numbers.** The exception message has GB figures (StorageQuotaExceededException.cs:18). The submission finalize endpoint maps it to `BusinessException(ProblemCodes.StorageQuotaExceeded, "This collection cannot take more files right now.")`. The detail is fixed, and the exception is not passed as the inner exception (`ProblemCodes.StorageQuotaExceeded`, src/wa.domain/Errors/ProblemCodes.cs:22, 507 at line 99). This is an existing closed code, so TA-4.1.3 needs no new code. The transfer endpoint mapping (src/wa.api/Endpoints/TransferWriteEndpoints.cs:61-64) stays: owners may see their own numbers. TA-4.2a thin-endpoint rule: the endpoint only maps the exception.

**D5 — Collect page shows a dedicated line.** Today a 507 falls to `{ kind: 'error' }` and shows "Something went wrong. Try again." (submission.ts:75, CollectPage.tsx:170), which is wrong. Add the outcome `{ kind: 'storageFull' }` for code `STORAGE_QUOTA_EXCEEDED` in `failureOutcome` (submission.ts:63), and show the new i18n key collect.guest.storageFull in the `.cp-problem` line. The form stays, because the owner can free space. The draft-keep rule (submission.ts:186) already keeps a draft after our own problem 5xx while the SAS is alive. No blob was copied, so a later Send finalizes the same draft. That rule is not changed.

**Out of scope (Open Questions):** admin platform-wide storage (OverviewStore.cs:27-29); quota at the guest draft step; a collection delete feature.

## 3. Implementation Plan

1. **Meter query (D1, D2).** `src/wa.infrastructure/Persistence/TransferStore.cs` `GetActiveStorageBytesAsync` (lines 24-48). Keep (a) and (b). Add the collection branch, and replace (c) with:
   ```csharp
   // (d) D-37: blobs of the owner's collection entries — every entry status; a blob counts while its BlobRef is referenced
   // (RefCount > 0) and its FileItem row exists, so a delete frees it the same way as a transfer blob.
   var ownerCollectionIds = db.Set<Collection>()
       .Where(c => c.OwnerAppUserId == ownerId)
       .Select(c => c.Id);
   var ownerEntryIds = db.Set<CollectionEntry>()
       .Where(e => ownerCollectionIds.Contains(e.CollectionId))
       .Select(e => e.Id);
   var collectionBlobIds = db.Set<FileItem>()
       .Where(f => f.CollectionEntryId != null && ownerEntryIds.Contains(f.CollectionEntryId.Value))
       .Select(f => f.BlobRefId);

   // (c) sum each physical blob once — transfer and collection blobs never share a BlobRef, so OR-ing the two sets cannot double-count.
   return await db.Set<BlobRef>()
       .Where(b => blobIds.Contains(b.Id) || (b.RefCount > 0 && collectionBlobIds.Contains(b.Id)))
       .SumAsync(b => b.SizeBytes, ct);
   ```
   Extend the `<remarks>` with one D-37 line. In `ITransferStore.cs:24-27` replace the summary with: "Bytes held by the user: unique BlobRefs of active transfers (Status IN (1,3,5)) plus BlobRefs of the user's collection entries that are still referenced (RefCount > 0) (D-37). Returns 0 when none." Keep the `<param>`/`<returns>` lines ("held by the user's active transfers and collection entries").

2. **Guest finalize quota (D3).** `src/wa.application/UseCases/Collections/FinalizeSubmissionHandler.cs`:
   - Add primary-ctor parameter `ITransferStore transfers` right after `IOwnerPlanLimits ownerLimits` (line 34). Add the field `private readonly ITransferStore _transfers = transfers;` and the XML `<param name="transfers">Source of the owner's storage meter (transfers and collection files, D-37).</param>`.
   - Add `/// <exception cref="StorageQuotaExceededException">The files would take the owner's storage past STORAGE_QUOTA (D-37).</exception>` to `Handle`.
   - Insert after line 81 (`totalRetries`), before the blob-copy comment:
     ```csharp
     // D-37: collection files count toward the owner's STORAGE_QUOTA, on the same meter as transfers (strict: exactly at quota passes). Before any blob moves.
     var usedBytes = await _transfers.GetActiveStorageBytesAsync(collection.OwnerAppUserId, cancellationToken);
     if (usedBytes + totalBytes > limits.StorageQuota)
         throw new StorageQuotaExceededException(usedBytes, totalBytes, limits.StorageQuota);
     ```
   - Add a D-37 sentence to the class summary (line 21 area): "The owner's STORAGE_QUOTA is checked on the shared meter before any blob is copied."
   - `using wa.application.UseCases.Transfers;` is already there (line 8).

3. **Endpoint mapping (D4).** `src/wa.api/Endpoints/CollectionEndpoints.cs` finalize route (catch list at lines 232-238): after the `TransferSizeExceededException` catch (line 232), add
   ```csharp
   catch (StorageQuotaExceededException) { throw new BusinessException(ProblemCodes.StorageQuotaExceeded, "This collection cannot take more files right now."); } // D-37: fixed text — the owner's usage numbers never reach the contributor
   ```
   `StorageQuotaExceededException` lives in `wa.application.UseCases.Transfers`. That namespace is already imported, because `TransferSizeExceededException` resolves there. Check the usings at the top of the file. Do not touch the draft route.

4. **Unit tests.** `tests/wa.application.unit/Collections/FinalizeSubmissionHandlerTests.cs`:
   - Add `private sealed class StubTransferStore : ITransferStore` with `public long Bytes { get; set; }` and `public Guid? LastOwner { get; private set; }`. `GetActiveStorageBytesAsync` records `LastOwner` and returns `Bytes`. Every other member throws `NotSupportedException`: `TransferExistsByLinkIdAsync`, `SaveFinalizeAsync`, `GetActiveTransferCountAsync`, `ListByOwnerAsync`, `GetByOwnerAsync`, `MarkDeletedAsync`. Copy the signatures from ITransferStore.cs:15-77.
   - Fixture (line 606): add `public StubTransferStore Transfers { get; } = new();`. Pass `Transfers` as the 3rd ctor argument (after the `StubOwnerLimits`). The default limits become `new LimitsRecord { MaxTransferSize = 1000, MaxSingleFile = 1000, StorageQuota = 1_000_000 }`. At line 122 add `StorageQuota = 1_000_000` (two 5-byte submissions must pass the quota). At line 253 add it too, so the test fails on size, not quota.
   - New facts:
     - `OverOwnerStorageQuota_Throws_NothingCopied_NoEntry_D37`: limits `{ MaxTransferSize = 1000, MaxSingleFile = 1000, StorageQuota = 10 }`, `Transfers.Bytes = 8`, one seeded 3-byte file. Expect `StorageQuotaExceededException`, `f.Blobs.Copies` empty, `f.Store.Entries` empty, no event published, and `f.Transfers.LastOwner == f.Collection.OwnerAppUserId` (the owner's meter, not a guest's).
     - `ExactlyAtOwnerStorageQuota_Accepted_D37`: same limits, `Transfers.Bytes = 7`, a 3-byte file. Expect one entry stored.
   - Run dotnet test tests/wa.application.unit with the test filter FullyQualifiedName~FinalizeSubmissionHandlerTests.

5. **Web (D5).**
   - `src/wa.web/src/features/collections/submission.ts`: add `| { kind: 'storageFull' }` to `SubmissionOutcome` (after `'full'`, line 31). In `failureOutcome` after the COLLECTION_FULL line (65) add `if (problem?.code === 'STORAGE_QUOTA_EXCEEDED') return { kind: 'storageFull' } // D-37: the owner's storage is full; the server text carries no numbers`. Update the doc line at 62 to mention it. Do not change the keep rule (line 186).
   - `src/wa.web/src/features/collections/CollectPage.tsx`: after the `'full'` branch (line 168) add `else if (outcome.kind === 'storageFull') setProblem(i18n.t('collect.guest.storageFull')) // D-37: the form stays; the owner can free space`.
   - Add collect.guest.storageFull right after collect.guest.full (line 546) in all 8 bundles under src/wa.web/src/core/i18n/locales/. Use no exclamation points (localeQuality AC-070-2.3) and no placeholders:
     - en: `This collection can't take more files right now. Let the person who asked for them know.`
     - de: `Diese Sammlung kann gerade keine weiteren Dateien annehmen. Gib der Person Bescheid, die sie angefordert hat.`
     - es: `Esta colección no puede recibir más archivos en este momento. Avisa a la persona que los pidió.`
     - fr: `Cette collection ne peut pas recevoir d’autres fichiers pour le moment. Prévenez la personne qui les a demandés.`
     - it: `Questa raccolta al momento non può ricevere altri file. Avvisa la persona che li ha richiesti.`
     - nl: `Deze verzameling kan nu geen bestanden meer ontvangen. Laat het weten aan de persoon die erom vroeg.`
     - pt: `Esta coleção não pode receber mais arquivos neste momento. Avise a pessoa que os pediu.`
     - tr: `Bu koleksiyon şu anda daha fazla dosya alamıyor. Dosyaları isteyen kişiye haber ver.`
   - `src/wa.web/src/features/collections/submission.test.ts`: next to the COLLECTION_FULL finalize case (line 476), add `'507 STORAGE_QUOTA_EXCEEDED on finalize -> storageFull, and the draft is kept: the next Send finalizes it again (D-37)'`. The first finalize gets `json(507, { code: 'STORAGE_QUOTA_EXCEEDED', status: 507, details: 'This collection cannot take more files right now.' })` and expects `{ kind: 'storageFull' }`. The second Send expects `submitted`, with the entry on `d1` (no new draft).
   - `src/wa.web/src/features/collections/CollectPage.test.tsx`: next to `'500 on finalize -> generic retry line'` (line 418), add `'507 STORAGE_QUOTA_EXCEEDED on finalize -> storage line, form stays (D-37)'`. Copy that test, with finalize answering 507 `{ code: 'STORAGE_QUOTA_EXCEEDED', status: 507 }`. Expect `.cp-problem` text = the en string, and `host.querySelector('form')` not null.
   - Run `cd src/wa.web && npx vitest run src/features/collections src/core/i18n`.

6. **Integration tests.** `tests/wa.api.integration/CollectionSubmissionEndpointTests.cs` (owner = Pro user, collection `_collection`, helpers at lines 91-165):
   - Refactor `OwnerGet` (line 507): move the cookie lines into `private static void AddOwnerCookie(HttpRequestMessage request, Guid userId)` and call it from `OwnerGet`.
   - Add `private async Task<(long Used, long Allowed)> PlanStorageAsync()`. It sends `OwnerGet(_collection.OwnerAppUserId, "/api/v1/billing/plan")`, asserts 200, and reads `storage.usedBytes` / `storage.allowedBytes`.
   - Add `private async Task<Guid> SeedStoredBytesAsync(long bytes)`. It inserts one CollectionEntry (Received, `SizeBytes = bytes`, `FileCount = 1`), one BlobRef (`BlobPaths.CollectionEntryFile(_collection.Id, entryId, fileId)`, `SizeBytes = bytes`, `RefCount = 1`) and one FileItem (`CollectionEntryId = entryId`, `TransferId = null`, `SortOrder = 0`) in one SaveChanges, clears the tracker, and returns entryId. The rows only; no physical blob.
   - Facts:
     - `Usage_IncludesCollectionBytes_FreedWhenFilesReleased_D37`: `SubmitAsync("Bo", null, [1,2,3])` and `SubmitAsync("Bo", null, [4,5])` (both 201, entry ids from `entryId`). `PlanStorageAsync().Used == 5`. Release entry 1 with the owner-delete idiom: ExecuteUpdate its BlobRefs `RefCount = 0`, `PhysicallyDeletedAtUtc = now+24h`, then Used == 2. Release entry 2 with the expiry idiom: ExecuteDelete its FileItems, then Used == 0.
     - `GuestFinalize_OverOwnerQuota_507_NoUsageNumbers_NoEntry_D37`: `allowed = PlanStorageAsync().Allowed`, then `SeedStoredBytesAsync(allowed - 1)`. `SubmitAsync("Bo", null, [1,2])` → 507. Code `STORAGE_QUOTA_EXCEEDED`, status 507, `details` == the fixed text. The raw body has neither `GB` nor `allowed.ToString()`. `EntryCountAsync() == 1`, and the collections container holds no blob (`GetBlobsAsync` empty). Then `SubmitAsync("Bo", null, [1])` → 201 (exactly at quota) and `EntryCountAsync() == 2`.
     - `OwnerTransferFinalize_SeesCollectionBytes_507_D37`: `SeedStoredBytesAsync(PlanStorageAsync().Allowed)`. POST `/api/v1/transfers/draft/{Guid.NewGuid():N}/finalize` with `AddOwnerCookie`, header `Idempotency-Key`, body `{ files: [{ fileId, name = "x.txt", sizeBytes = 1L, contentType = "text/plain", retries = 0 }] }` (shape of FinalizeAccountLimitsTests.cs:386) → 507 `STORAGE_QUOTA_EXCEEDED`. No `Transfer` row. The quota check runs before the copy (FinalizeTransferHandler.cs:79-91), so no staged blob is needed.
   - Gate: python scripts/gate.py with its integration option (two leading dashes, see the gate.py usage text) naming the classes CollectionSubmissionEndpointTests PlanUsageEndpointTests FinalizeAccountLimitsTests ResendMeterNoDoubleCountTests. Those classes cover the changed endpoint (#29), GET /billing/plan, and the transfer finalize plus meter query. Do not run the full integration suite (owner rule 2026-12-14). Docker must be running.

7. **Commit (Coder).** One `feat: CHORE-collect-storage-quota count collection files toward the owner's storage quota` commit with exactly the files in §4.

8. **Docs close-out (orchestrator, `docs:` commit — not the Coder).** In TA-4.2 row #29 (docs/03-technical-architecture.md:551), add 507 `STORAGE_QUOTA_EXCEEDED` (owner's quota, fixed detail without numbers, D-37). In the F-COL-002 spec FR-026-4, add a line: collection files count toward the owner's STORAGE_QUOTA (D-37). In `docs/REPO-FACTS.md`, add a meter note if it lists the storage meter source.

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `src/wa.infrastructure/Persistence/TransferStore.cs` | MODIFY | `GetActiveStorageBytesAsync`: add the owner's referenced collection blobs to the SUM (D2) |
| `src/wa.application/UseCases/Transfers/Interfaces/ITransferStore.cs` | MODIFY | doc comment of `GetActiveStorageBytesAsync` only (D-37 rule) |
| `src/wa.application/UseCases/Collections/FinalizeSubmissionHandler.cs` | MODIFY | inject `ITransferStore`; owner quota check before the blob copy (D3) |
| `src/wa.api/Endpoints/CollectionEndpoints.cs` | MODIFY | submission finalize: map `StorageQuotaExceededException` to 507 with fixed detail (D4) |
| `src/wa.web/src/features/collections/submission.ts` | MODIFY | `storageFull` outcome for `STORAGE_QUOTA_EXCEEDED` |
| `src/wa.web/src/features/collections/CollectPage.tsx` | MODIFY | show collect.guest.storageFull in the problem line |
| `src/wa.web/src/core/i18n/locales/en.json` | MODIFY | add collect.guest.storageFull |
| `src/wa.web/src/core/i18n/locales/de.json` | MODIFY | add collect.guest.storageFull |
| `src/wa.web/src/core/i18n/locales/es.json` | MODIFY | add collect.guest.storageFull |
| `src/wa.web/src/core/i18n/locales/fr.json` | MODIFY | add collect.guest.storageFull |
| `src/wa.web/src/core/i18n/locales/it.json` | MODIFY | add collect.guest.storageFull |
| `src/wa.web/src/core/i18n/locales/nl.json` | MODIFY | add collect.guest.storageFull |
| `src/wa.web/src/core/i18n/locales/pt.json` | MODIFY | add collect.guest.storageFull |
| `src/wa.web/src/core/i18n/locales/tr.json` | MODIFY | add collect.guest.storageFull |
| `tests/wa.application.unit/Collections/FinalizeSubmissionHandlerTests.cs` | MODIFY | `StubTransferStore`, fixture ctor + `StorageQuota` defaults, 2 new facts |
| `tests/wa.api.integration/CollectionSubmissionEndpointTests.cs` | MODIFY | `AddOwnerCookie`, `PlanStorageAsync`, `SeedStoredBytesAsync`, 3 new facts |
| `src/wa.web/src/features/collections/submission.test.ts` | MODIFY | 507 → `storageFull`, draft kept |
| `src/wa.web/src/features/collections/CollectPage.test.tsx` | MODIFY | 507 → storage line, form stays |

**Existing code the Coder changes**

`src/wa.infrastructure/Persistence/TransferStore.cs:30-48`:
```csharp
    public async Task<long> GetActiveStorageBytesAsync(Guid ownerId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        // (a) active transfer ids for this owner — Status IN (1,3,5): a Scheduled transfer is live and holds its blobs (US-022-01, D-5).
        var activeIds = db.Set<Transfer>()
            .Where(t => t.OwnerAppUserId == ownerId && (t.Status == 1 || t.Status == 3 || t.Status == TransferStatus.Scheduled))
            .Select(t => t.Id);

        // (b) distinct blob ids those transfers' FileItems reference.
        var blobIds = db.Set<FileItem>()
            .Where(f => f.TransferId != null && activeIds.Contains(f.TransferId.Value))
            .Select(f => f.BlobRefId)
            .Distinct();

        // (c) sum each physical blob once.
        return await db.Set<BlobRef>()
            .Where(b => blobIds.Contains(b.Id))
            .SumAsync(b => b.SizeBytes, ct);
    }
```
`Collection`, `CollectionEntry`, `FileItem`, `BlobRef` are in `wa.domain` (already imported, line 3).

`src/wa.application/UseCases/Collections/FinalizeSubmissionHandler.cs:32-47, 74-81` (ctor + insertion point):
```csharp
public sealed partial class FinalizeSubmissionHandler(
    ISubmissionStore store,
    IOwnerPlanLimits ownerLimits,
    IBlobStore blobStore,
    ...
        var limits = await _ownerLimits.ForOwnerAsync(collection.OwnerAppUserId, cancellationToken);
        var violation = SubmissionSize.Violation(request.Files.Select(f => f.SizeBytes).ToList(), limits);
        if (violation is not null) throw violation;

        var entryId = Guid.NewGuid();
        var totalBytes = request.Files.Sum(f => f.SizeBytes);
        var totalRetries = request.Files.Sum(f => f.Retries);
```
Only `tests/wa.application.unit/Collections/FinalizeSubmissionHandlerTests.cs:615` constructs the handler. MediatR's DI builds it in src; `ITransferStore` is already registered.

`src/wa.api/Endpoints/CollectionEndpoints.cs:232-238`:
```csharp
            catch (TransferSizeExceededException ex) { throw new BusinessException(ProblemCodes.TransferSizeExceeded, ex.Message); }
            catch (CollectionFullException ex) { throw new BusinessException(ProblemCodes.CollectionFull, ex.Message, ex); }
            catch (BlobSizeMismatchException ex) { throw new BusinessException(ProblemCodes.Validation, ex.Message, ex); }
```

`src/wa.web/src/features/collections/submission.ts:26-35, 62-76` — the `SubmissionOutcome` union and `failureOutcome` (shown in step 5). `src/wa.web/src/features/collections/CollectPage.tsx:166-170`:
```tsx
      else if (outcome.kind === 'closed') setProblem(i18n.t('collect.guest.closed'))
      else if (outcome.kind === 'full') setPhase((p) => (p.kind === 'found' ? { ...p, full: true } : p)) // D-37: swap the page to the full view
      else if (outcome.kind === 'tooLarge') setProblem(outcome.details ?? i18n.t('collect.guest.sendFailed')) // AC-026-3: the server names the limit
      else if (outcome.kind !== 'uploadIncomplete') setProblem(i18n.t('collect.guest.sendFailed'))
```
Locale anchor: line 546 "collect.guest.full": ... in every bundle. Insert the new key on line 547. Key parity is checked in `src/wa.web/src/core/i18n/init.test.ts`, and quality in `localeQuality.test.ts`.

Test fixture to change, `tests/wa.application.unit/Collections/FinalizeSubmissionHandlerTests.cs:608-619`:
```csharp
        public Fixture(LimitsRecord? limits = null)
        {
            Collection = new Collection { Id = Guid.NewGuid(), OwnerAppUserId = Guid.NewGuid(), Title = "T", LinkId = Link, RequireFiles = true };
            Store = new StubStore { Target = new SubmissionTarget(Collection, "Ana") };
            Blobs = new StubBlobStore();
            Events = new RecordingPublisher();
            Logger = new RecordingLogger();
            Handler = new FinalizeSubmissionHandler(
                Store, new StubOwnerLimits(limits ?? new LimitsRecord { MaxTransferSize = 1000, MaxSingleFile = 1000 }), Blobs, Events,
                ...
```
`LimitsRecord.StorageQuota` defaults to 0 (src/wa.domain/LimitsRecord.cs:38). Without the new default, every existing fact would hit the new quota check.

## 4. Open Questions / Risks

- **Race:** two finalizes can both pass the quota read and together overshoot the quota. The transfer path has the same race (no lock, FinalizeTransferHandler.cs:83-85). It is accepted at parity, and no lock is added.
- **Admin overview** platform-wide storage (OverviewStore.cs:27-29, 73) still counts transfers only. It is not the owner meter in the issue. A follow-up task can add collection bytes there.
- **Draft step** does not check quota: a contributor uploads, then the finalize refuses. That is parity with transfers, and scope says finalize.
- **Account deletion / EC-025-2** re-homing: `Collection.OwnerAppUserId` is non-null (src/wa.domain/Collection.cs:28). The bytes stay on that user id, and the meter is moot for a deleted account. No change.
- Escalations: none. No new package, schema, limit value, code, env var or telemetry name.
