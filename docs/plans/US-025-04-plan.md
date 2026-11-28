# US-025-04 plan — Set a due date when creating (F-COL-001, T-041 slice 4 — last)

## 1. Goal

The create card gets an optional native date picker. The picked date is sent as an ISO-8601 instant `dueAt` (end of that day in the collector's browser time zone, **D-24**), stored as `Collection.DueAtUtc`, and decides the initial status: past → `PastDue` (EC-025-4), future or none → `Open`. The 201 and the public GET return `dueAt` + `status`. The `(Status, DueAtUtc)` index the F-COL-004 timer needs is added.
**Exit check:** `CollectionLifecycleTests`, the new `CreateCollectionHandlerTests` facts, the integration facts `DueDate_Future_StoredOpen_ExposedOnCreateAndPublicGet` / `DueDate_Past_StoredPastDue` / `Schema_DueIndexIsStatusThenDueAt`, and the vitest cases in `dueDate.test.ts` + `CreateCollectionPage.test.tsx` are green, plus the full AGENT.md §4 gate.

## 2. Design & Decisions

**D-24 (owner, 2026-11-28, option A) — the time zone mapping.**
- A picked date `YYYY-MM-DD` means local 23:59:59.999 of that day in the browser. The SPA converts it with `new Date(y, m - 1, d, 23, 59, 59, 999).toISOString()`.
- The server never sees a date-only value or a zone. It stores the instant it gets. This follows the US-022-01 `scheduledSendAt` convention (`src/wa.api/Endpoints/TransferWriteEndpoints.cs:96-103`).
- So "today" is not past due, and yesterday or earlier is past due at create.
- Logged in `docs/Open-Decisions-and-Constants.md` (Part 1 row D-24 + Part 3 row). Spec wording is amended in this plan commit: FR-025-1, EC-025-4 and the US-025-04 happy path.

**Initial status is a pure domain function (TA-2 onion; golden rule 11 clock).**
- New `wa.domain.Collections.CollectionLifecycle.InitialStatus(DateTime? dueAtUtc, DateTime nowUtc)`.
- It returns `CollectionStatus.PastDue` when `dueAtUtc <= nowUtc`, else `CollectionStatus.Open`. No due date → `Open` (FR-028-5).
- `<=` matches the F-COL-004 timer predicate `DueAtUtc <= now` (F-COL-004 technical notes), so create-time and timer-time agree at the boundary.
- The handler calls it with `_time.GetUtcNow().UtcDateTime`. It never uses `DateTime.UtcNow`.
- F-COL-004 (T-045) will extend this class with the grace math (DUE_GRACE_DAYS). No grace constant is added here: the value is undecided, and F-COL-004 now says "pending (undecided)" after the stale D-21 label fix in this commit.

**Split with F-COL-004 (recorded).**
- The story AC says "future due date → when it passes → PastDue (banner)".
- This task covers it at the function level. `InitialStatus(due, now)` with `now` after `due` gives `PastDue`, so the same rule the timer applies is unit-tested here.
- The **stored** transition of an existing row over time is the T-045 timer sub-step: `f-expire`, its own `JobRun` key, TA-6.1/6.3. So is the banner (US-028-01).
- No effective-status-on-read is added. Two sources of truth would drift once the timer and grace exist, and F-COL-004 already chose the stored-status design.
- So until T-045 lands, a row created with a future date stays `Open` in storage after the date passes. That is documented here and is not a defect of this task.

**Where `dueAt` is parsed: the handler, not the endpoint.**
- Reason: the existing order pin is "plan check before validation" (`CreateCollectionHandler.cs:38-47`, test `Free_WithEmptyTitle_StillForbidden_NotValidation`). If the endpoint parsed `dueAt`, a Free user with a bad `dueAt` would get 400 instead of 403.
- So `CreateCollectionRequest.DueAt` and `CreateCollectionCommand.DueAt` carry the raw `string?`.
- The handler parses it after the description check with `DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var v)` and uses `v.UtcDateTime`.
  - `AssumeUniversal`: a string with no offset is read as UTC, so the result does not depend on the server's zone.
  - A failed parse (including empty or whitespace) throws the new `CollectionValidationException.ForDueAtInvalid()`, field `dueAt`. The endpoint already maps that to 400 VALIDATION with `errors[0].field` (`CollectionEndpoints.cs:43-46`). No new ProblemCode.
- Absent or JSON null means no due date.
- The parse is lenient on purpose: the only client is the SPA, which always sends `toISOString()`.
- No upper bound or "too far in the past" rule. The spec has none, and a new limit needs escalation (AGENT.md §7).

**Wire contract (TA-4.2 #25 / #27 extension; no new route).**
- POST body: optional `dueAt` (string).
- 201 adds `dueAt` (UTC ISO or null, via `EndpointFormatting.AsUtc` like `PublicTransferEndpoints.cs:38`). `status` is already there and now reflects `pastDue`.
- Public GET adds `status` ("open" | "pastDue" | "closed") and `dueAt`. These are the contributor-visible due state F-COL-004 needs (FR-028-1 contributor line). They carry no PII.
- The status-to-wire mapping moves into one private helper in `CollectionEndpoints` so both routes share it.
- The event payload and telemetry stay unchanged, so the R8 PII guard and closed sets are untouched.
- The web guest page (`CollectPage`) does **not** consume the new fields yet. The contributor past-due line is US-028-01.

**Schema (golden rule 4, TA-3.2 addition named in the story's tech note).**
- New index only: `IX_Collection_Due ON dbo.Collection (Status, DueAtUtc)`. Name follows `IX_Transfer_Sched` / `IX_Transfer_Expiry` (TA-3.2 DDL).
- Column `DueAtUtc DATETIME2 NULL` already exists (migration 20261128134610_AddCollection).
- New migration `AddCollectionDueIndex`. TA-3.2 DDL is amended in this plan commit.

**Web (UI notes: native `<input type=date>`, optional, helper copy from the story).**
- New pure helper `features/collections/dueDate.ts` holds the D-24 conversion:
  - `dueDateToIso('')` returns null;
  - a malformed or impossible date returns null (round-trip check on y/m/d);
  - otherwise it returns the ISO string of the local end of day.
- `createCollection` gets a 4th param `dueAt: string | null = null`. It adds `dueAt` to the body **only when non-null**, so the existing exact-body test stays valid.
- `CreatedCollection` is unchanged: the confirmation screen does not show the due date (not in the story).
- No `min` attribute: past dates are allowed (EC-025-4).
- Reuses the `.cc-input` / `.cc-helper` classes (`src/wa.web/src/index.css:1235`, `:1276`). No CSS or token change.
- Two new i18n keys in all 8 bundles. A server 400 on `dueAt` maps to the existing generic form error (field null), because the client cannot normally produce it.

**Out of scope:** editing the due date after creation (F-COL-004-4 / collection screen), banners, grace, auto-close, the timer, and the My Collections list (endpoint 26, T-042).

**T-041 close-out check.** The row (`docs/Milestone-Backlog.md:98`) lists:
- entity + DDL + migration — done in US-025-01/03; the index is added here;
- `CreateCollectionCommand` + POST 25 — done in US-025-01;
- 8-char linkId — done in US-025-01/02;
- plan gate — done in US-025-01 (D-23).

Nothing else is missing. After this story T-041 can be marked done.

## 3. Implementation Plan

1. **Domain: lifecycle function.**
   - CREATE `src/wa.domain/Collections/CollectionLifecycle.cs`: `public static class CollectionLifecycle` (namespace `wa.domain.Collections`, XML docs). It has `public static byte InitialStatus(DateTime? dueAtUtc, DateTime nowUtc) => dueAtUtc is { } due && due <= nowUtc ? CollectionStatus.PastDue : CollectionStatus.Open;`.
   - CREATE `tests/wa.domain.unit/Collections/CollectionLifecycleTests.cs`:
     - `NoDueDate_Open` (FR-028-5 / story "no due date");
     - `FutureDue_Open`;
     - `DueEqualsNow_PastDue` (boundary);
     - `PastDue_PastDue` (EC-025-4);
     - `FutureDue_OnceNowPassesIt_PastDue` (story AC, function level: same due, `now = due + 1 tick` → PastDue).
   - Verify: dotnet test tests/wa.domain.unit with filter FullyQualifiedName~CollectionLifecycle.
2. **Domain doc touch.** MODIFY `src/wa.domain/Collection.cs:33` summary of `DueAtUtc`: "Optional due date (UTC instant): end of the picked day in the collector's browser time zone (D-24); null = Open forever (FR-028-5)."
3. **Application: command, request, result, handler, exception.**
   - `CreateCollectionRequest`: append `string? DueAt` plus a `<param>` doc.
   - `CreateCollectionCommand`: append `string? DueAt = null` plus a `<param>` doc. The default keeps every existing construction compiling.
   - `CreateCollectionResult`: append `DateTime? DueAtUtc` plus a `<param>` doc.
   - `CollectionValidationException`:
     - add `public static CollectionValidationException ForDueAtInvalid() => new("dueAt", "Due date must be an ISO 8601 date-time.");`;
     - update the `Field` summary to "`title`, `description` or `dueAt`".
   - `CreateCollectionHandler`:
     - after the description check (line 47), parse `request.DueAt` per §2 into `DateTime? dueAtUtc` (private static helper `ParseDueAt`, `<exception>` doc);
     - at line 58, keep `now`;
     - line 65: `DueAtUtc = dueAtUtc`;
     - line 66: `Status = CollectionLifecycle.InitialStatus(dueAtUtc, now)`;
     - add `using System.Globalization;`;
     - pass `collection.DueAtUtc` as the new last result arg (line 88-89);
     - update the class summary ("US-025-04: optional due date, initial status from CollectionLifecycle").
   - `GetPublicCollectionResult`: append `byte Status, DateTime? DueAtUtc` plus docs. `GetPublicCollectionHandler` line 21-22 passes `collection.Status, collection.DueAtUtc`.
   - Tests, MODIFY `tests/wa.application.unit/Collections/CreateCollectionHandlerTests.cs`. Extend `Run` with a trailing `string? dueAt = null` that is passed into the command. Add:
     - `FutureDue_StoredOpen_ResultCarriesDue` — `Now.AddDays(7)` as `"O"` string: row DueAtUtc equals it, Status Open, result.DueAtUtc set (AC-025-1 "with a due date").
     - `PastDue_StoredPastDue` — `Now.AddDays(-1)` (EC-025-4).
     - `OffsetInput_StoredAsUtc` — `"2026-12-05T23:59:59.999+01:00"` gives DueAtUtc `2026-12-05T22:59:59.999Z`, Kind-independent compare (D-24 wire).
     - `NoDue_NullAndOpen` — no due date gives Open.
     - `MalformedDue_ThrowsValidation_FieldDueAt_NoStore` — `"tomorrow"` and `""`, as a Theory.
     - `Free_WithMalformedDue_StillForbidden` (order pin).
   - Tests, MODIFY `tests/wa.application.unit/Collections/GetPublicCollectionHandlerTests.cs`: add `KnownLink_ReturnsStatusAndDue` — a stub collection with Status PastDue + DueAtUtc gives both in the result.
   - Verify: dotnet test tests/wa.application.unit with filter FullyQualifiedName~Collection.
4. **API: endpoint.**
   - MODIFY `src/wa.api/Endpoints/CollectionEndpoints.cs`:
     - line 28: pass `req?.DueAt` as the new last command arg;
     - 201 object: add `dueAt = r.DueAtUtc is { } due ? EndpointFormatting.AsUtc(due) : (DateTime?)null`;
     - replace the inline ternary (line 35) with `status = StatusWire(r.Status)`;
     - public GET (line 54): add `status = StatusWire(r.Status), dueAt = …` (same expression);
     - add a `private static string StatusWire(byte status)` with XML docs;
     - update comment line 49 ("title + description + field setup + due state").
5. **Infrastructure + migration.**
   - MODIFY `src/wa.infrastructure/Persistence/EntityConfigurations/CollectionConfiguration.cs`: after line 41 add `b.HasIndex(c => new { c.Status, c.DueAtUtc }).HasDatabaseName("IX_Collection_Due");` with a comment "US-025-04: F-COL-004 timer query (TA-3.2 addition)". Update the class summary to list IX_Collection_Due.
   - Generate from the repo root: dotnet ef migrations add AddCollectionDueIndex with project src/wa.infrastructure and startup project src/wa.api (AGENT.md §5.3).
   - **Read Up AND Down.**
     - Up must be exactly one `CreateIndex(name: "IX_Collection_Due", table: "Collection", columns: new[] { "Status", "DueAtUtc" })`.
     - Down must be exactly one `DropIndex`.
     - Delete any `UpdateData` (stale ProLimitsTwentyGb, pitfalls.md "EF migrations") or other unrelated operation from both.
   - Do not hand-edit the snapshot.
   - Verify: `dotnet build src/wa.slnx`.
6. **Integration facts.** MODIFY `tests/wa.api.integration/CreateCollectionEndpointTests.cs`.
   - **Stale fact to fix:** `PublicGet_NoCookie_ExposesOnlyTitleDescriptionAndFieldSetup` (line 205-218) asserts the exact public key set.
     - Change the expected array to `["description", "dueAt", "requireEmail", "requireFiles", "requireName", "status", "title"]`.
     - Rename it `PublicGet_NoCookie_ExposesOnlyTitleDescriptionFieldSetupAndDueState`.
   - Add:
     - `DueDate_Future_StoredOpen_ExposedOnCreateAndPublicGet` (AC-025-1 with due date). POST `dueAt = DateTimeOffset.UtcNow.AddDays(30).ToString("O")`. Then:
       - 201 `status` "open";
       - `dueAt` parses to the same instant;
       - row DueAtUtc equals it, Status Open;
       - public GET `status` "open", `dueAt` same.
     - `DueDate_Past_StoredPastDue` (EC-025-4). `AddDays(-1)` gives 201 `status` "pastDue", row Status PastDue, public GET "pastDue".
     - `NoDueDate_OpenAndNullDueAt`: 201 `dueAt` is JSON null, row DueAtUtc null.
     - `MalformedDueDate_Validation_FieldDueAt_NoRow`: `"dueAt":"soon"` gives 400 VALIDATION, `errors[0].field` "dueAt", 0 rows.
     - `Schema_DueIndexIsStatusThenDueAt`: `SELECT c.name AS [Value] FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id WHERE i.name = 'IX_Collection_Due' AND i.object_id = OBJECT_ID('dbo.Collection') ORDER BY ic.key_ordinal` gives `["Status", "DueAtUtc"]`.
   - Verify (Docker running): dotnet test tests/wa.api.integration with filter FullyQualifiedName~CreateCollectionEndpointTests.
7. **Web helper.**
   - CREATE `src/wa.web/src/features/collections/dueDate.ts`. Export `dueDateToIso(value: string): string | null`:
     - regex `^(\d{4})-(\d{2})-(\d{2})$`;
     - `new Date(y, m - 1, d, 23, 59, 59, 999)`;
     - return null unless getFullYear/getMonth/getDate round-trip;
     - otherwise `toISOString()`;
     - top doc comment cites D-24.
   - CREATE `src/wa.web/src/features/collections/dueDate.test.ts`. Expectations are built with the same local constructor, so they do not depend on the test machine's zone. Cases:
     - '' → null;
     - '2026-02-30' → null;
     - 'abc' → null;
     - '2026-12-05' → equals `new Date(2026, 11, 5, 23, 59, 59, 999).toISOString()`;
     - parsing it back gives local hours 23 / minutes 59 and the same local date.
8. **Web client + page.**
   - MODIFY `createCollection.ts`: signature `createCollection(title, description, setup, dueAt: string | null = null)`, body `JSON.stringify({ title, description, ...setup, ...(dueAt !== null ? { dueAt } : {}) })`. Update the doc comment.
   - MODIFY `createCollection.test.ts`: add `'dueAt given -> sent in body; absent when null'`.
   - MODIFY `CreateCollectionPage.tsx`:
     - state `const [dueDate, setDueDate] = useState('')`;
     - after the description block (line 145), add a `<div>` with `<label className="pf-label" htmlFor="cc-due">{i18n.t('collect.create.dueLabel')}</label>`, `<input id="cc-due" className="cc-input" type="date" value={dueDate} aria-describedby="cc-due-helper" onChange={(e) => setDueDate(e.target.value)} />` and `<p id="cc-due-helper" className="cc-helper">{i18n.t('collect.create.dueHelper')}</p>`;
     - line 73: `createCollection(normalizedTitle, normalizeDescription(description), fieldSetup, dueDateToIso(dueDate))`;
     - add the import.
   - MODIFY `CreateCollectionPage.test.tsx`. Use the existing `stubFetch` / `setValue` helpers. Add:
     - `'due date input is optional with the grace helper'`: `#cc-due` has type date, no `required`, and `aria-describedby` points at helper text equal to the en copy;
     - `'picked due date reaches the POST as end of local day; empty sends no dueAt'`: set '2026-12-05' → `JSON.parse(posts[0].body).dueAt === dueDateToIso('2026-12-05')`. A second render without a date → no `dueAt` key.
   - MODIFY all 8 locale bundles `src/wa.web/src/core/i18n/locales/{en,de,es,fr,it,nl,pt,tr}.json`. Add the two keys after `collect.create.descriptionLabel` (see below).
   - Verify: `cd src/wa.web && npm run lint && npm run test:run && npm run build`.
9. **Full gate** (AGENT.md §4): domain/application/workers unit, integration (Docker), dotnet format src/wa.slnx (verify, no changes), web lint/test/build, theme/contrast/PII scripts. Then one `feat: US-025-04 …` commit with exactly the FILES FOR CODER plus the two generated migration files.

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `src/wa.domain/Collections/CollectionLifecycle.cs` | CREATE | `InitialStatus(DateTime? dueAtUtc, DateTime nowUtc)` per §2 |
| `src/wa.domain/Collection.cs` | MODIFY | `DueAtUtc` XML summary (D-24) |
| `src/wa.application/UseCases/Collections/CreateCollectionRequest.cs` | MODIFY | append `string? DueAt` + doc |
| `src/wa.application/UseCases/Collections/CreateCollectionCommand.cs` | MODIFY | append `string? DueAt = null` + doc |
| `src/wa.application/UseCases/Collections/CreateCollectionResult.cs` | MODIFY | append `DateTime? DueAtUtc` + doc |
| `src/wa.application/UseCases/Collections/CollectionValidationException.cs` | MODIFY | `ForDueAtInvalid()` (field `dueAt`); Field summary |
| `src/wa.application/UseCases/Collections/CreateCollectionHandler.cs` | MODIFY | parse dueAt after description check; store DueAtUtc; status from `CollectionLifecycle.InitialStatus`; result arg |
| `src/wa.application/UseCases/Collections/GetPublicCollectionResult.cs` | MODIFY | append `byte Status, DateTime? DueAtUtc` + docs |
| `src/wa.application/UseCases/Collections/GetPublicCollectionHandler.cs` | MODIFY | pass Status + DueAtUtc |
| `src/wa.api/Endpoints/CollectionEndpoints.cs` | MODIFY | pass DueAt; `dueAt` in 201 + public GET; `status` in public GET; `StatusWire` helper |
| `src/wa.infrastructure/Persistence/EntityConfigurations/CollectionConfiguration.cs` | MODIFY | `IX_Collection_Due` on (Status, DueAtUtc) |
| `src/wa.infrastructure/Persistence/Migrations/WaDbContextModelSnapshot.cs` | MODIFY | regenerated by `dotnet ef migrations add AddCollectionDueIndex` |
| `tests/wa.domain.unit/Collections/CollectionLifecycleTests.cs` | CREATE | 5 facts per step 1 |
| `tests/wa.application.unit/Collections/CreateCollectionHandlerTests.cs` | MODIFY | `Run` dueAt param + 6 facts per step 3 |
| `tests/wa.application.unit/Collections/GetPublicCollectionHandlerTests.cs` | MODIFY | `KnownLink_ReturnsStatusAndDue` |
| `tests/wa.api.integration/CreateCollectionEndpointTests.cs` | MODIFY | stale key-set fact + 5 facts per step 6 |
| `src/wa.web/src/features/collections/dueDate.ts` | CREATE | `dueDateToIso` (D-24) |
| `src/wa.web/src/features/collections/dueDate.test.ts` | CREATE | step 7 cases |
| `src/wa.web/src/features/collections/createCollection.ts` | MODIFY | optional 4th param `dueAt`, sent only when non-null |
| `src/wa.web/src/features/collections/createCollection.test.ts` | MODIFY | dueAt body case |
| `src/wa.web/src/features/collections/CreateCollectionPage.tsx` | MODIFY | date input + helper; pass `dueDateToIso(dueDate)` |
| `src/wa.web/src/features/collections/CreateCollectionPage.test.tsx` | MODIFY | 2 cases per step 8 |
| `src/wa.web/src/core/i18n/locales/en.json` | MODIFY | 2 keys |
| `src/wa.web/src/core/i18n/locales/de.json` | MODIFY | 2 keys |
| `src/wa.web/src/core/i18n/locales/es.json` | MODIFY | 2 keys |
| `src/wa.web/src/core/i18n/locales/fr.json` | MODIFY | 2 keys |
| `src/wa.web/src/core/i18n/locales/it.json` | MODIFY | 2 keys |
| `src/wa.web/src/core/i18n/locales/nl.json` | MODIFY | 2 keys |
| `src/wa.web/src/core/i18n/locales/pt.json` | MODIFY | 2 keys |
| `src/wa.web/src/core/i18n/locales/tr.json` | MODIFY | 2 keys |

Generated and inside the commit boundary, with paths known only after generation: src/wa.infrastructure/Persistence/Migrations/(timestamp)_AddCollectionDueIndex.cs and its .Designer.cs.

**Existing code the Coder changes**

`src/wa.application/UseCases/Collections/CreateCollectionHandler.cs:41-72` (current):
```csharp
var title = CollectionText.NormalizeTitle(request.Title);
if (title.Length == 0) throw CollectionValidationException.ForTitleRequired();
if (title.Length > Collection.TitleMaxLength) throw CollectionValidationException.ForTitleTooLong();

var description = CollectionText.NormalizeDescription(request.Description);
if (description is not null && description.Length > Collection.DescriptionMaxLength)
    throw CollectionValidationException.ForDescriptionTooLong();
// ← insert: var dueAtUtc = ParseDueAt(request.DueAt);
...
var now = _time.GetUtcNow().UtcDateTime;
var collection = new Collection
{
    ...
    DueAtUtc = null,                    // → dueAtUtc
    Status = CollectionStatus.Open,     // → CollectionLifecycle.InitialStatus(dueAtUtc, now)
    ...
};
```
Target helper (valid C#):
```csharp
/// <summary>Parses the optional ISO-8601 due instant; an offset-less value is read as UTC (D-24: the SPA always sends an instant).</summary>
/// <param name="raw">The raw <c>dueAt</c> from the request; null means no due date.</param>
/// <returns>The UTC due instant, or null when none was given.</returns>
/// <exception cref="CollectionValidationException">The value is not a parseable date-time.</exception>
private static DateTime? ParseDueAt(string? raw)
{
    if (raw is null) return null;
    if (!DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
        throw CollectionValidationException.ForDueAtInvalid();
    return parsed.UtcDateTime;
}
```
The handler's existing `<exception cref="CollectionValidationException">` line (34) should say "title, description or due date".

`src/wa.api/Endpoints/CollectionEndpoints.cs:28-40` and `:52-54` are shown in §3 step 4. Line 35 currently reads `status = r.Status == CollectionStatus.Open ? "open" : r.Status == CollectionStatus.PastDue ? "pastDue" : "closed",`. Move that expression verbatim into `StatusWire`.

`src/wa.application/UseCases/Collections/GetPublicCollectionHandler.cs:21-22` (current):
```csharp
return collection is null ? null : new GetPublicCollectionResult(
    collection.Title, collection.Description, collection.RequireName, collection.RequireEmail, collection.RequireFiles);
```

`tests/wa.application.unit/Collections/CreateCollectionHandlerTests.cs:60-61` (current `Run`):
```csharp
private static Task<CreateCollectionResult> Run(Fixture f, string? title, string? description = null, bool? requireName = null, bool? requireEmail = null, bool? requireFiles = null) =>
    f.Build().Handle(new CreateCollectionCommand(Owner, title, description, requireName, requireEmail, requireFiles), CancellationToken.None);
```
The fixture clock is `Now = 2026-11-28T12:00:00Z` (line 16) via `ManualTimeProvider`.

`tests/wa.api.integration/CreateCollectionEndpointTests.cs:216` (stale exact key set):
```csharp
Assert.Equal(["description", "requireEmail", "requireFiles", "requireName", "title"], pub.EnumerateObject().Select(p => p.Name).Order().ToArray());
```
Post helper: `Post(Guid? userId, string body)` (line 86). Schema helpers `ColumnShapeAsync` / `ColumnTypeAsync` show the `SqlQueryRaw<string>` + `[Value]` idiom for the index query.

`src/wa.web/src/features/collections/createCollection.ts:39-45`: current signature `createCollection(title: string, description: string | null, setup: FieldSetup)`. Body is `JSON.stringify({ title, description, ...setup })`. The only production caller is `CreateCollectionPage.tsx:73`. `createCollection.test.ts:26` asserts the exact body without `dueAt` and must stay green.

`src/wa.web/src/features/collections/CreateCollectionPage.tsx:139-145` is the description block. Insert the due-date block after it, before the field-setup `<fieldset>` (line 147).

**i18n keys** (insert after `collect.create.descriptionLabel`, en.json:296):

| Locale | `collect.create.dueLabel` | `collect.create.dueHelper` |
|---|---|---|
| en | Due date (optional) | Contributors can still submit during the grace window after this date. |
| de | Fälligkeitsdatum (optional) | Beitragende können nach diesem Datum während der Kulanzfrist weiterhin einreichen. |
| es | Fecha límite (opcional) | Los colaboradores aún pueden enviar durante el periodo de gracia después de esta fecha. |
| fr | Date limite (facultatif) | Les contributeurs peuvent encore envoyer pendant le délai de grâce après cette date. |
| it | Scadenza (facoltativa) | I contributori possono ancora inviare durante il periodo di tolleranza dopo questa data. |
| nl | Uiterste datum (optioneel) | Inzenders kunnen na deze datum nog insturen tijdens de respijtperiode. |
| pt | Data limite (opcional) | Os contribuidores ainda podem enviar durante o período de tolerância após esta data. |
| tr | Son tarih (isteğe bağlı) | Katkıda bulunanlar bu tarihten sonra ek süre boyunca göndermeye devam edebilir. |

## 4. Open Questions / Risks

- **R-1: the story AC's "when it passes" stays at function level until T-045.** A row created with a future date stays `Open` in storage after the date passes until the F-COL-004 timer lands. This split is recorded and was chosen by the coordinator, not a gap.
- **R-2: the DST edge is handled by the local Date constructor.** On a DST-change day, `new Date(y, m, d, 23, 59, 59, 999)` still gives local 23:59:59.999. Tests stay zone-independent by computing the expectation with the same constructor.
- **R-3: the server parse is lenient.** `DateTimeOffset.TryParse` with InvariantCulture also accepts non-ISO invariant forms and a date-only "2026-12-05" (read as UTC midnight). It is acceptable because the SPA is the only client. Tightening it would be a separate change.
- **R-4: migration regeneration trap.** If the Coder ever runs `migrations remove`, the stale ProLimitsTwentyGb UpdateData returns. Re-read Up/Down before committing (pitfalls.md).
- **R-5: T-042 / F-COL-004 dependency.** The My Collections due chip (FR-025-6) and the contributor past-due line will read the new `status` / `dueAt` fields. No web consumer exists yet.
- **Docs amended in this plan commit:**
  - `docs/Open-Decisions-and-Constants.md`: D-24 in Part 1 + Part 3;
  - F-COL-001 FR-025-1 / EC-025-4 and the US-025-04 happy path;
  - TA-3.2 DDL: `IX_Collection_Due`;
  - F-COL-004 + US-028-01: stale "D-21" changed to "pending (undecided)".
