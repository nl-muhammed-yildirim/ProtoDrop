# US-025-01 plan — Create a collection for incoming files (F-COL-001, T-041 slice 1)

## 1. Goal

A Pro/Business user creates a collection (title + optional description) from My Files with `POST /api/v1/collections` (endpoint 25). That call stores a `Collection` row with a minted 8-char linkId, emits the collection.created event and the collection_created telemetry, and makes `GET /api/v1/public/collections/{linkId}` answer 200 with the title and description. A Free user sees "Collect requires Pro." with a link to the plan screen.
**Exit check:** AC-025-1, AC-025-3 (server half) and AC-025-4 pass in `tests/wa.api.integration/CreateCollectionEndpointTests.cs`. EC-025-3 and the title/description caps pass in domain/application unit tests. The wa.web create card and the Free gate pass in vitest. The full AGENT.md §4 gate is green.

## 2. Design & Decisions

Owner decisions (2026-11-28, logged as **D-23** in `docs/Open-Decisions-and-Constants.md`, Parts 1/2/3, in this same docs commit):
- **Plan gate (option A).** New `PlanFeatures.Collect` (JSON key `collect`). A data migration sets FeaturesJson.collect to Free false / Pro true / Business true. The global gate row feature.collect is already seeded `"false"` (`src/wa.infrastructure/Persistence/Migrations/20261011215315_SeedPlansAndFeatureFlags.cs:25`) and **stays false**. Integration tests flip the row. Because `FeaturesProvider` derives the gate key from the property name (`src/wa.application/Limits/FeaturesProvider.cs:10`), `Collect` reads feature.collect automatically: gate off means `Features.Collect` is false on every plan.
- **Caps (option A).** `Collection.TitleMaxLength = 80` and `Collection.DescriptionMaxLength = 500` are domain constants next to the columns. This follows the `AppUser.OrgNameMaxLength` precedent (`src/wa.domain/AppUser.cs:37`, used at `src/wa.infrastructure/Persistence/EntityConfigurations/AppUserConfiguration.cs:45`). They are not Limits Registry keys. wa.web mirrors them, and a parity test reads the C# file (precedent `src/wa.web/src/features/recipient/recipientRoute.test.ts:10`).
- **Scope (option 3).** The event and telemetry ship here. The My Collections list (endpoint 26, `ListMyCollectionsQuery`), the copy field, the guest `/collect/{linkId}` SPA page (AC-025-2), field setup (US-025-03) and the due-date picker (US-025-04) stay in T-042 / later stories.

Structural choices:
- **Own entity, own area (FR-025-3, TA-3.2 addition, TA-4.2a).** Domain: `wa.domain/Collection.cs` plus byte constants `CollectionStatus` (Open 0 / PastDue 1 / Closed 2). This mirrors `src/wa.domain/TransferStatus.cs`, which uses byte constants instead of an enum so values compare without casts. Use cases live in the new `wa.application/UseCases/Collections/`, with the port in `UseCases/Collections/Interfaces/ICollectionStore.cs` (golden rule 10). No FK to Transfer and no reuse of transfer stores.
- **Schema = the FR-025-3 DDL exactly**, in one migration `AddCollection` (golden rule 4):
  - columns: Id, OwnerAppUserId NOT NULL + FK_Collection_Owner, Title NVARCHAR(80), Description NVARCHAR(500) NULL, DueAtUtc NULL, Status TINYINT, LinkId CHAR(8) + UQ_Collection_LinkId, CreatedAtUtc, ClosedAtUtc NULL;
  - DueAtUtc and Status are created now, so US-025-04 needs no schema change;
  - RequireName/RequireEmail/RequireFiles are **not** added: they are outside the FR-025-3 DDL and US-025-03 still calls them "proposed", so US-025-03 brings its own migration;
  - one index, IX_Collection_Owner (OwnerAppUserId, CreatedAtUtc). The global FK-index convention is removed (`src/wa.infrastructure/Persistence/EntityConfigurations/TransferConfiguration.cs:26`), and this composite index both covers the FK and serves T-042's list. Index hints are within the AGENT.md §7 autonomy list.
- **LinkId (FR-025-2, TA-9.6).** Reuse `LinkId.Mint()` (`src/wa.domain/ValueObjects/LinkId.cs:20`) with the ResendTransfer collision rule (`src/wa.application/UseCases/Transfers/ResendTransferHandler.cs:56`): mint; if it exists in Collection, mint once more; a second hit throws InvalidOperationException, which `GlobalErrorMiddleware` turns into 500 `INTERNAL`. Uniqueness is scoped to the Collection table (`/collect/` and `/t/` are separate namespaces). The collision telemetry is US-025-02's.
- **Gates.**
  - The phase gate becomes `FeatureGates.Collect` in `FeatureGates.All` (7 gates). Both new routes use `.RequireFeature(FeatureGates.Collect)` (404 `FEATURE_DISABLED`, `src/wa.api/Middleware/FeatureGateEndpointFilter.cs:19`).
  - The plan gate is enforced inside the handler: `CollectionForbiddenException`, mapped to 403 `FORBIDDEN` at the endpoint. This is exactly the analytics precedent (`src/wa.api/Endpoints/MyTransferEndpoints.cs:134`), and it keeps ProblemCodes closed at 28 members.
  - The plan check runs **before** validation, so a Free user never sees field errors.
  - Guest (no session) → 401 `UNAUTHENTICATED` (FR-025-4).
- **Text rules (FR-025-1, EC-025-3)** live in the pure domain helper `wa.domain/Collections/CollectionText.cs`:
  - title: each run of CR/LF becomes one space, then trim; emojis untouched; empty after that → 400 `VALIDATION`, field `title`;
  - description: CRLF/CR become LF (multi-line is allowed, since EC-025-3 is about the title), then trim; empty → null;
  - lengths are counted in UTF-16 code units *after* normalization. This matches both the NVARCHAR width and the browser's maxlength, so an emoji counts 2.
- **Event (TA-5.3 extension).** `EventType.CollectionCreated`, wire name collection.created, is the 14th member.
  - Payload: `new { collectionId, linkId, ownerId }`. No PII keys, so the R8 guard passes.
  - PartitionKey = collectionId "n" form, following the TA-5.3 per-entity-id convention.
  - Published after the row is saved, same as `DeleteTransferHandler` (store first, then publisher; outbox semantics of `IEventPublisher`).
  - f-email ignores the type: its dispatcher has a `_ => null` arm (`src/wa.workers/EmailEnvelopeDispatcher.cs:63`).
- **Telemetry (TA-10.2 extension).** TelemetryEvents.CollectionCreated (collection_created) is property-free and emitted via `WaTelemetryReporter.LogEvent`. That makes 27 events + 7 metrics = 34 names. Server-only: the client list is unchanged.
- **Public read (needed by AC-025-1).** `GET /api/v1/public/collections/{linkId}` (proposed TA-4.2 #27) mirrors `/api/v1/public/transfers/{linkId}` (`src/wa.api/Endpoints/PublicTransferEndpoints.cs:22`): anonymous, no cookie, body `{ title, description }` only. A malformed or unknown linkId gets the same 404 `NOT_FOUND` (no enumeration signal). Status/closing behavior is F-COL-004's.
- **SPA entitlement.** `GET /api/v1/billing/plan` gains features.collect. This is additive: `PlanUsageResult` gets a defaulted last parameter, so no caller breaks. The create page reads it up front and renders the Free gate *before* the user types (AC-025-4). The POST 403 still lands on the same gate panel because the server is the authority.
- **Web.**
  - A new non-P0 folder src/wa.web/src/features/collections/ and the route `/collections/new` (TA-4.3 extension); a signed-out visitor there gets `AuthPage`.
  - My Files gets a "Collections" section above the transfer list, rendered only when feature.collect is on ("absent, never disabled", `src/wa.web/src/core/features/featureGates.ts:7`). For now the section holds only the heading, the tagline and **New collection**; T-042 adds the rows.
  - The button reuses `.mf-new-btn` (44 px floor, so `scripts/check-tap-targets.mjs` stays green).
  - Plan deep link: `<a className="pf-plan-link" href={PLAN_PATH}>` (precedent `src/wa.web/src/features/files/DownloadsPanel.tsx:61`).

Tradeoffs:
- A Pro user with the gate off sees no entry point at all; that is intended until launch.
- Re-implementing the 8-char well-formed check privately in the public handler keeps `LinkId.cs` untouched; this is the existing precedent (`src/wa.application/UseCases/Transfers/GetDownloadAllUrlHandler.cs:143`).

## 3. Implementation Plan

Run `dotnet build src/wa.slnx` after each .NET step. Docker must be running for step 9.

1. **Domain closed sets + entity** (src/wa.domain/).
   - Add `PlanFeatures.Collect` (`[JsonPropertyName("collect")]`, XML doc) after `SsoScim` (`src/wa.domain/PlanFeatures.cs:26`). Fix the class summary ("six boolean feature flags").
   - Append `EventType.CollectionCreated` with wire name collection.created after `src/wa.domain/EventType.cs:67`, and update the enum summary ("14th (CollectionCreated) added for US-025-01").
   - Add `TelemetryEvents.CollectionCreated = "collection_created"` after `src/wa.domain/Telemetry/TelemetryEvents.cs:62` and append it to `Events` (`:87`).
   - Create `Collection.cs` (properties per the FR-025-3 DDL: `Guid Id`, `Guid OwnerAppUserId`, `string Title`, `string? Description`, `DateTime? DueAtUtc`, `byte Status`, `string LinkId`, `DateTime CreatedAtUtc`, `DateTime? ClosedAtUtc`, plus `public const int TitleMaxLength = 80; public const int DescriptionMaxLength = 500;`).
   - Create `CollectionStatus.cs` (byte consts) and `Collections/CollectionText.cs` (`NormalizeTitle(string?) → string`, `NormalizeDescription(string?) → string?`).
   - Every type and member gets XML docs (golden rule 10; CS1591 is a build error).
   - Tests:
     - `tests/wa.domain.unit/Collections/CollectionTextTests.cs` (EC-025-3: "Client\r\nonboarding" becomes "Client onboarding"; "  \n " becomes ""; an emoji title is kept byte-identical; description CRLF becomes LF and whitespace-only becomes null; consts are 80/500; CollectionStatus is 0/1/2).
     - Update `tests/wa.domain.unit/Events/EnvelopeShapeTests.cs:37-41` (add the tuple with wire name collection.created; count 14).
     - Update `tests/wa.domain.unit/Telemetry/TelemetryEventsTests.cs:20` (add "collection_created") and `:39` (34).
     - `tests/wa.domain.unit/Plans/PlanDefinitionTests.cs:9`: add `"collect":false` to FreeFeatures, plus a new fact `FeaturesJson_MissingCollect_Errors`.
   - Verify: `dotnet test tests/wa.domain.unit`.

2. **Application gates + plan usage.**
   - `FeatureGates.Collect = "feature.collect"` (XML doc). Add it to `All` (`src/wa.application/Limits/FeatureGates.cs:23`) and change "six" to "seven" in the docs.
   - `PlanUsageResult`: append `bool Collect = false` (`src/wa.application/UseCases/Billing/PlanUsageResult.cs:13`, plus a `<param>`).
   - `GetPlanUsageHandler`: pass `plan.Features.Collect` (`src/wa.application/UseCases/Billing/GetPlanUsageHandler.cs:41`).
   - Tests:
     - `tests/wa.application.unit/Features/GetFeatureGatesQueryTests.cs:19,45` (6 → 7).
     - `tests/wa.application.unit/Limits/FeaturesProviderTests.cs`: rename `GlobalGateKeys_AreTheFiveTa132Names` to Six and add feature.collect to the sorted array (`:144-148`); add `"collect":false/true/true` to the fixtures (`:14-16`); add a `collect` argument to `AssertFeatures` (`:153`) and its callers.
     - `tests/wa.application.unit/Telemetry/WaTelemetryReporterTests.cs:114` (33 → 34; fix the comment to 27 + 7).
     - `tests/wa.workers.unit/Email/EmailAudienceClassificationTests.cs:56`: add `[EventType.CollectionCreated] = None`.
     - `tests/wa.domain.unit/Flags/FeatureGateKeyLiteralGuardTests.cs:8`: add `collect` to the regex alternation; summary "seven".
   - Verify: `dotnet test tests/wa.application.unit`, then `dotnet test tests/wa.workers.unit`.

3. **Use cases** (src/wa.application/UseCases/Collections/, one type per file). Create:
   - `CreateCollectionRequest(string? Title, string? Description)` (HTTP body record, `UpdateProfileRequest` precedent);
   - `CreateCollectionCommand(Guid OwnerAppUserId, string? Title, string? Description) : IRequest<CreateCollectionResult>`;
   - `CreateCollectionResult(Guid CollectionId, string LinkId, string Title, string? Description, byte Status, DateTime CreatedAtUtc)`;
   - `CollectionForbiddenException` (message "Collect requires Pro.", `AnalyticsForbiddenException` shape);
   - `CollectionValidationException` (private ctor; `Field` property; factories `ForTitleRequired()`, `ForTitleTooLong()`, `ForDescriptionTooLong()`, whose messages interpolate `Collection.TitleMaxLength` / `DescriptionMaxLength`, never literals);
   - `Interfaces/ICollectionStore` (`Task<bool> LinkIdExistsAsync(string linkId, CancellationToken)`, `Task AddAsync(Collection collection, CancellationToken)`, `Task<Collection?> FindByLinkIdAsync(string linkId, CancellationToken)`);
   - `GetPublicCollectionQuery(string LinkId) : IRequest<GetPublicCollectionResult?>`, `GetPublicCollectionResult(string Title, string? Description)`;
   - the two handlers (sketched below).

   `CreateCollectionHandler(ICollectionStore store, IPlanContextAccessor plan, IEventPublisher events, WaTelemetryReporter telemetry, TimeProvider time)` uses a primary constructor with `private readonly _x = x;` fields (golden rule 11). Order:
   1. `(await _plan.GetAsync(ct)).Features.Collect` is false → throw `CollectionForbiddenException`.
   2. Title = `CollectionText.NormalizeTitle`: empty → ForTitleRequired; `> Collection.TitleMaxLength` → ForTitleTooLong.
   3. Description = `NormalizeDescription`: `> DescriptionMaxLength` → ForDescriptionTooLong.
   4. Mint the LinkId with the collision rule.
   5. Build `Collection { Id = Guid.NewGuid(), OwnerAppUserId = request.OwnerAppUserId, Status = CollectionStatus.Open, DueAtUtc = null, CreatedAtUtc = _time.GetUtcNow().UtcDateTime }`.
   6. `AddAsync`.
   7. Publish the envelope: `Type = EventType.CollectionCreated`, `OccurredAtUtc = CreatedAtUtc`, `CorrelationId` via a private `GetCorrelationGuid()` copied from `src/wa.application/UseCases/Transfers/DeleteTransferHandler.cs:68`, `PartitionKey = id.ToString("n")`, `Payload = new { collectionId = id, linkId, ownerId = request.OwnerAppUserId }`.
   8. `_telemetry.LogEvent(TelemetryEvents.CollectionCreated)`.
   9. Return the result.

   `GetPublicCollectionHandler(ICollectionStore store)`: a linkId that is not 8 chars of `LinkId.Charset` → null with no store call; otherwise `FindByLinkIdAsync` → null, or a result with Title/Description.

   - Tests:
     - `tests/wa.application.unit/Collections/CreateCollectionHandlerTests.cs`, with hand-rolled stubs `StubStore` (records `Added`, scripted `LinkIdExists` answers), `StubPlanContext(bool collect)`, `RecordingPublisher`, `WaTelemetryReporter` over `tests/wa.application.unit/Telemetry/RecordingLogger.cs:7` with key bytes "unit-test-key", and `ManualTimeProvider`. Facts:
       - Free → `CollectionForbiddenException`, 0 store calls, 0 events, no telemetry (AC-025-4);
       - Free + empty title → still Forbidden (order pin);
       - Pro, "Client onboarding" + description → one Added row (owner, title, description, Status 0, DueAtUtc null, CreatedAtUtc = clock, LinkId 8 chars in `LinkId.Charset`); exactly one envelope of type CollectionCreated whose serialized payload keys are exactly collectionId/linkId/ownerId and whose PartitionKey = id "n"; telemetry entry text "collection_created" (AC-025-1);
       - title with CRLF + emoji stored normalized (EC-025-3);
       - Theory: null / "" / "\r\n " → VALIDATION, Field "title";
       - a title of exactly `Collection.TitleMaxLength` chars is accepted, max+1 → Field "title";
       - description of max is accepted, max+1 → Field "description";
       - whitespace description → null;
       - one collision → second mint is used, 2 exists-checks;
       - two collisions → InvalidOperationException and nothing Added or published (EC-025-1).
     - `tests/wa.application.unit/Collections/GetPublicCollectionHandlerTests.cs`: known → title/description; unknown → null; Theory of malformed ("abc", "ABCDEFGH", "abcdefgi" containing excluded `i`) → null with 0 store calls.
   - Verify: `dotnet test tests/wa.application.unit`.

4. **Infrastructure.**
   - `CollectionConfiguration.cs` per the DDL:
     - `ToTable("Collection")`, PK_Collection;
     - `HasOne<AppUser>().WithMany().HasForeignKey(c => c.OwnerAppUserId).HasConstraintName("FK_Collection_Owner")`;
     - Title `HasColumnType($"NVARCHAR({Collection.TitleMaxLength})").IsRequired()`, Description `NVARCHAR({Collection.DescriptionMaxLength})`;
     - Status TINYINT with comment "0 Open,1 PastDue,2 Closed";
     - LinkId `CHAR(8)` with a unique index UQ_Collection_LinkId;
     - DueAtUtc/CreatedAtUtc/ClosedAtUtc as datetime2;
     - IX_Collection_Owner on (OwnerAppUserId, CreatedAtUtc).
   - `CollectionStore.cs`: `IDbContextFactory<WaDbContext>`, a fresh context per call (`src/wa.infrastructure/Persistence/PublicTransferStore.cs:25` style), `AsNoTracking` on reads.
   - Seed: in `src/wa.infrastructure/Persistence/EntityConfigurations/PlanConfiguration.cs:36,48,59`, append `,"collect":false` / `true` / `true` before the closing brace of each FeaturesJson.
   - Generate the migration from the repo root with the AGENT.md §5.3 command: `dotnet ef migrations add AddCollection` (project src/wa.infrastructure, startup project src/wa.api). Read the generated Up: it must have one CreateTable with PK_Collection / FK_Collection_Owner / UQ_Collection_LinkId / IX_Collection_Owner, plus three `UpdateData` on Plan.FeaturesJson, and nothing else. Down reverses it.
   - Verify: `dotnet build src/wa.slnx`.

5. **API.**
   - New `src/wa.api/Endpoints/CollectionEndpoints.cs` with `MapCollectionEndpoints` (shape below). Map it in `src/wa.api/Program.cs` after `:46`.
   - Register `ICollectionStore` in `src/wa.api/ApiServices.cs` next to `:61` (singleton over the context factory).
   - Add `collect = r.Collect` to the `features` object at `src/wa.api/Endpoints/BillingEndpoints.cs:112`.

6. **Integration tests.**
   - Fixture updates:
     - `tests/wa.api.integration/SeedDataIntegrationTest.cs:68,76,84`: the expected FeaturesJson strings gain `"collect":false/true/true`.
     - `tests/wa.api.integration/PlanCatalogIntegrationTests.cs:18`: FreeFeatures gains `"collect":false`; `AssertSame` (`:201`) also compares `Collect`.
     - `tests/wa.api.integration/FeatureGatesEndpointTests.cs:91` (6 → 7).
   - New `tests/wa.api.integration/CreateCollectionEndpointTests.cs`:
     - fixture: copy the `tests/wa.api.integration/EmailNotificationsSettingTests.cs` setup (Azurite + SQL 2022 per fact, env vars, `MigrateAsync`, seed one AppUser on plan "pro" and one on "free");
     - start the host only after setting the gate row (`FeatureGates.Collect`);
     - forge the `wa.session` cookie as in `Req`;
     - `TestFactory` swaps in a `RecordingPublisher` (`tests/wa.api.integration/AdsFlagToggleTests.cs:255-279`).
   - Facts:
     1. AC-025-1: Pro, gate on, POST `{"title":"Client onboarding","description":"Send your ID and contract."}` → 201 with an 8-char `linkId`. A Collection row exists (owner = pro user, Status 0). Anonymous GET `/api/v1/public/collections/{linkId}` with no cookie → 200, `title`/`description` equal. One recorded envelope of type CollectionCreated.
     2. AC-025-3: two creates → different linkIds; each public GET returns its own title.
     3. AC-025-4: Free user → 403 `FORBIDDEN`, 0 rows.
     4. FR-025-4: no cookie → 401 `UNAUTHENTICATED`.
     5. Gate off: POST and public GET → 404 `FEATURE_DISABLED`.
     6. Title of 81 chars → 400 `VALIDATION` with `errors[0].field == "title"`, 0 rows. Public GET of an unknown well-formed linkId → 404 `NOT_FOUND`.
     7. Schema: INFORMATION_SCHEMA reports Title nvarchar(80), Description nvarchar(500), LinkId char(8) (EmailNotificationsSettingTests.cs:104 idiom).
   - Verify: `dotnet test tests/wa.api.integration` filtered to FullyQualifiedName~CreateCollectionEndpointTests, then the same for SeedDataIntegrationTest, PlanCatalogIntegrationTests and FeatureGatesEndpointTests.

7. **Web data + rules** (src/wa.web/src/features/collections/).
   - `collectionsRoute.ts`: `NEW_COLLECTION_PATH = '/collections/new'`, `matchNewCollectionPath`.
   - `collectionText.ts`: constants COLLECTION_TITLE_MAX 80 and COLLECTION_DESCRIPTION_MAX 500 with a comment "mirrors Collection.TitleMaxLength/DescriptionMaxLength; server is the authority"; `normalizeTitle` and `normalizeDescription` are the same rules as the C# helper.
   - `createCollection.ts`:
     - `fetchCollectEntitlement(): Promise<boolean | null>` — GET API_BASE + '/billing/plan' with `credentials: 'include'` and the traceparent header; `features?.collect === true`; non-ok or throw → null;
     - `createCollection(title, description): Promise<CreateCollectionOutcome>` — POST API_BASE + '/collections' with a JSON body. 201 → `{ kind: 'created', collection: { id, linkId, title, description } }`; 403 → `proRequired`; 400 → `invalid` with field from `errors[0].field` (`'title' | 'description' | null`); else `error`;
     - `collectUrl(linkId)` = window.location.origin + '/collect/' + linkId.
   - Also: add `'feature.collect'` to FEATURE_GATE_KEYS (`src/wa.web/src/core/features/featureGates.ts:22`), and make `features?: { scheduling: boolean; analytics?: boolean; collect?: boolean }` (`src/wa.web/src/features/billing/planUsage.ts:13`).
   - Tests:
     - `collectionText.test.ts`: parity — read `../../../../wa.domain/Collection.cs` via readFileSync and match `TitleMaxLength = (\d+);` / `DescriptionMaxLength = (\d+);` against the TS constants; the normalize cases mirror step 1.
     - `collectionsRoute.test.ts`.
     - `createCollection.test.ts` (fetch stubbed: the four outcomes, request method/URL/credentials/body, entitlement true/false/500 → null).
     - Update `src/wa.web/src/core/features/featureGates.test.ts:18` (6 → 7).

8. **Web UI.**
   - `CreateCollectionPage.tsx`:
     - phases `checking | absent | gated | form | created`;
     - on mount `await Promise.all([loadFeatureGates(), fetchCollectEntitlement()])`. Read `useFeatureGateStore.getState()['feature.collect']`: off → `absent`, which renders `<ErrorScreen titleKey="notFoundTitle" actionLabelKey="goHome" onAction={…'/'}/>`. Entitlement false → `gated`. True or null → `form`;
     - `gated` renders a card with the copy collect.gate.proRequired ("Collect requires Pro.") and `<a className="pf-plan-link" href={PLAN_PATH}>`;
     - `form` is one card `.cc-card`: heading, labelled title `<input maxLength={COLLECTION_TITLE_MAX}>`, labelled description `<textarea maxLength={COLLECTION_DESCRIPTION_MAX}>`, and a Create button `.mf-new-btn` that is disabled while posting (double-submit guard);
     - inline validation: empty normalized title → collect.create.titleRequired with no request; server `invalid` → field-specific copy under the field (`aria-describedby`); `proRequired` → `gated`; `error` → collect.create.failed;
     - `created` shows the title, the link text `collectUrl(linkId)` and a "Back to My Files" button → pushState FILES_PATH + popstate;
     - tone: calm, no exclamation points;
     - i18n only (no literals).
   - `App.tsx`: before the `matchAccountPath` branch (`src/wa.web/src/App.tsx:172`), add `matchNewCollectionPath(pathname) ? (session ? <CreateCollectionPage /> : <AuthPage onSignedIn={handleSignedIn} />)`.
   - `FilesPage.tsx`: `const collectOn = useFeatureGate('feature.collect')`. Between the header (`:306`) and the search toolbar, render (only when collectOn) a `<section className="mf-collections" aria-labelledby="mf-collections-heading">` with `<h2 id=… className="mf-collections-heading">`, the tagline `<p className="mf-collections-tagline">` and `<button type="button" className="mf-new-btn">` whose handler does pushState NEW_COLLECTION_PATH + popstate (same idiom as `resend`, `:291-297`).
   - `index.css`: new `.mf-collections*` and `.cc*` rules after the `.mf-new-btn:hover` block. Use existing tokens only; inputs and the textarea use `var(--fs-body)` (16 px floor) and `var(--radius-md)`.
   - i18n: add these keys to all 8 locale files (en text below, others translated; fr/es/pt/it are beta, D-16). Key-set parity is pinned by `src/wa.web/src/core/i18n/init.test.ts:52`.
     - My Files section: files.collections.heading "Collections", files.collections.newCollection "New collection", files.collections.tagline "Collect files from many people.".
     - Create card: collect.create.heading "New collection", collect.create.titleLabel "Title", collect.create.descriptionLabel "Description (optional)", collect.create.submit "Create", collect.create.titleRequired "Add a title.", collect.create.titleTooLong "Use at most {{max}} characters.", collect.create.descriptionTooLong "Use at most {{max}} characters.", collect.create.failed "Something went wrong. Try again.".
     - Gate: collect.gate.proRequired "Collect requires Pro.", collect.gate.seePlans "See plans".
     - Created: collect.created.heading "Collection created", collect.created.linkLabel "Link to send", collect.created.backToFiles "Back to My Files".
   - Tests:
     - `CreateCollectionPage.test.tsx` (patterns from `src/wa.web/src/features/files/FilesPage.test.tsx:694-713`: jsdom, fetch routed by URL, `resetFeatureGates()` in afterEach). Cases:
       - Free (plan collect false) → "Collect requires Pro." with a link whose href is /account/plan, and no title input (AC-025-4);
       - Pro → form;
       - empty title submit → "Add a title." and no POST;
       - 201 → created view showing origin + '/collect/' + linkId;
       - POST 403 → gate panel;
       - 400 field title → inline title error;
       - gate off → not-found screen;
       - Create disabled while pending.
     - Extend `src/wa.web/src/features/files/FilesPage.test.tsx`: gate on → section + "New collection" rendered before the transfer list; click → pathname /collections/new; gate off → no section.
   - Verify (from src/wa.web): `npm run lint && npm run test:run && npm run build`.

9. **Full gate + docs.**
   - Run the AGENT.md §4 list: domain/application/workers unit, the filtered integration classes from step 6, `dotnet format src/wa.slnx` with verify-no-changes, the PII guard + selftest, and the theme/contrast scripts (no token change expected, so they must stay clean).
   - Docs in the same feat commit:
     - `docs/REPO-FACTS.md`: telemetry header "27 events + 7 metrics = 34 names" plus the name; API table + count (+2: `POST /api/v1/collections`, `GET /api/v1/public/collections/{linkId}` → 45 mappings); "Last updated".
     - `docs/03-technical-architecture.md`:
       - TA-3.2: append the Collection DDL as built;
       - TA-4.2: rows 25 and 27;
       - TA-4.3: `/collections/new`;
       - TA-5.3: row collection.created | collectionId | `{ collectionId, linkId, ownerId }` | `CreateCollectionCommand`;
       - TA-10.2: add collection_created.

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `src/wa.domain/Collection.cs` | CREATE | Entity per FR-025-3 DDL + TitleMaxLength 80 / DescriptionMaxLength 500 consts |
| `src/wa.domain/CollectionStatus.cs` | CREATE | byte consts Open 0 / PastDue 1 / Closed 2 |
| `src/wa.domain/Collections/CollectionText.cs` | CREATE | NormalizeTitle / NormalizeDescription (EC-025-3) |
| `src/wa.domain/PlanFeatures.cs` | MODIFY | + `Collect` (`collect`) |
| `src/wa.domain/EventType.cs` | MODIFY | + CollectionCreated (14th) |
| `src/wa.domain/Telemetry/TelemetryEvents.cs` | MODIFY | + CollectionCreated const + Events entry |
| `src/wa.application/Limits/FeatureGates.cs` | MODIFY | + Collect, All = 7 |
| `src/wa.application/UseCases/Billing/PlanUsageResult.cs` | MODIFY | + `bool Collect = false` |
| `src/wa.application/UseCases/Billing/GetPlanUsageHandler.cs` | MODIFY | pass `plan.Features.Collect` |
| `src/wa.application/UseCases/Collections/CreateCollectionRequest.cs` | CREATE | HTTP body record |
| `src/wa.application/UseCases/Collections/CreateCollectionCommand.cs` | CREATE | MediatR command |
| `src/wa.application/UseCases/Collections/CreateCollectionResult.cs` | CREATE | result record |
| `src/wa.application/UseCases/Collections/CreateCollectionHandler.cs` | CREATE | gate → validate → mint → save → event → telemetry |
| `src/wa.application/UseCases/Collections/CollectionForbiddenException.cs` | CREATE | plan gate (→ 403) |
| `src/wa.application/UseCases/Collections/CollectionValidationException.cs` | CREATE | Field + 3 factories (→ 400) |
| `src/wa.application/UseCases/Collections/GetPublicCollectionQuery.cs` | CREATE | query record |
| `src/wa.application/UseCases/Collections/GetPublicCollectionResult.cs` | CREATE | Title, Description |
| `src/wa.application/UseCases/Collections/GetPublicCollectionHandler.cs` | CREATE | well-formed check → store read |
| `src/wa.application/UseCases/Collections/Interfaces/ICollectionStore.cs` | CREATE | port (3 methods) |
| `src/wa.infrastructure/Persistence/EntityConfigurations/CollectionConfiguration.cs` | CREATE | DDL mapping + IX_Collection_Owner |
| `src/wa.infrastructure/Persistence/CollectionStore.cs` | CREATE | ICollectionStore over IDbContextFactory |
| `src/wa.infrastructure/Persistence/EntityConfigurations/PlanConfiguration.cs` | MODIFY | seed FeaturesJson + collect |
| `src/wa.infrastructure/Persistence/Migrations/WaDbContextModelSnapshot.cs` | MODIFY | regenerated by `dotnet ef migrations add AddCollection` (never hand-edit) |
| `src/wa.api/Endpoints/CollectionEndpoints.cs` | CREATE | endpoint 25 + public GET (#27) |
| `src/wa.api/Program.cs` | MODIFY | `app.MapCollectionEndpoints();` |
| `src/wa.api/ApiServices.cs` | MODIFY | register ICollectionStore |
| `src/wa.api/Endpoints/BillingEndpoints.cs` | MODIFY | features.collect |
| `src/wa.web/src/features/collections/collectionsRoute.ts` | CREATE | /collections/new matcher |
| `src/wa.web/src/features/collections/collectionText.ts` | CREATE | mirrored caps + normalizers |
| `src/wa.web/src/features/collections/createCollection.ts` | CREATE | entitlement + POST client + collectUrl |
| `src/wa.web/src/features/collections/CreateCollectionPage.tsx` | CREATE | create card, gate panel, created view |
| `src/wa.web/src/features/collections/collectionText.test.ts` | CREATE | parity + normalizers |
| `src/wa.web/src/features/collections/collectionsRoute.test.ts` | CREATE | matcher |
| `src/wa.web/src/features/collections/createCollection.test.ts` | CREATE | client outcomes |
| `src/wa.web/src/features/collections/CreateCollectionPage.test.tsx` | CREATE | AC-025-4 + form flows |
| `src/wa.web/src/core/features/featureGates.ts` | MODIFY | + 'feature.collect' |
| `src/wa.web/src/core/features/featureGates.test.ts` | MODIFY | length 7 |
| `src/wa.web/src/features/billing/planUsage.ts` | MODIFY | features.collect? |
| `src/wa.web/src/features/files/FilesPage.tsx` | MODIFY | gated Collections section |
| `src/wa.web/src/features/files/FilesPage.test.tsx` | MODIFY | section on/off + navigation |
| `src/wa.web/src/App.tsx` | MODIFY | /collections/new route |
| `src/wa.web/src/index.css` | MODIFY | `.mf-collections*`, `.cc*` rules |
| `src/wa.web/src/core/i18n/locales/en.json` | MODIFY | 16 keys |
| `src/wa.web/src/core/i18n/locales/nl.json` | MODIFY | same keys |
| `src/wa.web/src/core/i18n/locales/de.json` | MODIFY | same keys |
| `src/wa.web/src/core/i18n/locales/tr.json` | MODIFY | same keys |
| `src/wa.web/src/core/i18n/locales/fr.json` | MODIFY | same keys |
| `src/wa.web/src/core/i18n/locales/es.json` | MODIFY | same keys |
| `src/wa.web/src/core/i18n/locales/pt.json` | MODIFY | same keys |
| `src/wa.web/src/core/i18n/locales/it.json` | MODIFY | same keys |
| `tests/wa.domain.unit/Collections/CollectionTextTests.cs` | CREATE | EC-025-3, consts, status values |
| `tests/wa.domain.unit/Events/EnvelopeShapeTests.cs` | MODIFY | 14th type |
| `tests/wa.domain.unit/Telemetry/TelemetryEventsTests.cs` | MODIFY | + name, 34 |
| `tests/wa.domain.unit/Plans/PlanDefinitionTests.cs` | MODIFY | fixture + MissingCollect fact |
| `tests/wa.domain.unit/Flags/FeatureGateKeyLiteralGuardTests.cs` | MODIFY | regex + collect |
| `tests/wa.application.unit/Collections/CreateCollectionHandlerTests.cs` | CREATE | AC-025-1/4, EC-025-1/3, caps |
| `tests/wa.application.unit/Collections/GetPublicCollectionHandlerTests.cs` | CREATE | known/unknown/malformed |
| `tests/wa.application.unit/Features/GetFeatureGatesQueryTests.cs` | MODIFY | 7 gates |
| `tests/wa.application.unit/Limits/FeaturesProviderTests.cs` | MODIFY | six gate keys + collect fixtures |
| `tests/wa.application.unit/Telemetry/WaTelemetryReporterTests.cs` | MODIFY | 34 |
| `tests/wa.workers.unit/Email/EmailAudienceClassificationTests.cs` | MODIFY | CollectionCreated = None |
| `tests/wa.api.integration/CreateCollectionEndpointTests.cs` | CREATE | 7 facts (step 6) |
| `tests/wa.api.integration/SeedDataIntegrationTest.cs` | MODIFY | expected FeaturesJson |
| `tests/wa.api.integration/PlanCatalogIntegrationTests.cs` | MODIFY | fixture + AssertSame Collect |
| `tests/wa.api.integration/FeatureGatesEndpointTests.cs` | MODIFY | 7 gates |

Generated, also inside the commit boundary (path known only after generation): src/wa.infrastructure/Persistence/Migrations/(timestamp)_AddCollection.cs and its .Designer.cs. Docs in the same commit: docs/REPO-FACTS.md and docs/03-technical-architecture.md (step 9).

#### Existing code the Coder changes

`src/wa.domain/PlanFeatures.cs:24-26`, append the property after:
```csharp
    /// <summary>True when the plan includes SSO and SCIM provisioning.</summary>
    [JsonPropertyName("sso_scim")]
    public bool SsoScim { get; set; }
```
Adding the property changes `PlanDefinition`'s required FeaturesJson key set (`src/wa.domain/PlanDefinition.cs:16,141`). Any plan JSON without `collect` now fails validation: the seed, PlanDefinitionTests and PlanCatalogIntegrationTests fixtures. It also adds feature.collect to `FeaturesProvider.GlobalGateKeys`. Deserialization stays tolerant, so the `PlanContextAccessorTests` fixtures need no edit.

`src/wa.domain/EventType.cs:64-68`:
```csharp
    /// US-019-04 (FR-019-7, D-3): billing email request — f-email worker sends billing_* emails. 13th member.
    /// </summary>
    [JsonPropertyName("billing.email_requested")]
    BillingEmailRequested
}
```
Add `,` plus a new documented member `[JsonPropertyName("collection.created")] CollectionCreated`. `EventTypeConverter` indexes by reflection, so it needs no change.

`src/wa.domain/Telemetry/TelemetryEvents.cs:84-88`:
```csharp
        LoginFailed, AccountDeleted, PlanChanged, TranslationMissing, AdminAction, DlqCount,
        EmailTemplateFallback, TemplateRenderError, BrandingLogoMissing,
        AdImpression, AdError
    ];
```
Also fix the "(33 total)" doc on `AllNames()`.

`src/wa.application/Limits/FeatureGates.cs:19-23`:
```csharp
    /// <summary>Phase gate for download analytics (F-PRF-003); the flag key is <c>feature.analytics</c>.</summary>
    public const string Analytics = "feature.analytics";

    /// <summary>All six gates, in the story's order.</summary>
    public static readonly IReadOnlyList<string> All = [Search, DataExport, EmailSettings, Ads, Scheduling, Analytics];
```
Append `Collect` at the end of `All`. `GET /api/v1/features` and its tests iterate `All`, and the web store reads keys by name.

`src/wa.application/UseCases/Billing/PlanUsageResult.cs:13`:
```csharp
public sealed record PlanUsageResult(string PlanCode, long StorageUsedBytes, long StorageAllowedBytes, int ActiveTransfersUsed, int? ActiveTransfersAllowed, long MaxTransferSize, long MaxSingleFile, bool Scheduling = false, bool Analytics = false);
```
The only constructor caller is `GetPlanUsageHandler.cs:32-41`, whose last arguments are `plan.Features.Scheduling, plan.Features.Analytics);`. Add `plan.Features.Collect`.

`src/wa.api/Endpoints/BillingEndpoints.cs:112`:
```csharp
                features = new { scheduling = r.Scheduling, analytics = r.Analytics },   // US-022-01 (FR-022-3, D-6)
```

`src/wa.api/Program.cs:45-46`, add `app.MapCollectionEndpoints();` after:
```csharp
app.MapBillingEndpoints(builder.Configuration);
app.MapFeatureEndpoints();
```

`src/wa.api/ApiServices.cs:61`, add below it, in the same shape:
```csharp
        services.AddSingleton<wa.application.UseCases.Transfers.ITransferSearchStore>(sp => new wa.infrastructure.Persistence.TransferSearchStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>())); // US-045-01
```

New `CollectionEndpoints.cs`. The shape is pinned; the usings follow `src/wa.api/Endpoints/MyTransferEndpoints.cs:1-5`, and ProblemFieldError is `src/wa.api/Middleware/ProblemFieldError.cs:6`:
```csharp
endpoints.MapPost("/api/v1/collections", async (CreateCollectionRequest? req, HttpContext ctx, ISender sender, CancellationToken ct) =>
{
    if (ctx.Items[SessionMiddleware.SessionUserIdKey] is not Guid userId)
        return Results.Json(ProblemWriter.Build(401, ProblemCodes.Unauthenticated, ProblemCodes.TitleOf(ProblemCodes.Unauthenticated)), statusCode: 401);
    try
    {
        var r = await sender.Send(new CreateCollectionCommand(userId, req?.Title, req?.Description), ct);
        return Results.Json(new
        {
            id = r.CollectionId.ToString("n"),
            linkId = r.LinkId,
            title = r.Title,
            description = r.Description,
            status = r.Status == CollectionStatus.Open ? "open" : r.Status == CollectionStatus.PastDue ? "pastDue" : "closed",
            createdAt = EndpointFormatting.AsUtc(r.CreatedAtUtc)
        }, statusCode: 201);
    }
    catch (CollectionForbiddenException ex) { throw new BusinessException(ProblemCodes.Forbidden, ex.Message, ex); }
    catch (CollectionValidationException ex)
    {
        throw new BusinessException(ProblemCodes.Validation, ex.Message, ex) { Errors = [new ProblemFieldError(ex.Field, ex.Message)] };
    }
}).RequireFeature(FeatureGates.Collect);

endpoints.MapGet("/api/v1/public/collections/{linkId}", async (string linkId, ISender sender, CancellationToken ct) =>
{
    var r = await sender.Send(new GetPublicCollectionQuery(linkId), ct);
    if (r is null) throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound));
    return Results.Json(new { title = r.Title, description = r.Description }, statusCode: 200);
}).RequireFeature(FeatureGates.Collect);
```

`src/wa.infrastructure/Persistence/EntityConfigurations/PlanConfiguration.cs:36` (free; `:48` pro and `:59` business follow the same pattern):
```csharp
                FeaturesJson = "{\"ads\":true,\"scheduling\":false,\"analytics\":false,\"branding\":false,\"sso_scim\":false}",
```
The new values are `…,"sso_scim":false,"collect":false}` (free), `…"sso_scim":false,"collect":true}` (pro) and `…"sso_scim":true,"collect":true}` (business). The migration's `UpdateData` must carry these exact strings (precedent `src/wa.infrastructure/Persistence/Migrations/20261120093123_AddFreeAdsEnabled.cs:21-26`).

`src/wa.web/src/core/features/featureGates.ts:16-23`, append `'feature.collect',`:
```ts
export const FEATURE_GATE_KEYS = [
  'feature.search',
  'feature.dataExport',
  'feature.emailSettings',
  'feature.ads',
  'feature.scheduling',
  'feature.analytics',
] as const
```

`src/wa.web/src/features/files/FilesPage.tsx:301-306`, insert the gated section after the header div. Hooks go next to `analyticsOn` (`:86`); loading is already handled by `useEffect(() => { void loadFeatureGates() }, [])` at `:172`:
```tsx
  return (
    <div className="mf">
      <div className="mf-header">
        <h1 className="mf-h1">{i18n.t('files.page.heading')}</h1>
        <button type="button" className="mf-new-btn" ref={newTransferRef} onClick={onNewTransfer}>{i18n.t('files.page.newTransfer')}</button>
      </div>
```
`FilesPage` is a P0 surface (`scripts/check-tap-targets.mjs`, which lists src/features/files). The only new interactive element is the button, and it uses `.mf-new-btn` (`src/wa.web/src/index.css:1166`, `min-height: 44px`).

`src/wa.web/src/App.tsx:169-172`, insert the new branch after the admin branch:
```tsx
          ) : session && adminScreen !== null ? (
            // T-011-10 (FR-011-2): admin console — gated on session like files/profile; role gating inside AdminShell via /auth/me.
            <AdminShell screen={adminScreen} />
          ) : matchAccountPath(pathname) ? (
```

Test pins that move (exact lines):
- `tests/wa.domain.unit/Events/EnvelopeShapeTests.cs:41`: `Assert.Equal(13, ta53Types.Length);`
- `tests/wa.domain.unit/Telemetry/TelemetryEventsTests.cs:39`: `Assert.Equal(33, fields.Count);`
- `tests/wa.application.unit/Telemetry/WaTelemetryReporterTests.cs:114`: `Assert.Equal(33, …)`
- `tests/wa.workers.unit/Email/EmailAudienceClassificationTests.cs:56`: `[EventType.BillingEmailRequested] = Billing,`
- `tests/wa.domain.unit/Flags/FeatureGateKeyLiteralGuardTests.cs:8`: the regex alternation `(search|dataExport|emailSettings|ads|scheduling|analytics)`
- `tests/wa.application.unit/Limits/FeaturesProviderTests.cs:146-147`: the five-name array
- `tests/wa.application.unit/Features/GetFeatureGatesQueryTests.cs:19,45` and `tests/wa.api.integration/FeatureGatesEndpointTests.cs:91`: `Assert.Equal(6, …)`
- `src/wa.web/src/core/features/featureGates.test.ts:18`: `toHaveLength(6)`

## 4. Open Questions / Risks

1. **D-number collision moves.** D-23 was the next free number, but the Albums specs already cite "D-23 proposed" (`docs/features/Phase 2-Collect-Sign-Albums/F-ALB-001/F-ALB-001-create-album.md:23`). When those are logged they need a fresh number (D-24+), and the Albums references should be renumbered. That is outside this task.
2. **EC-025-2 vs the DDL.** OwnerAppUserId is NOT NULL (FR-025-3), yet EC-025-2 wants collections "re-homed as guest-owned" on account deletion. Accounts are only soft-deleted today, so the FK holds. The re-home behavior and its nullability belong to the account-deletion follow-up (F-COL-004 or F-XCT-005); this task does not touch `SoftDeleteWithReHomeAsync`.
3. **Link target.** The created view shows `{origin}/collect/{linkId}`, but the SPA page for it is US-025-02 / T-042 (AC-025-2). Until then the link opens the SPA 404 screen, though the API GET answers 200.
4. **EC-025-1 telemetry.** A second collision throws (500 `INTERNAL`), the same as transfers. A dedicated collision telemetry name is not in TA-10.2 and is left to US-025-02.
5. **AC-025-3 client half** ("each resolves to its own page") needs the guest page. The server half is covered here.
6. **Pending constant.** COLLECTION_MAX_ENTRIES (200) is still proposed and unused until F-COL-002.
