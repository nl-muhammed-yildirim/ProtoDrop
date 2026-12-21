# CHORE-collect-entry-cap — Cap guest submissions per collection and rate-limit the draft

Issue #942 · Feature F-COL-002 (FR-026-*), US-026-01 · Decision D-37 (2026-12-21, `docs/Open-Decisions-and-Constants.md` Part 1 row D-37, Part 2 row COLLECTION_MAX_ENTRIES, Part 3 2026-12-21 row) · launch blocker for the global gate feature.collect.

## 1. Goal

A collection stores at most 200 entries (COLLECTION_MAX_ENTRIES, D-37): the 201st finalize, any draft on a full collection, and the loser of a race for the last slot get 409 COLLECTION_FULL; the guest draft route is limited to 10/min per IP (429 `RATE_LIMITED`); the collect page shows a "full" state. Exit check: the tests in §3 green, `CollectionSubmissionEndpointTests` + `CreateCollectionEndpointTests` green once on the final code, AGENT.md §4 gates green.

## 2. Design & Decisions

**D1 — The cap is a domain constant, not a Limits Registry key.** `Collection.MaxEntries = 200` in `src/wa.domain/Collection.cs`, next to `TitleMaxLength` (src/wa.domain/Collection.cs:7). Same for all plans (Part 2 row: "same for all plans"), so it follows the D-23 precedent (COLLECTION_TITLE_MAX lives on `Collection`), not TA-3.4. No new value: 200 is the D-37 value.

**D2 — What counts.** Every stored `CollectionEntry` row of the collection, whatever its status (Received / Accepted / Declined / Done). A finalize on a collection closed meanwhile still stores a Declined entry (EC-026-2, src/wa.application/UseCases/Collections/FinalizeSubmissionHandler.cs:98-100), so it is a finalized entry too. Drafts are stateless and are not counted (EC-026-4). The count is `COUNT(*) WHERE CollectionId = @id` and is served by the existing index `IX_CollectionEntry_Collection (CollectionId, CreatedAtUtc)` (src/wa.infrastructure/Persistence/EntityConfigurations/CollectionEntryConfiguration.cs:32). **No schema change, no migration** (TA-3.2 unchanged).

**D3 — New problem code COLLECTION_FULL, HTTP 409, title "Collection full".** D-37 asks for a new closed code (TA-4.1.3). 409 = the request is valid but the collection state refuses it, same family as `ACTIVE_TRANSFERS_EXCEEDED` (409) and `MAX_DOWNLOADS_REACHED` (409). Not 403: 403 is already the closed-collection answer (src/wa.api/Endpoints/CollectionEndpoints.cs:198) and the client maps 403 to "closed". Not 422: that is the size-limit answer the client maps to `tooLarge`. The client tells COLLECTION_FULL apart from the finalize `IDEMPOTENCY_CONFLICT` 409 by the `code` field, not by status.
Application layer raises `CollectionFullException` (new, mirrors `CollectionClosedException`); the endpoint maps it to `BusinessException(ProblemCodes.CollectionFull, …)` (TA-2 onion: no ProblemCodes knowledge in wa.application handlers, same as today).

**D4 — Where the check runs.**
- Draft (TA-4.2 #28): after the closed check (closed keeps precedence → 403), before the size check: `CountEntriesAsync >= Collection.MaxEntries` → `CollectionFullException`. A guest never uploads files that cannot be finalized.
- Finalize (TA-4.2 #29): an **early** check right after the target lookup (before field validation and before any blob copy) — cheap refusal, no copy. Then the **authoritative** check inside the save transaction (D5).
- Public read (TA-4.2 #27): `full = count >= Collection.MaxEntries`.

**D5 — Concurrency: lock the collection row inside the save transaction.** `SubmissionStore.SaveEntryAsync` already opens a transaction (src/wa.infrastructure/Persistence/SubmissionStore.cs:33). It now first reads the `Collection` row `WITH (UPDLOCK, ROWLOCK)` — the repo idiom from `CollectionStore.ReopenAsync` (src/wa.infrastructure/Persistence/CollectionStore.cs:38) and `CollectionEntryStore` (src/wa.infrastructure/Persistence/CollectionEntryStore.cs:97) — then counts the entries, and returns `false` without inserting when the count is at the cap. Two finalizes for the last slot serialize on the U lock; the second one counts 200 after the first commits and is refused. The handler then deletes the blobs it copied (existing `DeleteCopiedAsync`) and throws `CollectionFullException`; no event, no telemetry. The port signature becomes `Task<bool> SaveEntryAsync(…, int maxEntries, CancellationToken ct)`: the application passes `Collection.MaxEntries`, so infrastructure holds no rule. EF stays in wa.infrastructure/Persistence (TA-2.3). Rejected alternatives: SERIALIZABLE on the count (range locks on the index, more deadlock-prone than one row lock); a counter column on `Collection` (schema change — AGENT.md §7).

**D6 — Rate limit: second-layer AspNetCoreRateLimit rule, 10/min per IP.** TA-9.5 lists `/api/v1/transfers/draft` 10/min (Front Door WAF, infra/bicep/modules/frontdoor.bicep:95). D-37 gives the guest submission draft the same value. In-API the only rule today is auth 5/min (src/wa.api/ApiServices.cs:136). Add a second rule with the existing pattern:
`Endpoint = "*:/api/v1/public/collections/*/submissions/draft", Period = "1m", Limit = 10`, same empty-body `QuotaExceededResponse`. The wildcard matcher matches the whole path, so `…/draft/{draftId}/finalize` is **not** limited (only the draft, per issue scope). The 429 body is written by the existing `RequestBlockedBehaviorAsync` hook (Problem+JSON `RATE_LIMITED` + `Retry-After`, src/wa.api/ApiServices.cs:144-148). Its details text is hard-coded "limit is 5 per minute." — change it to use the breached rule's limit (`rule.Limit`, InvariantCulture) so the draft 429 says 10. The chaos endpoint text (src/wa.api/Endpoints/SystemEndpoints.cs:50) stays: it mimics the auth breach.
Counter scope note: the library's default endpoint counter key includes the request path (see Open Questions Q1); the tests send all requests to one link, which proves the limit either way.

**D7 — Public response: one boolean `full`.** `GET /api/v1/public/collections/{linkId}` gains `full: true|false` (never the count — no signal about other contributors). `GetPublicCollectionResult` gains a trailing `bool Full`. Not PII; `PublicCollectionPiiTests` (string properties only) is unaffected.

**D8 — Collect page.** `publicCollection.ts` adds `full: boolean` (`dto.full === true`). `CollectPage.tsx`: after the closed view (closed wins), phase.full renders the same card as the closed view with the new line collect.guest.full (no form, no drop zone). `submission.ts` maps a problem body with code COLLECTION_FULL (draft or finalize) to a new outcome `{ kind: 'full' }` — checked before the status switch — and does **not** keep the draft for it (today 409 keeps the draft for the idempotency replay). `CollectPage` handles `full` by switching the page to the full view: `setPhase((p) => (p.kind === 'found' ? { ...p, full: true } : p))`.
New key collect.guest.full, all 8 locales (flat keys, after collect.guest.closed at line 545 of each file):

| Locale | Text |
|---|---|
| en | This collection is full and takes no more files. |
| de | Diese Sammlung ist voll und nimmt keine Dateien mehr an. |
| es | Esta colección está llena y no admite más archivos. |
| fr | Cette collection est complète et n’accepte plus de fichiers. |
| it | Questa raccolta è piena e non accetta altri file. |
| nl | Deze verzameling is vol en neemt geen bestanden meer aan. |
| pt | Esta coleção está cheia e não aceita mais arquivos. |
| tr | Bu koleksiyon dolu, daha fazla dosya kabul etmiyor. |

(fr uses the typographic apostrophe, like most fr.json values. No exclamation marks: `localeQuality.test.ts` "calm tone".)

**D9 — Privacy.** No new log line or telemetry property. The exception messages carry no name, email or link id. The 429 path writes no request log line (Program.cs comment at src/wa.api/Program.cs:27).

## 3. Implementation Plan

Run each step's command from the repo root unless noted.

1. **Domain.** `src/wa.domain/Collection.cs`: add `public const int MaxEntries = 200;` with XML doc ("COLLECTION_MAX_ENTRIES, D-37: stored entries per collection; same for all plans"). `src/wa.domain/Errors/ProblemCodes.cs`: add `public const string CollectionFull = "COLLECTION_FULL";` (XML doc: "D-37 (CHORE-collect-entry-cap): the collection holds Collection.MaxEntries entries; draft and finalize are refused") before `Internal`, the table row `[CollectionFull] = (409, "Collection full"), // D-37` before `[Internal]`, and raise the member count in the class summary (line 4) by one.
   Test: CREATE `tests/wa.domain.unit/Collections/CollectionFullProblemCodeTests.cs` — `CollectionFull_Is409_WithTitle` (wire name, `StatusOf` 409, `TitleOf` "Collection full"); `MaxEntries_IsD37Value` (`Assert.Equal(200, Collection.MaxEntries)`).
   Verify: `dotnet test tests/wa.domain.unit`.

2. **Application.** CREATE `src/wa.application/UseCases/Collections/CollectionFullException.cs` (sealed, parameterless ctor, message "This collection is full."). MODIFY `ISubmissionStore`: add `Task<int> CountEntriesAsync(Guid collectionId, CancellationToken ct);` and change `SaveEntryAsync` to `Task<bool> SaveEntryAsync(CollectionEntry entry, IReadOnlyList<BlobRef> blobRefs, IReadOnlyList<FileItem> fileItems, int maxEntries, CancellationToken ct)` (doc: returns false and writes nothing when the collection already holds `maxEntries` entries; the check runs under a lock on the collection row).
   - `CreateSubmissionDraftHandler.Handle`: after the closed check (line 33) add `if (await _store.CountEntriesAsync(target.Collection.Id, cancellationToken) >= Collection.MaxEntries) throw new CollectionFullException();` + `<exception>` doc.
   - `FinalizeSubmissionHandler.Handle`: after `var collection = target.Collection;` (line 58) add the same early check. Replace the save block (lines 153-161) so that a `false` result runs `await DeleteCopiedAsync(copiedPaths);` then `throw new CollectionFullException();` (outside the existing catch, so the copies are deleted once). Pass `Collection.MaxEntries`. Add the `<exception>` doc and one sentence to the class summary.
   - `GetPublicCollectionHandler.Handle`: compute `var full = await _store.CountEntriesAsync(collection.Id, cancellationToken) >= Collection.MaxEntries;` and pass it as the new last argument. Add `using wa.domain;`.
   - `GetPublicCollectionResult`: add trailing `bool Full` with `<param>` doc ("true once the collection holds Collection.MaxEntries entries (D-37); the count itself is not exposed").
   Tests (MODIFY, update each `StubStore` for the new port — add `public int EntryCount { get; set; }`, `CountEntriesAsync` returns it, `SaveEntryAsync` gets the `int maxEntries` parameter and returns `Task<bool>`):
   - `CreateSubmissionDraftHandlerTests`: `FullCollection_Throws_NoUploadUrlMinted` (EntryCount 200 → `CollectionFullException`, minter has 0 mints); `OneSlotLeft_DraftMinted` (199 → result not null); `ClosedAndFull_ClosedWins` (closed + 200 → `CollectionClosedException`).
   - `FinalizeSubmissionHandlerTests`: `FullCollection_ThrowsBeforeAnyBlobCopy` (200 → `CollectionFullException`, no copy, no entry, no event); `LastSlot_Saved_PassesMaxEntries` (199 → entry saved, the stub records `maxEntries == Collection.MaxEntries`); `SaveRefusedAtCap_RaceLost_CopiesDeleted_NoEvent` (stub `SaveReturns = false` → `CollectionFullException`, every copied path deleted, no event, no `collection_submitted`). Existing save stub returns `true`.
   - `GetPublicCollectionHandlerTests`: `Full_FalseBelowCap_TrueAtCap` (199 → false, 200 → true).
   Verify: `dotnet test tests/wa.application.unit`.

3. **Infrastructure.** `src/wa.infrastructure/Persistence/SubmissionStore.cs`: add `CountEntriesAsync` (`db.Set<CollectionEntry>().CountAsync(e => e.CollectionId == collectionId, ct)` on a fresh context). Rewrite `SaveEntryAsync` per D5:
   ```csharp
   public async Task<bool> SaveEntryAsync(CollectionEntry entry, IReadOnlyList<BlobRef> blobRefs, IReadOnlyList<FileItem> fileItems, int maxEntries, CancellationToken ct)
   {
       await using var db = await _factory.CreateDbContextAsync(ct);
       await using var tx = await db.Database.BeginTransactionAsync(ct);
       // D-37: the collection row under UPDLOCK serialises finalizes of one collection, so two cannot both take the last slot.
       await db.Set<Collection>()
           .FromSqlRaw("SELECT * FROM [Collection] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {0}", entry.CollectionId)
           .AsNoTracking()
           .FirstOrDefaultAsync(ct);
       var count = await db.Set<CollectionEntry>().CountAsync(e => e.CollectionId == entry.CollectionId, ct);
       if (count >= maxEntries)
       {
           await tx.RollbackAsync(ct);
           return false;
       }
       db.Set<CollectionEntry>().Add(entry);
       foreach (var br in blobRefs) db.Set<BlobRef>().Add(br);
       foreach (var fi in fileItems) db.Set<FileItem>().Add(fi);
       await db.SaveChangesAsync(ct);
       await tx.CommitAsync(ct);
       return true;
   }
   ```
   Verify: `dotnet build src/wa.api` (zero warnings).

4. **API.** `src/wa.api/Endpoints/CollectionEndpoints.cs`:
   - public GET (line 174): add `full = r.Full, // D-37: true once the collection holds Collection.MaxEntries entries; the count is not exposed`.
   - draft (line 198) and finalize (after line 231): `catch (CollectionFullException ex) { throw new BusinessException(ProblemCodes.CollectionFull, ex.Message, ex); }`.
   `src/wa.api/ApiServices.cs` (lines 134-148): add `var submissionDraftRule = new RateLimitRule { Endpoint = "*:/api/v1/public/collections/*/submissions/draft", Period = "1m", Limit = 10 };` with the same `QuotaExceededResponse`, a comment "TA-9.5 / D-37: the /api/v1/transfers/draft value (10/min per IP), applied to the guest submission draft only; finalize is not matched", `opts.GeneralRules = [authRule, submissionDraftRule];`, and the details text `$"Too many requests — limit is {rule.Limit.ToString(CultureInfo.InvariantCulture)} per minute."` (`using System.Globalization;`).
   Tests — MODIFY `tests/wa.api.integration/CollectionSubmissionEndpointTests.cs`; add a helper `SeedEntriesAsync(int n)` that inserts `n` `CollectionEntry` rows for `_collection` through `_db` (shape as at line 649: `SizeBytes = 1, FileCount = 1, Status = CollectionEntryStatus.Received, CreatedAtUtc = DateTime.UtcNow`), and add:
   - `Cap_Entry200Finalizes_Entry201Rejected409CollectionFull`: seed 199, `SubmitAsync` → 201 (count 200); then `DraftAsync` → 409 code COLLECTION_FULL; then `FinalizeUnstagedAsync("Bo", null)` → 409 COLLECTION_FULL; count stays 200.
   - `FullCollection_Draft409_NoUploadUrls`: seed 200, draft → 409, body `code` = COLLECTION_FULL, `status` 409.
   - `LastSlot_TwoFinalizesRace_OneWins`: seed 199, create + stage two drafts, `Task.WhenAll` both finalizes (different idempotency keys) → status set {201, 409}; count 200; blobs under the collections container prefix `{collectionId:N}/entries/` (check the real prefix via `BlobPaths.CollectionEntryFile`) belong to the winning entry only.
   - `SubmissionStore_ConcurrentSaveForLastSlot_ExactlyOneTrue`: after `StartAsync`, seed 199, build `new SubmissionStore(_factory!.Services.GetRequiredService<IDbContextFactory<WaDbContext>>())`, run two `SaveEntryAsync(entry, [], [], Collection.MaxEntries, default)` in parallel → exactly one `true`, count 200. (Deterministically exercises the lock path the HTTP race may not reach.)
   - `PublicGet_FullFlag_FalseBelowCap_TrueAtCap`: seed 199 → `full` false; seed 1 more → `full` true.
   - `DraftRateLimit_EleventhInAMinute_429ProblemJson`: 10 drafts with header `X-Real-IP: 203.0.113.10` → all 201; the 11th → 429, content type application/problem+json or the JSON shape used by `ChaosEndpointTests` (assert `code` RATE_LIMITED, `status` 429), `Retry-After` header present; one draft with `X-Real-IP: 203.0.113.11` → 201 (per IP). Add an optional `ip` parameter to `PostAsync`/`DraftAsync` for the header. (`X-Real-IP` is the library's default `RealIpHeader`; if the Coder finds TestServer resolves no IP through it, keep the first two assertions and drop the per-IP one, recorded in the commit message.)
   - MODIFY `tests/wa.api.integration/CreateCollectionEndpointTests.cs:217`: add `"full"` to the sorted key list (between `"dueAt"` and `"graceEndsAt"`).
   Verify (per owner rule: only the affected classes, once on the final code): `dotnet test tests/wa.api.integration` with the test filter option set to `FullyQualifiedName~CollectionSubmissionEndpointTests|FullyQualifiedName~CreateCollectionEndpointTests|FullyQualifiedName~UnreadableBodyTests|FullyQualifiedName~ChaosEndpointTests` (Docker running).

5. **Web.** `src/wa.web/src/features/collections/publicCollection.ts`: add `full: boolean` to the `found` variant (line 23), `full?: unknown` to the dto type, and `full: dto.full === true` (line 39); one doc line ("D-37: `full` — the collection takes no more entries"). `submission.ts`: add `| { kind: 'full' }` to `SubmissionOutcome`; in `failureOutcome` first line after `parseProblem`: `if (problem?.code === 'COLLECTION_FULL') return { kind: 'full' }`; in `finalize` change the keep rule so a `full` failure is not kept: `[409, 429].includes(res.status) && failure.kind !== 'full'`. `CollectPage.tsx`: after the phase.closed block add the phase.full block (same markup, text collect.guest.full), and in the send handler `else if (outcome.kind === 'full') setPhase((p) => (p.kind === 'found' ? { ...p, full: true } : p))`; add one doc line (D-37). Locales: add collect.guest.full to all 8 files (table in D8).
   Tests: `publicCollection.test.ts` lines 31 and 83 — add `full: false` to the expected objects; add `full: true from the reply`. `submission.test.ts`: a 409 COLLECTION_FULL on the draft → `{ kind: 'full' }`; on finalize → `{ kind: 'full' }` and the next Send mints a new draft (the draft was not kept). `CollectPage.test.tsx`: `full -> "This collection is full and takes no more files.", no form, no file input`; `closed and full -> closed line wins`; `409 COLLECTION_FULL on the draft -> page swaps to the full view` (pattern of the 403 test at line 358).
   Verify (from the wa.web project folder): `npm run lint && npm run test:run && npm run build`.

6. **Gate.** AGENT.md §4 unit suites + web scripts (`check-theme-tokens`, `check-contrast`, `check-telemetry-pii` + `selftest`). Integration: the filter in step 4 only (nightly run covers the rest).

7. **Docs close-out (orchestrator, `docs:` commit — not the Coder).** TA-4.1.3 code list + ADR line in TA-17 for COLLECTION_FULL (TA-18: "new codes need an ADR line"); TA-9.5 rate-limit bullet (API second layer now also covers the guest submission draft, 10/min); TA-4.2 #27 response adds `full`; `docs/REPO-FACTS.md` §1 ProblemCodes list and count (REPO-FACTS rule 1, line 103); F-COL-002 spec: add the cap EC/FR line referencing D-37.

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `src/wa.domain/Collection.cs` | MODIFY | add `MaxEntries = 200` (D-37) |
| `src/wa.domain/Errors/ProblemCodes.cs` | MODIFY | add CollectionFull const + table row (409, "Collection full"); summary count +1 |
| `src/wa.application/UseCases/Collections/CollectionFullException.cs` | CREATE | new exception, message "This collection is full." |
| `src/wa.application/UseCases/Collections/Interfaces/ISubmissionStore.cs` | MODIFY | add `CountEntriesAsync`; `SaveEntryAsync` gets `int maxEntries`, returns `Task<bool>` |
| `src/wa.application/UseCases/Collections/CreateSubmissionDraftHandler.cs` | MODIFY | full check after the closed check |
| `src/wa.application/UseCases/Collections/FinalizeSubmissionHandler.cs` | MODIFY | early full check; refused save → delete copies, throw |
| `src/wa.application/UseCases/Collections/GetPublicCollectionHandler.cs` | MODIFY | compute `full` |
| `src/wa.application/UseCases/Collections/GetPublicCollectionResult.cs` | MODIFY | trailing `bool Full` |
| `src/wa.infrastructure/Persistence/SubmissionStore.cs` | MODIFY | `CountEntriesAsync`; `SaveEntryAsync` with UPDLOCK + count (D5) |
| `src/wa.api/Endpoints/CollectionEndpoints.cs` | MODIFY | `full` on public GET; map `CollectionFullException` on draft + finalize |
| `src/wa.api/ApiServices.cs` | MODIFY | submission draft rate rule 10/min; 429 details from `rule.Limit` |
| `src/wa.web/src/features/collections/publicCollection.ts` | MODIFY | `full` on the found outcome |
| `src/wa.web/src/features/collections/submission.ts` | MODIFY | `full` outcome by code; not kept |
| `src/wa.web/src/features/collections/CollectPage.tsx` | MODIFY | full view; send handler switches to it |
| `src/wa.web/src/core/i18n/locales/en.json` | MODIFY | collect.guest.full |
| `src/wa.web/src/core/i18n/locales/de.json` | MODIFY | collect.guest.full |
| `src/wa.web/src/core/i18n/locales/es.json` | MODIFY | collect.guest.full |
| `src/wa.web/src/core/i18n/locales/fr.json` | MODIFY | collect.guest.full |
| `src/wa.web/src/core/i18n/locales/it.json` | MODIFY | collect.guest.full |
| `src/wa.web/src/core/i18n/locales/nl.json` | MODIFY | collect.guest.full |
| `src/wa.web/src/core/i18n/locales/pt.json` | MODIFY | collect.guest.full |
| `src/wa.web/src/core/i18n/locales/tr.json` | MODIFY | collect.guest.full |
| `tests/wa.domain.unit/Collections/CollectionFullProblemCodeTests.cs` | CREATE | code 409 + title; MaxEntries 200 |
| `tests/wa.application.unit/Collections/CreateSubmissionDraftHandlerTests.cs` | MODIFY | stub port update; 3 tests (step 2) |
| `tests/wa.application.unit/Collections/FinalizeSubmissionHandlerTests.cs` | MODIFY | stub port update; 3 tests (step 2) |
| `tests/wa.application.unit/Collections/GetPublicCollectionHandlerTests.cs` | MODIFY | stub port update; full flag test |
| `tests/wa.api.integration/CollectionSubmissionEndpointTests.cs` | MODIFY | seed helper, ip header; 6 tests (step 4) |
| `tests/wa.api.integration/CreateCollectionEndpointTests.cs` | MODIFY | add `"full"` to the public key list (line 217) |
| `src/wa.web/src/features/collections/publicCollection.test.ts` | MODIFY | `full` in expectations + 1 test |
| `src/wa.web/src/features/collections/submission.test.ts` | MODIFY | full outcome on draft + finalize |
| `src/wa.web/src/features/collections/CollectPage.test.tsx` | MODIFY | full view, closed wins, draft 409 swap |

**Existing code the Coder changes (context).**

`src/wa.application/UseCases/Collections/CreateSubmissionDraftHandler.cs:29-37`
```csharp
        if (!LinkId.IsWellFormed(request.LinkId)) return null;
        var target = await _store.FindTargetAsync(request.LinkId, cancellationToken);
        if (target is null) return null;
        if (target.Collection.Status == CollectionStatus.Closed) throw new CollectionClosedException();
        // + full check here
        var limits = await _ownerLimits.ForOwnerAsync(target.Collection.OwnerAppUserId, cancellationToken);
```

`src/wa.application/UseCases/Collections/FinalizeSubmissionHandler.cs:54-60` and `:151-161`
```csharp
        if (!LinkId.IsWellFormed(request.LinkId)) return null;
        var target = await _store.FindTargetAsync(request.LinkId, cancellationToken);
        if (target is null) return null;
        var collection = target.Collection;
        // + early full check here
        if (request.Files.Count == 0 && collection.RequireFiles) throw CollectionValidationException.ForFilesRequired();
...
        try
        {
            await _store.SaveEntryAsync(entry, blobRefs, fileItems, cancellationToken);   // -> var saved = await _store.SaveEntryAsync(..., Collection.MaxEntries, cancellationToken);
        }
        catch
        {
            await DeleteCopiedAsync(copiedPaths);
            throw;
        }
        // + if (!saved) { await DeleteCopiedAsync(copiedPaths); throw new CollectionFullException(); }
```
`Collection` resolves to `wa.domain.Collection` (`using wa.domain;` is present in both handlers).

`src/wa.application/UseCases/Collections/GetPublicCollectionHandler.cs:22-31`
```csharp
        var collection = target.Collection;
        var limits = await _ownerLimits.ForOwnerAsync(collection.OwnerAppUserId, cancellationToken);
        return new GetPublicCollectionResult(
            collection.Title, collection.Description, collection.RequireName, collection.RequireEmail, collection.RequireFiles,
            collection.Status, collection.DueAtUtc, limits.MaxTransferSize, limits.MaxSingleFile, target.CollectorName);
```
`GetPublicCollectionResult` is built only here (no other constructor call in src or tests).

`src/wa.api/Endpoints/CollectionEndpoints.cs:190-236` — draft catches at lines 197-198, finalize catches at lines 230-235; public GET anonymous object at lines 174-186. All three keep `.RequireFeature(FeatureGates.Collect)`. Note: the rate limiter runs before the feature gate (src/wa.api/Program.cs:28), so a gate-off draft can also get 429; no existing test sends more than 10 drafts per test (each test builds its own host, so the in-memory counters start fresh).

`src/wa.api/ApiServices.cs:136-148`
```csharp
        var authRule = new RateLimitRule { Endpoint = "*:/api/v1/auth/*", Period = "1m", Limit = 5 };
        authRule.QuotaExceededResponse = new QuotaExceededResponse { StatusCode = 429, ContentType = "application/json", Content = "" };
        services.Configure<IpRateLimitOptions>(opts =>
        {
            opts.EnableEndpointRateLimiting = true;
            opts.GeneralRules = [authRule];
            opts.RequestBlockedBehaviorAsync = async (context, _, counter, rule) =>
            {
                context.Response.Headers["Retry-After"] = counter.Timestamp.RetryAfterFrom(rule);
                await ProblemWriter.WriteCompleteAsync(context, 429, ProblemCodes.RateLimited, "Too many requests — limit is 5 per minute.");
            };
        });
```

`src/wa.web/src/features/collections/submission.ts:61-74` (`failureOutcome`) and `:174-182` (keep rule)
```ts
  const keep = server ? parseProblem(body) === null || Date.now() < draft.expiresAt : [409, 429].includes(res.status) || failure.kind === 'invalidField'
```
`ProblemError` has `code: string` (src/wa.web/src/core/api/errorMap.ts:10). `mapProblem` needs no change (unknown codes fall to the default; the collect page never calls it for this flow).

`src/wa.web/src/features/collections/CollectPage.tsx:111-120` (closed view to copy) and `:155-158` (send outcome chain).

Test stubs implementing `ISubmissionStore` (all must compile with the new port): `tests/wa.application.unit/Collections/CreateSubmissionDraftHandlerTests.cs:147`, `tests/wa.application.unit/Collections/FinalizeSubmissionHandlerTests.cs:581`, `tests/wa.application.unit/Collections/GetPublicCollectionHandlerTests.cs:105`. The only production implementation is `SubmissionStore` (registered in `src/wa.api/ApiServices.cs`).

## 4. Open Questions / Risks

- **Q1 — counter scope of the API limiter.** AspNetCoreRateLimit 5.0.0 with `EnableEndpointRateLimiting` appends an endpoint counter key; the default builder in `RateLimitConfiguration` is believed to be path-based, which would make the count per IP **per collection link** (the auth rule already behaves the same way per auth path). The cap of 200 bounds one collection either way. Making it a single per-IP counter across all links needs a custom `RateLimitConfiguration` and would change the auth rule's behaviour too — out of scope; owner may ask for it as a follow-up.
- **Q2 — Front Door WAF.** The first-layer WAF rule set (infra/bicep/modules/frontdoor.bicep:94-99) still gives `/api/v1/public/` 30/min; the issue scopes the change to `ApiServices.cs`. A WAF rule for the submission draft would be an infra change — follow-up if wanted.
- **R1 — `X-Real-IP` trust (pre-existing).** The library resolves the client IP from `X-Real-IP` first (default `RealIpHeader`); behind Front Door a client could set it to dodge the API layer. Same today for the auth rule; WAF stays the first line. Not changed here.
- **R2 — Lock hold time.** The UPDLOCK is held only for count + insert (blob copies run before the transaction), so contention per collection is short. `ReopenAsync` and the past-due timer touch the same row; both are short transactions.
- **R3 — docs.** COLLECTION_FULL must be added to TA-4.1.3, an ADR line and REPO-FACTS in the orchestrator's close-out (step 7); until then verify_plan in later plans will see the code in source only.
