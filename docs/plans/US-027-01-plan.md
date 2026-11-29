# US-027-01 plan — Review every submission in one place (F-COL-003, T-044 slice 1)

## 1. Goal

The collection owner opens `/collections/{id}` and sees every entry of that collection, newest first (sender name or "Anonymous", email if given, file count, total size, status chip, submit time), a count line ("12 submissions"), Prev/Next cursor paging, an empty state with **Copy link**, and a **Closed** chip on a closed collection. The data comes from new owner-only endpoint 30 `GET /api/v1/collections/{id}/entries`.
**Exit check:** the new `CollectionDashboardEndpointTests` integration class (AC-027-1, FR-027-5, owner-only 404, gate, empty, closed), `ListEntriesHandlerTests`, and the vitest files `collectionEntries.test.ts` / `CollectionDashboardPage.test.tsx` / `collectionsRoute.test.ts` / `CreateCollectionPage.test.tsx` green, plus the full AGENT.md §4 gate (integration project: this class via a test filter, the rest compiles).

## 2. Design & Decisions

No DECISION is needed. Each flagged item is settled by the spec or by a precedent in the code:

| Item | Resolution | Source |
|---|---|---|
| Endpoint | **Spec-numbered:** #30 `GET /api/v1/collections/{id}/entries?q=&status=&cursor=`. No other endpoint is added | F-COL-003 technical notes, US-027-01 |
| Dashboard header (title, link, status) | Not a new endpoint. The #30 response carries a `collection` object `{ id, title, linkId, status, dueAt }` and `total`. TA-4.2 has no row for #30 yet, so this is its first wire shape. A separate "get collection" route would be an unnumbered endpoint, so it is not added | TA-4.2 extension (spec), AGENT.md §7 |
| Page size | Reuse **TA-4.1.4's pinned 25**, the same as endpoint 14: `?limit=` optional, 1..25, default 25, anything else → 400 VALIDATION. Held as `ListEntriesQuery.PageSize = 25` with a TA-4.1.4 doc comment (precedent `ErasureReportPolicy.PageSize`, `src/wa.application/UseCases/Admin/ErasureReportPolicy.cs:7`). It is not a new limit | TA-4.1.4 (`docs/03-technical-architecture.md:512`), `src/wa.api/Endpoints/MyTransferEndpoints.cs:28-33` |
| Cursor | Reuse `wa.domain.Transfers.CursorCodec` (`src/wa.domain/Transfers/CursorCodec.cs:13,23`): base64(`{createdAtUtc:O}:{id:N}`), order `CreatedAtUtc DESC, Id DESC`, keyset predicate copied from `TransferStore.ListByOwnerAsync` (`src/wa.infrastructure/Persistence/TransferStore.cs:80-83`), the store encodes `nextCursor`. A malformed cursor → 400 VALIDATION | TA-4.1.4 |
| Ownership | `Collection.Id == id AND OwnerAppUserId == session user` in **one** predicate. A foreign owner, an unknown id and a malformed id all get the same **404 NOT_FOUND**, so the response never shows that a collection exists. No FORBIDDEN path. This follows `GET /api/v1/transfers/{id}` (`MyTransferEndpoints.cs:107-110`). No cookie → 401 UNAUTHENTICATED | TA-9.1, endpoint 15 precedent |
| Malformed id | Route param bound as `string` and parsed with `Guid.TryParse` → 404 NOT_FOUND (Problem+JSON). A `Guid` binder failure would give a bare 400 | Golden rule 5 |
| Feature gate | `.RequireFeature(FeatureGates.Collect)` → 404 FEATURE_DISABLED while the gate is off, like the other collection routes | `src/wa.api/Endpoints/CollectionEndpoints.cs:50`, D-23 |
| Plan gate (Pro+) on read | **Not applied.** D-23 gates *creating* a collection (endpoint 25). Reading your own collected entries stays available after a downgrade, so the owner does not lose access to submissions people already sent. Integration fact `FreeOwner_StillListsOwnEntries` pins this. The owner can overrule it (see §4) | D-23 (`docs/Open-Decisions-and-Constants.md:36`) |
| `q` / `status` | **Not built** (US-027-04 / FR-027-4). The endpoint ignores both params for now. `ListEntriesQuery` is a positional record, so US-027-04 adds `string? Q = null, IReadOnlyCollection<byte>? Statuses = null` and the store adds the extra `Where`. That is the endpoint-14 shape (`MyTransferEndpoints.cs:49-70`) | Scope |
| Total count | One extra `CountAsync` on `CollectionEntry WHERE CollectionId=@id`, served by `IX_CollectionEntry_Collection` (TA-3.2, `docs/03-technical-architecture.md:318`). Returned on every page | US-027-01 happy path 3 |
| Port | New `ICollectionEntryStore` (`UseCases/Collections/Interfaces/`), not a new member on `ICollectionStore`. Three hand-rolled `ICollectionStore` stubs exist (`tests/wa.application.unit/Collections/CreateCollectionHandlerTests.cs:265`, `GetPublicCollectionHandlerTests.cs:82`, `tests/wa.api.integration/CreateCollectionEndpointTests.cs:402`), and a new port keeps them untouched (the US-026-01 `ISubmissionStore` precedent). US-027-03 adds `SetStatusAsync` to this port. It has one method, `ListOwnedAsync`, which hides header + count + page (three queries, one context) behind one call | TA-2.3, golden rule 8 |
| PII | The owner sees sender name and email, which is the point of the feature. Nothing new is logged, and the endpoint has no telemetry (the spec names none for the list). Erasure scope is unchanged | TA-9.4 |
| Anonymous | Server returns `senderName: null`. The client renders the i18n word "Anonymous" and leaves the email cell empty | FR-026 (NULL = Anonymous), US-027-01 edge case |
| Navigation to `/collections/{id}` | **My Collections (endpoint 26, T-042) is not scheduled.** The create confirmation (`CreateCollectionPage` created phase) gets a **View submissions** button → `/collections/{id}` (the 201 already returns `id`, `src/wa.web/src/features/collections/createCollection.ts:54-55`). After leaving that screen the URL is the only way back until T-042. Recorded in §4 | Scope |
| UI | UI-Reference §4.7, lighter: a `<table>` on bg-elevated with a sticky `thead`, --fs-small cells, border row separators, and no row actions in this story (Zip = US-027-02, status actions = US-027-03). Chips use text + colour (F-TRF-016): Received fg-muted, Accepted accent, Declined warning, Done success on bg-subtle (`.mf-chip` recipe, `src/wa.web/src/index.css:1611-1623`). All tokens already exist, and accent/success/warning on bg-subtle are already REPORT-tier pairs in `scripts/check-contrast.mjs:32-40`. The table sits in an `overflow-x: auto` wrapper, so a ≤640 px screen never scrolls the page sideways | UI-Reference §4.7, §5 |
| Paging UI | Prev/Next with a `cursorsRef` array, the same as FilesPage (`src/wa.web/src/features/files/FilesPage.tsx:130-206`). Each page replaces the rows | UI-Reference §4.7 |
| Plurals | Two explicit keys `countOne` / `countMany`, the same as `files.delete.oneFile` / `filesMany`. There are no `_one/_other` suffixes, because fr/es/pt also resolve a `many` category | i18n precedent |

**Wire shape (endpoint 30, 200).** This is the single construction site, as TA-4.2a requires:
```json
{ "collection": { "id": "<n>", "title": "…", "linkId": "abcd2345", "status": "open|pastDue|closed", "dueAt": "…Z|null" },
  "total": 12,
  "items": [ { "id": "<n>", "senderName": "Maria|null", "senderEmail": "m@x.com|null", "fileCount": 2, "sizeBytes": 1234,
               "status": "received|accepted|declined|done", "submittedAt": "…Z" } ],
  "nextCursor": "…|null" }
```

## 3. Implementation Plan

1. **Application** (wa.application UseCases/Collections folder). Each file below holds one type and full XML docs.
   - `CollectionDashboardHeader` record `(Guid Id, string Title, string LinkId, byte Status, DateTime? DueAtUtc)`.
   - `CollectionEntryRow` record `(Guid Id, string? SenderName, string? SenderEmail, int FileCount, long SizeBytes, byte Status, DateTime CreatedAtUtc)`.
   - `ListEntriesResult` record `(CollectionDashboardHeader Collection, int Total, IReadOnlyList<CollectionEntryRow> Items, string? NextCursor)`.
   - `ListEntriesQuery(Guid OwnerId, Guid CollectionId, string? Cursor, int Limit) : IRequest<ListEntriesResult?>` with `public const int PageSize = 25;` (TA-4.1.4).
   - `Interfaces/ICollectionEntryStore.cs` with `Task<ListEntriesResult?> ListOwnedAsync(Guid ownerId, Guid collectionId, DateTime? afterUtc, Guid? afterIdExcluded, int limit, CancellationToken ct)`. It returns null when the collection is not this owner's or does not exist.
   - `ListEntriesHandler(ICollectionEntryStore entries)`: it decodes a non-empty cursor with `CursorCodec.Decode`, which lets a `CursorFormatException` propagate, and returns the store result unchanged. The body mirrors `ListMyTransfersHandler.Handle`.

   Tests in `tests/wa.application.unit/Collections/ListEntriesHandlerTests.cs`, with a hand-rolled stub that records its args:
   - `NoCursor_PassesNullsAndLimit`
   - `Cursor_DecodedIntoAfterValues` (encode with `CursorCodec.Encode`, then assert the stub got the same values)
   - `MalformedCursor_Throws_StoreNotCalled`
   - `StoreReturnsNull_ReturnsNull` (the not-owned case)
   - `PageSize_Is25_TA_4_1_4`

   Verify: `dotnet test tests/wa.application.unit`.
2. **Infrastructure**:
   - `src/wa.infrastructure/Persistence/CollectionEntryStore.cs` uses a primary constructor over `IDbContextFactory<WaDbContext>` (`CollectionStore` style, `src/wa.infrastructure/Persistence/CollectionStore.cs:11-13`) and opens one context, AsNoTracking. It runs three queries:
     1. Header projection with `c.Id == collectionId && c.OwnerAppUserId == ownerId`; null → return null.
     2. `CountAsync` of the entries.
     3. The keyset page: `Where(afterUtc == null || e.CreatedAtUtc < afterUtc.Value || (e.CreatedAtUtc == afterUtc.Value && e.Id < afterIdExcluded!.Value))`, then `OrderByDescending(CreatedAtUtc).ThenByDescending(Id).Take(limit + 1)`, then project to `CollectionEntryRow`.

     `nextCursor = rows.Count > limit ? CursorCodec.Encode(rows[limit-1].CreatedAtUtc, rows[limit-1].Id) : null`, the same as `TransferStore.cs:106-112`.
   - `src/wa.api/ApiServices.cs`: register `ICollectionEntryStore` → `CollectionEntryStore` singleton next to `:63-66`.

   Verify: `dotnet build src/wa.slnx`.
3. **API**: in `src/wa.api/Endpoints/CollectionEndpoints.cs`, map endpoint 30 after endpoint 25 (snippet under FILES FOR CODER). Update the class summary to say "TA-4.2 #30 owner entry list (US-027-01)". `StatusWire` and `EntryStatusWire` are reused.

   Verify: `dotnet build src/wa.slnx` and the AGENT.md §4 dotnet format verify step.
4. **Integration**: new `tests/wa.api.integration/CollectionDashboardEndpointTests.cs`. Copy the per-fact Azurite + SQL setup, `SeedUserAsync`, `StartAsync(gateOn)` and forged-cookie helper from `CreateCollectionEndpointTests.cs:24-104` (the TestFactory needs only the default host). Add helpers `SeedCollectionAsync(ownerId, linkId, status)` and `SeedEntryAsync(collectionId, name?, email?, fileCount, sizeBytes, status, createdAtUtc)`, which insert rows directly through `_db`. Use valid LinkIds such as `abcd2345` / `abcd2346`. Facts:
   - `ThreeEntries_ListedNewestFirst_WithPersonSizeStatusTime`: **AC-027-1**. Seed three entries at t-3h/t-2h/t-1h with statuses Received/Accepted/Declined, one of them anonymous (both fields null), plus one entry in a second collection of the same owner. Expect 200, `total` 3, `items` ids in order newest → oldest, exact `senderName` (null for the anonymous one), `senderEmail`, `fileCount`, `sizeBytes`, `status` wire names, `submittedAt` ends in `Z`, `nextCursor` null, and `collection` with id/title/linkId/`open`/`dueAt` null. The other collection's entry is absent.
   - `ThirtyEntries_PagedByCursor_25Then5_NoOverlap`: **FR-027-5**. Seed 30 entries, with pairs sharing one `CreatedAtUtc` to prove the Id tie-break. Page 1 has 25 rows and a non-null cursor. Page 2 (`?cursor=`) has 5 rows and a null cursor. The union holds 30 distinct ids, `submittedAt` never increases, and `total` is 30 on both pages.
   - `LimitTwo_WalksAllPages`: `?limit=2` over 5 entries gives 2/2/1, and the last cursor is null.
   - `NoEntries_EmptyItemsTotalZero`: server half of the empty state.
   - `ClosedCollection_StillListsEntries_StatusClosed`: Status=2, with one Done entry → `status` `closed` and item `done`.
   - `ForeignOwner_UnknownId_MalformedId_AllNotFound`: a second Pro user gets 404 `NOT_FOUND`, and so do a random Guid and `/collections/xyz/entries`. All three bodies have the same `code`.
   - `NoCookie_Unauthenticated`: 401 `UNAUTHENTICATED`.
   - `GateOff_FeatureDisabled`: 404 `FEATURE_DISABLED`.
   - `MalformedCursor_And_BadLimit_Validation`: `?cursor=!!!`, `?limit=0` and `?limit=26` each give 400 `VALIDATION`.
   - `FreeOwner_StillListsOwnEntries`: a Free-plan owner's collection returns 200 (no plan gate on read).

   Verify (Docker running): `dotnet test tests/wa.api.integration` filtered to FullyQualifiedName~CollectionDashboardEndpointTests.
5. **Web data + route**:
   - `src/wa.web/src/features/collections/collectionsRoute.ts`: add COLLECTION_DASHBOARD_RE = /^\/collections\/([0-9a-f]{32})$/, `matchCollectionDashboardPath(pathname): string | null` and `collectionDashboardPath(id): string`. The id is the lower-case `n` form the 201 returns.
   - New `collectionEntries.ts` with these exports:
     - `EntryStatus = 'received' | 'accepted' | 'declined' | 'done'`
     - `CollectionEntryDto`, `CollectionHeaderDto`
     - `EntriesOutcome = { kind: 'found'; collection; total; items; nextCursor } | { kind: 'notFound' } | { kind: 'error'; correlationId?: string }`
     - `entriesUrl(id, cursor)` builds `${API_BASE}/collections/${id}/entries` plus `?cursor=` with encodeURIComponent, and never sends limit.
     - `fetchCollectionEntries(id, cursor)` sends `credentials: 'include'` and the `traceparent` header. 404 → notFound (gate off and not-owned both, "absent, never disabled"). Other non-ok → `parseProblem` correlationId, the same as `publicCollection.ts:28-37`.
     - `entryStatusChip(status)` → `{ text, tone: 'gray'|'blue'|'amber'|'green' }`, with unknown → gray and the raw text.

   Tests:
   - `collectionEntries.test.ts`: URL shape with and without cursor, plus encoding; found parse; 404 → notFound; 500 → error with correlationId; network throw → error; credentials sent; the four chips and the unknown one.
   - `collectionsRoute.test.ts`: dashboard path matches 32-hex, rejects `new`, uppercase, 31 chars and a trailing slash, and `matchNewCollectionPath` is unchanged.
6. **Web page**: new `src/wa.web/src/features/collections/CollectionDashboardPage.tsx` (`{ collectionId: string }`).
   - Phases are loading (`<p role="status">`), notFound (`ErrorScreen titleKey="notFoundTitle" actionLabelKey="goHome"`), error (`somethingWrongTitle` / `tryAgain` + correlationId, retry refetches page 0) and found. This mirrors `CollectPage.tsx:67-75`.
   - Found phase layout:
     - `<h1 className="cd-heading">{title}</h1>` with a `Closed` chip when the status is closed.
     - The count line `countOne`/`countMany`.
     - total 0 → empty block: icon (aria-hidden), "No submissions yet.", and a **Copy link** button that calls `copyText(collectUrl(linkId))` (`src/wa.web/src/core/ui/copyText.ts:5`, `createCollection.ts:62`). The label reads "Copied" for 2 s, the `CollectLinkField` COPIED_MS idiom.
     - Otherwise, `<div className="cd-table-wrap"><table className="cd-table">` with a `thead` of Person / Email / Files / Size / Status / Submitted and one `tr` per item:
       - name or collect.dashboard.anonymous
       - email or empty
       - fileCount
       - `formatBytes(sizeBytes)` (`src/wa.web/src/core/upload/formatBytes.ts:4`)
       - chip `<span className="cd-chip cd-chip-{tone}">`
       - `formatDate(submittedAt, { month: 'short', day: 'numeric', year: 'numeric', hour: '2-digit', minute: '2-digit' })` (`src/wa.web/src/core/i18n/format.ts:13`)
     - Prev/Next buttons `cd-prev`/`cd-next` with the cursorsRef logic. A paging failure keeps the rows and shows an inline `role="alert"` collect.dashboard.loadFailed.
   - Wiring:
     - `App.tsx`: right after the `/collections/new` branch (`src/wa.web/src/App.tsx:176-178`), add `matchCollectionDashboardPath(pathname) !== null` → `session ? <CollectionDashboardPage collectionId={…} /> : <AuthPage onSignedIn={handleSignedIn} />`. Compute the id once at the top next to `collectLinkId` (`:79`).
     - `CreateCollectionPage.tsx` created phase (`:111-121`): add a `View submissions` button (`mf-new-btn`) before Back to My Files → `navigate(collectionDashboardPath(created.id))`. Copy keeps autofocus.
   - CSS in `src/wa.web/src/index.css`, after `.cc-*` (`:1208+`), existing tokens only: `.cd`, `.cd-heading`, `.cd-count`, `.cd-table-wrap { overflow-x: auto }`, `.cd-table` (the `.ad-table` recipe, `:1787-1811`), `.cd-table thead th { position: sticky; top: 0 }`, `.cd-chip` plus `-gray/-blue/-amber/-green` (blue = `the accent token`), `.cd-empty*`, `.cd-pager`. Buttons are min-height 44 px.
   - i18n: add these 23 flat keys to all 8 locale files (`src/wa.web/src/core/i18n/locales/*.json`, parity test), translated:

     | Key | English |
     |---|---|
     | collect.dashboard.loading | "Loading submissions…" |
     | collect.dashboard.countOne | "1 submission" |
     | collect.dashboard.countMany | "{{count}} submissions" |
     | collect.dashboard.closed | "Closed" |
     | collect.dashboard.anonymous | "Anonymous" |
     | collect.dashboard.col.person | "Person" |
     | collect.dashboard.col.email | "Email" |
     | collect.dashboard.col.files | "Files" |
     | collect.dashboard.col.size | "Size" |
     | collect.dashboard.col.status | "Status" |
     | collect.dashboard.col.submitted | "Submitted" |
     | collect.dashboard.status.received | "Received" |
     | collect.dashboard.status.accepted | "Accepted" |
     | collect.dashboard.status.declined | "Declined" |
     | collect.dashboard.status.done | "Done" |
     | collect.dashboard.empty | "No submissions yet." |
     | collect.dashboard.copyLink | "Copy link" |
     | collect.dashboard.copied | "Copied" |
     | collect.dashboard.prev | "Prev" |
     | collect.dashboard.next | "Next" |
     | collect.dashboard.loadFailed | "Couldn't load submissions. Try again." |
     | collect.dashboard.tableLabel | "Submissions" (`aria-label` of the table) |
     | collect.created.viewSubmissions | "View submissions" |

   Tests:
   - `CollectionDashboardPage.test.tsx` (stub fetch, `CollectPage.test.tsx:15-45` harness):
     - **AC-027-1**: 3 items, so 3 `tbody tr` in order, the "3 submissions" line, an Anonymous row without email, formatted size and all three chip texts.
     - The 1 item → "1 submission".
     - The empty state shows the text and Copy link; clicking it calls `navigator.clipboard.writeText` with `${origin}/collect/{linkId}` and the label becomes Copied.
     - A closed collection shows the Closed chip and still renders its rows.
     - Paging: page 1's nextCursor enables Next, and the 2nd fetch URL carries the cursor; Prev returns with `cursor` absent, and Prev is disabled on page 0.
     - 404 → not-found screen; 500 → error screen with Ref.
     - Signed-out routing is covered by App's branch, with no test (the AuthPage branch precedent).
   - `CreateCollectionPage.test.tsx`: new fact "created view → View submissions navigates to /collections/{id}" (use a 32-hex id).

   Verify: `cd src/wa.web && npm run lint && npm run test:run && npm run build`. Then from the repo root run `node scripts/check-theme-tokens.mjs`, `node scripts/check-contrast.mjs`, and `node scripts/check-telemetry-pii.mjs && node scripts/check-telemetry-pii.mjs selftest`.
7. **Full gate**: AGENT.md §4 (domain/application/workers unit, format verify, web gates). Run the integration project only for this class plus the existing `FullyQualifiedName~Collection` classes. Commit everything as one `feat: US-027-01 …` commit.

Docs close-out belongs to the orchestrator, not the Coder:
- TA-4.2 row #30 (wire shape above, owner-only 404, gate)
- TA-4.3 route `/collections/{id}`
- REPO-FACTS §2 endpoint count 51 → 52 and the Collections row
- US-027-01 status

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `src/wa.application/UseCases/Collections/CollectionDashboardHeader.cs` | CREATE | Header record (step 1) |
| `src/wa.application/UseCases/Collections/CollectionEntryRow.cs` | CREATE | Row record (step 1) |
| `src/wa.application/UseCases/Collections/ListEntriesResult.cs` | CREATE | Page result record |
| `src/wa.application/UseCases/Collections/ListEntriesQuery.cs` | CREATE | Query + `PageSize = 25` |
| `src/wa.application/UseCases/Collections/ListEntriesHandler.cs` | CREATE | Cursor decode + store call |
| `src/wa.application/UseCases/Collections/Interfaces/ICollectionEntryStore.cs` | CREATE | `ListOwnedAsync` port |
| `src/wa.infrastructure/Persistence/CollectionEntryStore.cs` | CREATE | Header + count + keyset page |
| `src/wa.api/ApiServices.cs` | MODIFY | Register `ICollectionEntryStore` |
| `src/wa.api/Endpoints/CollectionEndpoints.cs` | MODIFY | Endpoint 30 + class summary |
| `tests/wa.application.unit/Collections/ListEntriesHandlerTests.cs` | CREATE | Step 1 facts |
| `tests/wa.api.integration/CollectionDashboardEndpointTests.cs` | CREATE | Step 4 facts |
| `src/wa.web/src/features/collections/collectionsRoute.ts` | MODIFY | Dashboard matcher + path builder |
| `src/wa.web/src/features/collections/collectionsRoute.test.ts` | MODIFY | Dashboard path cases |
| `src/wa.web/src/features/collections/collectionEntries.ts` | CREATE | Fetch + outcome + chip mapping |
| `src/wa.web/src/features/collections/collectionEntries.test.ts` | CREATE | Step 5 tests |
| `src/wa.web/src/features/collections/CollectionDashboardPage.tsx` | CREATE | Dashboard screen |
| `src/wa.web/src/features/collections/CollectionDashboardPage.test.tsx` | CREATE | Step 6 tests |
| `src/wa.web/src/features/collections/CreateCollectionPage.tsx` | MODIFY | View submissions button |
| `src/wa.web/src/features/collections/CreateCollectionPage.test.tsx` | MODIFY | Navigation fact |
| `src/wa.web/src/App.tsx` | MODIFY | `/collections/{id}` branch |
| `src/wa.web/src/index.css` | MODIFY | `.cd-*` classes |
| `src/wa.web/src/core/i18n/locales/en.json` | MODIFY | 23 keys (step 6) |
| `src/wa.web/src/core/i18n/locales/de.json` | MODIFY | Same keys, translated |
| `src/wa.web/src/core/i18n/locales/es.json` | MODIFY | Same |
| `src/wa.web/src/core/i18n/locales/fr.json` | MODIFY | Same |
| `src/wa.web/src/core/i18n/locales/it.json` | MODIFY | Same |
| `src/wa.web/src/core/i18n/locales/nl.json` | MODIFY | Same |
| `src/wa.web/src/core/i18n/locales/pt.json` | MODIFY | Same |
| `src/wa.web/src/core/i18n/locales/tr.json` | MODIFY | Same |

**Existing code the Coder changes (discovery result).**

`src/wa.api/Endpoints/CollectionEndpoints.cs:23-50`: endpoint 25 is where the session idiom comes from (`ctx.Items[SessionMiddleware.SessionUserIdKey] is not Guid userId` → 401 `ProblemWriter.Build`). Add endpoint 30 directly after `:50`:
```csharp
// TA-4.2 #30 (FR-027-1/5, US-027-01): owner-only entry list; foreign, unknown and malformed ids share one 404 NOT_FOUND. q/status arrive with US-027-04.
endpoints.MapGet("/api/v1/collections/{id}/entries", async (string id, HttpContext ctx, HttpRequest request, ISender sender, CancellationToken ct) =>
{
    if (ctx.Items[SessionMiddleware.SessionUserIdKey] is not Guid userId)
        return Results.Json(ProblemWriter.Build(401, ProblemCodes.Unauthenticated, ProblemCodes.TitleOf(ProblemCodes.Unauthenticated)), statusCode: 401);

    var limit = ListEntriesQuery.PageSize;
    var limitParam = request.Query["limit"].FirstOrDefault();
    if (limitParam is not null && (!int.TryParse(limitParam, out limit) || limit is <= 0 or > ListEntriesQuery.PageSize))
        throw new BusinessException(ProblemCodes.Validation, "limit must be a positive integer at most 25.");
    if (!Guid.TryParse(id, out var collectionId))
        throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound));

    ListEntriesResult? r;
    try { r = await sender.Send(new ListEntriesQuery(userId, collectionId, request.Query["cursor"].FirstOrDefault(), limit), ct); }
    catch (wa.domain.Transfers.CursorFormatException ex) { throw new BusinessException(ProblemCodes.Validation, ex.Message, ex); }
    if (r is null) throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound));

    return Results.Json(new
    {
        collection = new
        {
            id = r.Collection.Id.ToString("n"),
            title = r.Collection.Title,
            linkId = r.Collection.LinkId,
            status = StatusWire(r.Collection.Status),
            dueAt = r.Collection.DueAtUtc is { } due ? EndpointFormatting.AsUtc(due) : (DateTime?)null
        },
        total = r.Total,
        items = r.Items.Select(e => new
        {
            id = e.Id.ToString("n"),
            senderName = e.SenderName,
            senderEmail = e.SenderEmail,
            fileCount = e.FileCount,
            sizeBytes = e.SizeBytes,
            status = EntryStatusWire(e.Status),
            submittedAt = EndpointFormatting.AsUtc(e.CreatedAtUtc)
        }),
        nextCursor = r.NextCursor
    }, statusCode: 200);
}).RequireFeature(FeatureGates.Collect);
```
`StatusWire` (`:140-141`) and `EntryStatusWire` (`:146-152`) already exist in this class. `BusinessException` → Problem+JSON comes through the existing middleware (`using wa.domain.Errors;` is at `:7`). If the analyzer flags the `int.TryParse(string, out)` overload, use the culture overload. `MyTransferEndpoints.cs:32` compiles with the plain one today.

`src/wa.api/ApiServices.cs:62-66`: the collection ports block. Add, in the same fully-qualified style:
`services.AddSingleton<wa.application.UseCases.Collections.ICollectionEntryStore>(sp => new wa.infrastructure.Persistence.CollectionEntryStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));`

Reference only (do not edit): `src/wa.infrastructure/Persistence/TransferStore.cs:73-115` (`ListByOwnerAsync`, the keyset + `Take(limit + 1)` + cursor pattern) and `src/wa.application/UseCases/Transfers/ListMyTransfersHandler.cs:17-27` (handler body). `CollectionEntry` columns are in `src/wa.domain/CollectionEntry.cs` (`SizeBytes`/`FileCount` are denormalized, so no FileItem join is needed), and the status bytes are in `src/wa.domain/CollectionEntryStatus.cs` / `CollectionStatus.cs`.

`src/wa.web/src/features/collections/collectionsRoute.ts:6-22`: NEW_COLLECTION_PATH, `matchNewCollectionPath` and the COLLECT_PATH_RE pattern. Append the dashboard matcher in the same style.

`src/wa.web/src/App.tsx:28` import line (add `matchCollectionDashboardPath`), `:79` (`const collectLinkId = matchCollectPath(pathname)`, add `const dashboardCollectionId = matchCollectionDashboardPath(pathname)`), and the branch at `:176-178`:
```tsx
          ) : matchNewCollectionPath(pathname) ? (
            // US-025-01 (F-COL-001): create-collection screen; a signed-out visitor gets the sign-in card.
            session ? <CreateCollectionPage /> : <AuthPage onSignedIn={handleSignedIn} />
```
The new branch goes directly below it, before `matchAccountPath`.

`src/wa.web/src/features/collections/CreateCollectionPage.tsx:111-121`: the created phase. `navigate` (`:27-30`) is the local helper to reuse. created.id comes from `CreatedCollection` (`createCollection.ts:13-18`).
```tsx
          <CollectLinkField url={collectUrl(created.linkId)} autoFocus />
          <button type="button" className="mf-new-btn" onClick={() => navigate(FILES_PATH)}>{i18n.t('collect.created.backToFiles')}</button>
```
The existing fact `CreateCollectionPage.test.tsx:159-177` posts `id: 'x'`. Leave it alone; the new fact uses a 32-hex id.

`src/wa.web/src/features/files/FilesPage.tsx:130-206`: the cursorsRef / `goToPage` / `applyPage` paging pattern and the Prev/Next markup (`:400-408`) to mirror. `src/wa.web/src/index.css:1787-1811` `.ad-table` and `:1611-1623` `.mf-chip*` are the CSS recipes to copy into `.cd-*` (do not reuse the admin/files class names).

## 4. Open Questions / Risks

- **No way back to a collection after its confirmation screen.** Until T-042 (My Collections list, endpoint 26) lands, `/collections/{id}` is reachable only from the create confirmation's **View submissions** button or a saved URL. If the owner wants the dashboard to be usable right away, T-042's list should come before or right after US-027-03. This plan does not build it.
- **No plan gate on read** (owner can overrule): a Pro → Free downgrade keeps read access to the owner's existing collections' entries. The alternative is a 403 FORBIDDEN like endpoint 25. That would lock collected files away after a downgrade, and US-027-02/03 would have to follow the same choice.
- **`q` / `status` are silently ignored** until US-027-04. A client that sends them gets the full list. This is acceptable because no client sends them yet.
- **"Closed" chip only**: a PastDue collection shows no header chip. Due-state UI is F-COL-004/T-045.
- Count + page are two queries without a transaction, so a submission that lands between them can make `total` one higher than the rows walked. This is benign and is accepted.
