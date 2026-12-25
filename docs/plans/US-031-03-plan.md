# US-031-03 (T-031-03, issue #474) — Decline when the document isn't right

## Goal

A signer whose turn it is can decline with an optional reason (max 200 chars). The recipient becomes Declined (terminal), a Declined audit entry is written, `document_declined` is reported, no document.signed is published, and the sender's tracking shows the Declined chip plus the reason ("—" when empty). Exit check: the AC-031-5 integration fact and both story ACs pass with unit + targeted integration + web gate green, with the landing bundle unchanged.

Specs: `docs/features/Phase 2-Collect-Sign-Albums/F-SGN-002/US-031-03-decline-document.md`; F-SGN-002 FR-031-6, AC-031-5, endpoint 38 `POST /api/v1/sign/{linkId}/sign/{token}/decline`. Owner D-40 (2026-12-22, issue body): a decline ends the document. The retention start is task #486, out of scope.

## Design & Decisions

1. **Reason column on the recipient row (story Technical notes; TA-3 entities; golden rule 4).** Add `DocumentRecipient.DeclineReason` (`string?`, NVARCHAR(200) NULL) with `public const int DeclineReasonMaxLength = 200` next to the column. This follows the domain-constant-next-to-the-column precedent (ORG_NAME_MAX_LENGTH, COLLECTION_TITLE_MAX, SIGNATURE_MAX_BYTES / D3). The value is in the spec, so no escalation is needed. The F-SGN-002 DDL puts DeclineReason on Signature, but the story overrides that: a decline has no signature row. Migration `AddDocumentRecipientDeclineReason` lives in `wa.infrastructure/Persistence` (TA-2.3).
   - No `DeclinedAtUtc` column. The Declined audit entry's AtUtc is the decline instant (see Open Questions).
   - The column is not `[Pii]`-marked. The name matches no PII-convention keyword (email/mail/name/ip/address), and Transfer.Note (free text) is unmarked too. ErasureScope stays at 22 columns.
2. **Use case (TA-2.2, golden rule 8).** The new pair `DeclineDocumentCommand` / `DeclineDocumentHandler` mirrors `SignDocumentHandler`'s gates:
   - A malformed link or token, an unknown document, or a token not for a recipient of this document returns null (the endpoint maps null to 404 NOT_FOUND).
   - State `Declined` for this recipient means an idempotent 200 with `Created=false`. Nothing is written and no telemetry is sent.
   - Any other non-`Active` state (waiting, signed, voided, completed) throws `SignStateChangedException` (409 SIGN_STATE_CHANGED, D1 2026-12-25). The closed ProblemCodes set is reused and no new code is added (golden rule 5).
   - The reason is trimmed, and blank becomes null. Over `DocumentRecipient.DeclineReasonMaxLength` throws `DocumentValidationException.ForField("reason", …)` (400 VALIDATION).
   - The audit entry comes from `AuditEntry.Declined(document.Id, recipient.Id, recipient.Address, ip, browser, now)`. Use the same IP and browser derivation as `SignDocumentHandler.cs:95-105`.
   - **No event is published.** IEventPublisher is not injected; story: "no document.signed". The chain already stops on Declined: `DocumentSigningChain.IsComplete` requires all Signed, and later signers resolve to Stopped. So the document can never complete, which satisfies D-40 with no DocumentStatus change. DocumentStatus stays `Sending`/`Signed` (no new status: closed set, out of scope).
3. **Persistence (TA-2.3, TA-3 concurrency).** `IDocumentStore.TryDeclineAsync(DeclineAttempt, ct)` returns `DeclineOutcome { Declined, AlreadyDeclined, StateChanged }`. `DocumentStore` runs one transaction:
   - It locks the document row with a no-op `ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, d => d.Status))` where Status is Sending or Signed. 0 rows means StateChanged, after a re-read of the recipient. A concurrent void serializes behind the lock, the same as TrySignAsync.
   - It updates the recipient where `Status == Pending`, setting `Status = Declined` and `DeclineReason`. 0 rows triggers a re-read: Declined gives AlreadyDeclined, anything else StateChanged.
   - It then runs `db.Add(attempt.Audit)`, `SaveChangesAsync` and `CommitAsync`.
   - **Trap:** `tests/wa.domain.unit/Documents/AuditEntryAppendOnlyGuardTests.cs` flags any file that both contains `ExecuteUpdate` and names the audit entry type in code. DocumentStore.cs therefore must keep adding the entry untyped and never write that type name. That applies even in the new record's usage: the `DeclineAttempt` record lives in IDocumentStore.cs.
4. **Endpoint (TA-4.2 endpoint 38, TA-4.1.3).** `POST /api/v1/sign/{linkId}/sign/{token}/decline`:
   - It is anonymous: the token is the permission.
   - The body is `DeclineDocumentRequest(string? Reason)`, bound nullable so an empty body is allowed. The `CreateDocumentDraftRequest?` pattern is at `DocumentEndpoints.cs:14`.
   - It goes through the existing `Guard` with `.RequireFeature(FeatureGates.Sign)`.
   - 200 answers the signer-state body `{state:"declined", linkId, title, waitingFor:null, senderName:null, signedAt:null}`. There is no 201: the decline creates no resource, and the client handles both outcomes the same way.
5. **Tracking (US-030-01).** Append `string? DeclineReason` as the last positional parameter of `DocumentTrackingSigner`. The handler is the only constructor caller. The endpoint adds `declineReason = s.DeclineReason`. Only the authenticated owner sees it, because the tracking route is already owner-gated.
6. **Telemetry (TA-10.2, golden rule 6).** Add `TelemetryEvents.DocumentDeclined = "document_declined"`, appended to `Events`. Add `WaTelemetryReporter.DocumentDeclined(Guid documentId)` with template `"document_declined {documentId}"` and the `n` format.
   - The reason is never logged (TA-9.4).
   - `documentId` is already in SERVER_PROPS (`scripts/check-telemetry-pii.mjs:73`), so that script needs no change. It must still run because a reporter call is added.
   - Pins: 39 events become 40, and 46 total becomes 47.
7. **Web (TA-8, TA-8.4 budget).** Landing is at 309950 of 310000 B gz, so nothing new may reach the eager bundle.
   - All new UI lives in the already-lazy `SignerPage` / `DocumentTrackingPage` chunks (`App.tsx:57-59`).
   - New strings go in a lazy `declineStrings.ts` bundle (the `signPadStrings.ts` addResourceBundle pattern, 8 locales) with a quality test.
   - Reused eager pieces cost zero bytes: `ConfirmDialog` (already imported by `App.tsx:10`), the counter key `link.ready.noteCounter` ("{{used}} of {{max}} characters", en.json:570), documents.track.signerDeclined (en.json:958) and documents.sign.declined (en.json:969).
   - Ghost button `au-ghost-btn` sits next to Sign. The danger chip is `chip chip-bad` (index.css ~4391-4425), and the reason line uses `cd-tracking-at doc-activity-time` (muted).
   - No index.css change is needed.
   - **Edge case "pad content discarded":** on success, SignerPage sets the declined phase, which unmounts SignaturePad. **"No un-decline":** the declined screen has no action.

## Implementation Plan

1. **Domain.** In `src/wa.domain/DocumentRecipient.cs`, add the const and the property, with XML docs citing US-031-03.
   - Verify: `dotnet test tests/wa.domain.unit`. The PII convention and ErasureScope tests must stay green.
2. **Telemetry.** Add the const and the `Events` entry in `TelemetryEvents.cs`, and the reporter method in `WaTelemetryReporter.cs`.
   - In `TelemetryEventsTests.cs`, add "document_declined" to the expected set. Rename `ConstMembers_AreExactlyThirtyNineEventsPlusSevenMetrics` to `ConstMembers_AreExactlyFortyEventsPlusSevenMetrics` and change 46 to 47.
   - In `WaTelemetryReporterTests.cs`, change 46 to 47 at line 114. Add the fact `DocumentDeclined_LogsDocumentIdOnly`: the template is `document_declined {documentId}`, and no reason or email appears in the state.
   - Verify: `dotnet test tests/wa.domain.unit` and dotnet test tests/wa.application.unit with the test filter FullyQualifiedName~Telemetry.
3. **Store port.** In `IDocumentStore.cs`, add `Task<DeclineOutcome> TryDeclineAsync(DeclineAttempt attempt, CancellationToken ct);`. Add `public sealed record DeclineAttempt(Guid DocumentId, Guid RecipientId, string? Reason, AuditEntry Audit, DateTime NowUtc);` and `public enum DeclineOutcome { Declined, AlreadyDeclined, StateChanged }`.
   - In `tests/wa.application.unit/Documents/DocumentStubs.cs` `StubDocumentStore`, add `public DeclineOutcome NextDecline { get; set; } = DeclineOutcome.Declined;` and `public List<DeclineAttempt> DeclineAttempts { get; } = [];`. TryDeclineAsync records the attempt and returns NextDecline. Without this the build fails with CS0535.
4. **Command + handler.** Create `DeclineDocumentCommand.cs`:
   - `public sealed record DeclineDocumentCommand(string? LinkId, string? Token, string? Reason, string? ClientIp, string? UserAgent) : IRequest<DeclineDocumentResult?>;`
   - `public sealed record DeclineDocumentResult(string LinkId, string Title, bool Created);`
   - Create `DeclineDocumentHandler.cs` per Decision 2. Its constructor takes `IDocumentStore, SignerLinkTokens, WaTelemetryReporter, TimeProvider`, and the gates are copied from `SignDocumentHandler.cs:67-79`.
   - The order is: link/token/found/Resolve gates, then the Declined idempotent return, then the non-Active throw, then the reason validation, then the audit, then TryDeclineAsync. After TryDeclineAsync: StateChanged throws `SignStateChangedException`, AlreadyDeclined returns `Created=false`, and Declined reports telemetry once and returns `Created=true`.
   - Validation runs after the state gates. A repeat decline with a long reason then stays the idempotent 200, and an inactive signer gets 409, not 400.
   - Tests in `tests/wa.application.unit/Documents/DeclineDocumentHandlerTests.cs` use the setup of `SignDocumentHandlerTests` (Tokens, ManualTimeProvider at 2026-12-25 10:00Z, RecordingLogger, `_doc` "abcd2345" Sending, `_first`/`_second`):
     - `ActiveSigner_WithReason_DeclinesWithTrimmedReason_AuditDeclined_TelemetryOnce` (AC1). The attempt Reason is trimmed, the audit Type is Declined, the actor is the first address, AtUtc is Now, and `document_declined` is logged once.
     - `ActiveSigner_BlankReason_StoresNull` (AC2, `""` and `"   "`) and `NullReason_StoresNull`.
     - `ReasonOver200_ThrowsValidation_NothingStored`. Use a 201-char string. Its sibling `Reason200_Accepted` is the boundary.
     - `AlreadyDeclined_Returns_NotCreated_NoStoreCall_NoTelemetry` (EC terminal).
     - `SecondSignerWhileFirstPending_ThrowsSignStateChanged`, `SignedSigner_ThrowsSignStateChanged` and `VoidedDocument_ThrowsSignStateChanged`.
     - `StoreStateChanged_Throws` and `StoreAlreadyDeclined_NotCreated_NoTelemetry`.
     - `BadToken_Null`, `MalformedLink_Null` and `UnknownDocument_Null`.
   - Verify: dotnet test tests/wa.application.unit with the test filter FullyQualifiedName~Documents.
5. **Tracking DTO.** In `GetDocumentTrackingQuery.cs:27`, append `string? DeclineReason`. In `GetDocumentTrackingHandler.cs:37`, pass `r.DeclineReason`.
   - Add a fact to `GetDocumentTrackingHandlerTests.cs`: `DeclinedSigner_CarriesReason`, built from a recipient with Status Declined and DeclineReason "Wrong name". The `R(...)` helper must accept the reason, or set it on the found recipient.
   - Verify: as in step 4.
6. **Infrastructure.**
   - In `DocumentRecipientConfiguration.cs`, add `b.Property(x => x.DeclineReason).HasColumnType($"NVARCHAR({DocumentRecipient.DeclineReasonMaxLength})").IsRequired(false);` after line 25.
   - Implement `DocumentStore.TryDeclineAsync` per Decision 3, plus a private `ReadDeclinedStateAsync`.
   - Run the docs/AGENT.md §5.3 dotnet ef migrations add command (project src/wa.infrastructure, startup project src/wa.api) with the migration name AddDocumentRecipientDeclineReason.
   - **Read the generated Up/Down.** They must contain only AddColumn/DropColumn `DeclineReason` (nvarchar(200), nullable) on the DocumentRecipient table. Strip any unrelated UpdateData/AlterColumn noise (pitfalls.md).
   - Verify: `dotnet build` and `dotnet test tests/wa.domain.unit`. The audit guard test must stay green.
7. **Endpoint.** In `src/wa.api/Endpoints/DocumentEndpoints.cs`:
   - Add `public sealed record DeclineDocumentRequest(string? Reason);` beside the other request records.
   - Map the decline route directly after the signature POST (line ~139), per Decision 4. Pass `ctx.Connection.RemoteIpAddress?.ToString()` and `ctx.Request.Headers.UserAgent.ToString()`.
   - Add `declineReason = s.DeclineReason` after `signedAt` in the tracking projection (line 94).
   - Integration facts in `tests/wa.api.integration/SignDocumentEndpointTests.cs` reuse `StartAsync`, `CreateDocumentAsync`, `Req` and `SignerLinkToken.Create`. Add a local `DeclineAsync(linkId, recipientId, reason?)` helper next to `SignAsync`.
     - `Decline_WithReason_200_RecipientDeclined_AuditDeclined_TrackingShowsReason` (AC-031-5 / AC1). The body state is "declined". The DB recipient has Status Declined and the reason. Exactly one Declined audit row exists. Owner tracking signers[0] has `status` "declined" and `declineReason` set, and signers[1] has `turn` "stopped". No DocumentSigned appears in `_factory!.Publisher.Published`.
     - `Decline_WithoutReason_200_TrackingReasonNull` (AC2). It sends an empty JSON `{}` and a body-less POST.
     - `Decline_ReasonTooLong_400_Validation_NothingChanged`.
     - `Decline_Twice_200_SingleAuditRow` (EC terminal).
     - `Decline_ThenSecondSigner_CannotSign_409_DocumentNotCompleted`.
     - `Decline_ThenSign_409` (no un-decline).
     - `Decline_SecondSignerFirst_409`, `Decline_VoidedDocument_409` and `Decline_BadToken_404`.
   - `DocumentEndpointTests.cs:477` (`Signer_FirstDeclined_BothSignersSeeDeclined`) has no exact-key assertion on tracking signers, so it needs no change.
   - Verify: dotnet test tests/wa.api.integration with the test filter "FullyQualifiedName~SignDocumentEndpointTests|FullyQualifiedName~DocumentEndpointTests". Docker must be running. Do not run the full suite.
8. **Web client.** In `src/wa.web/src/features/documents/documents.ts`:
   - Add `declineReason?: string | null` to `TrackedSigner` (line 42).
   - Add `export const MAX_DECLINE_REASON_LENGTH = 200` with the doc comment "Mirrors `DocumentRecipient.DeclineReasonMaxLength` in wa.domain".
   - Add `export type DeclineOutcome = { kind: 'found'; signer: SignerState } | { kind: 'conflict' } | { kind: 'invalid' } | { kind: 'linkChanged' } | { kind: 'error' }`.
   - Add `declineDocument(linkId, token, reason)`, modelled on `signDocument` (lines 190-207). It POSTs `${API_BASE}/sign/${linkId}/sign/${token}/decline` with headers traceparent plus `'Content-Type': 'application/json'` and the body `JSON.stringify({ reason })`. The mapping is 404 linkChanged, 409 conflict, 400 invalid, other non-ok error, ok found.
   - Tests in documents.test.ts stub fetch and check the URL, method and body, and each status mapping.
9. **Strings.** Create `declineStrings.ts` as DECLINE_STRINGS for en, nl, fr, es, pt, it, de and tr, registered with `addResourceBundle` exactly like `signPadStrings.ts`.
   - Keys: documents.decline.button "Decline", documents.decline.title "Decline this document?", documents.decline.body "The sender will see that you declined. This can't be undone.", documents.decline.reasonLabel "Reason (optional)", documents.decline.confirm "Confirm decline", documents.decline.busy "Declining…", documents.decline.cancel "Cancel", documents.decline.failed "Couldn't decline — try again.", documents.decline.tooLong "Keep the reason to {{max}} characters.", documents.decline.trackReason "Reason: {{reason}}", documents.decline.trackNoReason "Reason: —".
   - Write proper translations, with no "!" and no English copies unless listed in SAME_AS_EN.
   - Create `declineStrings.test.ts` by copying the quality rules of `signPadStrings.test.ts`.
10. **Dialog + pad + page.**
    - Create `DeclineDialog.tsx`, a default export with props `{ onClose(): void; onConfirm(reason: string): Promise<string | null> }`. It renders `ConfirmDialog` with titleId `sg-decline-title` and `confirmClassName="pf-modal-confirm"`, plus `<p className="pf-modal-copy">` holding the body.
      - It has a labelled `<textarea id="sg-decline-reason" className="input" maxLength={MAX_DECLINE_REASON_LENGTH}>` with `aria-describedby` pointing to the counter `<p id="sg-decline-count" className="cc-helper">{i18n.t('link.ready.noteCounter', { used, max })}</p>`.
      - The error shown is whatever key onConfirm resolves to. It imports `./declineStrings`.
    - In `SignaturePad.tsx`, add the optional prop `onDecline?: () => void` to `Props` (lines 45-48). Render `{onDecline && <button type="button" className="au-ghost-btn es-action" disabled={busy} onClick={onDecline}>{i18n.t('documents.decline.button')}</button>}` directly after the submit button (line 208). Import `./declineStrings`.
    - In `SignerPage.tsx`, add `const [declining, setDeclining] = useState(false)`. Add `onDecline(reason)`, which calls `declineDocument`:
      - found: `setDeclining(false); setPhase(outcome)`.
      - linkChanged: setPhase.
      - conflict: `setDeclining(false); setAttempt(n => n + 1)`.
      - invalid: `'documents.decline.tooLong'`.
      - error: `'documents.decline.failed'`.
    - Line 114 passes `onDecline={() => setDeclining(true)}` to SignaturePad and renders `{declining && <DeclineDialog …/>}` alongside it in `action`.
    - Tests:
      - `SignerPage.test.tsx`: `decline: opens dialog, confirms with reason, posts it, shows the declined screen and removes the pad`; `decline: empty reason posts null/empty and shows declined`; `decline: 409 re-reads the state`; `decline: counter shows used of 200`.
      - `DocumentTrackingPage.test.tsx`: `declined signer shows the chip and the reason` and `declined signer without reason shows the dash`.
11. **Tracking UI.** In `DocumentTrackingPage.tsx` line 58, the status span becomes `className={s.status === 'declined' ? 'cd-tracking-status chip chip-bad' : 'cd-tracking-status'}`. After it, add `{s.status === 'declined' && <span className="cd-tracking-at doc-activity-time">{s.declineReason ? i18n.t('documents.decline.trackReason', { reason: s.declineReason }) : i18n.t('documents.decline.trackNoReason')}</span>}`. Import `./declineStrings`.
    - Verify steps 8-11 from src/wa.web: `npm run lint && npm run test:run && npm run build`, then `node ../../scripts/check-bundle-budget.mjs`. The landing must stay ≤ 310000 and unchanged. Then run `node ../../scripts/check-telemetry-pii.mjs && node ../../scripts/check-telemetry-pii.mjs selftest`.
12. **Final gate:** `dotnet test tests/wa.domain.unit`, `dotnet test tests/wa.application.unit` and `dotnet test tests/wa.workers.unit`, plus the step 7 filtered integration run and the step 11 web commands. The theme and contrast checks are not needed because no tokens change. Make one `feat:` commit.

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `src/wa.domain/DocumentRecipient.cs` | MODIFY | `DeclineReasonMaxLength = 200` const + `string? DeclineReason` |
| `src/wa.domain/Telemetry/TelemetryEvents.cs` | MODIFY | `DocumentDeclined` const + Events entry |
| `src/wa.application/Telemetry/WaTelemetryReporter.cs` | MODIFY | `DocumentDeclined(Guid documentId)` |
| `src/wa.application/UseCases/Documents/Interfaces/IDocumentStore.cs` | MODIFY | `TryDeclineAsync`, `DeclineAttempt`, `DeclineOutcome` |
| `src/wa.application/UseCases/Documents/DeclineDocumentCommand.cs` | CREATE | command + result records |
| `src/wa.application/UseCases/Documents/DeclineDocumentHandler.cs` | CREATE | handler (Decision 2) |
| `src/wa.application/UseCases/Documents/GetDocumentTrackingQuery.cs` | MODIFY | `DocumentTrackingSigner` + `DeclineReason` |
| `src/wa.application/UseCases/Documents/GetDocumentTrackingHandler.cs` | MODIFY | pass `r.DeclineReason` |
| `src/wa.infrastructure/Persistence/EntityConfigurations/DocumentRecipientConfiguration.cs` | MODIFY | NVARCHAR(200) NULL column |
| `src/wa.infrastructure/Persistence/DocumentStore.cs` | MODIFY | `TryDeclineAsync` + re-read helper |
| `src/wa.infrastructure/Persistence/Migrations/WaDbContextModelSnapshot.cs` | MODIFY | via `dotnet ef migrations add AddDocumentRecipientDeclineReason`; the generated migration pair is created by the tool |
| `src/wa.api/Endpoints/DocumentEndpoints.cs` | MODIFY | decline route, request record, tracking `declineReason` |
| `src/wa.web/src/features/documents/documents.ts` | MODIFY | `declineReason`, MAX_DECLINE_REASON_LENGTH, `declineDocument` |
| `src/wa.web/src/features/documents/declineStrings.ts` | CREATE | lazy 8-locale bundle |
| `src/wa.web/src/features/documents/declineStrings.test.ts` | CREATE | quality rules |
| `src/wa.web/src/features/documents/DeclineDialog.tsx` | CREATE | ConfirmDialog + textarea + counter |
| `src/wa.web/src/features/documents/SignaturePad.tsx` | MODIFY | optional `onDecline` ghost button |
| `src/wa.web/src/features/documents/SignerPage.tsx` | MODIFY | dialog state + decline flow |
| `src/wa.web/src/features/documents/DocumentTrackingPage.tsx` | MODIFY | chip + reason line |
| `src/wa.web/src/features/documents/documents.test.ts` | MODIFY | `declineDocument` mapping |
| `src/wa.web/src/features/documents/SignerPage.test.tsx` | MODIFY | decline flow tests |
| `src/wa.web/src/features/documents/DocumentTrackingPage.test.tsx` | MODIFY | reason / dash tests |
| `tests/wa.domain.unit/Telemetry/TelemetryEventsTests.cs` | MODIFY | 40 events / 47 total, rename fact |
| `tests/wa.application.unit/Telemetry/WaTelemetryReporterTests.cs` | MODIFY | 47 + DocumentDeclined fact |
| `tests/wa.application.unit/Documents/DocumentStubs.cs` | MODIFY | stub `TryDeclineAsync` |
| `tests/wa.application.unit/Documents/DeclineDocumentHandlerTests.cs` | CREATE | handler facts (step 4) |
| `tests/wa.application.unit/Documents/GetDocumentTrackingHandlerTests.cs` | MODIFY | `DeclinedSigner_CarriesReason` |
| `tests/wa.api.integration/SignDocumentEndpointTests.cs` | MODIFY | decline facts (step 7) |

**Existing code to change (excerpts).**

`DocumentStore.cs:47-108`, the TrySignAsync model and its re-read helper. Copy the transaction, lock and re-read shape. Note the untyped `db.Add(attempt.Audit)`:
```csharp
await using var tx = await db.Database.BeginTransactionAsync(ct);
var documentRows = await db.Set<Document>()
    .Where(d => d.Id == attempt.DocumentId && (d.Status == DocumentStatus.Sending || d.Status == DocumentStatus.Signed))
    .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, DocumentStatus.Signed), ct);
if (documentRows == 0) return await ReadSignedStateAsync(db, attempt.RecipientId, ct);
var recipientRows = await db.Set<DocumentRecipient>()
    .Where(r => r.Id == attempt.RecipientId && r.DocumentId == attempt.DocumentId && r.Status == DocumentRecipientStatus.Pending)
    .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, DocumentRecipientStatus.Signed).SetProperty(r => r.SignedAtUtc, attempt.NowUtc), ct);
...
db.Add(attempt.Audit); // the audit guard (US-032-02) flags ExecuteUpdate in any file that names the entry type, so it is added untyped
await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
```
For decline, the document lock must not change Status. Use `s.SetProperty(d => d.Status, d => d.Status)`.

`DocumentEndpoints.cs:121-139`, the signature POST to mirror. Decline returns `Results.Json(new { state = SignerPageStates.WireName(SignerPageState.Declined), linkId = r.LinkId, title = r.Title, waitingFor = (string?)null, senderName = (string?)null, signedAt = (DateTime?)null })` (200). Its handler takes `(string linkId, string token, DeclineDocumentRequest? body, HttpContext ctx, ISender sender, CancellationToken ct)` and sends `body?.Reason`. Tracking projection `DocumentEndpoints.cs:88-95`:
```csharp
signedAt = s.SignedAtUtc is { } at ? EndpointFormatting.AsUtc(at) : (DateTime?)null
```

`GetDocumentTrackingQuery.cs:27`:
```csharp
public sealed record DocumentTrackingSigner(int Order, string Email, byte Status, DateTime? SignedAtUtc, SignerTurn Turn);
```
`GetDocumentTrackingHandler.cs:37`: `new DocumentTrackingSigner(r.Order, r.Address, r.Status, r.SignedAtUtc, turns[r.Id])`.

`WaTelemetryReporter.cs:117-118` (model):
```csharp
public void SignatureCreated(Guid documentId, byte method) =>
    _logger.LogInformation("signature_created {documentId} {method}", documentId.ToString("n"), SignMethod.WireName(method));
```

`SignerPage.tsx:103-115`:
```tsx
async function onSign(method: SignMethodWire, image: Blob): Promise<string | null> {
  const outcome = await signDocument(linkId, token, method, image)
  switch (outcome.kind) {
    case 'found': setPhase(outcome); return null
    case 'linkChanged': setPhase(outcome); return null
    case 'conflict': setAttempt((n) => n + 1); return null // EC-031-5
    case 'tooLarge': return 'documents.signPad.tooLarge'
    case 'error': return 'documents.signPad.failed'
  }
}
const action = phase.signer.state === 'active' ? <SignaturePad onSign={onSign} /> : undefined
```
State hooks must sit above the early returns of the component (rules-of-hooks).

`SignaturePad.tsx:45-48` (`interface Props { onSign: … }`) and `:206-208`:
```tsx
<button type="submit" className="btn-primary es-action" disabled={!ready || busy}>
  {busy ? i18n.t('documents.signPad.signing') : i18n.t('documents.signPad.sign')}
</button>
```

`DocumentTrackingPage.tsx:55-60`:
```tsx
<li key={s.order} className="cd-tracking-row">
  <span className="cd-tracking-order">{s.order}.</span>{' '}
  <span className="cd-tracking-email">{s.email}</span>{' '}
  <span className="cd-tracking-status">{signerLabel(s)}</span>
  {s.signedAt && <time className="cd-tracking-at doc-activity-time" dateTime={s.signedAt}>…</time>}
</li>
```

`documents.ts:190-207` `signDocument`: copy it for `declineDocument`, as in step 8.

Tests:
- `TelemetryEventsTests.cs:32` `ConstMembers_AreExactlyThirtyNineEventsPlusSevenMetrics` asserts 46 at line 39, and the expected list ends `"signature_created"`.
- `WaTelemetryReporterTests.cs:114` asserts 46, and the SignatureCreated fact at lines 130-140 is the model for the new one.
- `DocumentStubs.cs:36-41` `TrySignAsync` is the model for the stub.
- `GetDocumentTrackingHandlerTests.cs:11-16` holds the `StoreWithDocument` / `R(...)` helpers.

## Open Questions / Risks

1. **Retention start (D-40, #486).** No `DeclinedAtUtc` column is added. #486 can read the Declined audit entry's AtUtc. If #486 wants a column, it adds the column there.
2. **D-40 is not logged** in `Open-Decisions-and-Constants.md` Part 3. Docs close-out:
   - Log D-40.
   - Add a Part 2 row for DECLINE_REASON_MAX_LENGTH = 200 (domain constant).
   - Add the telemetry name `document_declined` to REPO-FACTS.
   - Add the missing endpoint rows 37/38 to the TA-4.2 table.
3. **DeclineReason is free text and not `[Pii]`-marked** (Transfer.Note precedent). If erasure must scrub it, that belongs to EC-032-4 or the erasure feature, not this task.
4. **409 reuse.** The decline route reuses SIGN_STATE_CHANGED for every non-active state (D1). No new ProblemCode is added.
5. **DocumentStatus is unchanged on decline.** The document stays Sending or Signed and never completes. A dedicated "declined" document status would be a closed-set change and needs a decision. It is not assumed here.
6. **Migration noise.** EF may emit unrelated UpdateData. The Coder must hand-check Up/Down (pitfalls.md).
