# CHORE-finalize-idempotency — finalize and send are safe to retry after a lost client (#863)

Branch `feature/CHORE-finalize-idempotency` (already holds the owner-decision commit 3633623). Owner decisions 2026-12-17, option A both (`docs/Open-Decisions-and-Constants.md` Part 3, last two rows) are binding: (1) transfer.created at least once via an outbox row written in the send transaction plus a timer relay, no schema change, no new Azure resource; (2) key lock in the existing `IdempotencyKey` table, pending row = `ResultJson` null, no migration.

## 1. Goal

Make POST finalize and POST send replay their committed 2xx wire body on a retry with the same `Idempotency-Key` (even after the first client vanished or the process died after commit), never lose the transfer.created event of a committed send, and never run the handler twice for a key that is still running. Exit check: the three repro facts in `tests/wa.api.integration/IdempotencyMiddlewareReproTests.cs` and the two #863 facts in `tests/wa.application.unit/Transfers/SendTransferHandlerTests.cs` (adapted as in step 9/10) are green, plus the docs/AGENT.md section 4 gate with only the integration classes listed in step 13.

## 2. Design & Decisions

**D1 — The middleware owns the key lock (TA-4.1.5, owner decision 2).** `IdempotencyMiddleware` claims the key BEFORE running the pipeline by inserting a pending row (`ResultJson` null, `StatusCode` 0, `CreatedAtUtc` now, `ExpiresAtUtc` now + 24 h). `PK_Idem` on `Key` is the lock: a lost INSERT race (SQL 2627/2601) means another request holds it. Loop (bounded by `WaitLimit`):
- row completed (`ResultJson` not null) and not expired → replay it (today's behaviour);
- no row, an expired row, or a pending row older than `TakeoverAfter` → try to claim (INSERT, or an optimistic UPDATE that matches the `CreatedAtUtc` it saw); won → run; lost → re-read at once;
- pending and fresh → wait `PollInterval`, re-read; past `WaitLimit` → `500` Problem+JSON with code `INTERNAL` (closed list unchanged, TA-4.1.3). Spec S-21/S-27 already treat a 5xx as "unknown" — never a 4xx.
After the run: 2xx → store the captured body with `CancellationToken.None` (the bug at `src/wa.api/Middleware/IdempotencyMiddleware.cs:88`) and write it out; anything else, or an exception → release the claim (`DELETE … WHERE Key=@k AND ResultJson IS NULL`, `CancellationToken.None`). The release never deletes a completed row, so a handler that committed its result and failed later keeps its replay.

**D2 — Constants are protocol internals, not limits.** `WaitLimit = 5 s`, `PollInterval = 250 ms`, `TakeoverAfter = 10 min` are `private static readonly TimeSpan` fields in the middleware, like `SbEventPublisher.PublishTimeout` (`src/wa.infrastructure/Events/SbEventPublisher.cs:25`). TA-3.4 holds per-plan product limits (`LimitsRecord`, Appendix A); these never vary by plan or flag, so golden rule 2 does not apply and no DECISION is needed. `TakeoverAfter` must exceed the longest finalize (server-side blob copy); 10 min is far above the ingress timeouts.

**D3 — Committed finalize/send write their key row atomically, in WIRE form.** A crash between the business commit and the middleware's store would otherwise leave a pending row: after takeover, finalize would create a second transfer and send would answer 500 forever (`src/wa.application/UseCases/Transfers/SendTransferHandler.cs:72`). So the handlers write the completed key row (`ResultJson` = wire body, `StatusCode` 201) inside their own transaction: finalize already does this in `TransferStore.SaveFinalizeAsync` (update-or-insert, `src/wa.infrastructure/Persistence/TransferStore.cs:216`) — it now finds and updates the middleware's pending row; send gets the same in `SendStore.SaveSendAsync`. The wire body is built at ONE construction site, the new `TransferWireBodies` (wa.application, string-returning, `JsonSerializerOptions.Web` = the options `Results.Json` uses here, since the app has no global JSON options); the endpoints return `Results.Content(json, "application/json", Encoding.UTF8, 201)` from the same mapper, so the first answer and every replay are byte-identical. Tradeoff: wa.application now knows the camelCase wire names of two responses; the alternative (endpoint-built body passed into the command) splits one transaction across layers. TA-2.x thin-endpoint rule still holds: the endpoint only maps.

**D4 — Finalize handler stops replaying by itself.** Step 1 of `FinalizeTransferHandler.Handle` (`src/wa.application/UseCases/Transfers/FinalizeTransferHandler.cs:58-64`) deserialized a PascalCase row; with wire-form rows and the middleware lock it is dead and wrong (a pending row has `ResultJson` null). Remove it and the port member `ITransferStore.FindByIdempotencyKeyAsync` (`src/wa.application/UseCases/Transfers/Interfaces/ITransferStore.cs:15`) plus its implementation (`src/wa.infrastructure/Persistence/TransferStore.cs:18`) and every test-stub copy. Replay is the middleware's single job (TA-4.1.5). Header-less finalize keeps today's behaviour (out of scope, see Risks).

**D5 — Outbox row in the send transaction (TA-4.1.7, owner decision 1).** `SendTransferHandler` builds the envelope as today, turns it into a `DomainEvent` via a new factory `DomainEvent.FromEnvelope(envelope, createdAtUtc)` (wa.domain; the one place that serializes an envelope into a row; `SbEventPublisher` uses it too) and passes it to `ISendStore.SaveSendAsync`, which inserts it in the send transaction with `IsPublished = false`. After commit the handler calls `PublishAsync(envelope, CancellationToken.None)` inside try/catch: a failure is logged and swallowed — the row is safe, the relay sends it. `SbEventPublisher.PublishAsync` becomes idempotent per EventId: it reuses an existing row (no second INSERT into `PK_DomainEvents`), skips the send when the row is already published, else sends `row.EnvelopeJson` and flags it. `InMemoryEventPublisher` / `HttpHandOffEventPublisher` do not touch the DB and need no change.

**D6 — The relay is an f-expire sub-step in wa.workers (TA-6.2/6.3).** No new function, no new Azure resource, no new env var: wa.workers already has SQL (`WaDb`) and `Wa:ServiceBus:ConnectionString` (`src/wa.workers/WorkerServices.cs:35`, `:80-88`), and f-expire already hosts timer sub-steps (`src/wa.workers/ExpireFunction.cs:60-81`). New port `IOutboxRelay.RelayAsync(nowUtc, ct)` in wa.application/Ports, implemented by `SbEventPublisher` (it owns the connection, the topic and the send code) and by `InMemoryEventPublisher` (returns 0: no broker, nothing to relay). Relay rule: rows `IsPublished = false` with `CreatedAtUtc` in [now − 24 h, now − 2 min], oldest first, at most 500 per run; each sent with MessageId = EventId and the stored PartitionKey, then flagged and saved one by one; the first send failure logs and stops the run (broker down; the next run retries). Min age 2 min keeps the relay off rows whose in-request publish may still be running (publish timeout 10 s). The 24 h horizon stops a first deployment from re-sending months-old failed rows (late emails for dead transfers); see Open Questions. Consumers stay safe: broker MessageId dedup (TA-5.1) + `EventDeduplicator` 15-min window (`src/wa.application/Events/EventDeduplicator.cs`). It runs FIRST inside the f-expire try block, so a failing later step never starves it. No JobRun claim: f-expire has concurrency 1 and a duplicate send is deduped.

**D7 — Telemetry/logging.** No new TA-10.2 names. New `[LoggerMessage]` lines carry ids, the key (SHA-256 hex per TA-4.1.5, already logged by the replay line) and wire names only — no addresses, no bodies.

**D8 — Collection submission finalize (#29) keeps working unchanged.** Its handler writes no key row (grep: no `IdempotencyKey` under src/wa.application/UseCases/Collections), so the middleware claims, runs, and completes it with `CancellationToken.None`. Only its crash-after-commit window remains (out of scope — Risks).

## 3. Implementation Plan

Each step ends with a build of the touched project; run the tests listed per step. TDD: the #863 repro facts are already red.

1. **Domain factory.** `src/wa.domain/DomainEvent.cs`: add `public static DomainEvent FromEnvelope(EventEnvelope envelope, DateTime createdAtUtc)` — body = the object initializer now at `src/wa.infrastructure/Events/SbEventPublisher.cs:53-63` (`EnvelopeJson = JsonSerializer.Serialize(envelope)`, `EventType = EventTypeConverter.WireName(envelope.Type)`, `IsPublished = false`, `CreatedAtUtc = createdAtUtc`). XML docs.
2. **Ports.**
   - `src/wa.application/Ports/IdempotencyEntry.cs`: `ResultJson` becomes `string?` (null = pending, "the first request is still running"); append positional `DateTime CreatedAtUtc` (last); add `public bool IsPending => ResultJson is null;` with docs.
   - `src/wa.application/Ports/IIdempotencyStore.cs`: `FindAsync` doc now returns pending rows too; keep `SaveAsync` (completion, update-or-insert); add `Task<bool> TryClaimAsync(string key, IdempotencyEntry? seen, CancellationToken ct)` (seen null → insert a pending row, false on 2627/2601; seen not null → UPDATE to a fresh pending row only `WHERE Key=@key AND CreatedAtUtc=@seen.CreatedAtUtc AND (ResultJson IS NULL OR ExpiresAtUtc <= now)`, true when 1 row changed) and `Task ReleaseAsync(string key, CancellationToken ct)` (deletes the row only while pending).
   - CREATE `src/wa.application/Ports/IOutboxRelay.cs`: `Task<int> RelayAsync(DateTime nowUtc, CancellationToken cancellationToken)` — "re-sends unpublished outbox rows (TA-4.1.7 at least once); returns how many were published".
   - `src/wa.application/UseCases/Transfers/Interfaces/ISendStore.cs`: `SaveSendAsync(Transfer transfer, IReadOnlyList<EmailRecipient> recipients, DomainEvent outboxRow, IdempotencyKey? idempotencyKey, CancellationToken ct)` — doc: one transaction, outbox row + completed key row (when given) committed with the send.
   - `src/wa.application/UseCases/Transfers/Interfaces/ITransferStore.cs`: delete `FindByIdempotencyKeyAsync` (line 15).
3. **Wire mapper.** CREATE `src/wa.application/UseCases/Transfers/TransferWireBodies.cs` — `public static class TransferWireBodies` with `public static string Finalize(FinalizeTransferResult result)` and `public static string Send(SendTransferResult result)`; each `JsonSerializer.Serialize(new { … }, JsonSerializerOptions.Web)` with the anonymous objects moved VERBATIM from `src/wa.api/Endpoints/TransferWriteEndpoints.cs:53` and `:103` (`status` for send uses `wa.domain.TransferStatus.Scheduled`). Doc: TA-4.2#2/#3 wire shape, single construction site, shared by endpoint and handler so the replay equals the first answer.
4. **Finalize handler.** `src/wa.application/UseCases/Transfers/FinalizeTransferHandler.cs`: delete step 1 (lines 58-64; renumber the comment of step 2 is optional); `ResultJson = TransferWireBodies.Finalize(result)` at line 178; drop `using System.Text.Json;` if now unused (IDE0005 is a build error). Update the class summary (EC-002-1 replay now lives in the middleware, TA-4.1.5).
5. **Send command + handler.**
   - `src/wa.application/UseCases/Transfers/SendTransferCommand.cs`: append `string? IdempotencyKey = null` (doc: client key; the completed key row is written in the send transaction).
   - `src/wa.application/UseCases/Transfers/SendTransferHandler.cs`: make it `sealed partial`. Build `result` (the `SendTransferResult` now at lines 195-203) BEFORE the save. Build `var outboxRow = DomainEvent.FromEnvelope(envelope, now);` and, when `!string.IsNullOrEmpty(request.IdempotencyKey)`, `new IdempotencyKey { Key = request.IdempotencyKey, ResultJson = TransferWireBodies.Send(result), TransferId = transfer.Id, CreatedAtUtc = now, ExpiresAtUtc = now.AddHours(24), StatusCode = 201 }`. Call `SaveSendAsync(transfer, recipients, outboxRow, keyRow, cancellationToken)`. Replace line 188 with a try/catch around `PublishAsync(envelope, CancellationToken.None)` that logs `LogPublishDeferred(_logger, ex, envelope.EventId)` (`[LoggerMessage(Level = LogLevel.Warning, Message = "transfer.created publish deferred to the outbox relay eventId={EventId}")]`, `private static partial void LogPublishDeferred(ILogger logger, Exception exception, Guid eventId);`). Fix the step 2 comment at line 71 (a same-key retry is replayed by the middleware; a different-key double send stays 500) and the step 9 comment (at least once, TA-4.1.7). Update the logger ctor param doc ("logs a deferred publish").
6. **Infrastructure stores.**
   - `src/wa.infrastructure/Persistence/IdempotencyStore.cs`: `FindAsync` maps `ResultJson` (no `!`) and `CreatedAtUtc`; add `TryClaimAsync` (insert: `Add` + `SaveChangesAsync` with `catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2627 or 2601 })` → false, precedent `src/wa.infrastructure/Persistence/DataExportStore.cs:42`; takeover: `ExecuteUpdateAsync` with the WHERE from step 2, setting `ResultJson` null, `StatusCode` 0, `TransferId` null, `CreatedAtUtc` now, `ExpiresAtUtc` now + 24 h) and `ReleaseAsync` (`Where(k => k.Key == key && k.ResultJson == null).ExecuteDeleteAsync(ct)`). Class doc: the lock protocol (TA-4.1.5).
   - `src/wa.infrastructure/Persistence/SendStore.cs` `SaveSendAsync` (lines 27-68): after the recipients loop add `db.Set<DomainEvent>().Add(outboxRow);` and, when `idempotencyKey` is not null, the update-or-insert block copied from `TransferStore.cs:227-238` (pending row from the middleware → update `ResultJson`, `TransferId`, `StatusCode`, `ExpiresAtUtc`; none → `Add`). Same `SaveChangesAsync` + `CommitAsync`.
   - `src/wa.infrastructure/Persistence/TransferStore.cs`: delete `FindByIdempotencyKeyAsync` (lines 17-22). Fix the comment at line 226 ("the middleware's pending row, or an expired one").
7. **Publishers.**
   - `src/wa.infrastructure/Events/SbEventPublisher.cs`: implement `IOutboxRelay` too. Extract `private static async Task SendAsync(ServiceBusSender sender, string envelopeJson, Guid eventId, string? partitionKey, CancellationToken ct)` (linked CTS with `PublishTimeout`, MessageId, PartitionKey — today's lines 69-76). `PublishAsync`: load the row by EventId; null → `DomainEvent.FromEnvelope(envelope, now)`, Add, Save (as today); found and published → return `IsPublished = true` without sending; else send `row.EnvelopeJson`, flag, save. `RelayAsync`: constants `RelayMinAge = 2 min`, `RelayHorizon = 24 h`, `RelayBatchSize = 500`; query `!IsPublished && CreatedAtUtc <= now - RelayMinAge && CreatedAtUtc >= now - RelayHorizon` ordered by `CreatedAtUtc`, `Take(RelayBatchSize)`; return 0 when empty; in ONE try: create client + sender, per row send → `IsPublished = true` → `SaveChangesAsync` → count; catch → `LogRelayFailed(_logger, ex, eventId, eventType)` (`Level = Error`, `Message = "OUTBOX_RELAY_FAILED eventId={EventId} eventType={EventType}"`) and return the count so far. Update the class summary (TA-4.1.7 at least once; reuse of a row written by a use-case transaction).
   - `src/wa.infrastructure/Events/InMemoryEventPublisher.cs`: implement `IOutboxRelay` → `Task.FromResult(0)` with doc (no broker and no outbox table in this double; the workers' local fallback).
8. **Workers.**
   - `src/wa.workers/WorkerServices.cs` lines 80-88: SB present → register `SbEventPublisher` as a concrete singleton, then `IEventPublisher` and `IOutboxRelay` both resolving to it; absent → one `InMemoryEventPublisher` instance registered as both.
   - `src/wa.workers/ExpireFunction.cs`: add ctor param `IOutboxRelay outbox` (+ field, `<param>` doc); first statement inside the timer's try: `var relayed = await _outbox.RelayAsync(now, context.CancellationToken); LogOutboxRelayed(_logger, relayed);` (`Message = "f-expire outbox: {Count} events re-published"`). Update the class and `Run` summaries. The HTTP trigger stays as is.
9. **API.** `src/wa.api/Endpoints/TransferWriteEndpoints.cs`: finalize returns `Results.Content(TransferWireBodies.Finalize(result), "application/json", Encoding.UTF8, 201)`; send reads `request.Headers["Idempotency-Key"].FirstOrDefault()` and passes it as the command's last argument, returns `Results.Content(TransferWireBodies.Send(result), "application/json", Encoding.UTF8, 201)`. Add `using System.Text;`.
   `src/wa.api/Middleware/IdempotencyMiddleware.cs`: rewrite `InvokeAsync` after the three pass-through guards per D1; sketch (valid C#):
   ```csharp
   var deadline = _timeProvider.GetUtcNow() + WaitLimit;
   while (true)
   {
       var now = _timeProvider.GetUtcNow().UtcDateTime;
       var entry = await _store.FindAsync(key, context.RequestAborted);
       if (entry is { ResultJson: { } json } && entry.ExpiresAtUtc > now)
       {
           LogIdempotentReplay(_logger, key, entry.StatusCode);
           context.Response.StatusCode = entry.StatusCode;
           context.Response.ContentType = "application/json";
           await context.Response.WriteAsync(json, Encoding.UTF8);
           return;
       }

       var claimable = entry is null || entry.ExpiresAtUtc <= now || entry.CreatedAtUtc <= now - TakeoverAfter;
       if (claimable)
       {
           if (await _store.TryClaimAsync(key, entry, context.RequestAborted))
           {
               await RunClaimedAsync(context, key);
               return;
           }
           continue; // another request claimed it first: re-read
       }

       if (_timeProvider.GetUtcNow() >= deadline)
       {
           LogStillRunning(_logger, key);
           await ProblemWriter.WriteAsync(context, 500, ProblemCodes.Internal, "A request with this Idempotency-Key is still running. Try again later.");
           return;
       }

       await Task.Delay(PollInterval, _timeProvider, context.RequestAborted);
   }
   ```
   `RunClaimedAsync`: swap in the buffer; `var keep = false; try { await _next(context); context.Response.Body = originalBody; if 2xx { keep = true; var body = Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length); try { await _store.SaveAsync(key, body, status, CancellationToken.None); } catch (Exception ex) { LogSaveFailed(_logger, ex, key); } } await originalBody.WriteAsync(buffer.GetBuffer().AsMemory(0, (int)buffer.Length), context.RequestAborted); } finally { context.Response.Body = originalBody; if (!keep) await _store.ReleaseAsync(key, CancellationToken.None); }`. New logs: `LogStillRunning` (Warning, `"Idempotency key {Key} still running after the wait; answering 500"`), `LogSaveFailed` (Error, `"Idempotency result for key {Key} could not be stored"`). `using wa.domain.Errors;`. Update the class summary (lock, wait, takeover, release; TA-4.1.5).
10. **Repro + middleware tests** — `tests/wa.api.integration/IdempotencyMiddlewareReproTests.cs` (stays the carrier, stays uncommitted until the Coder's `feat:` commit):
    - `FakeStore`: implement `TryClaimAsync`/`ReleaseAsync` with the pending-row model under `_gate` (seen null → fail if the key exists, else add a pending entry; seen not null → succeed only if the current row's `CreatedAtUtc` equals `seen.CreatedAtUtc` and it is pending or expired; release removes only pending rows). Every `new IdempotencyEntry(...)` gets the 5th argument (`CreatedAtUtc`).
    - (a1) `Finalize_ClientGoneAfterCommit_RetryReplaysWireForm`: the handler stand-in writes the row the NEW handler writes — wire form (`WireFinalize`, 201) — instead of the PascalCase body; assertions unchanged.
    - (a2) and (c): unchanged apart from the FakeStore.
    - Add: `NonSuccess_ReleasesClaim_RetryRunsHandlerAgain` (first `Next` answers 422 → row gone → second run calls `Next`); `HandlerThrows_ReleasesClaim` (`Next` throws → exception propagates, row gone); `CommittedThenFailed_KeepsCompletedRow_RetryReplays` (`Next` writes a completed wire row into the fake, then sets 500 → retry gets 201 + body, `Next` ran once); `StalePendingRow_IsTakenOver` (seed a pending row with `CreatedAtUtc` 11 min ago → `Next` runs, 201 stored); `FreshPendingRow_PastWaitLimit_Answers500Internal_HandlerNotRun` (seed a fresh pending row; middleware built with a nested `StepClock : TimeProvider` whose `GetUtcNow()` adds 1 s per call; assert status 500, body `code` = `INTERNAL`, `Next` not called).
11. **Application unit tests.**
    - `tests/wa.application.unit/Transfers/SendTransferHandlerTests.cs`: `StubSendStore.SaveSendAsync` → new signature, record `OutboxRows` and `IdempotencyKeys`. #863 facts: `CancelAfterSaveStore` gets the new signature and records the outbox row; `Handle_RequestCancelledRightAfterSave_StillLeavesTransferCreatedEvent` additionally asserts the outbox row (EventType "transfer.created", `IsPublished` false) was in the save; `Handle_PublisherThrowsAfterSave_StillLeavesTransferCreatedEvent` drops the `publisher.Published` assertion and asserts instead: the handler returned a non-null result (no throw — remove the try/catch) and `store.OutboxRows` holds one transfer.created row whose `EventId` matches and whose `EnvelopeJson` parses with `eventType` = "transfer.created". Add: `Handle_WithIdempotencyKey_SavesWireBodyKeyRowInSave` (`ResultJson` has `id`, `linkId`, `status` = "Active", `StatusCode` 201, `Key` echoed) and `Handle_WithoutIdempotencyKey_SavesNoKeyRow`. Delete the stub's `FindByIdempotencyKeyAsync` (around line 1192).
    - `tests/wa.application.unit/Transfers/FinalizeTransferHandlerTests.cs`: replace `Handle_IdempotentReplay_ReturnsIdenticalResult_without_duplicate_blob_copy` (line 91) with `Handle_SavesWireBodyInKeyRow` (saved key row `ResultJson` parses with camelCase `id`, `linkId`, `publicUrl`, `files[0].id`; `StatusCode` 201); delete `StorageBytesActive_NotEmitted_OnIdempotentReplay` (line 373; replay is the middleware's now, covered by step 10 and `FinalizeEndpointTests`); delete both stubs' `FindByIdempotencyKeyAsync` (lines 415-416, 468-469).
    - New `SaveSendAsync` signature in: `ResendFilesGoneTests.cs:167`, `ResendTransferHandlerTests.cs:233`, `SendTransferFilesGoneTests.cs:163`, `SendTransferSupersedeTests.cs:161` (bodies unchanged).
    - Delete the orphaned `FindByIdempotencyKeyAsync` stub method in: `GetPlanUsageHandlerTests.cs:159`, `DeleteTransferCommandTests.cs:217`, `GetMyTransferTests.cs:170`, `ListMyTransfersTests.cs:213`, `ResendFilesGoneTests.cs:229`, `ResendTransferHandlerTests.cs:256-257`, `SearchMyTransfersTests.cs:136`, `SendTransferFilesGoneTests.cs:235`, `SendTransferSupersedeTests.cs:234`.
    - Run: `dotnet test tests/wa.domain.unit` and `dotnet test tests/wa.application.unit`.
12. **Integration + workers tests.**
    - `tests/wa.api.integration/UnreadableBodyTests.cs` `CountingIdempotencyStore` (231-242) and `tests/wa.api.integration/RequestLogStatusTests.cs` `StubIdempotencyStore` (245-252) + line 135: add `TryClaimAsync` (returns true) / `ReleaseAsync` (no-op; the counting one counts `Releases`), add the 5th `IdempotencyEntry` argument. `UnreadableBody_WithIdempotencyKey_IsNotStored` keeps `Saves == 0` and also asserts `Releases == 1`.
    - CREATE `tests/wa.api.integration/IdempotencyStoreTests.cs` (Testcontainers SQL, same setup as `tests/wa.api.integration/Events/OutboxRetryTests.cs:20-30`): `Claim_NewKey_InsertsPendingRow_SecondClaimLoses`; `Claim_StalePending_TakenOverOnce` (two takeovers with the same `seen` → exactly one true); `Claim_CompletedFreshRow_IsNeverTakenOver`; `Release_DeletesPendingOnly`; `Save_CompletesPendingRow_FindReturnsBody`.
    - `tests/wa.api.integration/Events/OutboxRetryTests.cs`: replace the `ThrowsAnyAsync<DbUpdateException>` half of `FailedPublish_LeavesRowUnpublished_And_SameEventIdCannotCreateASecondRow` (lines 81-85) with: a second publish of the same envelope does not throw, still one row, still unpublished (rename the fact to `…_And_SameEventIdReusesTheRow`). Add `Publish_RowWrittenByUseCase_IsReusedNotInsertedTwice` (pre-insert `DomainEvent.FromEnvelope(...)`, publish → one row) and `Relay_BrokerUnreachable_ReturnsZero_RowStaysUnpublished` (row aged 5 min; relay with the empty-config publisher → 0, no throw, row unpublished) and `Relay_NoRowInWindow_ReturnsZeroWithoutConnecting` (only rows aged 30 s and 25 h → 0 and NO error logged, versus the previous fact where the 5-min row reaches the broker and one error is logged; use a nested recording `ILogger<SbEventPublisher>` that counts Error entries — the early `return 0` on an empty batch happens before any connection attempt). A live-broker relay fact is not possible without Service Bus; the send path is the shared `SendAsync` helper already exercised by `PublishAsync`.
    - `tests/wa.api.integration/SendEndpointTests.cs`: add `Send_Endpoint_KeyRowHoldsWireBody_AndOutboxRowCommitted` (POST with key → `IdempotencyKey` row `ResultJson` equals the response body, `StatusCode` 201; one transfer.created row with `IsPublished` false since the SB endpoint is a dummy) and `Send_Endpoint_SameKeyAfterCommit_Replays201` (second POST same key → 201, identical body, transfer still Status 1).
    - `tests/wa.api.integration/FinalizeEndpointTests.cs`: add `Finalize_Endpoint_KeyRowHoldsWireBody` (row `ResultJson` equals the 201 body; parses with `id`, `linkId`).
    - `tests/wa.workers.unit/WorkerServicesTests.cs`: add `ServiceBusKeyPresent_OutboxRelayIsTheSbPublisher` (`IOutboxRelay` resolves to `SbEventPublisher`, same instance as `IEventPublisher`) and `ServiceBusKeyAbsent_OutboxRelayIsInMemory`.
13. **Docs (Coder edits, same commit).**
    - `docs/03-technical-architecture.md` TA-4.1.5 (line 518): append the lock protocol — pending row first (`ResultJson` null), same-key request waits up to 5 s then gets 500 `INTERNAL`, stale pending row taken over after 10 min, non-2xx releases the claim, finalize and send write their completed wire-form row in their own transaction.
    - TA-4.1.7 (line 522): replace the "MVP simplification … accept at-most-once for transfer.created" clause with: transfer.created is at least once (#863, owner decision 2026-12-17) — its outbox row commits with the send, the post-commit publish reuses it, and the f-expire outbox sub-step re-sends rows unpublished for 2 min (horizon 24 h, batch 500); consumers dedupe by eventId (TA-5.2).
    - TA-6.3: add step "0. Outbox relay (#863): before the expiry claim, `IOutboxRelay.RelayAsync` re-sends unpublished `DomainEvents` rows (2 min to 24 h old, oldest first, batch 500, stop on the first broker failure)".
    - `docs/features/Phase W-Web-Redesign/F-UXR-005/F-UXR-005-send-flow.md` line 383: replace "the repeat of a committed finalize can fail on the primary key and also answer such a 5xx" with "a repeat while that attempt still runs answers 500 `INTERNAL` after a short wait (#863)", and "because the handler saves the transfer before it publishes the event (`SendTransferHandler.cs:185`, `:188`)" with "because a send commits before its later steps can fail". Nothing else in the spec.
14. **Gate** (docs/AGENT.md section 4): `dotnet test tests/wa.domain.unit`, `dotnet test tests/wa.application.unit`, `dotnet test tests/wa.workers.unit`, `dotnet format src/wa.slnx` in verify mode (the exact docs/AGENT.md section 4 line), `node scripts/check-telemetry-pii.mjs && node scripts/check-telemetry-pii.mjs selftest` (new `[LoggerMessage]` lines). Integration, ONLY these classes, each via the dotnet test filter option `FullyQualifiedName~<Class>` (Docker running): `IdempotencyMiddlewareReproTests`, `IdempotencyStoreTests`, `OutboxRetryTests`, `FinalizeEndpointTests`, `SendEndpointTests`, `UnreadableBodyTests`, `RequestLogStatusTests`, `CollectionSubmissionEndpointTests`, `ResendSendDetachTests`, `DegradedEmailSeamTests`, `ScheduledSendEndpointTests`. Never the full suite. wa.web untouched: no npm gate needed.

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `src/wa.domain/DomainEvent.cs` | MODIFY | static `FromEnvelope(envelope, createdAtUtc)` factory (step 1) |
| `src/wa.application/Ports/IdempotencyEntry.cs` | MODIFY | nullable `ResultJson`, appended `CreatedAtUtc`, `IsPending` |
| `src/wa.application/Ports/IIdempotencyStore.cs` | MODIFY | add `TryClaimAsync`, `ReleaseAsync`; docs |
| `src/wa.application/Ports/IOutboxRelay.cs` | CREATE | relay port (step 2) |
| `src/wa.application/UseCases/Transfers/Interfaces/ISendStore.cs` | MODIFY | `SaveSendAsync` gains `DomainEvent outboxRow, IdempotencyKey? idempotencyKey` |
| `src/wa.application/UseCases/Transfers/Interfaces/ITransferStore.cs` | MODIFY | delete `FindByIdempotencyKeyAsync` |
| `src/wa.application/UseCases/Transfers/TransferWireBodies.cs` | CREATE | finalize + send wire-body mapper (step 3) |
| `src/wa.application/UseCases/Transfers/FinalizeTransferHandler.cs` | MODIFY | drop step 1; wire-form `ResultJson` |
| `src/wa.application/UseCases/Transfers/SendTransferCommand.cs` | MODIFY | append `string? IdempotencyKey = null` |
| `src/wa.application/UseCases/Transfers/SendTransferHandler.cs` | MODIFY | outbox row + key row into the save; publish with None in try/catch; partial + log |
| `src/wa.infrastructure/Persistence/IdempotencyStore.cs` | MODIFY | map pending rows; `TryClaimAsync`; `ReleaseAsync` |
| `src/wa.infrastructure/Persistence/SendStore.cs` | MODIFY | outbox row + key row in the send transaction |
| `src/wa.infrastructure/Persistence/TransferStore.cs` | MODIFY | delete `FindByIdempotencyKeyAsync`; comment |
| `src/wa.infrastructure/Events/SbEventPublisher.cs` | MODIFY | row reuse in `PublishAsync`; `IOutboxRelay.RelayAsync`; shared send helper |
| `src/wa.infrastructure/Events/InMemoryEventPublisher.cs` | MODIFY | `IOutboxRelay` returning 0 |
| `src/wa.workers/WorkerServices.cs` | MODIFY | register `IOutboxRelay` with the publisher |
| `src/wa.workers/ExpireFunction.cs` | MODIFY | outbox relay as first timer sub-step |
| `src/wa.api/Endpoints/TransferWriteEndpoints.cs` | MODIFY | `Results.Content` via `TransferWireBodies`; pass the key to the send command |
| `src/wa.api/Middleware/IdempotencyMiddleware.cs` | MODIFY | claim / wait / takeover / release; store with None |
| `tests/wa.api.integration/IdempotencyMiddlewareReproTests.cs` | MODIFY | uncommitted repro file: FakeStore lock model, (a1) wire row, five new facts (step 10) |
| `tests/wa.api.integration/IdempotencyStoreTests.cs` | CREATE | real-SQL facts for claim/takeover/release/save |
| `tests/wa.api.integration/Events/OutboxRetryTests.cs` | MODIFY | row reuse instead of DbUpdateException; relay facts |
| `tests/wa.api.integration/SendEndpointTests.cs` | MODIFY | key row = wire body; same-key replay after commit |
| `tests/wa.api.integration/FinalizeEndpointTests.cs` | MODIFY | key row = wire body |
| `tests/wa.api.integration/UnreadableBodyTests.cs` | MODIFY | stub gets the new members; `Releases == 1` |
| `tests/wa.api.integration/RequestLogStatusTests.cs` | MODIFY | stub gets the new members; 5-arg entry at line 135 |
| `tests/wa.application.unit/Transfers/SendTransferHandlerTests.cs` | MODIFY | uncommitted #863 facts adapted; stub signature; two new facts |
| `tests/wa.application.unit/Transfers/FinalizeTransferHandlerTests.cs` | MODIFY | replay facts replaced by the wire-row fact; stub cleanup |
| `tests/wa.application.unit/Transfers/ResendFilesGoneTests.cs` | MODIFY | `SaveSendAsync` signature; drop `FindByIdempotencyKeyAsync` |
| `tests/wa.application.unit/Transfers/ResendTransferHandlerTests.cs` | MODIFY | same |
| `tests/wa.application.unit/Transfers/SendTransferFilesGoneTests.cs` | MODIFY | same |
| `tests/wa.application.unit/Transfers/SendTransferSupersedeTests.cs` | MODIFY | same |
| `tests/wa.application.unit/Billing/GetPlanUsageHandlerTests.cs` | MODIFY | drop `FindByIdempotencyKeyAsync` stub |
| `tests/wa.application.unit/Transfers/DeleteTransferCommandTests.cs` | MODIFY | drop `FindByIdempotencyKeyAsync` stub |
| `tests/wa.application.unit/Transfers/GetMyTransferTests.cs` | MODIFY | drop `FindByIdempotencyKeyAsync` stub |
| `tests/wa.application.unit/Transfers/ListMyTransfersTests.cs` | MODIFY | drop `FindByIdempotencyKeyAsync` stub |
| `tests/wa.application.unit/Transfers/SearchMyTransfersTests.cs` | MODIFY | drop `FindByIdempotencyKeyAsync` stub |
| `tests/wa.workers.unit/WorkerServicesTests.cs` | MODIFY | two `IOutboxRelay` resolution facts |
| `docs/03-technical-architecture.md` | MODIFY | TA-4.1.5, TA-4.1.7, TA-6.3 (step 13) |
| `docs/features/Phase W-Web-Redesign/F-UXR-005/F-UXR-005-send-flow.md` | MODIFY | line 383 two clauses only (step 13) |

**Existing code the Coder changes (discovery result).**

`src/wa.api/Middleware/IdempotencyMiddleware.cs:61-98` — today: `FindAsync` → replay if not expired; else buffer, `_next`, and on 2xx `SaveAsync(key, body, status, context.RequestAborted)` (line 88, the bug) then write with `RequestAborted` (line 91); non-2xx writes through. Keep lines 37-59 (POST + path + header guards), `IsProtectedPath` (102-119) and `LogIdempotentReplay` (121-122) unchanged.

`src/wa.infrastructure/Persistence/IdempotencyStore.cs:20-58` — `FindAsync` returns `entry.ResultJson!` (line 26) and no `CreatedAtUtc`; `SaveAsync` is update-or-insert with a 24 h TTL. Singleton over `IDbContextFactory<WaDbContext>` (registered `src/wa.api/ApiServices.cs:91`, unchanged ctor). Needs `using Microsoft.Data.SqlClient;` for the 2627/2601 filter.

`src/wa.application/UseCases/Transfers/FinalizeTransferHandler.cs:58-64` (removed):
```csharp
var existing = await _store.FindByIdempotencyKeyAsync(request.IdempotencyKey, cancellationToken);
if (existing is not null && existing.ExpiresAtUtc > _timeProvider.GetUtcNow().UtcDateTime)
{
    var cached = JsonSerializer.Deserialize<FinalizeTransferResult>(existing.ResultJson!);
    return cached;
}
```
and line 178 `ResultJson = JsonSerializer.Serialize(result),` → `TransferWireBodies.Finalize(result)`.

`src/wa.application/UseCases/Transfers/SendTransferHandler.cs:184-203`:
```csharp
// 8. Persist: Transfer update + EmailRecipient rows in one transaction.
await _store.SaveSendAsync(transfer, recipients, cancellationToken);
// 9. Emit transfer.created via the outbox (separate operation — TA-4.1.7 at-most-once accepted at M0).
await _eventPublisher.PublishAsync(envelope, cancellationToken);
… telemetry (lines 192-193, unchanged) …
return new SendTransferResult(transfer.Id, transfer.LinkId, transfer.Status, transfer.ExpiresAtUtc, transfer.TotalBytes, transfer.FileCount, addresses, transfer.ScheduledSendAtUtc);
```
`now` (line 99) is the handler clock read — reuse it for the outbox row and key row. Callers of the ctor are unchanged (no new dependency).

`src/wa.infrastructure/Persistence/SendStore.cs:27-68` — one context + `BeginTransactionAsync`; FILES_GONE gate, SupersededBy raw UPDATE, recipients replace, `Update(transfer)`, `SaveChangesAsync`, `CommitAsync`. Insert the outbox row and the key row just before line 66 (`SaveChangesAsync`).

`src/wa.infrastructure/Persistence/TransferStore.cs:216-240` (`SaveFinalizeAsync`) — keep; its existing-row branch now updates the middleware's pending row. Lines 17-22 (`FindByIdempotencyKeyAsync`) go.

`src/wa.infrastructure/Events/SbEventPublisher.cs:47-88` — `PublishAsync`: builds the row inline (53-63), `SaveChangesAsync`, then try { client, sender, message, send } catch → `LogPublishFailed`, final save of the flag. The ctor comment at line 39 relies on the empty-config throw from the `ServiceBusClient` ctor inside the try — keep the client creation inside the try in both `PublishAsync` and `RelayAsync`.

`src/wa.api/Endpoints/TransferWriteEndpoints.cs:50-53` and `:100-103` — the two `Results.Json(new { … }, statusCode: 201)` lines whose anonymous objects move verbatim into `TransferWireBodies`.

`src/wa.workers/WorkerServices.cs:80-88` — `IEventPublisher` selection (SB key → `SbEventPublisher`, else `new InMemoryEventPublisher()`). `src/wa.workers/ExpireFunction.cs:28-87` — primary-ctor function; DI builds it, no test constructs it directly.

Stubs that implement a changed port (all compile errors until updated): `ISendStore` — the six `SaveSendAsync` stubs named in step 11; `IIdempotencyStore` — `UnreadableBodyTests.cs:231`, `RequestLogStatusTests.cs:245`, the repro `FakeStore`. `IdempotencyEntry` ctor calls: `RequestLogStatusTests.cs:135`, repro file lines 53 and 142, `IdempotencyStore.cs:26`.

## 4. Open Questions / Risks

- **Relay horizon 24 h** (D6) is my call, not an owner decision: it bounds "at least once" to rows younger than a day so the first deployment does not mail old, failed transfer.created rows. If the owner wants no horizon, delete the lower bound and accept a one-off back-catalog send (or clean old unpublished rows before deploy). Not blocking.
- **No index on `DomainEvents.IsPublished`**: the relay query scans the table every 15 min. Adding an index is a schema change, excluded by owner decision 1; fine at MVP volume, revisit with a migration if the table grows.
- **Takeover of a live request**: a request running longer than `TakeoverAfter` (10 min) can be taken over and run twice. Far beyond ingress timeouts; accepted.
- **Collection submission finalize** keeps a crash-after-commit window (no in-transaction key row); out of #863 scope (finalize and send only).
- **Header-less finalize** still sends `IdempotencyKey = ""` (`src/wa.api/Endpoints/TransferWriteEndpoints.cs:39`) and upserts a row with an empty key. After D4 nothing reads it, so the old cross-request replay through that row is gone; the junk row itself is pre-existing and out of scope.
- **Keys longer than 128 chars** (`VARCHAR(128)`) make the claim INSERT throw before the pipeline, a bare 500 (the middleware sits before GlobalErrorMiddleware). Before this change the same key failed later in the handler. wa.web sends 64-hex keys (TA-4.1.5); not addressed.
- **Local stack**: with the in-memory or hand-off publisher the send's outbox rows stay unpublished (no relay without Service Bus). Harmless; noted in the `InMemoryEventPublisher` doc.
