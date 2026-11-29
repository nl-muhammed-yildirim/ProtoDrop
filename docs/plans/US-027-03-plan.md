# US-027-03 plan — Accept, decline, or complete a submission (F-COL-003, T-044 slice 3)

## 1. Goal

The collection owner sets each entry to **Accepted**, **Declined** or **Done** from ghost row actions on `/collections/{id}`. Done asks for confirmation first and cannot be undone. The server applies the change through new endpoint 31 `PATCH /api/v1/collections/{id}/entries/{entryId}` (`SetEntryStatusCommand`), publishes collection.entry.status_changed `{ collectionId, entryId, from, to }` and emits `collection_status_changed`. The contributor emails are T-046 (F-COL-005), so this task only publishes the event.
**Exit check:** these tests pass:
- `EntryStatusRulesTests` (domain unit)
- `SetEntryStatusHandlerTests` (application unit)
- `CollectionEntryStatusEndpointTests`, the new integration class, run with a FullyQualifiedName~CollectionEntryStatusEndpointTests filter
- `collectionEntries.test.ts` and `CollectionDashboardPage.test.tsx` (vitest)
- the updated closed-set pins (`EnvelopeShapeTests`, `TelemetryEventsTests`, `WaTelemetryReporterTests`, `EmailAudienceClassificationTests`)

The full AGENT.md §4 gate must also pass. The integration project runs this class plus `FullyQualifiedName~Collection`, and the rest must compile.

## 2. Design & Decisions

No DECISION is needed. No ProblemCode, limit, PII field or environment variable is added. The event name and the telemetry name are both defined by the spec (US-027-03 technical notes), so adding them to the closed sets is allowed.

| Item | Resolution | Source |
|---|---|---|
| Endpoint | #31 `PATCH /api/v1/collections/{id}/entries/{entryId}`. Body `{ "status": "accepted" \| "declined" \| "done" }`. 200 response `{ id, status }` (id in `n` form, status as its wire name). It requires a cookie. Without one → 401 `UNAUTHENTICATED`. `.RequireFeature(FeatureGates.Collect)` → 404 `FEATURE_DISABLED` | F-COL-003 technical notes, TA-4.2 extension |
| Transition table | A pure domain function `EntryStatusRules.Decide(from, to)` returns `Apply`, `NoOp` or `Rejected`. **from = Done**: to Done → NoOp, anything else → Rejected (Done is terminal, EC-027-3, US-029-01). **from = to** → NoOp. **Any other pair** → Apply. Received, Accepted and Declined can each move to the other two working states or to Done (US-029-01 "Done is the exit from any working state"; EC-027-3 re-accept after decline) | FR-027-3, EC-027-3, US-029-01 |
| Allowed targets | Only `accepted`, `declined` and `done`, matched exactly and case-sensitively (`EntryStatusRules.TryParseTarget`). `received` is not an owner action, so it is rejected, as are a missing body, an unknown value and wrong case. All of these → 400 `VALIDATION` with field `status` | FR-027-3 (three actions) |
| Changing a Done entry | 400 `VALIDATION` with field `status` and the message "This submission is done; its status can no longer change." The closed list has no generic conflict code: every 409 member is domain-specific (REPO-FACTS §1), and a new code would need escalation. VALIDATION with a field error matches how this class already rejects request values (`CollectionEndpoints.cs:46-50`). The client resyncs on any failure, so it never needs to tell this case apart from others | TA-4.1.3, golden rule 5 |
| Same status sent again | 200 with the current status. **No event, no telemetry**, and `DoneAtUtc` is left alone. This makes PATCH naturally idempotent, so no `Idempotency-Key` is needed (TA-4.1.5 covers the POST finalize routes only) | AC-029-3 spirit (no duplicate notification) |
| Ownership / existence leak | Same rules as #30. The collection must exist and be owned by the session user (`Collection.Id && OwnerAppUserId`), and the entry must belong to that collection (`Id && CollectionId`). A foreign owner, an unknown collection, an unknown entry, an entry from another collection and a malformed id all give the same 404 `NOT_FOUND`. Body validation runs **before** the store call, so a 400 never depends on existence. The Done-terminal 400 only happens after ownership is proven | TA-9.1, #30 precedent `CollectionEndpoints.cs:53-93` |
| Concurrency (two tabs) | The store reads the entry with `WITH (UPDLOCK, ROWLOCK)` inside one transaction, decides, saves and commits. This is the `BillingGraceStore.TryDowngradeAsync` idiom (`src/wa.infrastructure/Persistence/BillingGraceStore.cs:58-71`), which also calls a pure domain rule inside the lock. Concurrent PATCHes are serialised, so `from` in the event is always the true previous value, and a Done that commits first makes the later Accept fail with 400. There is no retry loop and no new constant. The handler publishes after the commit, as `FinalizeSubmissionHandler` does | TA-2.3, TA-5.2 |
| Port | Add `SetStatusAsync` to the existing `ICollectionEntryStore`, as the US-027-01 plan said it would. It returns `EntryStatusChange(byte From, EntryStatusDecision Decision)`, or null when the entry is not found or not owned. That is one deep call: owner check, lock, rule, save. The only other implementation is the `StubStore` in `ListEntriesHandlerTests.cs:68`, which gets a throwing member. `ApiServices.cs` is unchanged because the registration already exists | TA-2.3, golden rule 8 |
| DoneAtUtc | Set to `TimeProvider` now only on an Apply whose target is Done. Accept and Decline never touch it. It is null anyway, because Done cannot be left | FR-029-1 |
| Event | New `EventType.CollectionEntryStatusChanged`, wire name collection.entry.status_changed, 16th member. PartitionKey is `entryId` (`n`), the same as collection.entry.created. Payload `new { collectionId, entryId, from, to }`, where `from` and `to` are **wire names** (`received`/`accepted`/`declined`/`done`). There is **no email and no name**: T-046 looks up the contributor address from the entry. R8 (`scripts/check-telemetry-pii.mjs:81`) lists `to` as an address-capable key. Here it carries only a status word, so the guard passes and nothing leaks. Published only on Apply | TA-5.3, TA-9.4, spec event shape |
| Email classification | `EmailAudienceClassificationTests` adds `[EventType.CollectionEntryStatusChanged] = None // T-046`. `EmailEnvelopeDispatcher` falls through to `_ => null`, so no worker change is needed | FR-046-4 tripwire |
| Telemetry | `collection_status_changed`, server-only and **property-free**, through `_telemetry.LogEvent(...)` exactly like `collection_created` (`CreateCollectionHandler.cs:89`). The from/to properties are left out: they are not in the SERVER_PROPS allowlist (`scripts/check-telemetry-pii.mjs:73`), and widening that allowlist is a reviewed change the spec does not ask for | TA-10.2 |
| Plan gate | None, the same as the #30 read. D-23 gates creation only, so a downgraded owner can still triage the submissions they already have | D-23 |
| Bounced address (EC-029-2) | The state change never waits on or reads email delivery. An integration fact seeds an `EmailSuppression` row for the contributor address and asserts that Done still returns 200 and the event is published | EC-029-2 |
| UI — actions | A new **Actions** column with ghost buttons (`au-ghost-btn cd-action`, 44 px, `src/wa.web/src/index.css:913-931`). Which buttons show is decided by `entryActions(status)`: received → Accept, Decline, Mark done; accepted → Decline, Mark done; declined → Accept, Mark done; done → none. Each button has an `aria-label` that names the person ("Anonymous" when no name was given) | UI-Reference §4.7 ("actions in row ghost buttons") |
| UI — no optimism | **Not optimistic.** While the request runs, that row's buttons are disabled and the `<tr>` gets `aria-busy`. On 200 the row takes `status` from the response and the polite status region says "Status changed to {status}.". On any failure a `role="alert"` message appears and the current page is fetched again, so the row shows the server's truth (two-tab case). An optimistic update would have to roll back a rejected Done, and that flicker is worse than the round-trip | UI-Reference §4.7, server-authoritative state |
| UI — Done confirm | A new `DoneConfirmDialog` that reuses the repo's modal pattern: `FilesPage.tsx:32-60` `DeleteConfirmDialog` and its `pf-modal-*` classes (`index.css:1060-1145`). The dialog has `role="dialog"`, `aria-modal`, `aria-labelledby`, `useFocusTrap(ref, { onEscape: onClose })` (`src/wa.web/src/core/ui/useFocusTrap.ts:14`) and closes on a backdrop click. The title is "Mark as done?" and the copy is "The contributor will be notified." (verbatim, FR-029-1). Cancel uses `pf-modal-cancel`. Confirm uses `btn-primary`, not the danger red, because Done is final but not destructive. If the request fails, the modal stays open with an inline `pf-modal-error` alert (FilesPage precedent) | US-027-03 UI notes, EC-016-2 |
| UI — focus | Clicking an action can remove the button that was clicked, for example Accept is gone once the entry is accepted. After a successful change, focus moves to the first `.cd-action` in that row (`tr[data-entry-id]`). If the row has none, as with Done, focus moves to the heading `h1.cd-heading` (`tabIndex={-1}`) | WCAG 2.4.3 |

**Wire shape (endpoint 31).** This is the single construction site (TA-4.2a).
```
PATCH /api/v1/collections/{id}/entries/{entryId}   body { "status": "declined" }
200 { "id": "<n>", "status": "declined" }
400 VALIDATION errors[0].field = "status"   (bad target, or entry already done)
404 NOT_FOUND (foreign/unknown/malformed)  · 404 FEATURE_DISABLED · 401 UNAUTHENTICATED
```

## 3. Implementation Plan

1. **Domain rules.** Each new file holds one type and full XML docs.
   - `src/wa.domain/Collections/EntryStatusDecision.cs`: `public enum EntryStatusDecision { Apply, NoOp, Rejected }`.
   - `src/wa.domain/Collections/EntryStatusRules.cs` (static), with three members:
     - `Decide(byte from, byte to)` implements the table in §2.
     - `TryParseTarget(string? wire, out byte status)` accepts `accepted`, `declined` and `done` with `StringComparison.Ordinal`.
     - `WireName(byte status)` moves the switch from `CollectionEndpoints.EntryStatusWire` here unchanged, with unknown → `done`.
   - `src/wa.domain/EventType.cs`: append `[JsonPropertyName("collection.entry.status_changed")] CollectionEntryStatusChanged` after `CollectionEntryCreated` (doc: US-027-03, 16th member). Update the class summary line that counts members.
   - `src/wa.domain/Telemetry/TelemetryEvents.cs`: add `public const string CollectionStatusChanged = "collection_status_changed";` after `CollectionSubmitted` (doc: US-027-03, server-only, property-free) and add it to the `Events` array. Update the "(35 total)" doc to 36.

   Tests:
   - new `tests/wa.domain.unit/Collections/EntryStatusRulesTests.cs`:
     - `Decide_FullMatrix` is a Theory over all 16 (from,to) pairs: Done→{R,A,Dc} Rejected, Done→Done NoOp, x→x NoOp, every other pair Apply. It encodes EC-027-3 (Declined→Accepted Apply) and Done terminal.
     - `TryParseTarget_AcceptsThreeActions`
     - `TryParseTarget_Rejects` with `received`, upper-case done, `""`, `null`, `archived`
     - `WireName_AllFour`
   - `tests/wa.domain.unit/Events/EnvelopeShapeTests.cs`: add `(EventType.CollectionEntryStatusChanged, "collection.entry.status_changed")`, change 15 → 16 and update the comment.
   - `tests/wa.domain.unit/Telemetry/TelemetryEventsTests.cs`: add `"collection_status_changed"` to the expected set and change the counts from 28 events / 35 consts to 29 / 36 (comments too).

   Verify: `dotnet test tests/wa.domain.unit`.
2. **Application.**
   - New `src/wa.application/UseCases/Collections/SetEntryStatusRequest.cs`: `record SetEntryStatusRequest(string? Status)`, the HTTP body.
   - New `SetEntryStatusCommand.cs`: `record SetEntryStatusCommand(Guid OwnerId, Guid CollectionId, Guid EntryId, string? Status) : IRequest<SetEntryStatusResult?>`.
   - New `SetEntryStatusResult.cs`: `record SetEntryStatusResult(Guid EntryId, byte Status)`.
   - New `EntryStatusChange.cs`: `record EntryStatusChange(byte From, EntryStatusDecision Decision)`.
   - `Interfaces/ICollectionEntryStore.cs`: add `Task<EntryStatusChange?> SetStatusAsync(Guid ownerId, Guid collectionId, Guid entryId, byte to, DateTime nowUtc, CancellationToken ct);`. The doc says it returns null when the entry is not this owner's, and that the store applies only on `Apply`, under a row lock.
   - `CollectionValidationException.cs`: add the field `status` to the `Field` doc. Add `ForEntryStatusInvalid()` → ("status", "Status must be accepted, declined or done.") and `ForEntryDone()` → ("status", "This submission is done; its status can no longer change.").
   - New `SetEntryStatusHandler.cs`, a primary constructor over `ICollectionEntryStore`, `IEventPublisher`, `WaTelemetryReporter` and `TimeProvider`. Its `Handle`:
     1. `TryParseTarget`, or throw `ForEntryStatusInvalid`.
     2. `now = _time.GetUtcNow().UtcDateTime`.
     3. `change = await SetStatusAsync(...)`. Null → return null.
     4. `Rejected` → throw `ForEntryDone`.
     5. `NoOp` → return `new(EntryId, change.From)`.
     6. `Apply` → `PublishAsync(new EventEnvelope { EventId = Guid.NewGuid(), Type = EventType.CollectionEntryStatusChanged, Version = 1, OccurredAtUtc = now, CorrelationId = GetCorrelationGuid(), PartitionKey = request.EntryId.ToString("n"), Payload = new { collectionId = request.CollectionId, entryId = request.EntryId, from = EntryStatusRules.WireName(change.From), to = EntryStatusRules.WireName(target) } })`, then `_telemetry.LogEvent(TelemetryEvents.CollectionStatusChanged)`, then return `new(EntryId, target)`.

     `GetCorrelationGuid` is copied from `CreateCollectionHandler.cs:108-118` (the same private helper, per the precedent).
   - `tests/wa.application.unit/Collections/ListEntriesHandlerTests.cs`: add `SetStatusAsync` to `StubStore` as `=> throw new NotSupportedException()`.

   New `tests/wa.application.unit/Collections/SetEntryStatusHandlerTests.cs` uses a stub store that records its args and returns a configured `EntryStatusChange?`. The publisher and `RecordingLogger` + `WaTelemetryReporter` fixture come from `CreateCollectionHandlerTests.cs:124-131` and `:294`, and the clock is `ManualTimeProvider`. Facts:
   - `Apply_PublishesStatusChanged_ExactPayload_AndLogsOnce`: the payload keys are exactly `collectionId, entryId, from, to`, from `received` and to `declined`. PartitionKey is the entry in `n` form, and OccurredAtUtc is now. The log is `collection_status_changed`, and the store got `to = Declined` and `nowUtc`.
   - `Apply_ToDone_ReturnsDone`
   - `NoOp_NoEventNoTelemetry_ReturnsCurrent`
   - `Rejected_ThrowsFieldStatus_NoEvent`
   - `InvalidTarget_ThrowsBeforeStore`: a Theory over `received`, `Done`, null and `x`, and the store is never called.
   - `NotOwned_ReturnsNull_NoEvent`

   Verify: `dotnet test tests/wa.application.unit`.
3. **Infrastructure**: `src/wa.infrastructure/Persistence/CollectionEntryStore.cs` adds `SetStatusAsync` (snippet below). Update the class summary to mention US-027-03.

   Verify: `dotnet build src/wa.slnx`.
4. **API**: `src/wa.api/Endpoints/CollectionEndpoints.cs`.
   - Map #31 right after #30 (snippet below).
   - `EntryStatusWire` becomes `=> EntryStatusRules.WireName(status)`. Keep the private method so the call sites stay; add `using wa.domain.Collections;`.
   - Extend the class summary with "US-027-03: owner entry status change (TA-4.2 #31)".

   Verify: `dotnet build src/wa.slnx`, then the AGENT.md §4 dotnet format verify step.
5. **Workers tripwire**: in `tests/wa.workers.unit/Email/EmailAudienceClassificationTests.cs`, after `:58` add `[EventType.CollectionEntryStatusChanged] = None, // US-027-03: accepted/declined/done emails ship with T-046 (F-COL-005)`. In `tests/wa.application.unit/Telemetry/WaTelemetryReporterTests.cs:114`, change 35 → 36 and update the comment to 29 events.

   Verify: `dotnet test tests/wa.workers.unit` and `dotnet test tests/wa.application.unit`.
6. **Integration**: new `tests/wa.api.integration/CollectionEntryStatusEndpointTests.cs`.
   - Harness: copy the container setup, `SeedUserAsync`, `SeedCollectionAsync`, `SeedEntryAsync` and the forged cookie from `CollectionDashboardEndpointTests.cs:19-141`. Use a `TestFactory` with the `RecordingPublisher` from `CollectionSubmissionEndpointTests.cs:518-537`, so `StartAsync` builds `new TestFactory()`.
   - Helper `Patch(userId?, path, string? json)`: a `HttpMethod.Patch` request with `StringContent(json, UTF8, "application/json")`, where null means no body.
   - Facts:
     - `ReceivedEntry_Declined_ChipStatusAndEventPublished`: **AC-027-4 / AC story 1**. 200 `{ id, status: "declined" }`. The DB row has Status = Declined and DoneAtUtc null. There is a single envelope of type CollectionEntryStatusChanged whose payload keys are exactly the four, from `received` / to `declined`, with the entry id as PartitionKey. A follow-up GET #30 shows the item `declined`.
     - `DeclinedEntry_ReAccepted`: **EC-027-3**. A Declined row is set to `accepted` → 200, event from `declined` / to `accepted`.
     - `Done_IsTerminal_ThenAcceptAndDeclineRejected`: **AC story 2 server half / FR-029-1**. received → `done` gives 200 and DoneAtUtc set (≥ the time before the request). Then `accepted` and `declined` each give 400 `VALIDATION` with `errors[0].field == "status"`. Status stays Done, DoneAtUtc is unchanged and there is exactly one envelope in total.
     - `SameStatus_NoOp_NoEvent`: accepted → `accepted` and done → `done` both give 200 with the current status. There are zero envelopes and DoneAtUtc is unchanged.
     - `InvalidTarget_Validation`: a Theory over the bodies `{"status":"received"}`, `{"status":"Done"}`, `{"status":"archived"}` and `{}`. Each gives 400 `VALIDATION` with field `status`, the row is unchanged and there are no envelopes.
     - `ForeignUnknownMalformedAndCrossCollection_AllNotFound`: a second Pro owner; a random collection Guid; a random entry Guid; an entry of the owner's *other* collection sent through this collection's path; `xyz` as the collection id; `xyz` as the entry id. All give 404 `NOT_FOUND`, with no row change and no envelope.
     - `NoCookie_Unauthenticated`: 401 `UNAUTHENTICATED`.
     - `GateOff_FeatureDisabled`: 404 `FEATURE_DISABLED`.
     - `BouncedAddress_DoneStands`: **EC-029-2**. Seed an `EmailSuppression { Address = entry email, SenderEmail = null }` row. `done` gives 200, the row is Done and one envelope is published.
     - `ConcurrentDoneAndAccept_SerialisedByRowLock`: **two tabs**. On a Received entry, send `done` and `accepted` at once with `Task.WhenAll`. At least one gets 200. The final DB status is reached by following the envelopes' (from → to) chain from `received`, each envelope's `from` equals the previous `to`, and every non-200 response is the 400 terminal case.
     - `FreeOwner_CanSetStatus`: no plan gate on writes (D-23).

   Verify (Docker running): dotnet test tests/wa.api.integration with filter FullyQualifiedName~CollectionEntryStatusEndpointTests.
7. **Web data**: `src/wa.web/src/features/collections/collectionEntries.ts`.
   - `export type EntryAction = 'accepted' | 'declined' | 'done'`.
   - `entryActions(status: string): EntryAction[]` follows the §2 table, and an unknown status → `[]`.
   - `entryStatusUrl(id, entryId)` builds `${API_BASE}/collections/${id}/entries/${entryId}`.
   - `setEntryStatus(id, entryId, action): Promise<{ kind: 'ok'; status: EntryStatus } | { kind: 'error' }>` sends `method: 'PATCH'`, `credentials: 'include'` and the headers `Content-Type: application/json` plus `traceparent` (the `OrgNameSection.tsx:53-58` shape), with body `JSON.stringify({ status: action })`. 200 → ok with the response status. Any other status or a throw → error.

   Tests in `collectionEntries.test.ts`:
   - `entryActions` for the four statuses and an unknown one.
   - `setEntryStatus`: method, URL, body, credentials and Content-Type are sent; 200 → ok/declined; 400 → error; network throw → error.
8. **Web page.**
   - New `src/wa.web/src/features/collections/DoneConfirmDialog.tsx`. Its props are `{ busy, failed, onClose, onConfirm }`, and it follows the FilesPage dialog pattern from §2: `aria-labelledby="cd-done-title"`, Cancel/Confirm disabled while `busy`, and `{failed && <p role="alert" className="pf-modal-error">…statusFailed</p>}`.
   - `CollectionDashboardPage.tsx`, new state:
     - `pendingId: string | null`
     - `confirmId: string | null`, the entry whose Done is being confirmed
     - `confirmFailed: boolean`
     - `statusError: boolean`
     - `announce: string`
     - `focusAfter: string | null`, the entry id
   - `changeStatus(row, action)`:
     1. Set `pendingId`.
     2. `await setEntryStatus(...)`.
     3. ok → `setRows(rs => rs.map(r => r.id === row.id ? { ...r, status: outcome.status } : r))`, `announce = t('collect.dashboard.statusChanged', { status: entryStatusChip(outcome.status).text })`, `focusAfter = row.id`, and `statusError = false`. Done-from-dialog also clears `confirmId`.
     4. error → in the dialog set `confirmFailed` (the modal stays open); otherwise `statusError = true` and `void goToPage(pageIndex)` to resync.
     5. `finally` clears `pendingId`.
   - Accept/Decline buttons call `changeStatus` directly, with no modal. Mark done sets `confirmId`.
   - Add `<th scope="col">colActions</th>`. Each row gets `<tr data-entry-id={row.id} aria-busy={pendingId === row.id}>` and a `<td className="cd-actions">` that maps `entryActions(row.status)` to `<button type="button" className="au-ghost-btn cd-action" disabled={pendingId !== null} aria-label={t('collect.dashboard.action{Accept|Decline|Done}For', { name })}>`. `name` is the sender name or the anonymous text.
   - The `cd-loading` status `<p>` (`CollectionDashboardPage.tsx:158`) renders `loading ? loadingText : announce`.
   - Add `{statusError && <p className="cd-error" role="alert">statusFailed</p>}` next to the `pageError` alert.
   - Effect on `[focusAfter, rows]`: focus the first `tr[data-entry-id="…"] .cd-action`, or the heading ref (`tabIndex={-1}` on `h1.cd-heading`), then clear `focusAfter`.
   - Render `{confirmId && <DoneConfirmDialog …/>}`.
   - CSS (`src/wa.web/src/index.css`, after `.cd-pager` rules ~`:2269-2296`, existing tokens only):
     - `.cd-actions { white-space: nowrap; }`
     - `.cd-action { padding: 12px 12px; }`, which keeps the `au-ghost-btn` 44 px min-height
     - `.cd-heading:focus { outline: none; }` is **not** added, because the global focus ring stays.
   - i18n: add 13 flat keys to all 8 locale files (`src/wa.web/src/core/i18n/locales/{en,de,es,fr,it,nl,pt,tr}.json`), translated, after `collect.dashboard.tableLabel`:

     | Key | English |
     |---|---|
     | collect.dashboard.colActions | "Actions" |
     | collect.dashboard.actionAccept | "Accept" |
     | collect.dashboard.actionDecline | "Decline" |
     | collect.dashboard.actionDone | "Mark done" |
     | collect.dashboard.actionAcceptFor | "Accept the submission from {{name}}" |
     | collect.dashboard.actionDeclineFor | "Decline the submission from {{name}}" |
     | collect.dashboard.actionDoneFor | "Mark the submission from {{name}} as done" |
     | collect.dashboard.doneTitle | "Mark as done?" |
     | collect.dashboard.doneCopy | "The contributor will be notified." |
     | collect.dashboard.doneCancel | "Cancel" |
     | collect.dashboard.doneConfirm | "Mark done" |
     | collect.dashboard.statusChanged | "Status changed to {{status}}." |
     | collect.dashboard.statusFailed | "Couldn't change the status. Try again." |

   Tests: extend `CollectionDashboardPage.test.tsx` with a method-aware fetch stub (GET → page handlers in order; PATCH → recorded, configurable response). New facts:
   - **AC story 1 (AC-027-4)**: a received row; clicking Decline gives no dialog, sends PATCH body `{"status":"declined"}`, and the chip text becomes "Declined" with class `cd-chip-amber`. The status region reads "Status changed to Declined." The row now offers Accept + Mark done.
   - Accept on a received row gives a "Accepted" `cd-chip-blue` chip, and Accept is no longer offered.
   - **EC-027-3**: a declined row offers Accept, and clicking it gives "Accepted".
   - **AC story 2**: Mark done opens a `role="dialog"` with "Mark as done?" and "The contributor will be notified.", and no PATCH has been sent yet. Confirm sends PATCH `done`, the dialog closes, the chip reads "Done" with `cd-chip-green`, the row has no `.cd-action`, and the heading has focus.
   - Cancel, Escape and a backdrop click each close the dialog with no PATCH and no status change.
   - Done confirm failure (PATCH 500): the dialog stays open with a `role="alert"`.
   - Accept failure (PATCH 400): a `role="alert"` statusFailed message appears and a second GET for the page is made. Its response shows `done`, so the chip reads "Done".
   - While a PATCH is pending, the row's buttons are disabled.

   Verify: `cd src/wa.web && npm run lint && npm run test:run && npm run build`. Then from the repo root run `node scripts/check-theme-tokens.mjs`, `node scripts/check-contrast.mjs`, and `node scripts/check-telemetry-pii.mjs && node scripts/check-telemetry-pii.mjs selftest` (R8 must accept the new payload).
9. **Full gate**: AGENT.md §4. Run the integration project for `FullyQualifiedName~Collection`, which covers this class and the earlier collection classes. Commit as one `feat: US-027-03 …` commit.

**Docs close-out belongs to the orchestrator, not the Coder:**
- `docs/03-technical-architecture.md`:
  - TA-4.2 row #31 (the wire shape above)
  - TA-5.3 row collection.entry.status_changed (entryId, `{ collectionId, entryId, from, to }` as wire status names, `SetEntryStatusCommand`, 16th)
  - TA-10.2 `collection_status_changed` (server-only, property-free)
- REPO-FACTS §1:
  - event types 16
  - telemetry 29 + 7 = 36
- REPO-FACTS §2:
  - endpoints 52 → 53
  - Collections PATCH row
- US-027-03 status and the F-COL-003 table.

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `src/wa.domain/Collections/EntryStatusDecision.cs` | CREATE | Apply / NoOp / Rejected enum |
| `src/wa.domain/Collections/EntryStatusRules.cs` | CREATE | `Decide`, `TryParseTarget`, `WireName` |
| `src/wa.domain/EventType.cs` | MODIFY | 16th member `CollectionEntryStatusChanged` |
| `src/wa.domain/Telemetry/TelemetryEvents.cs` | MODIFY | `CollectionStatusChanged` const + Events array |
| `src/wa.application/UseCases/Collections/SetEntryStatusRequest.cs` | CREATE | HTTP body record |
| `src/wa.application/UseCases/Collections/SetEntryStatusCommand.cs` | CREATE | MediatR command |
| `src/wa.application/UseCases/Collections/SetEntryStatusResult.cs` | CREATE | `(EntryId, Status)` |
| `src/wa.application/UseCases/Collections/EntryStatusChange.cs` | CREATE | Store result `(From, Decision)` |
| `src/wa.application/UseCases/Collections/SetEntryStatusHandler.cs` | CREATE | Parse, store, event + telemetry on Apply |
| `src/wa.application/UseCases/Collections/Interfaces/ICollectionEntryStore.cs` | MODIFY | `SetStatusAsync` member |
| `src/wa.application/UseCases/Collections/CollectionValidationException.cs` | MODIFY | `ForEntryStatusInvalid`, `ForEntryDone`, Field doc |
| `src/wa.infrastructure/Persistence/CollectionEntryStore.cs` | MODIFY | `SetStatusAsync` (UPDLOCK transaction) |
| `src/wa.api/Endpoints/CollectionEndpoints.cs` | MODIFY | Endpoint 31, `EntryStatusWire` delegates, summary |
| `tests/wa.domain.unit/Collections/EntryStatusRulesTests.cs` | CREATE | Step 1 facts |
| `tests/wa.domain.unit/Events/EnvelopeShapeTests.cs` | MODIFY | 16th type + count |
| `tests/wa.domain.unit/Telemetry/TelemetryEventsTests.cs` | MODIFY | New name + counts 29/36 |
| `tests/wa.application.unit/Collections/SetEntryStatusHandlerTests.cs` | CREATE | Step 2 facts |
| `tests/wa.application.unit/Collections/ListEntriesHandlerTests.cs` | MODIFY | Stub gets `SetStatusAsync` |
| `tests/wa.application.unit/Telemetry/WaTelemetryReporterTests.cs` | MODIFY | Count 35 → 36 |
| `tests/wa.workers.unit/Email/EmailAudienceClassificationTests.cs` | MODIFY | Classify the new event `None` |
| `tests/wa.api.integration/CollectionEntryStatusEndpointTests.cs` | CREATE | Step 6 facts |
| `src/wa.web/src/features/collections/collectionEntries.ts` | MODIFY | `EntryAction`, `entryActions`, `setEntryStatus` |
| `src/wa.web/src/features/collections/collectionEntries.test.ts` | MODIFY | Step 7 tests |
| `src/wa.web/src/features/collections/DoneConfirmDialog.tsx` | CREATE | Done confirm modal |
| `src/wa.web/src/features/collections/CollectionDashboardPage.tsx` | MODIFY | Actions column, status change, dialog, focus |
| `src/wa.web/src/features/collections/CollectionDashboardPage.test.tsx` | MODIFY | Step 8 tests |
| `src/wa.web/src/index.css` | MODIFY | `.cd-actions`, `.cd-action` |
| `src/wa.web/src/core/i18n/locales/en.json` | MODIFY | 13 keys |
| `src/wa.web/src/core/i18n/locales/de.json` | MODIFY | Same keys, translated |
| `src/wa.web/src/core/i18n/locales/es.json` | MODIFY | Same |
| `src/wa.web/src/core/i18n/locales/fr.json` | MODIFY | Same |
| `src/wa.web/src/core/i18n/locales/it.json` | MODIFY | Same |
| `src/wa.web/src/core/i18n/locales/nl.json` | MODIFY | Same |
| `src/wa.web/src/core/i18n/locales/pt.json` | MODIFY | Same |
| `src/wa.web/src/core/i18n/locales/tr.json` | MODIFY | Same |

**Existing code the Coder changes (discovery result).**

`src/wa.infrastructure/Persistence/CollectionEntryStore.cs:12-46` holds the class with `ListOwnedAsync` (`:21-45`). Add after it:
```csharp
/// <inheritdoc />
/// <remarks>US-027-03: owner check, then the entry row under UPDLOCK/ROWLOCK (BillingGraceStore idiom) so concurrent changes serialise and From is exact.</remarks>
public async Task<EntryStatusChange?> SetStatusAsync(Guid ownerId, Guid collectionId, Guid entryId, byte to, DateTime nowUtc, CancellationToken ct)
{
    await using var db = await _factory.CreateDbContextAsync(ct);
    var owned = await db.Set<Collection>().AsNoTracking().AnyAsync(c => c.Id == collectionId && c.OwnerAppUserId == ownerId, ct);
    if (!owned) return null;

    await using var tx = await db.Database.BeginTransactionAsync(ct);
    var entry = await db.Set<CollectionEntry>()
        .FromSqlRaw("SELECT * FROM [CollectionEntry] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {0} AND [CollectionId] = {1}", entryId, collectionId)
        .FirstOrDefaultAsync(ct);
    if (entry is null)
    {
        await tx.RollbackAsync(ct);
        return null;
    }

    var from = entry.Status;
    var decision = EntryStatusRules.Decide(from, to);
    if (decision == EntryStatusDecision.Apply)
    {
        entry.Status = to;
        if (to == CollectionEntryStatus.Done) entry.DoneAtUtc = nowUtc;
        await db.SaveChangesAsync(ct);
    }
    await tx.CommitAsync(ct);
    return new EntryStatusChange(from, decision);
}
```
Add `using wa.domain.Collections;`. The table name `CollectionEntry` comes from `EntityConfigurations/CollectionEntryConfiguration.cs:13`. The entity is tracked here (no `AsNoTracking`), which is what lets `SaveChangesAsync` write it.

`src/wa.api/Endpoints/CollectionEndpoints.cs`: #30 sits at `:53-93`, and the validation catch idiom is at `:46-50`. Add #31 directly after `:93`:
```csharp
// TA-4.2 #31 (FR-027-3, US-027-03): owner-only status change; foreign/unknown/malformed/cross-collection ids share one 404 NOT_FOUND; Done is terminal (400 VALIDATION field status).
endpoints.MapPatch("/api/v1/collections/{id}/entries/{entryId}", async (string id, string entryId, SetEntryStatusRequest? req, HttpContext ctx, ISender sender, CancellationToken ct) =>
{
    if (ctx.Items[SessionMiddleware.SessionUserIdKey] is not Guid userId)
        return Results.Json(ProblemWriter.Build(401, ProblemCodes.Unauthenticated, ProblemCodes.TitleOf(ProblemCodes.Unauthenticated)), statusCode: 401);
    if (!Guid.TryParse(id, out var collectionId) || !Guid.TryParse(entryId, out var entryGuid))
        throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound));

    SetEntryStatusResult? r;
    try { r = await sender.Send(new SetEntryStatusCommand(userId, collectionId, entryGuid, req?.Status), ct); }
    catch (CollectionValidationException ex)
    {
        throw new BusinessException(ProblemCodes.Validation, ex.Message, ex) { Errors = [new ProblemFieldError(ex.Field, ex.Message)] };
    }
    if (r is null) throw new BusinessException(ProblemCodes.NotFound, ProblemCodes.TitleOf(ProblemCodes.NotFound));

    return Results.Json(new { id = r.EntryId.ToString("n"), status = EntryStatusWire(r.Status) }, statusCode: 200);
}).RequireFeature(FeatureGates.Collect);
```
`EntryStatusWire` (`:190-196`) becomes `private static string EntryStatusWire(byte status) => EntryStatusRules.WireName(status);` and keeps its XML doc.

`src/wa.application/UseCases/Collections/CreateCollectionHandler.cs:78-89` is the template for the envelope, then the `LogEvent` call. `:108-118` is `GetCorrelationGuid`, which you copy. `FinalizeSubmissionHandler.cs:158-167` shows the same envelope with an entry PartitionKey.

`src/wa.web/src/features/collections/CollectionDashboardPage.tsx:108-171` is the found-phase JSX (the heading at `:111`, the table at `:129-157`, the status region at `:158`, the alerts at `:159`). `goToPage` (`:71-86`) is the resync call. It returns early while `loading`, so call it only after `pendingId` is cleared.

`src/wa.web/src/features/files/FilesPage.tsx:32-60` is the dialog template to mirror (do not edit it). Call `useFocusTrap` **inside** the dialog component, as its doc comment at `:28-30` explains.

Reference only: `tests/wa.api.integration/CollectionDashboardEndpointTests.cs:19-141` (harness), `tests/wa.api.integration/CollectionSubmissionEndpointTests.cs:518-537` (TestFactory + RecordingPublisher) and `tests/wa.application.unit/Collections/CreateCollectionHandlerTests.cs:124-131` (fixture).

## 4. Open Questions / Risks

- **Done-terminal code.** 400 `VALIDATION` (field `status`) is used because the closed list has no generic conflict code. If the owner prefers a 409, that needs a new ProblemCode (escalation, AGENT.md §7). The client is unaffected, because it resyncs on any failure.
- **Modal copy promises a notification.** "The contributor will be notified." is the verbatim FR-029-1 copy, but the emails only ship with T-046. The feature.collect gate is still seeded false (D-23 / 2026-11-28 launch-blocker row), so no live user sees the copy before T-046.
- **`to` payload key.** R8 lists `to` as a raw-address key, and here it carries a status word. The guard passes. T-046 must read the address from the entry, not from `to`.
- **Done-row dimming** (US-029-01 UI note, opacity 0.75 on meta) belongs to F-COL-005 / US-029-01. It is left out of this task.
- **Docs drift spotted.** The TA-4.2 #30 row says item fields `entryId` / `createdAt`, but the code returns `id` / `submittedAt` (`CollectionEndpoints.cs:83-90`). The orchestrator should fix the doc during close-out.
- **`FromSqlRaw` + tracking** relies on EF composing `FirstOrDefault` over raw SQL, as `BillingGraceStore.cs:62-65` already does. If no retrying execution strategy is configured, `BeginTransactionAsync` works as it does in that store.
- **Concurrency fact**: it asserts invariants, not one fixed winner, so it is deterministic whichever request takes the lock first.
