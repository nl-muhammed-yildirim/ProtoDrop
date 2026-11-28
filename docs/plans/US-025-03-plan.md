# US-025-03 plan — Decide what each sender must provide (F-COL-001, T-041 slice 3)

## 1. Goal

The create card gets three switches: name required (on), email required (off) and files required (on). They are stored as three BIT columns on `Collection`, and the anonymous public GET returns them. The guest page `/collect/{linkId}` then renders the name, email and files fields, each marked Required or Optional, through one pure, unit-tested function that F-COL-002 will reuse.
**Exit check:** the story's AC 1 ("email required → the email field is shown and marked required") passes in `CollectPage.test.tsx` and in the integration fact `EmailRequired_StoredAndExposed`. For AC 2 ("email optional → a submission without email succeeds"), this task ships the client half only: with email optional, the field is shown as optional and is not `required`. The server half (accepting a submission without an email) needs the submission endpoint, so it belongs to US-026-02 (see §2 "Split"). Then run the AGENT.md §4 gate, with the integration project filtered to `CreateCollectionEndpointTests`.

## 2. Design & Decisions

**ADR note: schema is three BIT columns (the story's own proposal). No escalation is needed.**
- FR-025-1 says the field setup is part of a collection. The US-025-03 technical note names the shape: RequireName BIT, RequireEmail BIT, RequireFiles BIT, "simpler than JSON, migration note".
- So this schema is inside the current task's spec (AGENT.md §7), and golden rule 4 is met by migration `AddCollectionFieldSetup` (TA-3.2 addition).
- The story's "D-21" is a stale reference. D-23 records that the Phase 2a specs said "D-21" for what is the search decision (`docs/Open-Decisions-and-Constants.md:36`). No open decision covers the field setup.
- Rejected: one JSON column. It needs a parser and validation for three fixed flags, it cannot be queried in SQL, and a closed set of three gains nothing from it.
- The columns are `BIT NOT NULL`.
  - There is **no EF model default** (`HasDefaultValue`). A bool store default makes EF skip `false` on insert, so "name off" would silently store the DB default `1`.
  - The defaults live in **one place**, the handler: `request.X ?? Collection.DefaultRequireX`.
  - The migration's AddColumn `defaultValue` only backfills rows that already exist. The Coder sets it by hand to the FR-025-1 defaults (1/0/1).
  - Precedent for BIT: `src/wa.infrastructure/Persistence/EntityConfigurations/DomainEventsConfiguration.cs:23`.
- The domain constants go next to the columns, following the D-23 caps precedent in `src/wa.domain/Collection.cs:7-10`:
  - `public const bool DefaultRequireName = true;`
  - `public const bool DefaultRequireEmail = false;`
  - `public const bool DefaultRequireFiles = true;`
  - They are not Limits Registry keys: they are product defaults, not limits.

**Wire contract (TA-4.2 #25 and #27 extension; no new route).**
- POST `/api/v1/collections` body: optional `requireName`, `requireEmail`, `requireFiles` (`bool?`). If a toggle is absent or null, its FR-025-1 default applies (story edge case "defaults apply when untouched").
- The 201 response echoes the three stored values.
- GET `/api/v1/public/collections/{linkId}` returns `{ title, description, requireName, requireEmail, requireFiles }`. These are flat booleans with no PII (TA-9.4), and the same names are used everywhere.
- The collection.created event payload and `collection_created` telemetry are **unchanged**, so the R8 PII guard and the closed sets are unaffected.

**Rendering semantics (decided here, used by F-COL-002).**
- A field that is not required is still **shown**, marked Optional. US-026-02 says so for email ("optional → shown with optional hint"), and the "Anonymous" fallback (US-026-02 tech note) exists for a name that was not required and not given.
- The same rule is applied to files: files off means the files row is Optional. A contributor can then make a metadata-only submission (US-025-03 alternative flow).
- FR-026-1's wording ("name (if required)") and US-026-01's "just the fields, no upload" can be read as *hidden* (Open Questions 1).
- The pure function returns `{ key, required }` per field. Changing that mapping later would be a one-line change in `contributorFields`.

**Split with F-COL-002 (documented).**
- This task:
  - stores and exposes the setup;
  - renders the guest page's fields card: name and email `<input>`s with `required` / `aria-required` when they are required, and a files row with its Required/Optional mark. There is no drop zone and no submit.
- US-026-01/02 add:
  - the drop zone and the submission endpoints (28/29);
  - the server-side check that enforces the setup (`FinalizeSubmissionCommand`);
  - the "Anonymous" fallback.
- Today the gate feature.collect is seeded false, so no real contributor sees inputs that cannot be submitted.

**Changing the setup after creation.** No edit endpoint or UI exists, and none is added. TA-3.2 gets a comment: an edit (if one is added later) applies to **new** submissions only.

**Client (TA-8.2 feature folder src/wa.web/src/features/collections).**
- `fieldSetup.ts` (pure, deep module) holds:
  - `FieldSetup`;
  - DEFAULT_FIELD_SETUP (parity-tested against `Collection.cs`, same idiom as `src/wa.web/src/features/collections/collectionText.test.ts:7`);
  - `readFieldSetup(dto)`, where a non-boolean member falls back to its default;
  - `contributorFields(setup)`, which returns the fields in the order name, email, files.
- Create card: three `.pf-switch` switches inside a `<fieldset className="cc-fields">`. The markup copies `src/wa.web/src/features/profile/EmailNotificationsSection.tsx:77-87` (44 px input, `src/wa.web/src/index.css:1027-1038`). The helper line is "Contributors will fill in only what you require."
- `createCollection()` always sends the three values. The server default only matters for other clients.

**i18n.** 10 new keys, in all 8 locales, appended after collect.guest.loading (`src/wa.web/src/core/i18n/locales/en.json:308`, the same line in every locale). Key parity is pinned by `src/wa.web/src/core/i18n/init.test.ts:52`.

**Not touched:**
- no new package, env var, limit, ProblemCode, telemetry name, event or route;
- REPO-FACTS has no closed-set change;
- `ICollectionStore` and `CollectionStore` are unchanged (they work on the entity).

## 3. Implementation Plan

1. **Domain.**
   - In `src/wa.domain/Collection.cs`, add the three `Default*` consts after `DescriptionMaxLength` (:10), each with an XML `<summary>` citing FR-025-1.
   - Add three properties after `ClosedAtUtc` (:37): `public bool RequireName { get; set; }`, `RequireEmail` and `RequireFiles`. Each `<summary>` says "contributors must provide …; see DefaultRequire…". There are **no initializers**, because the handler applies the defaults.
   - Test: in `tests/wa.domain.unit/Collections/CollectionTextTests.cs`, add `FieldSetupDefaults_NameOnEmailOffFilesOn()` next to `Caps_AreEightyAndFiveHundred` (:55).
   - Verify: `dotnet test tests/wa.domain.unit`.

2. **Application.**
   - `CreateCollectionRequest` gets `bool? RequireName, bool? RequireEmail, bool? RequireFiles` appended, with `<param>` docs.
   - `CreateCollectionCommand` gets the same three `bool?` appended (positional, no defaults).
   - `CreateCollectionResult` gets `bool RequireName, bool RequireEmail, bool RequireFiles` appended.
   - `GetPublicCollectionResult` becomes `(string Title, string? Description, bool RequireName, bool RequireEmail, bool RequireFiles)`.
   - `CreateCollectionHandler`, in the initializer at :59-69, adds `RequireName = request.RequireName ?? Collection.DefaultRequireName` (and the same for Email and Files). Extend the result at :85. Add one sentence to the class summary about the defaults.
   - `GetPublicCollectionHandler.cs:21` passes the three flags.
   - Tests in `tests/wa.application.unit/Collections/CreateCollectionHandlerTests.cs`:
     - `Run` gets `bool? requireName = null, bool? requireEmail = null, bool? requireFiles = null` and passes them;
     - `NoToggles_AppliesDefaults_NameEmailFiles_TrueFalseTrue()` (story edge case): checks the row and the result;
     - a `[Theory]` `ExplicitToggles_StoredVerbatim(bool n, bool e, bool f)` with InlineData `(false,false,false)`, `(true,true,true)`, `(false,true,false)`.
   - In `GetPublicCollectionHandlerTests.cs:12-18`, the known link is seeded with `RequireName = false, RequireEmail = true, RequireFiles = true`; assert all three.
   - Verify: `dotnet test tests/wa.application.unit`.

3. **Infrastructure and migration.**
   - In `CollectionConfiguration.cs`, after :26, add `b.Property(c => c.RequireName).HasColumnType("BIT").IsRequired();`, and the same for Email and Files. Add a comment: "no HasDefaultValue — a bool store default would swallow false on insert (US-025-03)".
   - Generate the migration from the repo root: dotnet ef migrations add AddCollectionFieldSetup with project src/wa.infrastructure and startup project src/wa.api (AGENT.md §5.3 command).
   - **Read the generated Up AND Down** (pitfalls.md "EF migrations").
     - Up must be exactly three `AddColumn<bool>` (table Collection, type `BIT`, nullable false). Down must be exactly three `DropColumn`.
     - Strip any `UpdateData` on `Plan` (a stale ProLimitsTwentyGb re-emit) from both Up and Down.
   - By hand, set `defaultValue: true` for RequireName and RequireFiles (RequireEmail stays `false`). Add the comment `// backfills existing rows to the FR-025-1 defaults; the EF model has no default (US-025-03)`.
   - Do not hand-edit the snapshot. If you ever run `migrations remove`, re-check the pitfall.

4. **API.** In `CollectionEndpoints.cs`:
   - :28 → `new CreateCollectionCommand(userId, req?.Title, req?.Description, req?.RequireName, req?.RequireEmail, req?.RequireFiles)`;
   - add `requireName = r.RequireName, requireEmail = r.RequireEmail, requireFiles = r.RequireFiles` to the 201 anonymous object (:29-37) and to the public GET object (:51);
   - update the :46 comment to "title + description + field setup".

5. **Integration facts** (`tests/wa.api.integration/CreateCollectionEndpointTests.cs`).
   - Rename `PublicGet_NoCookie_ExposesOnlyTitleAndDescription` (:205-218) to `PublicGet_NoCookie_ExposesOnlyTitleDescriptionAndFieldSetup`. The expected names become `["description", "requireEmail", "requireFiles", "requireName", "title"]`; keep the LF assertion. **This is a stale US-025-02 fact and it must change.**
   - `EmailRequired_StoredAndExposed()` (story AC 1, server half): POST `{"title":"T","requireEmail":true}`. The row has true/true/true; the 201 body has `requireEmail` true; the public GET has `requireName` true, `requireEmail` true, `requireFiles` true.
   - `NoToggles_DefaultsStored_AllFalseStoredAsFalse()`:
     - POST `{"title":"A"}` → row true/false/true, GET the same;
     - POST `{"title":"B","requireName":false,"requireEmail":false,"requireFiles":false}` → row false/false/false. This proves there is no store-default trap.
   - `Schema_FieldSetupColumnsAreNotNullBit()`: the query is `SELECT DATA_TYPE + '|' + IS_NULLABLE AS [Value] FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'Collection' AND COLUMN_NAME = '{column}'`. Each of the three equals `"bit|NO"`. Add a helper beside `ColumnTypeAsync` (:243), because that helper concatenates CHARACTER_MAXIMUM_LENGTH, which is NULL for bit.
   - Verify (Docker running): dotnet test tests/wa.api.integration filtered to FullyQualifiedName~CreateCollectionEndpointTests → 12/12.

6. **Pure function.**
   - Create `src/wa.web/src/features/collections/fieldSetup.ts` (snippet in §4).
   - Create `fieldSetup.test.ts`:
     - parity: `/DefaultRequireName = (true|false);/` etc. read from `../../../../wa.domain/Collection.cs` equal DEFAULT_FIELD_SETUP;
     - `contributorFields` for all 8 combinations returns keys `['name','email','files']` in order, with each `required` equal to its flag;
     - `readFieldSetup(undefined)` and `readFieldSetup({})` → defaults;
     - `{ requireName: 'yes', requireEmail: 1, requireFiles: null }` → defaults;
     - `{ requireName: false, requireEmail: true, requireFiles: false }` → verbatim.
   - Verify: `npx vitest run src/features/collections/fieldSetup.test.ts` (from src/wa.web).

7. **Clients.**
   - `createCollection.ts:38` becomes `createCollection(title, description, setup: FieldSetup)`, with body `JSON.stringify({ title, description, ...setup })`. In `createCollection.test.ts:15-25`, the call passes DEFAULT_FIELD_SETUP and the expected body includes the three flags. Also update the other `createCollection('…', …)` calls in that file to pass a setup.
   - `publicCollection.ts`: the `found` variant gets `fieldSetup: FieldSetup`, filled with `readFieldSetup(dto)`.
   - `publicCollection.test.ts:27-30`: the expected `found` adds `fieldSetup: DEFAULT_FIELD_SETUP` (the response has no flags). Add a case where `{ title, description, requireName:false, requireEmail:true, requireFiles:false }` is mapped verbatim.

8. **Create card.**
   - In `CreateCollectionPage.tsx`, add `const [fieldSetup, setFieldSetup] = useState<FieldSetup>(DEFAULT_FIELD_SETUP)`. Line :63 passes `fieldSetup`.
   - Between the description `<div>` (:129-135) and `formError` (:137), insert `<fieldset className="cc-fields">` containing:
     - `<legend className="pf-label">` collect.fields.legend;
     - three `<label className="pf-switch" htmlFor="cc-require-…">` + `<input id="cc-require-name|email|files" className="pf-switch-input" type="checkbox" role="switch" checked={fieldSetup.requireX} onChange={(e) => setFieldSetup((s) => ({ ...s, requireX: e.target.checked }))} />` + `<span>` label key;
     - `<p className="cc-helper">` collect.fields.helper.
   - Render the switches from a small module-level array `[{ key: 'requireName', id: 'cc-require-name', labelKey: 'collect.fields.requireName' }, …]`. Keep `key` typed as `keyof FieldSetup`.
   - Tests in `CreateCollectionPage.test.tsx`:
     - update :105-112: the expected POST body is `{ title, description: null, requireName: true, requireEmail: false, requireFiles: true }`;
     - new `it('field setup defaults name on / email off / files on; toggles reach the POST (US-025-03)')`: on the Pro form, `#cc-require-name` is checked, `#cc-require-email` is unchecked and `#cc-require-files` is checked; the helper text is present. Click `#cc-require-email` and `#cc-require-name` (act), submit → body `requireName: false, requireEmail: true, requireFiles: true`.

9. **Guest page.**
   - In `CollectPage.tsx`, after the description (:53), render `<div className="cp-fields">` over `contributorFields(phase.fieldSetup)`:
     - name and email: `<div className="cp-field">` > `<label className="pf-label" htmlFor="cp-name|cp-email">{label} <span className="cp-field-mode">{required ? collect.guest.required : collect.guest.optional}</span></label>` + `<input id=… className="cc-input" type="text|email" autoComplete="name|email" required={required} aria-required={required} />`;
     - files: `<div className="cp-field">` > `<p className="pf-label" id="cp-files">` with the files label and the same mode span. The drop zone arrives with F-COL-002.
     - Inputs are uncontrolled (nothing is submitted yet).
   - Update the component doc comment, which currently says "extend this shell in US-025-03".
   - Tests in `CollectPage.test.tsx`: the `ok` helper (:40) gets an optional `setup?: Partial<FieldSetup>` that is spread into the body.
     - Defaults → `#cp-name` `required` true, `#cp-email` `required` false with an "Optional" mark, and the files row "Required".
     - Story AC 1: `requireEmail: true` → `#cp-email` has `required` true and `aria-required="true"`, and its label contains "Required".
     - Story AC 2, client half: `requireEmail: false` → `#cp-email.required === false` and `aria-required="false"`. Nothing blocks an empty email.
     - `requireName: false, requireFiles: false` → both marked "Optional".

10. **Styles and copy.**
    - In `index.css`, after the `.cc-gate, .cc-created-title` block (:1252-1257), add:
      - `.cc-fields { display:flex; flex-direction:column; gap:8px; margin:0; padding:0; border:0; min-width:0; }`;
      - `.cc-fields legend { padding:0; margin-bottom:4px; }`;
      - `.cc-helper { margin:0; font-size: var(--fs-small); }` plus `color:` set to the same muted-foreground token `.cp-description` uses (`src/wa.web/src/index.css:1287`).
    - After `.cp-description` (:1284-1290), add:
      - `.cp-fields { display:flex; flex-direction:column; gap:16px; width:100%; }`;
      - `.cp-field { display:flex; flex-direction:column; gap:4px; width:100%; }`;
      - `.cp-field-mode { font-size: var(--fs-small); font-weight: 400; }` plus the same muted-foreground `color:` as `.cp-description`.
      - Use existing tokens only.
    - Locales: append after :308 in all 8 files, fixing the trailing comma (see the table in §4).
    - Verify (src/wa.web): `npm run lint && npm run test:run && npm run build`. From the repo root, run `node scripts/check-theme-tokens.mjs`, `node scripts/check-contrast.mjs`, `node scripts/check-telemetry-pii.mjs && node scripts/check-telemetry-pii.mjs selftest`. Also run the dotnet format verify-no-changes check on src/wa.slnx.

11. **Docs, in the feat commit.**
    - In `docs/03-technical-architecture.md` TA-3.2 DDL (:288-300):
      - add `RequireName BIT NOT NULL, -- FR-025-1 default 1 (US-025-03)`, `RequireEmail BIT NOT NULL, -- default 0` and `RequireFiles BIT NOT NULL, -- default 1`;
      - change the heading comment to "migrations AddCollection + AddCollectionFieldSetup";
      - add one comment line: "defaults applied by CreateCollectionHandler; a later setup edit applies to new submissions only".
    - TA-4.2 rows #25 and #27 (:522-523): mention the three flags (#27 becomes "public title + description + field setup").
    - In `F-COL-001-create-collection.md`, append the three columns to the technical-notes DDL with "(US-025-03)".
    - Fix the stale "D-21" in `US-025-03-field-setup.md` (it becomes "decided in plan US-025-03: three BITs").

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `src/wa.domain/Collection.cs` | MODIFY | 3 `Default*` consts + 3 bool properties |
| `tests/wa.domain.unit/Collections/CollectionTextTests.cs` | MODIFY | + defaults pin fact |
| `src/wa.application/UseCases/Collections/CreateCollectionRequest.cs` | MODIFY | + 3 `bool?` |
| `src/wa.application/UseCases/Collections/CreateCollectionCommand.cs` | MODIFY | + 3 `bool?` |
| `src/wa.application/UseCases/Collections/CreateCollectionResult.cs` | MODIFY | + 3 bool |
| `src/wa.application/UseCases/Collections/CreateCollectionHandler.cs` | MODIFY | apply defaults, store, return |
| `src/wa.application/UseCases/Collections/GetPublicCollectionResult.cs` | MODIFY | + 3 bool |
| `src/wa.application/UseCases/Collections/GetPublicCollectionHandler.cs` | MODIFY | pass the flags |
| `tests/wa.application.unit/Collections/CreateCollectionHandlerTests.cs` | MODIFY | Run params + defaults fact + verbatim theory |
| `tests/wa.application.unit/Collections/GetPublicCollectionHandlerTests.cs` | MODIFY | assert flags |
| `src/wa.infrastructure/Persistence/EntityConfigurations/CollectionConfiguration.cs` | MODIFY | 3 BIT NOT NULL, no default |
| `src/wa.infrastructure/Persistence/Migrations/WaDbContextModelSnapshot.cs` | MODIFY | regenerated by `dotnet ef migrations add AddCollectionFieldSetup` |
| `src/wa.api/Endpoints/CollectionEndpoints.cs` | MODIFY | command args + 2 response shapes |
| `tests/wa.api.integration/CreateCollectionEndpointTests.cs` | MODIFY | stale exact-shape fact + 3 facts |
| `src/wa.web/src/features/collections/fieldSetup.ts` | CREATE | FieldSetup, defaults, readFieldSetup, contributorFields |
| `src/wa.web/src/features/collections/fieldSetup.test.ts` | CREATE | parity + 8 combos + parsing |
| `src/wa.web/src/features/collections/createCollection.ts` | MODIFY | send setup |
| `src/wa.web/src/features/collections/createCollection.test.ts` | MODIFY | body shape |
| `src/wa.web/src/features/collections/publicCollection.ts` | MODIFY | found.fieldSetup |
| `src/wa.web/src/features/collections/publicCollection.test.ts` | MODIFY | found shape + verbatim case |
| `src/wa.web/src/features/collections/CreateCollectionPage.tsx` | MODIFY | 3 switches + helper |
| `src/wa.web/src/features/collections/CreateCollectionPage.test.tsx` | MODIFY | defaults + toggles in POST |
| `src/wa.web/src/features/collections/CollectPage.tsx` | MODIFY | fields card |
| `src/wa.web/src/features/collections/CollectPage.test.tsx` | MODIFY | story AC 1 / AC 2 client half / defaults |
| `src/wa.web/src/index.css` | MODIFY | `.cc-fields`, `.cc-helper`, `.cp-fields`, `.cp-field`, `.cp-field-mode` |
| `src/wa.web/src/core/i18n/locales/en.json` | MODIFY | 10 keys |
| `src/wa.web/src/core/i18n/locales/nl.json` | MODIFY | 10 keys |
| `src/wa.web/src/core/i18n/locales/de.json` | MODIFY | 10 keys |
| `src/wa.web/src/core/i18n/locales/tr.json` | MODIFY | 10 keys |
| `src/wa.web/src/core/i18n/locales/fr.json` | MODIFY | 10 keys |
| `src/wa.web/src/core/i18n/locales/es.json` | MODIFY | 10 keys |
| `src/wa.web/src/core/i18n/locales/pt.json` | MODIFY | 10 keys |
| `src/wa.web/src/core/i18n/locales/it.json` | MODIFY | 10 keys |

The migration files are generated and also fall inside the commit boundary, but their paths are known only after generation: src/wa.infrastructure/Persistence/Migrations/(timestamp)_AddCollectionFieldSetup.cs and its .Designer.cs. Docs in the same commit (step 11): docs/03-technical-architecture.md, F-COL-001-create-collection.md and US-025-03-field-setup.md.

#### Existing code and context

C# shapes the Coder changes (all current on disk):
```csharp
// CreateCollectionRequest.cs:6
public sealed record CreateCollectionRequest(string? Title, string? Description);
// CreateCollectionCommand.cs:9
public sealed record CreateCollectionCommand(Guid OwnerAppUserId, string? Title, string? Description) : IRequest<CreateCollectionResult>;
// CreateCollectionResult.cs:10
public sealed record CreateCollectionResult(Guid CollectionId, string LinkId, string Title, string? Description, byte Status, DateTime CreatedAtUtc);
// GetPublicCollectionResult.cs:6
public sealed record GetPublicCollectionResult(string Title, string? Description);
// GetPublicCollectionHandler.cs:21
return collection is null ? null : new GetPublicCollectionResult(collection.Title, collection.Description);
// CreateCollectionHandler.cs:59-69 (initializer) and :85
var collection = new Collection { Id = Guid.NewGuid(), OwnerAppUserId = request.OwnerAppUserId, Title = title, Description = description,
    DueAtUtc = null, Status = CollectionStatus.Open, LinkId = linkId.Value, CreatedAtUtc = now };
return new CreateCollectionResult(collection.Id, collection.LinkId, collection.Title, collection.Description, collection.Status, collection.CreatedAtUtc);
// CollectionConfiguration.cs:26
b.Property(c => c.Status).HasColumnType("TINYINT").HasComment("0 Open,1 PastDue,2 Closed");
// CollectionEndpoints.cs:28 and :51
var r = await sender.Send(new CreateCollectionCommand(userId, req?.Title, req?.Description), ct);
return Results.Json(new { title = r.Title, description = r.Description }, statusCode: 200);
```
There are no other callers of these records: CodeGraph shows only the endpoint, the handlers and the two unit-test files. All three `ICollectionStore` test stubs (`CreateCollectionHandlerTests.cs:160`, `GetPublicCollectionHandlerTests.cs:48`, `CreateCollectionEndpointTests.cs:269`) are untouched, because the port does not change. CS1573 makes `<param>` docs on every new positional record member mandatory.

`tests/wa.api.integration/CreateCollectionEndpointTests.cs:205-218` (the stale fact):
```csharp
    public async Task PublicGet_NoCookie_ExposesOnlyTitleAndDescription() // AC-025-2 (server half)
    ...
        Assert.Equal(["description", "title"], pub.EnumerateObject().Select(p => p.Name).Order().ToArray());
```
Use the `Post(...)` / `JsonOf(...)` / `_db.Set<Collection>().AsNoTracking()` helpers (:86-106); AsNoTracking reads see fresh rows without clearing the change tracker.

`src/wa.web/src/features/collections/fieldSetup.ts` (new, target shape):
```ts
/** US-025-03 (FR-025-1): the collector's per-field setup; DEFAULT_FIELD_SETUP mirrors Collection.Default* (parity test). */
export interface FieldSetup { requireName: boolean; requireEmail: boolean; requireFiles: boolean }
export const DEFAULT_FIELD_SETUP: Readonly<FieldSetup> = { requireName: true, requireEmail: false, requireFiles: true }
export type ContributorFieldKey = 'name' | 'email' | 'files'
export interface ContributorField { key: ContributorFieldKey; required: boolean }
/** Wire -> setup; a missing or non-boolean member takes its default. */
export function readFieldSetup(dto: { requireName?: unknown; requireEmail?: unknown; requireFiles?: unknown } | null | undefined): FieldSetup {
  const pick = (v: unknown, d: boolean): boolean => (typeof v === 'boolean' ? v : d)
  return {
    requireName: pick(dto?.requireName, DEFAULT_FIELD_SETUP.requireName),
    requireEmail: pick(dto?.requireEmail, DEFAULT_FIELD_SETUP.requireEmail),
    requireFiles: pick(dto?.requireFiles, DEFAULT_FIELD_SETUP.requireFiles),
  }
}
/** The contributor page's fields in render order; every field is shown, `required` decides the mark (US-026-02). */
export function contributorFields(setup: FieldSetup): ContributorField[] {
  return [
    { key: 'name', required: setup.requireName },
    { key: 'email', required: setup.requireEmail },
    { key: 'files', required: setup.requireFiles },
  ]
}
```

`publicCollection.ts:11-22`: the found variant is `{ kind: 'found'; title: string; description: string | null }`, mapped from `dto as { title: string; description?: string | null }`. Widen the dto cast with the three `unknown` members and add `fieldSetup: readFieldSetup(dto)`.

`createCollection.ts:38-45`: the signature is `createCollection(title: string, description: string | null)`, with body `JSON.stringify({ title, description })`. Its only production caller is `CreateCollectionPage.tsx:63`.

`CreateCollectionPage.tsx:129-139`, insert the fieldset between these:
```tsx
        <div>
          <label className="pf-label" htmlFor="cc-description">{i18n.t('collect.create.descriptionLabel')}</label>
          <textarea id="cc-description" … />
          …
        </div>

        {formError && <p className="pf-error" role="alert">{formError}</p>}
```
`.cc-card > div { width: 100% }` (`index.css:1224`) does not match a `<fieldset>`, so `.cc-fields` needs `width: 100%` too. Add it.

`CollectPage.tsx:49-56`:
```tsx
  return (
    <section className="cp" ref={sectionRef} tabIndex={-1}>
      <div className="cp-card">
        <h1 className="cp-heading">{i18n.t('collect.guest.heading', { title: phase.title })}</h1>
        {phase.description && <p className="cp-description">{phase.description}</p>}
      </div>
    </section>
  )
```
`CollectPage.test.tsx:40` helper: `const ok = (title: string, description: string | null): Handler => () => new Response(JSON.stringify({ title, description }), { status: 200 })`.

Locale keys. Append after :308 in every file, and add a comma after the collect.guest.loading line.

| key | en | nl | de | tr | fr | es | pt | it |
|---|---|---|---|---|---|---|---|---|
| collect.fields.legend | What contributors provide | Wat inzenders opgeven | Was Beitragende angeben | Katkıda bulunanların vereceği bilgiler | Ce que les contributeurs fournissent | Lo que aportan los contribuyentes | O que os contribuidores fornecem | Cosa forniscono i contributori |
| collect.fields.helper | Contributors will fill in only what you require. | Inzenders vullen alleen in wat je verplicht maakt. | Beitragende füllen nur aus, was du verlangst. | Katkıda bulunanlar yalnızca zorunlu tuttuğun alanları doldurur. | Les contributeurs ne remplissent que ce que vous exigez. | Los contribuyentes solo rellenan lo que exijas. | Os contribuidores preenchem apenas o que você exigir. | I contributori compilano solo ciò che richiedi. |
| collect.fields.requireName | Name required | Naam verplicht | Name erforderlich | Ad zorunlu | Nom obligatoire | Nombre obligatorio | Nome obrigatório | Nome obbligatorio |
| collect.fields.requireEmail | Email required | E-mail verplicht | E-Mail erforderlich | E-posta zorunlu | E-mail obligatoire | Correo obligatorio | E-mail obrigatório | Email obbligatoria |
| collect.fields.requireFiles | Files required | Bestanden verplicht | Dateien erforderlich | Dosyalar zorunlu | Fichiers obligatoires | Archivos obligatorios | Arquivos obrigatórios | File obbligatori |
| collect.guest.nameLabel | Your name | Je naam | Dein Name | Adın | Votre nom | Tu nombre | Seu nome | Il tuo nome |
| collect.guest.emailLabel | Your email | Je e-mail | Deine E-Mail | E-postan | Votre e-mail | Tu correo | Seu e-mail | La tua email |
| collect.guest.filesLabel | Files | Bestanden | Dateien | Dosyalar | Fichiers | Archivos | Arquivos | File |
| collect.guest.required | Required | Verplicht | Erforderlich | Zorunlu | Obligatoire | Obligatorio | Obrigatório | Obbligatorio |
| collect.guest.optional | Optional | Optioneel | Optional | İsteğe bağlı | Facultatif | Opcional | Opcional | Facoltativo |

## 4. Open Questions / Risks

1. **Optional fields are shown, not hidden.** US-026-02 is followed: an optional field is shown with an "optional" hint. FR-026-1's "(if required)" and US-026-01's "just the fields, no upload" for files off can be read as "hidden". If the owner wants files-off to hide the drop zone, F-COL-002 changes one line in `contributorFields` (or adds a `shown` flag). This is not an AGENT.md §7 item, so it is not escalated.
2. **Hand-edited migration default.** The `defaultValue: true` edit affects only rows that already exist. No such rows exist outside dev, because the gate is seeded false. The EF model deliberately has no default, so a future `migrations add` will not re-emit it. The cost is that the DB default constraints (system-named) are not modelled; that is acceptable.
3. **Wrong-typed JSON** (for example `"requireName":"yes"`) fails minimal-API body binding exactly like a wrong-typed `title` does today. It is not a new path, and no fact is added for it.
4. **The submission half of story AC 2 and the "Anonymous" fallback** are built in US-026-01/02 (the server validates against the stored flags).
5. **Guest inputs with no submit** are visible only while feature.collect is on, which is test-only until the Phase 2a launch. F-COL-002 adds the submit.
6. **Branch base.** This branch is cut from feature/US-025-02 (PR #731). The cited line numbers are PR #731's content, so they stay valid after the rebase onto develop.
