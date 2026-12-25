# US-031-01 plan: sign by drawing, typing or uploading (T-031-01, F-SGN-002)

Issue #470 (story #469). Spec: `docs/features/Phase 2-Collect-Sign-Albums/F-SGN-002/F-SGN-002-sign.md` (FR-031-1, FR-031-2, FR-031-3, AC-031-1, AC-031-2, AC-031-4, EC-031-1..5) and `docs/features/Phase 2-Collect-Sign-Albums/F-SGN-002/US-031-01-sign-with-3-methods.md`. The file `docs/plans/T-031-01-plan.md` belongs to US-018-01 and is not this plan.

## 1. Goal

A signer whose turn it is can sign with a drawn, typed or uploaded image. The server stores one `Signature` row, the image blob, the recipient's Signed status and an audit `Signed` entry in one transaction. A repeat or a stale sign cannot create a second row.
**Exit check:** filtered `SignDocumentEndpointTests` prove AC-031-1, AC-031-2, AC-031-4 and EC-031-1/3/5. The web gate is green. A manual pass on `/sign/{linkId}/sign/{token}` signs in all three modes and lands on the signed screen.

Scope split (recorded so the Reviewer does not count these as gaps):
- T-031-02 (#472) owns the "You've signed / Next: ... will be notified" success copy (FR-031-5) and AgreedOn display. This task re-uses the existing `signed` state screen.
- T-031-03 (#474) owns decline (FR-031-6, AC-031-5) and the `DeclineReason` column.
- The rendered PDF pages of FR-031-1 wait for DECISION D2 (section 4). This task ships the pad and the sign path only.
- AC-031-3 and the GET states were done by US-031-04 (`docs/plans/US-031-04-plan.md`).

## 2. Design & Decisions

**D1. Domain (TA-3.2 addition, TA-0.2 rule 7).**
- New entity `Signature`: Id, DocumentRecipientId, Method (byte), SigBlobRefId, PageNumber (default 1), SignedAtUtc. Leave out X/Y: the spec DDL leaves them out and placement is fixed at page 1, bottom-left (FR-031-2).
- Add `Signature.MaxImageBytes = 1_048_576`, the 1 MB cap of EC-031-3 and FR-031-1. It is a domain constant, like `Collection.MaxEntries` (D-37) and ORG_NAME_MAX_LENGTH. The value comes from the spec, not from a plan. See DECISION D3.
- New byte-const class `SignMethod` (Draw 0, Type 1, Upload 2), with `WireName` and `TryParse("draw" | "type" | "upload")`. It follows the `src/wa.domain/DocumentStatus.cs:7` pattern. The name is deliberately not "SignatureMethod". `scripts/check-telemetry-pii.mjs:111` treats the word "signature" as PII in any logger argument (R7). The reporter logs the result of `SignMethod.WireName(method)`, so a class named SignatureMethod would fail the PII gate.
- Do not use the identifier words "signature" or "sig" in any logger or reporter argument anywhere in this task. Log only ids.

**D2. Schema (TA-3.2, golden rule 4).**
- Add `SignatureConfiguration`:
  - Table `Signature`, key `PK_Signature`.
  - `FK_Sig_Recip` to DocumentRecipient, cascade (the recipient already cascades from Document at `src/wa.infrastructure/Persistence/EntityConfigurations/DocumentRecipientConfiguration.cs:16-20`).
  - `FK_Sig_Blob` to BlobRef with the same delete behavior as Document's SourceBlobRefId FK in `DocumentConfiguration`, so there is no second cascade path.
  - Method is TINYINT with comment `0 Draw, 1 Type, 2 Upload`.
  - PageNumber is INT with default 1. Name the default constraint `DF_Sig_Page` if EF allows it, otherwise keep the EF default name.
  - SignedAtUtc is datetime2.
  - Unique index `UQ_Signature_Recipient` on DocumentRecipientId. This is the database backstop for AC-031-4: one row per recipient.
- Add one migration, `AddSignature`. Do not add a `DeclineReason` column: it is T-031-03, and it conflicts with SigBlobRefId NOT NULL (O2). `WaDbContext` picks up the configuration through `ApplyConfigurationsFromAssembly` (`src/wa.infrastructure/Persistence/WaDbContext.cs:33`), so it needs no change.

**D3. Blob path (TA-3.5 addition).**
- Add `BlobPaths.DocumentSignature(documentId, recipientId)`, which returns `documents/{documentId:N}/signatures/{recipientId:N}.png`. It goes next to `DocumentSource` (`src/wa.application/Blob/BlobPaths.cs:36-37`).
- Uploaded JPEG or WebP bytes are stored raw under the spec's `.png` name, with their sniffed Content-Type. Draw and Type are always PNG. See risk R2.

**D4. Use case (TA-2.x CQRS, one handler per use case, golden rule 8).**
- `SignDocumentCommand(LinkId, Token, Method, Content, ClientIp, UserAgent) : IRequest<SignDocumentResult?>`. `Content` is a Stream.
- `SignDocumentHandler` runs these steps in order:
  1. Run `LinkId.IsWellFormed` and `SignerLinkTokens.Read`, then `IDocumentStore.FindByLinkIdAsync`. A malformed link, a bad token or an unknown document returns null, which the endpoint answers as 404 `NOT_FOUND`. These are the same gates as `GetSignerStateHandler` (`src/wa.application/UseCases/Documents/GetSignerStateHandler.cs`).
  2. `SignerPageStates.Resolve(...)` returns null: return null. `Signed`: return outcome AlreadySigned with the stored SignedAtUtc (EC-031-1: idempotent, no error, no new row). Any other state (Waiting, Declined, Voided): throw `SignStateChangedException`, which the endpoint answers as 409 (EC-031-5, US-031-04).
  3. `SignMethod.TryParse` fails: throw `DocumentValidationException` (field `method`), answered as 400 `VALIDATION`.
  4. Read the body with a bounded read of at most MaxImageBytes + 1 bytes. Copy `ReadBoundedAsync` from `src/wa.application/UseCases/Auth/UploadOrgLogoHandler.cs` (a private helper; do not share it, because sharing is a refactor). Over the cap: throw `SignatureTooLargeException`, answered as 422 SIGNATURE_TOO_LARGE (EC-031-3; the status follows the 422 of `LOGO_TOO_LARGE`). Empty body: `DocumentValidationException` (field `image`).
  5. Sniff the first bytes with the existing `LogoContentSniffer.Sniff` (`src/wa.application/UseCases/Auth/LogoContentSniffer.cs`). Draw and Type need Png. Upload accepts Png, Jpeg or WebP. SVG or unknown bytes throw `DocumentValidationException` (field `image`). SVG is never stored (XSS surface).
  6. Get `now` from `TimeProvider`. This is the server clock for AgreedOn (FR-031-3, US-031-02).
  7. Call `IDocumentStore.TrySignAsync(attempt, writeBlob, ct)`. `writeBlob` is a callback that runs `IBlobContentWriter.UploadAsync(path, stream, contentType, ct)`. The store runs it only after it holds the row locks (D5). So a losing double-click never overwrites the winner's blob.
  8. On outcome `Signed`, publish document.signed { documentId, recipientId }, using the existing `EventType.DocumentSigned` (`src/wa.domain/EventType.cs:138-141`). Copy the envelope shape of `src/wa.application/UseCases/Documents/CreateDocumentHandler.cs:123-132`. The f-email next-signer mail already consumes this event. Then call `_telemetry.SignatureCreated(document.Id, method)`.
  9. On outcome `StateChanged` (a race lost inside the transaction), throw `SignStateChangedException`. On outcome `AlreadySigned`, return the stored state.
- The audit entry is built in the handler and passed in `attempt`: `AuditEntry.Signed(documentId, recipientId, recipient.Address, _telemetry.IpSlot(ip), BrowserFamily.FromUserAgent(ua), now)` (`src/wa.domain/AuditEntry.cs:89-94`). Copy the null handling of `DocumentAuditRecorder` for a missing IP. The audit AtUtc is the SignedAtUtc (US-031-02).

**D5. Store transaction (TA-2.3, AC-032-2 hook `src/wa.domain/AuditEntry.cs:9`).**
`DocumentStore.TrySignAsync` uses one context and one transaction, like `src/wa.infrastructure/Persistence/AlbumContributionStore.cs:44-98` (`BeginTransactionAsync`; an early return disposes the transaction, which rolls back):
1. Run ExecuteUpdate on Document `WHERE Id = @doc AND Status IN (Sending, Signed)`, setting `Status = Signed`. If 0 rows change, return `StateChanged`: the document was voided or completed, or is a draft. This also takes the document row lock, so a concurrent void (later task) serializes behind the sign.
2. Run ExecuteUpdate on DocumentRecipient `WHERE Id = @rid AND DocumentId = @doc AND Status = Pending`, setting `Status = Signed, SignedAtUtc = now`. If 0 rows change, re-read the row. Signed: return `AlreadySigned` with its SignedAtUtc. Otherwise: return `StateChanged`. A concurrent double-click blocks here until the winner commits, then sees 0 rows.
3. If no recipient of the document is still Pending or Declined, run ExecuteUpdate on Document to `Status = Completed`.
4. Await `writeBlob(ct)`. If it throws, nothing is committed.
5. Add BlobRef (BlobPath, SizeBytes, RefCount 1, CreatedAtUtc now), Signature and the audit entry. Call `SaveChangesAsync`, then `CommitAsync`.
6. The unique index (D2) turns any remaining race into a `DbUpdateException`. Catch it, roll back and return `AlreadySigned` after a re-read. Do not leak a 500.
- If the transaction fails after `writeBlob`, an orphan blob can remain at a deterministic path. The next successful sign overwrites it. Accept this and name no cleanup job (R3).
- `TrySignAsync` returns `SignOutcome(SignOutcomeKind Kind, DateTime? SignedAtUtc)`, where the kind is Signed, AlreadySigned or StateChanged.

**D6. Problem codes (TA-4.1.3, golden rule 5).**
- Add SIGNATURE_TOO_LARGE (422, "Signature too large"). The spec names it in EC-031-3.
- Add SIGN_STATE_CHANGED (409, "Sign state changed"). This code is not in the spec, see DECISION D1. The plan builds on option A and tags it. If the owner picks B, the change is one const in `src/wa.domain/Errors/ProblemCodes.cs`, one Guard line and one web branch.
- Both codes get a pin test, following `tests/wa.domain.unit/Auth/LogoProblemCodesTests.cs`. The ProblemCodes closed set grows from 29 to 31 entries.

**D7. Telemetry (TA-10.2 extension, golden rule 6).**
- Add `TelemetryEvents.SignatureCreated = "signature_created"`, appended after `SignStateViewed` in the Events array (`src/wa.domain/Telemetry/TelemetryEvents.cs:113`).
- Add the reporter method `SignatureCreated(Guid documentId, byte method)` with the template `signature_created {documentId} {method}` and the arguments `documentId.ToString("n")` and `SignMethod.WireName(method)` (shape of `AlbumDownload`, `src/wa.application/Telemetry/WaTelemetryReporter.cs:106`). It has no string parameter, so the closed list of string parameters (`tests/wa.application.unit/Telemetry/WaTelemetryReporterTests.cs:216-226`) stays the same.
- Update the pins: 38 events become 39, and the total of 45 becomes 46. The pins are `tests/wa.domain.unit/Telemetry/TelemetryEventsTests.cs:20,32,39` and `tests/wa.application.unit/Telemetry/WaTelemetryReporterTests.cs:114`. Rename the method `ConstMembers_AreExactlyThirtyEightEventsPlusSevenMetrics` to `...ThirtyNine...`.
- Add `documentId` and `method` to SERVER_PROPS (`scripts/check-telemetry-pii.mjs:73`). Both are not PII: one is a GUID, the other a wire enum.

**D8. API (TA-4.2 endpoint 37).**
- `POST /api/v1/sign/{linkId}/sign/{token}/signature?method=draw|type|upload`. The body is the raw image bytes, read from `ctx.Request.Body` as in the PUT logo precedent (`src/wa.api/Endpoints/AccountEndpoints.cs:59-78`). The request Content-Type is ignored: the server sniffs the bytes.
- The route is anonymous (the token is the permission, TA-4.2) and has `.RequireFeature(FeatureGates.Sign)`. IP and UA come from ctx, as in the GET at `src/wa.api/Endpoints/DocumentEndpoints.cs:103-119`.
- Response: 201 when signed, 200 when already signed. The body is the GET's shape with state `signed`, `waitingFor` null and `senderName` null.
- Guard (`src/wa.api/Endpoints/DocumentEndpoints.cs:141-154`) maps two new exceptions: `SignStateChangedException` to 409 and `SignatureTooLargeException` to 422.
- No CORS change: the allowed headers already cover Content-Type, and POST is allowed.

**D9. Web (UI-Reference 4.6 card, F-SGN-002 UI notes).**
- New `SignaturePad.tsx`, rendered as the `action` of the existing `Screen` for state `active` (`src/wa.web/src/features/documents/SignerPage.tsx:21-42,95-96`). It has three tab buttons (`role="tablist"`, `aria-selected`).
- **Draw** is a 300x150 canvas with pointer events and a Clear button. Sign stays disabled until there is a stroke.
- **Type** is a text input with a live preview. On Sign it renders to an off-screen 600x150 canvas with fillText in a `cursive` stack (no web font) and exports a PNG blob. Enter in the input submits (EC-031-4: keyboard only, through a `<form onSubmit>`).
- **Upload** is a file input that accepts png, jpeg and webp. The client checks the 1 MB cap (MAX_SIGNATURE_BYTES in documents.ts, which mirrors `Signature.MaxImageBytes`), shows the field-error class and an image preview.
- **EC-031-2:** when `canvas.getContext('2d')` is null, the pad hides Draw and Type and opens on Upload with a short note. Type needs a canvas to make its PNG (story technical notes), so it cannot survive a missing canvas. See O1.
- Sign button is `btn-primary`; it shows `signing...` and is disabled while the request runs (prevents the double-submit on the client side; the server still guarantees AC-031-4).
- Outcomes:
  - 201 or 200: show the returned `signed` state.
  - 409: bump `attempt`, which re-fetches the state and shows the voided, waiting or declined screen (EC-031-5). `SignerPage.tsx:66` already documents this hook.
  - 422: show an inline "too large" error and keep the pad.
  - 404: show the link-changed screen.
  - Other errors: show an inline retry.
- Use existing classes only (`btn-primary`, `btn-secondary`, `field-error`, `es-*`). Any new rules use the existing color tokens from `src/wa.web/src/styles/tokens.css` (bg-subtle, border, fg-muted). Add no new token.

## 3. Implementation Plan

1. **Domain.** Add `src/wa.domain/Signature.cs` and `src/wa.domain/SignMethod.cs` (D1). Add `SignatureTooLarge` and `SignStateChanged` to `src/wa.domain/Errors/ProblemCodes.cs`: the consts after `CollectionFull` at :87, and the Table rows after :120. Add `SignatureCreated` to `src/wa.domain/Telemetry/TelemetryEvents.cs` (const after :88, Events array :113).
   - Tests:
     - `tests/wa.domain.unit/Documents/SignMethodTests.cs`: byte values 0/1/2, WireName, TryParse accepts exactly draw, type and upload (case-sensitive) and rejects null, an empty string and "svg".
     - `tests/wa.domain.unit/Documents/SignProblemCodesTests.cs`: the two codes' status and title.
     - Update `tests/wa.domain.unit/Telemetry/TelemetryEventsTests.cs` (add "signature_created", 39+7=46).
   - Verify: dotnet test tests/wa.domain.unit filtered to FullyQualifiedName~SignMethod, then ~SignProblemCodes, then ~TelemetryEvents.
2. **Application.**
   - Add `BlobPaths.DocumentSignature` (D3).
   - Add `TrySignAsync` and the records `SignAttempt` and `SignOutcome` to `IDocumentStore`.
   - Add `SignDocumentCommand`, `SignDocumentHandler`, `SignDocumentResult`, `SignStateChangedException` and `SignatureTooLargeException` under src/wa.application/UseCases/Documents/.
   - Add the `SignatureCreated` reporter method.
   - Update `StubDocumentStore` in `tests/wa.application.unit/Documents/DocumentStubs.cs`: record the attempt, run the callback, return a configurable outcome. It is the only hand-rolled implementer of `IDocumentStore`.
   - Tests in `tests/wa.application.unit/Documents/SignDocumentHandlerTests.cs`. Reuse `StubContentWriter` (`tests/wa.application.unit/Albums/AlbumStubs.cs:128`), `AlbumEvents` (:180), `ManualTimeProvider`, `RecordingLogger`, and the tokens and fixtures of `GetSignerStateHandlerTests`. Cover:
     - draw with PNG: the attempt carries Method Draw, SignedAtUtc equals now, and the audit is of type Signed with AtUtc equal to now. The blob is written to the signatures path with image/png, one document.signed event is published, and a `signature_created` line is logged (AC-031-1).
     - type with PNG: Method Type, PNG stored (AC-031-2).
     - upload with JPEG: Method Upload, image/jpeg stored.
     - a 1 MB PNG upload is accepted; 1 MB + 1 throws `SignatureTooLargeException` before any write (EC-031-3).
     - an SVG upload, a JPEG sent as draw, an empty body and the method "pen" each throw `DocumentValidationException`.
     - an already-signed recipient: AlreadySigned, with no write, no event and no telemetry (EC-031-1, AC-031-4).
     - a waiting, voided or declined state throws `SignStateChangedException` (EC-031-5).
     - a store StateChanged outcome throws `SignStateChangedException`, and no event is published.
     - a bad link or token returns null.
   - Also add one fact to `WaTelemetryReporterTests`: `SignatureCreated` renders `signature_created {n-guid} upload`, and the counts become 46.
   - Verify: dotnet test tests/wa.application.unit filtered to FullyQualifiedName~SignDocumentHandler, then ~WaTelemetryReporter, then ~Pii (PiiConvention: Signature has no string columns).
3. **Infrastructure.**
   - Add `SignatureConfiguration` (D2).
   - Implement `DocumentStore.TrySignAsync` (D5).
   - Generate the migration: dotnet ef migrations add AddSignature, with the project and startup-project arguments from docs/AGENT.md section 5.3. This creates `<timestamp>_AddSignature.cs` and its Designer file, and updates `WaDbContextModelSnapshot.cs`. Check the generated Up(): one CreateTable `Signature`, two FKs, the unique index, default 1. Nothing else.
   - Verify: `dotnet build` succeeds.
4. **API.**
   - Map the POST route and the two Guard catches in `src/wa.api/Endpoints/DocumentEndpoints.cs` (D8). No `ApiServices` change: MediatR scans the handler, and every dependency is already registered (`IBlobContentWriter` at `src/wa.api/ApiServices.cs:52`, the document store at :70, and the tokens next to it).
   - Tests: new class `tests/wa.api.integration/SignDocumentEndpointTests.cs`. Copy the setup of `tests/wa.api.integration/DocumentEndpointTests.cs:28-130` (StartAsync, Req, StageAsync) and `CreateDocumentAsync` (:287-297). Use a small valid PNG byte array, for example a 1x1 PNG literal. Cover:
     - draw sign: 201, state `signed`; one Signature row with Method 0 and PageNumber 1; the recipient is Signed with SignedAtUtc equal to Signature.SignedAtUtc; the Document status is Signed; one AuditEntry of type Signed whose AtUtc equals SignedAtUtc; the blob exists at `BlobPaths.DocumentSignature`; one document.signed envelope is published (AC-031-1, audit atomic).
     - type sign stores a PNG blob, Method 1 (AC-031-2).
     - the same POST twice in a row: 201 then 200, and exactly one Signature row and one Signed audit row (AC-031-4, EC-031-1).
     - two parallel POSTs (Task.WhenAll): exactly one row, and the statuses are {201, 200} (AC-031-4 race).
     - a 2 MB upload: 422 SIGNATURE_TOO_LARGE, with no row and no blob (EC-031-3).
     - the second signer posting first: 409, no row.
     - a voided document (set Status 4 through ExecuteUpdate before the POST): 409, no row (EC-031-5).
     - both signers sign in order: the document becomes Completed.
     - a bad token answers 404 `NOT_FOUND`.
     - an SVG upload answers 400 `VALIDATION`.
   - Also append the new POST to the list in `DocumentEndpointTests.GateOff_AllRoutes_Answer404_FeatureDisabled` (:256-271).
   - Verify: dotnet test tests/wa.api.integration filtered to FullyQualifiedName~SignDocumentEndpointTests, then FullyQualifiedName~DocumentEndpointTests. Docker must be running. Do not run the full suite (nightly rule).
5. **Web.**
   - In `src/wa.web/src/features/documents/documents.ts`:
     - Add `MAX_SIGNATURE_BYTES = 1048576`.
     - Add `type SignMethodWire = 'draw' | 'type' | 'upload'`.
     - Add `signDocument(linkId, token, method, blob): Promise<SignOutcome>`, where the outcome is one of found, conflict, tooLarge, linkChanged or error. It POSTs the blob as the body, with `credentials: 'include'` and the traceparent header, the same as `loadSignerState` at :161.
   - New `src/wa.web/src/features/documents/SignaturePad.tsx` (D9).
   - `SignerPage.tsx`: in state `active`, pass `<SignaturePad .../>` as the `action`. On found, `setPhase`. On conflict, bump `attempt`.
   - Add the i18n keys (table below) to all 8 locale files under src/wa.web/src/core/i18n/locales/.
   - Tests:
     - New `src/wa.web/src/features/documents/SignaturePad.test.tsx`. jsdom has no 2d context, so stub `HTMLCanvasElement.prototype.getContext` and `toBlob` with vi.spyOn for the draw and type cases. Leave them unstubbed for the no-canvas case. Cover:
       - draw: Sign is disabled until a pointer stroke, then calls onSign with draw and a PNG blob.
       - Clear disables Sign again.
       - type: Enter submits with type (EC-031-4).
       - upload: a 2 MB file shows the too-large error and does not call onSign (EC-031-3).
       - no canvas: only Upload is offered (EC-031-2).
     - Extend `SignerPage.test.tsx`:
       - active, then Sign returns 201 and the signed screen shows.
       - active, then Sign returns 409, which triggers a re-fetch to `voided` and shows the voided screen (EC-031-5).
       - 422 shows the inline error.
   - Verify: `cd src/wa.web && npm run lint && npm run test:run && npm run build`.
6. **Gate (AGENT.md section 4, task-scoped).** Run:
   - the three unit projects;
   - the two filtered integration classes;
   - the web trio;
   - from the repo root: `node scripts/check-theme-tokens.mjs`, `node scripts/check-contrast.mjs`, `node scripts/check-telemetry-pii.mjs` and `node scripts/check-telemetry-pii.mjs selftest`.

i18n keys (English given; translate the other 7 locales the same way US-031-04 did):

| Key | en |
|---|---|
| documents.sign.pad.label | Your signature |
| documents.sign.pad.draw | Draw |
| documents.sign.pad.type | Type |
| documents.sign.pad.upload | Upload |
| documents.sign.pad.clear | Clear |
| documents.sign.pad.typeLabel | Type your name |
| documents.sign.pad.uploadLabel | Choose an image (PNG, JPEG or WebP, up to 1 MB) |
| documents.sign.pad.noCanvas | Your browser can't draw here. Upload an image of your signature instead. |
| documents.sign.pad.tooLarge | This image is larger than 1 MB. Choose a smaller one. |
| documents.sign.pad.wrongType | Use a PNG, JPEG or WebP image. |
| documents.sign.pad.sign | Sign |
| documents.sign.pad.signing | Signing... |
| documents.sign.pad.failed | We couldn't save your signature. Try again. |

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `src/wa.domain/Signature.cs` | CREATE | Entity + `MaxImageBytes` const (D1) |
| `src/wa.domain/SignMethod.cs` | CREATE | Byte consts Draw/Type/Upload, WireName, TryParse (D1) |
| `src/wa.domain/Errors/ProblemCodes.cs` | MODIFY | Two consts + two Table rows (D6) |
| `src/wa.domain/Telemetry/TelemetryEvents.cs` | MODIFY | SignatureCreated const + Events array (D7) |
| `src/wa.application/Blob/BlobPaths.cs` | MODIFY | `DocumentSignature` (D3) |
| `src/wa.application/UseCases/Documents/Interfaces/IDocumentStore.cs` | MODIFY | `TrySignAsync` + `SignAttempt`, `SignOutcome`, `SignOutcomeKind` records (D5) |
| `src/wa.application/UseCases/Documents/SignDocumentCommand.cs` | CREATE | Command + `SignDocumentResult` (D4) |
| `src/wa.application/UseCases/Documents/SignDocumentHandler.cs` | CREATE | Handler (D4) |
| `src/wa.application/UseCases/Documents/SignStateChangedException.cs` | CREATE | 409 refusal |
| `src/wa.application/UseCases/Documents/SignatureTooLargeException.cs` | CREATE | 422 refusal |
| `src/wa.application/Telemetry/WaTelemetryReporter.cs` | MODIFY | `SignatureCreated(Guid, byte)` (D7) |
| `src/wa.infrastructure/Persistence/EntityConfigurations/SignatureConfiguration.cs` | CREATE | Table, FKs, unique index (D2) |
| `src/wa.infrastructure/Persistence/DocumentStore.cs` | MODIFY | `TrySignAsync` transaction (D5) |
| `src/wa.infrastructure/Persistence/Migrations/WaDbContextModelSnapshot.cs` | MODIFY | Regenerated by `dotnet ef migrations add AddSignature` (plus the generated migration + Designer files) |
| `src/wa.api/Endpoints/DocumentEndpoints.cs` | MODIFY | POST route + two Guard catches (D8) |
| `scripts/check-telemetry-pii.mjs` | MODIFY | SERVER_PROPS += documentId, method (D7) |
| `src/wa.web/src/features/documents/documents.ts` | MODIFY | MAX_SIGNATURE_BYTES, `signDocument` (step 5) |
| `src/wa.web/src/features/documents/SignaturePad.tsx` | CREATE | Pad component (D9) |
| `src/wa.web/src/features/documents/SignerPage.tsx` | MODIFY | Render the pad in `active`, handle outcomes |
| `src/wa.web/src/core/i18n/locales/en.json` | MODIFY | Keys from the table; same keys in de, es, fr, it, nl, pt, tr |
| `tests/wa.domain.unit/Documents/SignMethodTests.cs` | CREATE | Step 1 |
| `tests/wa.domain.unit/Documents/SignProblemCodesTests.cs` | CREATE | Step 1 |
| `tests/wa.domain.unit/Telemetry/TelemetryEventsTests.cs` | MODIFY | 39 events, 46 total, rename method |
| `tests/wa.application.unit/Documents/DocumentStubs.cs` | MODIFY | StubDocumentStore implements `TrySignAsync` |
| `tests/wa.application.unit/Documents/SignDocumentHandlerTests.cs` | CREATE | Step 2 |
| `tests/wa.application.unit/Telemetry/WaTelemetryReporterTests.cs` | MODIFY | Count 46 + SignatureCreated fact |
| `tests/wa.api.integration/SignDocumentEndpointTests.cs` | CREATE | Step 4 |
| `tests/wa.api.integration/DocumentEndpointTests.cs` | MODIFY | Gate-off list gets the POST |
| `src/wa.web/src/features/documents/SignaturePad.test.tsx` | CREATE | Step 5 |
| `src/wa.web/src/features/documents/SignerPage.test.tsx` | MODIFY | Sign 201 / 409 / 422 cases |

Existing code the Coder changes:

`src/wa.domain/Errors/ProblemCodes.cs:86-91,118-122`. Add the two consts before `Internal`, and the two Table rows before `[Internal]`:
```csharp
    /// <summary>HTTP 409: D-37 (CHORE-collect-entry-cap): the collection holds Collection.MaxEntries entries; draft and finalize are refused.</summary>
    public const string CollectionFull = "COLLECTION_FULL";
    /// <summary>HTTP 500: an unexpected server error; the body carries only the correlation id, never internals.</summary>
    public const string Internal = "INTERNAL";
    ...
        [CollectionFull] = (409, "Collection full"), // D-37
        [Internal] = (500, "Internal server error")
```

`src/wa.domain/Telemetry/TelemetryEvents.cs:87-88,113`. Add the const after `SignStateViewed` and append `SignatureCreated` to the end of the Events array line:
```csharp
    public const string SignStateViewed = "sign_state_viewed";
    ...  AlbumDownload, DocumentSent, SignStateViewed
```

`src/wa.application/Telemetry/WaTelemetryReporter.cs:109-112`. Add the new method after this one, with the same shape:
```csharp
    public void SignStateViewed(SignerPageState state) =>
        _logger.LogInformation("sign_state_viewed {state}", SignerPageStates.WireName(state));
```

`src/wa.application/UseCases/Documents/Interfaces/IDocumentStore.cs:6-32`. The interface has `LinkIdExistsAsync`, `AddAsync` and `FindByLinkIdAsync`, plus the record `DocumentWithRecipients(Document, IReadOnlyList<DocumentRecipient>)`. Add `Task<SignOutcome> TrySignAsync(SignAttempt attempt, Func<CancellationToken, Task> writeBlob, CancellationToken ct);`. `SignAttempt` carries DocumentId, RecipientId, the Signature, the BlobRef, the AuditEntry and NowUtc.

`src/wa.infrastructure/Persistence/DocumentStore.cs:11-45`. This is a singleton that opens one context per call (`_factory.CreateDbContextAsync`). Add `TrySignAsync` after `FindByLinkIdAsync`, following D5.

`src/wa.api/Endpoints/DocumentEndpoints.cs:103-119` (the GET to mirror) and :141-154 (Guard). Add the POST after :119, before `return endpoints;`. Read `method` from the query. Pass `ctx.Request.Body`, the IP and the UA into the command. Map a null result to `NOT_FOUND`. Return 201 or 200 with the GET body shape. In Guard, add:
```csharp
        catch (SignStateChangedException ex) { throw new BusinessException(ProblemCodes.SignStateChanged, ex.Message, ex); }
        catch (SignatureTooLargeException ex) { throw new BusinessException(ProblemCodes.SignatureTooLarge, ex.Message, ex); }
```

`src/wa.web/src/features/documents/SignerPage.tsx:95-96`. Today the active state renders `Screen` without an action:
```tsx
  const view = describe(phase.signer)
  return <Screen icon={view.icon} heading={view.heading} lines={view.lines} linkId={linkId} headingRef={headingRef} />
```
When `phase.signer.state === 'active'`, pass `action={<SignaturePad onSign={...} />}`. `onSign(method, blob)` calls `signDocument(linkId, token, method, blob)`: found sets the phase, conflict bumps `setAttempt`, linkChanged sets the phase, and tooLarge or error return a message key the pad shows inline. Update the doc comment at :63-67 (the pad is no longer "US-031-01 later").

`src/wa.web/src/features/documents/documents.ts:143-170`: `SignerState`, `SignerStateOutcome` and `loadSignerState`. Add `signDocument` below them. The imports API_BASE and `getTraceParent` already exist at :1-2.

`tests/wa.application.unit/Documents/DocumentStubs.cs:8-33`: `StubDocumentStore`. Add `public SignOutcome NextSign { get; set; }`, record `SignAttempts`, and invoke `writeBlob` only when `NextSign.Kind` is Signed.

`tests/wa.api.integration/DocumentEndpointTests.cs:261-266`. Add a fourth request to the list: `Req(HttpMethod.Post, "/api/v1/sign/abcd1234/sign/" + new string('a', 64) + "/signature?method=draw", null)`.

`scripts/check-telemetry-pii.mjs:73`: SERVER_PROPS. Append 'documentId' and 'method'.

## 4. Escalations

```
DECISION: Which closed Problem+JSON code does the sign POST answer when the signer's state is no longer active (voided, not their turn, declined)?
CONTEXT: EC-031-5 and US-031-04 require a 409 that makes the client re-fetch, but TA-4.1.3 has no fitting 409 code and the code list is closed. The spec names only SIGNATURE_TOO_LARGE.
OPTIONS:
  A) New code SIGN_STATE_CHANGED (409, "Sign state changed") — one exact meaning; closed set grows by one with a pin test.
  B) Reuse an existing 409 (e.g. IDEMPOTENCY_CONFLICT) — no new code, but wrong meaning and misleading for clients and dashboards.
RECOMMEND: A — a dedicated code keeps the closed list meaningful; the plan is written for A and needs three one-line edits if B is chosen.
BLOCKS: none (plan proceeds with A, tagged for owner confirmation)
```

```
DECISION: How does the anonymous signer page get the PDF pages to render (FR-031-1)?
CONTEXT: The documents container has no SAS mint and no TA-3.6 row; the signer has no session. Rendering needs pdfjs-dist (ADR-021 per D-40) plus a byte source.
OPTIONS:
  A) The signer GET returns a short read SAS (inline) on source.pdf, using the existing 30-min RecipientTtl; needs a documents SAS mint and blob CORS GET — fastest render, a SAS-TTL security choice.
  B) A new token-gated API route streams source.pdf — no SAS, no blob CORS; costs API bandwidth per view.
RECOMMEND: A — it matches the transfer and album read pattern; confirm the TTL as a security-shaped choice.
BLOCKS: the FR-031-1 page-render slice (follow-up task); not this plan
```

```
DECISION: Where does the 1 MB signature image cap (EC-031-3) live?
CONTEXT: Golden rule 2 forbids literal limits, but the signer is anonymous with no plan context, and the spec fixes the value at 1 MB for everyone.
OPTIONS:
  A) Domain constant Signature.MaxImageBytes = 1048576 plus a Part 2 row SIGNATURE_MAX_BYTES — same as COLLECTION_MAX_ENTRIES and ORG_NAME_MAX_LENGTH.
  B) A Limits Registry key resolved through the document owner's plan — plan-tunable, but needs a seed row, a schema touch and an owner lookup on an anonymous route.
RECOMMEND: A — the value is a spec constant, not a plan limit.
BLOCKS: none (plan proceeds with A)
```

## 5. Open Questions / Risks

- **O1 (EC-031-2).** The spec says Type still works without a canvas, but the story says Type renders to PNG through a canvas. Without a canvas, only Upload can produce an image. The plan offers Upload only and shows a note. React 18 browsers all have a canvas element; the case is a blocked 2d context, for example privacy hardening. The owner may want to reword the EC.
- **O2.** The spec DDL puts `DeclineReason` on `Signature`, but `SigBlobRefId` is NOT NULL, so a decline row has no blob. Leave it to T-031-03 (store the reason on DocumentRecipient, or make SigBlobRefId nullable). That decision is not taken here.
- **O3 (FR-031-7).** The optional "Your name" field is not in scope. The audit actor is the recipient address (`src/wa.domain/AuditEntry.cs:89-94`).
- **R1.** The transaction holds the Document and Recipient row locks during one blob upload of at most 1 MB. This is acceptable for sequential signers; note it for F-SGN-004 load.
- **R2.** Uploaded JPEG and WebP bytes sit at a `.png` path with the correct Content-Type. PDFsharp burn-in (F-SGN-004) may not read WebP. That task must transcode or reject it.
- **R3.** A failed commit after the blob write leaves an orphan blob at a deterministic path. The next successful sign overwrites it. No sweeper is added.
- **Close-out (orchestrator, docs only):** update the counts in `docs/REPO-FACTS.md` (ProblemCodes and TelemetryEvents) and the TA-3.2, TA-3.5, TA-4.1.3, TA-4.2 and TA-10.2 docs lines. Log D1 and D3 in Part 3 of `docs/Open-Decisions-and-Constants.md` once they are confirmed.
