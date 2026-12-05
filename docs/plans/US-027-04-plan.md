# US-027-04 plan — Find a specific person's submission (F-COL-003, T-044 slice 4)

## 1. Goal

The collection owner filters the `/collections/{id}` table live with a search box (sender name or email, partial, case-insensitive) and a status select (All / Received / Accepted / Declined / Done). The data comes from the existing endpoint 30, which gains `q` and `status` query params, keeps cursor paging correct, and orders search results exact email > name match > email-partial match > recency.
**Exit check:** these tests pass:
- `EntrySearchTests` (domain unit, the deterministic sort)
- `ListEntriesHandlerTests` (application unit)
- the new facts in `CollectionDashboardEndpointTests` (integration, run with a FullyQualifiedName~CollectionDashboardEndpointTests filter)
- `collectionEntries.test.ts` and `CollectionDashboardPage.test.tsx` (vitest)

The full AGENT.md §4 gate must also pass. The integration project runs this class only, and the rest must compile.

## 2. Design & Decisions

No DECISION is needed. There is no new route (REPO-FACTS count stays 54), no new ProblemCode, no new limit, no schema change, no new env var and no new package.

| Item | Resolution | Source |
|---|---|---|
| Route | Endpoint 30 `GET /api/v1/collections/{id}/entries` gains `?q=` and `?status=`. The response shape is **unchanged**. `total` stays the **unfiltered** entry count of the collection, so the client can tell "no submissions yet" (total 0) from "no match" (items empty while a filter is set) | F-COL-003 technical notes, TA-4.2 #30 |
| `q` normalisation and max length | Reuse `wa.domain.Transfers.SearchTerm.Normalize` (`src/wa.domain/Transfers/SearchTerm.cs:21`). It trims, turns blank into null (= no search), and throws `SearchTermTooLongException` above `SearchTerm.MaxLength` = 100. That exception maps to the existing **400 `Q_TOO_LONG`** (`src/wa.domain/Errors/ProblemCodes.cs:85`). This is the F-XCT-002 search policy (FR-045-1, EC-045-3) that the story links to. It is an existing input-width constant, not a new limit, so no Limits Registry entry and no DECISION are needed | F-XCT-002, golden rule 2 |
| Matching | Literal case-insensitive substring via EF string Contains on `SenderName` / `SenderEmail` (D-21 precedent, `src/wa.infrastructure/Persistence/TransferSearchStore.cs:34`). EF sends Contains as an **escaped** LIKE, so `%`, `_` and `[` match literally (FR-045-6). Integration fact `LiteralWildcards_MatchLiterally` proves it. Case-insensitivity comes from the CI_AS column collation. No full-text index | US-027-04 edge cases, D-21 |
| Sort | A rank as a SQL CASE: **3** exact email (`SenderEmail == term`, case-insensitive under CI_AS), **2** name contains, **1** email contains, **0** not a match (filtered out). Order rank DESC, CreatedAtUtc DESC, Id DESC. The ranks are constants in a new pure domain class `wa.domain.Collections.EntrySearch`. Its reference function `EntrySearch.Rank(term, name, email)` (OrdinalIgnoreCase) is the **unit-tested** definition of the order. The integration fact `ExactEmailFirst_ThenName_ThenEmailPartial_ThenRecency` pins the SQL CASE against that definition. "Name match" ranks above "email partial", which is the literal reading of "exact email > name match > recency" | US-027-04 technical notes |
| Cursor (TA-4.1.4) | No q → the plain `CursorCodec` keyset (unchanged). With q → the existing `SearchCursorCodec` (`src/wa.domain/Transfers/SearchCursorCodec.cs:17`) `rank|createdAt|id|term`. The handler rejects a cursor whose term differs from the current term, or a plain cursor sent with q, with `CursorFormatException` → 400 VALIDATION. This is exactly `SearchMyTransfersHandler` (`src/wa.application/UseCases/Transfers/SearchMyTransfersHandler.cs:33-41`). The status filter is not bound into the cursor. A keyset position stays valid for any status subset, and the SPA resets paging on every filter change anyway | TA-4.1.4, US-045-01 precedent |
| Status filter | Wire `received|accepted|declined|done`. Absent, empty or `all` → no predicate. Anything else → 400 VALIDATION. The parsing is `EntrySearch.TryParseStatusFilter` (pure, exact lower-case, the same style as `EntryStatusRules.TryParseTarget`). It is a single value because the UI is a single `<select>`. It applies in both modes (plain list and search) as an AND | FR-027-4 |
| Feature gate | The search is part of F-COL-003 behind feature.collect (already on the route). The feature.search gate (FR-045-5) covers **transfer** search only and is not read here. See §5 | FR-027-4 |
| Port change | `ICollectionEntryStore.ListOwnedAsync` gains `string? term, byte? status, int? afterRank` (the `ITransferSearchStore.SearchByOwnerAsync` shape). One store method still hides header + count + page, which keeps it a deep module. The two hand-rolled stubs (`ListEntriesHandlerTests.cs:78`, `SetEntryStatusHandlerTests.cs:120`) get the new signature. There are no other implementers | TA-2.3, golden rule 8 |
| Ownership / errors | Unchanged. Foreign, unknown and malformed ids share 404 NOT_FOUND. An over-long q returns 400 Q_TOO_LONG for any id, which is the same for every id, so it does not show whether a collection exists | TA-9.1 |
| PII | `q` can hold an email, as on endpoint 14 / 21 `?q=` (D-21 precedent). The endpoint logs nothing and emits no telemetry, and q is never logged | TA-9.4 |
| UI (UI-Reference §4.7) | A filter bar above the table: `<input type="search">` + status `<select>`, inside `role="search"`. The search is debounced at the house 300 ms (SEARCH_DEBOUNCE_MS). The select applies immediately (no submit). Both reuse SEARCH_MAX_LENGTH / `normalizeQuery` from `src/wa.web/src/features/files/search.ts:2-8`, so the server's Q_TOO_LONG is only a backstop. A filter change refetches page 0 **without** the full-page loading screen, so the input keeps focus (`aria-busy` on the table plus the existing `cd-loading` status line). The filter bar is hidden only when total is 0 (the empty state with Copy link stays as it is) | US-027-04 UI notes, US-045-01 precedent |
| No results | q set → "No submissions match '{q}'." (spec text). Status only → "No submissions with this status.". This is a muted paragraph, not `role="alert"`. It is not an error | US-027-04 alt flow |
| Stale responses | A `seqRef` request counter: every fetch (filter effect, Prev/Next, resync) takes `++seqRef.current` and drops its outcome when a newer fetch started. Fast typing never shows an older result | correctness |
| Row leaves the filter after a status change | It stays visible with its new chip until the next fetch, matching the existing non-optimistic flow (`changeStatus` only patches the row) | scope |

## 3. Implementation Plan

1. **Domain**: create `src/wa.domain/Collections/EntrySearch.cs` (static class, full XML docs).
   - Constants `RankExactEmail = 3`, `RankName = 2`, `RankEmail = 1`.
   - `public static int Rank(string term, string? senderName, string? senderEmail)` returns:
     - 3 when the email equals the term (OrdinalIgnoreCase)
     - else 2 when the name contains the term (OrdinalIgnoreCase)
     - else 1 when the email contains the term
     - else 0

     The doc comment says the store's SQL CASE mirrors it, with CI_AS collation in SQL.
   - `public static bool TryParseStatusFilter(string? wire, out byte? status)`: null, "" or "all" → true with status null; "received"/"accepted"/"declined"/"done" → true with the `CollectionEntryStatus` byte; anything else → false.

   Tests in `tests/wa.domain.unit/Collections/EntrySearchTests.cs`:
   - `Rank_ExactEmail_CaseInsensitive_Is3`
   - `Rank_ExactEmailAndNameMatch_Is3`
   - `Rank_NameContains_CaseInsensitive_Is2`
   - `Rank_EmailPartial_Is1`
   - `Rank_NoMatch_Or_Anonymous_Is0` (null name and null email)
   - `Ranks_Ordered_3_2_1`
   - `Order_ExactEmail_ThenName_ThenEmailPartial_ThenRecency`: a fixture of 5 rows (exact-old, name-new, name-old, partial-newest, no-match), sorted by Rank DESC, CreatedAtUtc DESC, Id DESC, gives the expected id sequence. This is the story's "deterministic sort, unit-tested".
   - `TryParseStatusFilter` theory over null / "" / "all" / the four names / "Accepted" / "bogus".

   Verify: `dotnet test tests/wa.domain.unit`.
2. **Application**:
   - `ListEntriesQuery`: append `string? Q = null, byte? Status = null` (positional defaults, so existing constructions still compile). Document both.
   - `ICollectionEntryStore.ListOwnedAsync` → `(Guid ownerId, Guid collectionId, string? term, byte? status, int? afterRank, DateTime? afterUtc, Guid? afterIdExcluded, int limit, CancellationToken ct)`. Update the docs: term null = plain newest-first list; otherwise the ranked search; total is always unfiltered.
   - `ListEntriesHandler.Handle`:
     1. `var term = SearchTerm.Normalize(request.Q);` (it throws before the store on too long).
     2. With a cursor: term null → `CursorCodec.Decode`; else `SearchCursorCodec.Decode`, then a term mismatch (Ordinal) → `throw new CursorFormatException("cursor belongs to a different search.")`.
     3. Pass term, `request.Status`, rank, position and limit to the store.

     Update the class summary (US-027-04).
   - Update the `SetEntryStatusHandlerTests` stub signature only.

   Tests in `ListEntriesHandlerTests`. The stub records `Term`, `Status` and `AfterRank`, and the existing 5 facts keep passing and assert `Term`/`Status`/`AfterRank` null. New facts:
   - `Q_Trimmed_PassedAsTerm`
   - `BlankQ_IsPlainList_PlainCursorDecoded`
   - `Q_WithSearchCursor_DecodesRankAndPosition`
   - `Q_CursorForOtherTerm_Throws_StoreNotCalled`
   - `Q_WithPlainCursor_Throws_StoreNotCalled`
   - `QTooLong_Throws_StoreNotCalled` (`SearchTermTooLongException`, `new string('a', SearchTerm.MaxLength + 1)`)
   - `Status_PassedThrough`

   Verify: `dotnet test tests/wa.application.unit`.
3. **Infrastructure**: in `CollectionEntryStore.ListOwnedAsync`, keep the header and count queries unchanged. Then build `var entries = db.Set<CollectionEntry>().AsNoTracking().Where(e => e.CollectionId == collectionId).Where(e => status == null || e.Status == status.Value);`.
   - **term null**: the existing keyset page over `entries` (unchanged code), with the plain `CursorCodec` nextCursor.
   - **term set**:
     1. `entries.Select(e => new { E = e, Rank = e.SenderEmail == term ? EntrySearch.RankExactEmail : e.SenderName != null && e.SenderName.Contains(term) ? EntrySearch.RankName : e.SenderEmail != null && e.SenderEmail.Contains(term) ? EntrySearch.RankEmail : 0 })`
     2. `.Where(x => x.Rank > 0)`
     3. The search keyset `.Where(x => afterRank == null || x.Rank < afterRank.Value || (x.Rank == afterRank.Value && (x.E.CreatedAtUtc < afterUtc!.Value || (x.E.CreatedAtUtc == afterUtc.Value && x.E.Id < afterIdExcluded!.Value))))`. This is a copy of `TransferSearchStore.cs:41-44`.
     4. Order rank DESC, CreatedAtUtc DESC, Id DESC, then `.Take(limit + 1)`, then `.Select(x => new { x.Rank, Row = new CollectionEntryRow(...) })`.

     `nextCursor = rows.Count > limit ? SearchCursorCodec.Encode(term, rows[limit-1].Rank, rows[limit-1].Row.CreatedAtUtc, rows[limit-1].Row.Id) : null`.

   The `CollectionId` predicate keeps the scan inside one collection via `IX_CollectionEntry_Collection` (TA-3.2). Verify: `dotnet build src/wa.slnx`.
4. **API**: in `CollectionEndpoints.cs` endpoint 30, after the Guid parse:
   - Add `if (!EntrySearch.TryParseStatusFilter(request.Query["status"].FirstOrDefault(), out var statusFilter)) throw new BusinessException(ProblemCodes.Validation, "status must be one of all / received / accepted / declined / done.");`.
   - Pass `request.Query["q"].FirstOrDefault()` and `statusFilter` into `ListEntriesQuery`.
   - Add `catch (wa.domain.Transfers.SearchTermTooLongException ex) { throw new BusinessException(ProblemCodes.QTooLong, ex.Message, ex); }` next to the cursor catch.
   - Update the route comment ("q/status arrive with US-027-04" → "US-027-04: q search (ranked, search cursor) + status filter").

   Verify: `dotnet build src/wa.slnx`, then the dotnet format verify step on src/wa.slnx (zero-warning build).
5. **Integration**: add the facts below to `tests/wa.api.integration/CollectionDashboardEndpointTests.cs`, reusing `SeedCollectionAsync` / `SeedEntryAsync` / `GetOkAsync` (`:82-141`):
   - `SearchMaria_OnlyMatching_CaseInsensitive_NameBeforeEmailPartial` (**AC-027-3**, US happy path 1):
     - Seed "Maria K." mk@x.com at t-3h, "Maria L." ml@x.com at t-2h, "John D." john@x.com at t-4h, and null name with Maria.S@x.com at t-1h.
     - `?q=MARIA` → ids [Maria L., Maria K., anonymous]. The newer email-partial row ranks below the name matches, and John is absent.
     - `total` is 4 (unfiltered, all 4 seeded).
   - `ExactEmailFirst_ThenName_ThenEmailPartial_ThenRecency` (US gherkin case 2):
     - Seed exact "Maria"/"Maria@X.com" at t-5h (oldest), "anna.maria@x.com" at t-1h, and "Bob"/"bob@x.com".
     - `?q=maria@x.com` → [exact, partial]. Also assert this equals the order the seeded rows get from `EntrySearch.Rank` + recency.
   - `NoMatch_EmptyItems_NotAnError`: `?q=zzz` → 200, items `[]`, nextCursor null, total = seeded count.
   - `EmptyQ_And_StatusAll_IsFullList`: `?q=&status=`, `?q=%20%20` and `?status=all` each return the same ids as the bare URL.
   - `StatusFilter_Alone_And_CombinedWithQ` (US happy path 2):
     - Seed Maria Received, Maria Accepted, John Accepted.
     - `?status=accepted` → the 2 accepted rows newest first.
     - `?q=maria&status=accepted` → only Maria Accepted.
   - `Search_PagedByCursor_NoOverlap_TermBound` (US happy path 3):
     - Seed 23 "Maria {i}" (pairs sharing a timestamp for the Id tie-break) and 5 "John {i}".
     - `?q=maria&limit=10` walks 10/10/3, and the last cursor is null. The union holds 23 distinct ids and contains no John.
     - Page 2's cursor with `q=john` → 400 VALIDATION. The same cursor without q → 400 VALIDATION.
   - `LiteralWildcards_MatchLiterally`: names "100% done", "a_b", "[x]" and "plain". `q=%25` → only "100% done"; `q=_` → only "a_b"; `q=%5B` → only "[x]".
   - `QTooLong_And_BadStatus_400`: 101 × 'a' → 400 `Q_TOO_LONG`; `status=bogus` and `status=Accepted` → 400 `VALIDATION`.
   - `ForeignOwner_WithQuery_NotFound`: a second user's `?q=maria` on the owner's collection → 404 `NOT_FOUND`.

   Verify (Docker running): dotnet test tests/wa.api.integration filtered to FullyQualifiedName~CollectionDashboardEndpointTests.
6. **Web data**: in `src/wa.web/src/features/collections/collectionEntries.ts`:
   - Add `export type EntryStatusFilter = EntryStatus | ''` and `export interface EntriesFilter { q: string; status: EntryStatusFilter }` plus `export const NO_FILTER: EntriesFilter = { q: '', status: '' }`.
   - `entriesUrl(id, cursor, filter = NO_FILTER)` builds a `URLSearchParams` in the order q (when non-empty), status (when non-empty), cursor (when non-null). The URL has no `?` when the params are empty. The existing assertions (`collectionEntries.test.ts:11,15`) still hold.
   - `fetchCollectionEntries(id, cursor, filter = NO_FILTER)` passes the filter through.

   Tests in `collectionEntries.test.ts`, describe 'entriesUrl (US-027-04)':
   - q encodes `?q=maria%20k` (URLSearchParams gives `maria+k`; assert via `new URL(...).searchParams.get('q') === 'maria k'`)
   - status only
   - q + status + cursor all present
   - NO_FILTER equals the old URL
6b. **Web page**: in `CollectionDashboardPage.tsx`:
   - State:
     - `query` (raw input)
     - `committedQ` (the debounced `normalizeQuery(query)`, set by a 300 ms SEARCH_DEBOUNCE_MS effect copied from `FilesPage.tsx:100-105`)
     - `statusFilter: EntryStatusFilter`
     - `seqRef`
     - `foundRef` (true after the first found)
   - Memo `filter = { q: committedQ, status: statusFilter }`.
   - The load effect is keyed on `[collectionId, attempt, committedQ, statusFilter]`:
     1. Before the first found it sets phase loading. After that it sets `loading`, clears `pageError` and does **not** blank the page.
     2. It resets `cursorsRef` to `[null]`, takes `seq = ++seqRef.current`, and fetches page 0 with the filter.
     3. When the outcome arrives, it does nothing if seq is stale. found → the existing assignments plus `setPageIndex(0)`. Otherwise, the first load → `setPhase(outcome)`; later loads → `setPageError(true)` (rows kept).
     4. It always clears `loading` for the current seq.

     The cleanup no longer needs `cancelled`, because the seq guard replaces it.
   - `goToPage` / `resyncPage`: pass `filter`, and use the same seq guard.
   - Render, when total > 0:
     1. Above `.cd-table-wrap`: `<div className="cd-filter" role="search">` with:
        - `<input type="search" className="cd-filter-input" maxLength={SEARCH_MAX_LENGTH}>` (aria-label collect.dashboard.searchLabel, placeholder collect.dashboard.searchPlaceholder)
        - `<select className="cd-filter-select">` (aria-label collect.dashboard.statusFilterLabel) with options: '' → collect.dashboard.statusAll, then the four statuses reusing the collect.dashboard.statusReceived/Accepted/Declined/Done labels
     2. When `rows.length === 0 && (committedQ !== '' || statusFilter !== '')`, render `<p className="cd-no-match">` instead of the table: collect.dashboard.noMatch with `{ query: committedQ }` when q is set, else collect.dashboard.noMatchStatus. The pager stays (both buttons disabled).
     3. The count line and the empty state (total 0) are unchanged.

   Update the component doc comment (US-027-04).
   - CSS: in `src/wa.web/src/index.css`, after `.cd-count` (~`:2353`), using existing tokens only:
     - `.cd-filter`: flex, wrap, gap 8px, margin 0 0 12px, max-width 640px.
     - `.cd-filter-input`: flex 1 1 240px, min-width 0, min-height 44px, padding 8px 12px, font-size = the fs-body token (16 px floor of check-tap-targets), background = bg-elevated token, color = fg token, 1px solid border token, radius-sm token. This is the `.ad-filter-input` recipe (`src/wa.web/src/index.css:2031`) plus the 44 px / body-size rules of `.mf-search-input` (`:1596`).
     - `.cd-filter-select`: the same box rules without flex.
     - `.cd-no-match`: margin 16px 0, the fs-small token, the fg-muted token colour.
   - i18n: add these 6 flat keys to all 8 locales, after collect.dashboard.zipFailed (line 373 in every file):

     | Key | en | de | es | fr | it | nl | pt | tr |
     |---|---|---|---|---|---|---|---|---|
     | collect.dashboard.searchLabel | Search submissions | Einreichungen durchsuchen | Buscar envíos | Rechercher des envois | Cerca invii | Inzendingen zoeken | Pesquisar envios | Gönderimlerde ara |
     | collect.dashboard.searchPlaceholder | Name or email | Name oder E-Mail | Nombre o correo | Nom ou e-mail | Nome o email | Naam of e-mail | Nome ou e-mail | Ad veya e-posta |
     | collect.dashboard.statusFilterLabel | Filter by status | Nach Status filtern | Filtrar por estado | Filtrer par statut | Filtra per stato | Filteren op status | Filtrar por status | Duruma göre filtrele |
     | collect.dashboard.statusAll | All | Alle | Todos | Tous | Tutti | Alle | Todos | Tümü |
     | collect.dashboard.noMatch | No submissions match '{{query}}'. | Keine Einreichungen passend zu '{{query}}'. | Ningún envío coincide con '{{query}}'. | Aucun envoi ne correspond à '{{query}}'. | Nessun invio corrisponde a '{{query}}'. | Geen inzendingen gevonden voor '{{query}}'. | Nenhum envio corresponde a '{{query}}'. | '{{query}}' ile eşleşen gönderim yok. |
     | collect.dashboard.noMatchStatus | No submissions with this status. | Keine Einreichungen mit diesem Status. | No hay envíos con este estado. | Aucun envoi avec ce statut. | Nessun invio con questo stato. | Geen inzendingen met deze status. | Nenhum envio com este status. | Bu durumda gönderim yok. |

   Tests in `CollectionDashboardPage.test.tsx`, new describe 'CollectionDashboardPage (US-027-04)', using the existing `stubFetch` / `page` / `render` / `flush` harness. Call `vi.useFakeTimers()` **before** `render` (precedent `FilesPage.test.tsx:789`) and `vi.useRealTimers()` in a finally block.
   - **AC-027-3**: typing "maria" causes no `q=` fetch at t+299 ms. At t+300 the fetch URL has `q=maria` and no cursor, the rows are replaced, and the input is still in the DOM (no loading screen).
   - Changing the status select to `accepted` fetches at once with `status=accepted`.
   - No match for q: the text "No submissions match 'zzz'." appears, there is no `table`, and the count line still shows the total.
   - Status-only no match: the noMatchStatus text appears.
   - A filter change resets paging: go to page 2, type a query, and the next fetch has no `cursor=` while Prev is disabled.
   - Total 0: no `.cd-filter`, and the empty state is unchanged.
   - Stale responses: the first filtered fetch resolves **after** the second (deferred promises in the handler list), and the rows show the second result.

   Verify: from the wa.web folder, `npm run lint && npm run test:run && npm run build`, then `node ../../scripts/check-theme-tokens.mjs`, `node ../../scripts/check-contrast.mjs` and `node ../../scripts/check-telemetry-pii.mjs`.
7. **Full gate**: AGENT.md §4 (the integration project builds; the run is filtered to this class). Then the commit `feat: US-027-04 find a specific person's submission — q search + status filter on endpoint 30`.

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `src/wa.domain/Collections/EntrySearch.cs` | CREATE | Rank constants 3/2/1, `Rank(term, name, email)` reference function, `TryParseStatusFilter` |
| `tests/wa.domain.unit/Collections/EntrySearchTests.cs` | CREATE | Rank cases, deterministic order fixture, status-filter theory |
| `src/wa.application/UseCases/Collections/ListEntriesQuery.cs` | MODIFY | Append `string? Q = null, byte? Status = null` + docs |
| `src/wa.application/UseCases/Collections/Interfaces/ICollectionEntryStore.cs` | MODIFY | `ListOwnedAsync` gains `term`, `status`, `afterRank` + docs |
| `src/wa.application/UseCases/Collections/ListEntriesHandler.cs` | MODIFY | Normalise q (SearchTerm), plain vs search cursor decode, term binding, pass filter |
| `src/wa.infrastructure/Persistence/CollectionEntryStore.cs` | MODIFY | Status predicate both modes; ranked CASE search page + SearchCursorCodec when term set |
| `src/wa.api/Endpoints/CollectionEndpoints.cs` | MODIFY | Endpoint 30: parse `status`, pass `q`, map SearchTermTooLongException → Q_TOO_LONG, comment |
| `tests/wa.application.unit/Collections/ListEntriesHandlerTests.cs` | MODIFY | Stub signature + Term/Status/AfterRank capture; 7 new facts |
| `tests/wa.application.unit/Collections/SetEntryStatusHandlerTests.cs` | MODIFY | Stub `ListOwnedAsync` signature only |
| `tests/wa.api.integration/CollectionDashboardEndpointTests.cs` | MODIFY | 9 new facts (step 5) |
| `src/wa.web/src/features/collections/collectionEntries.ts` | MODIFY | `EntriesFilter`, NO_FILTER, filter-aware `entriesUrl` / `fetchCollectionEntries` |
| `src/wa.web/src/features/collections/collectionEntries.test.ts` | MODIFY | URL-with-filter cases |
| `src/wa.web/src/features/collections/CollectionDashboardPage.tsx` | MODIFY | Filter bar, debounce, filter-keyed load without blanking, seq guard, no-match text |
| `src/wa.web/src/features/collections/CollectionDashboardPage.test.tsx` | MODIFY | US-027-04 describe (7 tests) |
| `src/wa.web/src/index.css` | MODIFY | `.cd-filter`, `.cd-filter-input`, `.cd-filter-select`, `.cd-no-match` |
| `src/wa.web/src/core/i18n/locales/en.json` | MODIFY | 6 keys (table above) |
| `src/wa.web/src/core/i18n/locales/de.json` | MODIFY | 6 keys |
| `src/wa.web/src/core/i18n/locales/es.json` | MODIFY | 6 keys |
| `src/wa.web/src/core/i18n/locales/fr.json` | MODIFY | 6 keys |
| `src/wa.web/src/core/i18n/locales/it.json` | MODIFY | 6 keys |
| `src/wa.web/src/core/i18n/locales/nl.json` | MODIFY | 6 keys |
| `src/wa.web/src/core/i18n/locales/pt.json` | MODIFY | 6 keys |
| `src/wa.web/src/core/i18n/locales/tr.json` | MODIFY | 6 keys |

**`src/wa.application/UseCases/Collections/ListEntriesHandler.cs`** — current body (`:16-26`). Mirror `SearchMyTransfersHandler.cs:30-44` for the search branch:
```csharp
public async Task<ListEntriesResult?> Handle(ListEntriesQuery request, CancellationToken cancellationToken)
{
    DateTime? afterUtc = null;
    Guid? afterIdExcluded = null;
    if (!string.IsNullOrEmpty(request.Cursor))
    {
        (afterUtc, afterIdExcluded) = CursorCodec.Decode(request.Cursor);
    }
    return await _entries.ListOwnedAsync(request.OwnerId, request.CollectionId, afterUtc, afterIdExcluded, request.Limit, cancellationToken);
}
```

**`src/wa.infrastructure/Persistence/CollectionEntryStore.cs`** — `ListOwnedAsync` (`:22-46`). The header (`:25-30`) and count (`:32`) stay. Replace the page query (`:34-45`) with the two-mode version from step 3. `wa.domain.Collections` and `wa.domain.Transfers` are already imported (`:4-5`). The current page query:
```csharp
var rows = await db.Set<CollectionEntry>()
    .AsNoTracking()
    .Where(e => e.CollectionId == collectionId)
    .Where(e => afterUtc == null || e.CreatedAtUtc < afterUtc.Value || (e.CreatedAtUtc == afterUtc.Value && e.Id < afterIdExcluded!.Value))
    .OrderByDescending(e => e.CreatedAtUtc)
    .ThenByDescending(e => e.Id)
    .Take(limit + 1)
    .Select(e => new CollectionEntryRow(e.Id, e.SenderName, e.SenderEmail, e.FileCount, e.SizeBytes, e.Status, e.CreatedAtUtc))
    .ToListAsync(ct);
var nextCursor = rows.Count > limit ? CursorCodec.Encode(rows[limit - 1].CreatedAtUtc, rows[limit - 1].Id) : null;
return new ListEntriesResult(header, total, rows.Take(limit).ToList(), nextCursor);
```
`SetStatusAsync` (`:50-76`) is untouched.

**`src/wa.api/Endpoints/CollectionEndpoints.cs`** — endpoint 30 (`:55-96`). Edit only `:65-71`:
```csharp
if (!Guid.TryParse(id, out var collectionId))
    throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound));

ListEntriesResult? r;
try { r = await sender.Send(new ListEntriesQuery(userId, collectionId, request.Query["cursor"].FirstOrDefault(), limit), ct); }
catch (wa.domain.Transfers.CursorFormatException ex) { throw new BusinessException(ProblemCodes.Validation, ex.Message, ex); }
```
`wa.domain.Collections` is already imported (EntryStatusRules is used at `:230`). The response projection (`:73-95`) is unchanged.

**`tests/wa.application.unit/Collections/ListEntriesHandlerTests.cs`** — the stub (`:68-91`) changes to the 9-arg `ListOwnedAsync` and records `Term`, `Status` and `AfterRank`. `Page()` (`:65`) is reused. `using wa.domain.Transfers;` (`:2`) already covers `SearchCursorCodec` / `SearchTerm`.

**`tests/wa.application.unit/Collections/SetEntryStatusHandlerTests.cs`** — `:120-121` only:
```csharp
public Task<ListEntriesResult?> ListOwnedAsync(Guid ownerId, Guid collectionId, DateTime? afterUtc, Guid? afterIdExcluded, int limit, CancellationToken ct) =>
    throw new NotSupportedException();
```

**`src/wa.web/src/features/collections/collectionEntries.ts`** — `entriesUrl` / `fetchCollectionEntries` (`:36-55`). Add the third param with a default so the other callers stay valid. Callers: `CollectionDashboardPage.tsx:82,115,177` and `collectionEntries.test.ts:11,15,29,45,50,57`.

**`src/wa.web/src/features/collections/CollectionDashboardPage.tsx`** — the load effect (`:78-98`), `goToPage` (`:111-126`), `resyncPage` (`:174-187`) and the found-phase render (`:221-309`). Imports to add: `useMemo` and `SEARCH_DEBOUNCE_MS, SEARCH_MAX_LENGTH, normalizeQuery` from `'../files/search'`, plus the `EntriesFilter` / `EntryStatusFilter` types. The US-027-03 / US-027-02 / US-029-01 row logic (actions, Zip, Done dimming) is untouched.

**`src/wa.web/src/features/collections/CollectionDashboardPage.test.tsx`** — the harness `stubFetch` (`:36-44`) returns handlers in order. For the stale-response test, wrap a handler in a deferred `Promise<Response>`. That needs the handler type widened to `() => Response | Promise<Response>`, a backwards-compatible change.

## 4. Open Questions / Risks

- **feature.search not applied** to collection search (it gates F-XCT-002 transfer search, FR-045-5). Collection search rides feature.collect only. If the owner wants one kill switch for all search, it is a one-line handler flag read later.
- **`total` stays unfiltered.** The count line keeps saying "12 submissions" while a filter shows fewer rows. A filtered "3 of 12" count would be a wire-shape addition; not in the spec.
- **EF Contains escaping**: the plan relies on EF 10 escaping `%`/`_`/`[` in the LIKE parameter (D-21 precedent). If `LiteralWildcards_MatchLiterally` fails, the Coder should switch the two Contains to EF.Functions.Like with a pattern built by a small pure escape helper in `EntrySearch` (escape char `\`), and unit-test the helper. Same semantics, no plan change needed.
- **Parallel T-029-02** may also edit `SetEntryStatusHandlerTests.cs`. This plan touches only its stub's `ListOwnedAsync` line, so any conflict is a one-line rebase.
- **Docs close-out (orchestrator)**: TA-4.2 row 30 (`docs/03-technical-architecture.md:550`, "q / status reserved … (ignored)") and REPO-FACTS endpoint row (`docs/REPO-FACTS.md:61`) must describe `q` (1..100, Q_TOO_LONG, ranked search cursor) and `status`. The route count is unchanged.
