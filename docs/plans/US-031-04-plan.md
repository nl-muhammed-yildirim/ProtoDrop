# US-031-04 plan — Know whose turn it is (task T-031-04, issue #476)

Feature F-SGN-002 Sign, story US-031-04 (parent #475), milestone Phase2-Collect-Sign-Albums.
Note: `docs/plans/T-031-04-plan.md` belongs to an unrelated Phase 1 task; this plan is filed under the story id.

## 1. Goal

Deliver the signer's state read and its state screens. A signer who opens `/sign/{linkId}/sign/{token}` sees exactly one of five states: your turn, not your turn yet (with the earlier signer's name), already signed (with the date), declined, or voided (with the sender's name).
**Exit check:** filtered `DocumentEndpointTests` prove the four integration facts in step 5. The web gate is green. A manual pass shows each screen with `Ref: {linkId}`.

Owner decision D-40 (2026-12-22, issue #476) applies: signers go one after another. A signer link works while that signature is pending, until it is used to sign or decline, or the document is voided. It has no expiry in days.

## 2. Design & Decisions

**D1 — Validity comes from state only (D-40, FR-031-4, TA-9.4).** The token is the existing stateless HMAC `SignerLinkToken` (T-030-01). Use `SignerLinkTokens.Read` (`src/wa.application/UseCases/Documents/SignerLinkTokens.cs:17`). It returns the recipient id, or null for a forged or malformed token. Do not add a schema, an expiry or a "used" column. "Used" means the recipient status is no longer Pending. No escalation is needed: no package, no schema change, no limit change and no new env var. The token reuses the `Wa:Jwt:Secret` bytes, the same as `src/wa.workers/WorkerServices.cs:284`.

**D2 — The state rule is a pure domain function (TA-2.x onion; DocumentSigningChain precedent).** Add the enum `SignerPageState { Active, Waiting, Signed, Declined, Voided }` and the static `SignerPageStates.Resolve(byte documentStatus, IReadOnlyList<DocumentRecipient> recipients, Guid recipientId)`. It returns `SignerPageState?`. It builds on `DocumentSigningChain.Turns` (`src/wa.domain/DocumentSigningChain.cs`). Precedence:
1. The recipient id is not in the list: null (shown as 404).
2. The document is `DocumentStatus.Draft`: null. A draft has no sent link.
3. The document is `DocumentStatus.Voided`: Voided. Void wins over every turn (EC-031-5 read side).
4. Otherwise map the recipient's `SignerTurn`: Signed→Signed, Declined→Declined, Stopped→Declined (an earlier signer declined, so the chain stopped), Waiting→Waiting, Active→Active.

Turn is per recipient row, not per address (EC-030-3). The same email listed twice gets two states.

**D3 — One query and handler per use case (TA-0.2 rule 8).** The query is `GetSignerStateQuery(string? LinkId, string? Token, string? ClientIp, string? UserAgent) : IRequest<SignerStateResult?>`. The handler:
1. Check `LinkId.IsWellFormed` (`src/wa.domain/ValueObjects/LinkId.cs:32`). Not well formed returns null.
2. Call `_tokens.Read(token)`. Null returns null.
3. Call `IDocumentStore.FindByLinkIdAsync`. Null returns null.
4. Call `SignerPageStates.Resolve`. Null returns null.
5. Call `DocumentAuditRecorder.RecordViewAsync(documentId, recipient, clientIp, userAgent, ct)` for every resolved state. The T-032-01 contract says the signer page GET records the view. The 24 h dedup lives inside the recorder (AC-032-1/5).
6. Emit `WaTelemetryReporter.SignStateViewed(state)`.
7. Build the result.

The result is `SignerStateResult(Guid DocumentId, string LinkId, string Title, SignerPageState State, string? WaitingFor, string? SenderName, DateTime? SignedAtUtc)`:
- `WaitingFor` is set only for Waiting. It is the local part of the address of `DocumentSigningChain.Current(recipients)`. FR-031-7 derives the signer name from the email local part.
- `SenderName` is set only for Voided. It comes from `IDocumentSignerEmailStore.GetAsync(documentId)`: `OwnerDisplayName.Trim()`, or the `OwnerEmail` local part when the name is blank. This is the same rule as `SendDocumentSignerEmailHandler` at about line 150. Reuse the port; do not add a new store method.
- `SignedAtUtc` is set only for Signed. It is the recipient's `SignedAtUtc`.

There is no plan gate in the handler. The signer is a guest, and the owner's plan was checked at send. The route keeps the global `FeatureGates.Sign` flag, as every document route does.

**D4 — The route is anonymous and the token is the permission (TA-4.2, ContributePage precedent).** Add `GET /api/v1/sign/{linkId}/sign/{token}` in `src/wa.api/Endpoints/DocumentEndpoints.cs`, with `.RequireFeature(FeatureGates.Sign)` and no session check.
- 200 body: `{ state, linkId, title, waitingFor, senderName, signedAt }`. `state` is the wire name: `active|waiting|signed|declined|voided`.
- A null result answers 404 `NOT_FOUND` (closed `ProblemCodes`, TA-4.1.3). This covers a bad token, an unknown link, a foreign recipient and a draft. One answer for all of them avoids an oracle.
- Client IP and UA follow the precedent at `src/wa.api/Endpoints/PublicTransferEndpoints.cs:101-102`.
- The request log keeps only the route template (`src/wa.api/Middleware/LogRoute.cs`), so the raw token is never logged (TA-9.4).
- The route never returns signer emails. The only identity it returns is the `waitingFor` local part that the spec requires.

**D5 — Telemetry (TA-10.2 closed set).** The spec's telemetry note names the event sign_state_viewed with property `{ state }`. Add `TelemetryEvents.SignStateViewed` and the reporter method `SignStateViewed(SignerPageState state)` with template "sign_state_viewed {state}". It passes `SignerPageStates.WireName(state)`. The method takes an enum, not a string, so the string-parameter closed list in `WaTelemetryReporterTests` stays unchanged. Add `state` to SERVER_PROPS in `scripts/check-telemetry-pii.mjs:73`. The TA-10.2 and REPO-FACTS doc lines are updated at close-out, not by the Coder.

**D6 — Web: one guest page, 4.6-style state screens (UI-Reference 4.6; ErrorScreen layout).**
- `matchSignerPath` returns `{ linkId, token }` for `/^\/sign\/([0-9a-hjkmnpqrstvwxyz]{8})\/sign\/([A-Za-z0-9_-]{64})$/`. It must not overlap TRACKING_PATH_RE.
- `loadSignerState` follows the `loadDocumentTracking` pattern. 404 maps to linkChanged and any other non-OK status maps to error.
- `SignerPage` reuses the `es`, `es-card`, `es-icon`, `es-heading`, `es-sub` and `es-ref` classes from `src/wa.web/src/features/errors/errorMap.css`. It adds no new CSS and no new tokens.
- Each screen shows an icon, one sentence and `Ref: {linkId}` (the error.ref.label key).
- The Waiting screen adds the "you'll be notified" note and keeps the same URL.
- The Active screen shows the title and the "your turn" sentence only. The pad and the PDF belong to US-031-01.
- The page exposes a reload through an attempt counter (the ContributePage pattern). US-031-01 calls it after a 409.
- It is a guest route in `App.tsx`, placed next to the contribute branch. It has its own title key, app.title.sign.

**AC/EC coverage and split (recorded, not silently dropped):**

| ID | Here | Elsewhere |
|---|---|---|
| AC-031-3 not-your-turn screen with the previous signer | domain + handler + integration + page | — |
| EC-031-1 reused URL shows "Already signed" | repeated GET on a Signed recipient gives `signed` twice | the idempotent POST belongs to US-031-01 |
| EC-031-5 voided between load and sign | GET on a Voided document gives the voided screen; the page reload hook exists | the POST 409 belongs to US-031-01; the void write belongs to T-030-04 |
| AC-031-4 one Signature row | — | US-031-01 (#470) |
| Declined screen | read side here | the decline write belongs to T-031-03 (#474) |
| "document visible read-only" while waiting | — | US-031-01 (PDF view needs SAS/CSP choices) |

Tests seed Signed, Declined and Voided rows directly through `WaDbContext`, because the write paths are not built yet.

## 3. Implementation Plan

1. **Domain.**
   - Create `src/wa.domain/SignerPageState.cs`. The `Signed` member needs the CA1720 `SuppressMessage` copied from `src/wa.domain/SignerTurn.cs`.
   - Create `src/wa.domain/SignerPageStates.cs` with `Resolve` and `WireName`. `WireName` throws `ArgumentOutOfRangeException` for unknown values, like `DocumentSigningChain.WireName`.
   - Tests: create `tests/wa.domain.unit/Documents/SignerPageStatesTests.cs` with the `R(order, status, address)` helper style from `DocumentSigningChainTests`. Cover:
     - the first pending signer gives Active and the second gives Waiting;
     - the first signed gives Signed for the first and Active for the second;
     - the first declined gives Declined for the first and Declined (Stopped) for the second;
     - Voided beats Signed, Active and Waiting;
     - Draft gives null;
     - an unknown recipient id gives null;
     - one address on two rows gives two states;
     - the wire names.
   - Verify: dotnet test tests/wa.domain.unit filtered to FullyQualifiedName~SignerPageStates.
2. **Telemetry.**
   - Add `SignStateViewed = "sign_state_viewed"` after `DocumentSent` in `src/wa.domain/Telemetry/TelemetryEvents.cs:85`, and append it to the `Events` array (:110).
   - Add the reporter method in `src/wa.application/Telemetry/WaTelemetryReporter.cs` after `AlbumDownload` (:105-106).
   - Update the pins: `TelemetryEventsTests` (expected set +1, 37→38 in the comments and method name, 44→45) and `WaTelemetryReporterTests.cs:114` (44→45).
   - Add a reporter fact to `WaTelemetryReporterTests`: the rendered text is "sign_state_viewed waiting" and Args is `["waiting"]`.
   - Add `state` to SERVER_PROPS.
   - Verify:
     - dotnet test tests/wa.domain.unit filtered to FullyQualifiedName~TelemetryEvents
     - dotnet test tests/wa.application.unit filtered to FullyQualifiedName~WaTelemetryReporter
     - `node scripts/check-telemetry-pii.mjs && node scripts/check-telemetry-pii.mjs selftest`
3. **Application.**
   - Create `GetSignerStateQuery.cs` (query and result records) and `GetSignerStateHandler.cs` in src/wa.application/UseCases/Documents/. The handler is a sealed class with ctor `(IDocumentStore, IDocumentSignerEmailStore, SignerLinkTokens, DocumentAuditRecorder, WaTelemetryReporter)`.
   - Tests: create `tests/wa.application.unit/Documents/GetSignerStateHandlerTests.cs`.
     - Use `StubDocumentStore.Found` and `StubDocumentAuditStore` from `DocumentStubs.cs`.
     - Add a new `StubDocumentSignerEmailStore` to `DocumentStubs.cs`. It holds a settable `Context` and a `Calls` counter.
     - Build tokens with `new SignerLinkTokens(Encoding.UTF8.GetBytes("k"))`.
     - Use `ManualTimeProvider` and `RecordingLogger` for the recorder and reporter.
   - Facts:
     - a malformed linkId, a forged token, a missing document, a foreign recipient and a draft each return null with no view recorded;
     - the second signer gets Waiting with `WaitingFor == "first"`;
     - Voided gets `SenderName == "Doc User"`, and falls back to the email local part when the display name is blank;
     - Signed carries `SignedAtUtc`;
     - Active has null WaitingFor, SenderName and SignedAtUtc, and does not call the email store;
     - a view is recorded with the recipient and the IP;
     - the telemetry line renders "sign_state_viewed active".
   - Verify: dotnet test tests/wa.application.unit filtered to FullyQualifiedName~GetSignerState.
4. **API.**
   - In `src/wa.api/ApiServices.cs` after :73, register:
     - `SignerLinkTokens` (Wa:Jwt:Secret bytes, the ContributorLinkTokens line pattern);
     - `IDocumentSignerEmailStore` → `wa.infrastructure.Persistence.DocumentSignerEmailStore(IDbContextFactory<WaDbContext>)`.
   - Map the GET in `src/wa.api/Endpoints/DocumentEndpoints.cs` after the tracking route (:99).
   - Verify: dotnet build src/wa.slnx -warnaserror, then dotnet format src/wa.slnx in verify mode (no changes expected).
5. **Integration** (`tests/wa.api.integration/DocumentEndpointTests.cs`).
   - Build tokens with `SignerLinkToken.Create(recipientId, Encoding.UTF8.GetBytes(TestSecret))`. Send requests without a user id.
   - Add facts:
     - (a) Signer 2 opens before signer 1 signs: 200, `state=waiting`, `waitingFor=first`, `title="NDA 2026"`. Signer 1 gets `state=active` (AC-031-3).
     - (b) Seed recipient 1 as Signed with SignedAtUtc and GET twice: both give `signed` with the same `signedAt` (EC-031-1).
     - (c) Seed the document as Voided: `voided` with `senderName="Doc User"` (EC-031-5 read side).
     - (d) A token for a random Guid, a token from a wrong key and a non-64-char token each answer 404 `NOT_FOUND`.
     - (e) A signer GET writes one Viewed audit row tied to that recipient.
   - Add `Req(HttpMethod.Get, "/api/v1/sign/abcd1234/sign/" + new string('a', 64))` to `GateOff_AllRoutes_Answer404_FeatureDisabled` (:255-267).
   - `DocumentAndAuditRoutes_HaveNoUpdateOrDeleteVerb` needs no change (GET).
   - Verify (Docker running): dotnet test tests/wa.api.integration filtered to FullyQualifiedName~DocumentEndpointTests. Do NOT run the full integration suite.
6. **Web route and client.**
   - Add `matchSignerPath` to `src/wa.web/src/features/documents/documentsRoute.ts`, and update its header comment.
   - Add the `SignerState` type, the `SignerStateOutcome` type and `loadSignerState` to `src/wa.web/src/features/documents/documents.ts`. The fetch is `${API_BASE}/sign/${linkId}/sign/${token}` with `credentials: 'include'` and the traceparent header.
   - Tests in `documentsRoute.test.ts`:
     - accept a valid 64-char token;
     - reject a 63-char token, an uppercase linkId and a trailing slash;
     - `matchDocumentTrackingPath` still rejects the signer path.
   - Verify: `npm run test:run -- documentsRoute` in src/wa.web.
7. **Web page.**
   - Create `src/wa.web/src/features/documents/SignerPage.tsx` with props `{ linkId, token }`.
   - Phases: loading, then a state screen, linkChanged or error. Error offers a Try again button that bumps the attempt counter.
   - Focus the heading after load (a ContributePage focus ref).
   - Dates use `formatDate` from `src/wa.web/src/core/i18n/format.ts`.
   - Each screen renders `<p className="es-ref">{t('error.ref.label')} {linkId}</p>`.
   - Test: create `SignerPage.test.tsx` (the `DocumentTrackingPage.test.tsx` pattern: jsdom, `createRoot`, `act`, `vi.stubGlobal('fetch')`). Cover:
     - one test per state with the exact rendered sentence;
     - the waiting screen shows the name and the note;
     - 404 gives the link-changed screen;
     - 500, then Try again, then 200 gives the active screen;
     - every screen shows `Ref: abcd2345`.
8. **Wire-up, titles and i18n.**
   - In `App.tsx`:
     - import `matchSignerPath`;
     - add a lazy `SignerPage`;
     - add `const signer = matchSignerPath(pathname)`;
     - add a guest branch before the `documentTrackingLinkId` branch: `<Suspense fallback={null}><SignerPage key={signer.token} linkId={signer.linkId} token={signer.token} /></Suspense>`.
   - In `routeTitle.ts`, add app.title.sign to ROUTE_TITLE_KEYS and return it for `matchSignerPath(pathname) !== null` before the tracking line (:72).
   - Add two `routeTitle.test.ts` rows: the signer path gives app.title.sign for both signed-in and signed-out.
   - Add the keys below to all 8 locales in src/wa.web/src/core/i18n/locales/. Use real translations. Keep the {{placeholders}} identical. Use no "!" and no value equal to English. Use plain `'` for apostrophes, as en.json does today.
   - Final gate in src/wa.web:
     - `npm run lint && npm run test:run && npm run build`
     - `node ../../scripts/check-theme-tokens.mjs`
     - `node ../../scripts/check-contrast.mjs`
     - `node ../../scripts/check-telemetry-pii.mjs`

**i18n keys (en values; translate for de, es, fr, it, nl, pt and tr):**

| Key | en |
|---|---|
| app.title.sign | Sign a document |
| documents.sign.loading | Loading document… |
| documents.sign.yourTurn | It's your turn to sign {{title}}. |
| documents.sign.waiting | It's not your turn yet — {{name}} signs first. |
| documents.sign.waitingNote | You'll be notified when it's your time. |
| documents.sign.signed | You've already signed {{title}}. |
| documents.sign.signedOn | Signed on {{date}} |
| documents.sign.declined | This signature was declined. |
| documents.sign.voided | This document was voided. |
| documents.sign.sentBy | Sent by {{name}} |
| documents.sign.linkChanged | This signing link isn't valid any more. |

The `waiting` value is the AC-031-3 sentence verbatim; keep it exactly as written.

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `src/wa.domain/SignerPageState.cs` | CREATE | Enum Active, Waiting, Signed (CA1720 suppress), Declined, Voided |
| `src/wa.domain/SignerPageStates.cs` | CREATE | `Resolve(byte, IReadOnlyList<DocumentRecipient>, Guid) → SignerPageState?` (D2) + `WireName` |
| `src/wa.domain/Telemetry/TelemetryEvents.cs` | MODIFY | Add `SignStateViewed` const + append to `Events` |
| `src/wa.application/Telemetry/WaTelemetryReporter.cs` | MODIFY | Add `SignStateViewed(SignerPageState state)` |
| `src/wa.application/UseCases/Documents/GetSignerStateQuery.cs` | CREATE | Query + `SignerStateResult` records (D3) |
| `src/wa.application/UseCases/Documents/GetSignerStateHandler.cs` | CREATE | Handler flow (D3) |
| `src/wa.api/ApiServices.cs` | MODIFY | Register `SignerLinkTokens` + `IDocumentSignerEmailStore` |
| `src/wa.api/Endpoints/DocumentEndpoints.cs` | MODIFY | Map anonymous GET `/api/v1/sign/{linkId}/sign/{token}` (D4) |
| `scripts/check-telemetry-pii.mjs` | MODIFY | Add `'state'` to SERVER_PROPS (path outside src/tests; listed for completeness) |
| `src/wa.web/src/features/documents/documentsRoute.ts` | MODIFY | `matchSignerPath` + header comment |
| `src/wa.web/src/features/documents/documents.ts` | MODIFY | `SignerState`, `SignerStateOutcome`, `loadSignerState` |
| `src/wa.web/src/features/documents/SignerPage.tsx` | CREATE | Guest state page (D6) |
| `src/wa.web/src/features/documents/SignerPage.test.tsx` | CREATE | Page tests (step 7) |
| `src/wa.web/src/App.tsx` | MODIFY | Lazy import, matcher, guest branch |
| `src/wa.web/src/routeTitle.ts` | MODIFY | Add the app.title.sign key and its matcher line |
| `src/wa.web/src/routeTitle.test.ts` | MODIFY | Two matrix rows |
| `src/wa.web/src/features/documents/documentsRoute.test.ts` | MODIFY | Signer-path cases |
| `src/wa.web/src/core/i18n/locales/en.json` | MODIFY | 11 keys (table above) |
| `src/wa.web/src/core/i18n/locales/de.json` | MODIFY | same keys, translated |
| `src/wa.web/src/core/i18n/locales/es.json` | MODIFY | same keys, translated |
| `src/wa.web/src/core/i18n/locales/fr.json` | MODIFY | same keys, translated |
| `src/wa.web/src/core/i18n/locales/it.json` | MODIFY | same keys, translated |
| `src/wa.web/src/core/i18n/locales/nl.json` | MODIFY | same keys, translated |
| `src/wa.web/src/core/i18n/locales/pt.json` | MODIFY | same keys, translated |
| `src/wa.web/src/core/i18n/locales/tr.json` | MODIFY | same keys, translated |
| `tests/wa.domain.unit/Documents/SignerPageStatesTests.cs` | CREATE | Step 1 facts |
| `tests/wa.domain.unit/Telemetry/TelemetryEventsTests.cs` | MODIFY | Expected set +1; 38 events; 45 total |
| `tests/wa.application.unit/Telemetry/WaTelemetryReporterTests.cs` | MODIFY | 44→45 at :114; new SignStateViewed fact |
| `tests/wa.application.unit/Documents/DocumentStubs.cs` | MODIFY | Add `StubDocumentSignerEmailStore` |
| `tests/wa.application.unit/Documents/GetSignerStateHandlerTests.cs` | CREATE | Step 3 facts |
| `tests/wa.api.integration/DocumentEndpointTests.cs` | MODIFY | Facts (a)–(e) + gate-off list entry |

**`src/wa.api/Endpoints/DocumentEndpoints.cs`.** The tracking route at :73-99 is the template. The new route has no `SessionUserIdKey` check. It wraps the call in the same `Guard(...)`, throws `BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound))` on null, and ends with `.RequireFeature(FeatureGates.Sign)`:

```csharp
        endpoints.MapGet("/api/v1/sign/{linkId}", async (string linkId, HttpContext ctx, ISender sender, CancellationToken ct) =>
        {
            if (ctx.Items[SessionMiddleware.SessionUserIdKey] is not Guid userId) return Unauthenticated();
            return await Guard(async () =>
            {
                var r = await sender.Send(new GetDocumentTrackingQuery(userId, linkId), ct)
                    ?? throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound));
                return Results.Json(new
                {
                    id = r.Id.ToString("n"),
                    ...
                    signedAt = s.SignedAtUtc is { } at ? EndpointFormatting.AsUtc(at) : (DateTime?)null
                    ...
                }, statusCode: 200);
            });
        }).RequireFeature(FeatureGates.Sign);
```

Body for the new route: `state = SignerPageStates.WireName(r.State), linkId = r.LinkId, title = r.Title, waitingFor = r.WaitingFor, senderName = r.SenderName, signedAt = r.SignedAtUtc is { } at ? EndpointFormatting.AsUtc(at) : (DateTime?)null`. For IP and UA use `ctx.Connection.RemoteIpAddress?.ToString()` and `ctx.Request.Headers.UserAgent.ToString()`.

**`src/wa.api/ApiServices.cs` (:70-76).** Insert after the `DocumentAuditRecorder` line:

```csharp
        services.AddSingleton<wa.application.UseCases.Documents.IDocumentStore>(sp => new wa.infrastructure.Persistence.DocumentStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        // US-032-01 (F-SGN-003): audit trail port + the view recorder the signer page read calls.
        services.AddSingleton<wa.application.UseCases.Documents.IDocumentAuditStore>(...);
        services.AddSingleton(sp => new wa.application.UseCases.Documents.DocumentAuditRecorder(...));
        // US-036-01: contributor link tokens — the same Wa:Jwt:Secret bytes as the unlock tokens.
```

New lines (mirror `src/wa.workers/WorkerServices.cs:284-285`):

```csharp
        // US-031-04: signer link tokens (same Wa:Jwt:Secret bytes as the worker that mints them) + the owner-name port for the voided screen.
        services.AddSingleton(_ => new wa.application.UseCases.Documents.SignerLinkTokens(System.Text.Encoding.UTF8.GetBytes(configuration["Wa:Jwt:Secret"]!)));
        services.AddSingleton<wa.application.UseCases.Documents.IDocumentSignerEmailStore>(sp => new wa.infrastructure.Persistence.DocumentSignerEmailStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
```

The worker and the API must share the key, or every link answers 404. Integration fact (a) proves it, because the test mints with `TestSecret`.

**`src/wa.domain/Telemetry/TelemetryEvents.cs` (:84-85, :110).**

```csharp
    /// <summary>Event <c>document_sent</c> (US-030-01, F-SGN-001): an owner sent a document for signature; server-only, carries no properties.</summary>
    public const string DocumentSent = "document_sent";
    ...
        AdImpression, ..., AlbumDownload, DocumentSent
```

Add `SignStateViewed` with the doc comment "(US-031-04, F-SGN-002): a signer opened their link; server-emitted with the resolved state only", and append it to the array.

**`src/wa.application/Telemetry/WaTelemetryReporter.cs` (:102-106).**

```csharp
    public void AlbumDownload(Guid albumId, string platform) =>
        _logger.LogInformation("album_download {albumId} {platform}", albumId.ToString("n"), platform);
```

The new method: `public void SignStateViewed(SignerPageState state) => _logger.LogInformation("sign_state_viewed {state}", SignerPageStates.WireName(state));`. It needs `using wa.domain;`.

**`tests/wa.domain.unit/Telemetry/TelemetryEventsTests.cs` (:15-40).** The expected list ends `"album_download", "document_sent",`. Add "sign_state_viewed". Change the comments "exactly these 37" and "37 events" to 38. Rename `ConstMembers_AreExactlyThirtySevenEventsPlusSevenMetrics` to `...ThirtyEight...`. Change `Assert.Equal(44, fields.Count)` to 45.

**`tests/wa.application.unit/Telemetry/WaTelemetryReporterTests.cs` (:114).** `Assert.Equal(44, TelemetryEvents.AllNames().Count); // ... (37 events + 7 metrics)` becomes 45 with the comment "(38 events + 7 metrics)". The string-param closed list at about :213 stays unchanged, because the new parameter is an enum.

**`scripts/check-telemetry-pii.mjs` (:73).**

```js
const SERVER_PROPS = new Set(['bytes', 'durationMs', 'retries', 'sizeBytes', 'seconds', 'count', 'linkId', 'albumId', 'isVideo', 'isMobile', 'platform'])
```

Append `'state'`.

**`tests/wa.api.integration/DocumentEndpointTests.cs` (:255-267).** Append the signer route to the `GateOff_AllRoutes_Answer404_FeatureDisabled` request array:

```csharp
            Req(HttpMethod.Get, "/api/v1/sign/abcd1234", _proUserId)
```

Reuse `CreateDocumentAsync()`; it returns (LinkId, Doc, Recipients) for first@ and second@example.com, title "NDA 2026", owner DisplayName "Doc User". Seed states through the factory's `WaDbContext`.

**`tests/wa.application.unit/Documents/DocumentStubs.cs`.** Add `internal sealed class StubDocumentSignerEmailStore : IDocumentSignerEmailStore` with `public DocumentSignerEmailContext? Context { get; set; }` and `public int Calls { get; private set; }`. `GetAsync` increments `Calls` and returns `Context`. The other stubs in this file (`StubDocumentStore.Found`, `StubDocumentAuditStore.ViewCalls`/`ViewAnswer`) are reused as they are. Two other implementers of the port exist; their signatures do not change and they need no edit: `SendDocumentSignerEmailHandlerTests.cs:226` and `tests/wa.workers.unit/Email/EmailTriggersTests.cs:265`.

**`src/wa.web/src/features/documents/documentsRoute.ts`.** Header comment (:1-4): "The signer's own page ... is a later task and must not match here." Change it to name `matchSignerPath`. Add the matcher below `matchDocumentTrackingPath`. Return `{ linkId, token } | null`, the `matchContributePath` shape.

**`src/wa.web/src/features/documents/documents.ts` (:131-140).** Copy `loadDocumentTracking`:

```ts
export async function loadDocumentTracking(linkId: string): Promise<DocumentTrackingOutcome> {
  try {
    const res = await fetch(`${API_BASE}/sign/${linkId}`, { credentials: 'include', headers: { traceparent: getTraceParent() } })
    if (res.status === 404) return { kind: 'notFound' }
    if (!res.ok) return { kind: 'error' }
    return { kind: 'found', document: (await res.json()) as DocumentTracking }
  } catch {
    return { kind: 'error' }
  }
}
```

The new types:
- `SignerState = { state: 'active'|'waiting'|'signed'|'declined'|'voided'; linkId: string; title: string; waitingFor: string | null; senderName: string | null; signedAt: string | null }`
- `SignerStateOutcome = { kind: 'found'; signer: SignerState } | { kind: 'linkChanged' } | { kind: 'error' }`

**`src/wa.web/src/App.tsx`.**
- The imports are at :36-39, and line :39 imports from documentsRoute.
- Add `const SignerPage = lazy(() => import('./features/documents/SignerPage'))` beside :58.
- Add the matcher beside :136.
- Add the render branch immediately before `) : documentTrackingLinkId !== null ? (` at about :295.
- Leave `handleSignedIn` (:187) unchanged. The signer page never shows the sign-in card.

**`src/wa.web/src/routeTitle.ts`.** Add the new key after 'app.title.documentTracking' (:40). Add `if (matchSignerPath(pathname) !== null) return 'app.title.sign'` before :72, and extend the import at :13. The en value must stay distinct from every other title (routeTitle.test.ts:107).

**`src/wa.web/src/routeTitle.test.ts`.** Add these after the `/sign/abcd2345` rows (about :57):

```ts
  [`/sign/abcd2345/sign/${'a'.repeat(64)}`, '', false, 'app.title.sign'],
  [`/sign/abcd2345/sign/${'a'.repeat(64)}`, '', true, 'app.title.sign'],
```

**Locale files.** Append the 11 keys at the end of each file, after the last documents.activity.anonymous line. Add a comma to the line before them. Put app.title.sign there as well; the key order does not matter.

## 4. Open Questions / Risks

1. **D-40 is not yet in `docs/Open-Decisions-and-Constants.md` on develop.** It exists only in issue #476 and on branch docs/W-52-26-batch-4. Close-out must log it in Part 3. The design does not depend on any value beyond "no day expiry".
2. **Privacy:** a later signer sees the earlier signer's email local part. FR-031-7 and AC-031-3 mandate this. The full address and the domain are never returned.
3. **Rate limiting:** the TA-9.5 WAF rule covers `/api/v1/public/*` only. `/api/v1/sign/*` has no edge throttle. Brute force is infeasible: the HMAC is 256 bits and the response is a uniform 404. Recommend a follow-up to add the path to the WAF rule. No change in this task.
4. **The GET writes a row:** it records an audit view (the T-032-01 contract, with 24 h dedup). Prefetchers or link scanners can create a Viewed entry. This is accepted per AC-032-1. The tracking page labels a view with no recipient as anonymous, and this view does carry the recipient.
5. **The AC split with US-031-01 (#470), T-031-03 (#474) and T-030-04 (#467)** is recorded in section 2. The reviewer must not fail this task for AC-031-4, the 409 POST or the read-only document view.
6. **Stopped maps to Declined.** When an earlier signer declined, later signers see "This signature was declined." The spec has no separate stopped screen. If the owner wants different copy for later signers, that is a follow-up.
