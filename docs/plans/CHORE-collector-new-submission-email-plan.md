# CHORE-collector-new-submission-email — Email the collector about new files

**Board:** #918 | **Feature:** F-COL-005 (FR-029-7), milestone T-046 | **Found during:** #824
**Branch:** `feature/CHORE-collector-new-submission-email`

## 1. Goal

collection.entry.created reaches a new f-email handler that sends the collection owner exactly one email per entry ("New submission to {collection} from {name}", or without a name), skipped when the owner muted notifications or the address is suppressed. Exit check: the new unit and integration facts below are green, and the `docs/AGENT.md` §4 gates are green.

## 2. Design & Decisions

Grounding. `FinalizeSubmissionHandler.cs:182-191` publishes `EventType.CollectionEntryCreated` with the payload `{ collectionId, entryId, senderEmail, sizeBytes, fileCount }`. `EmailEnvelopeDispatcher.cs:63-70` has no arm for it, so the event is dropped. The contributor emails use `SendCollectionStatusEmailHandler.cs:85-185` (TA-6.7 #8), and this task copies its shape.

- **D1. New handler, owner audience (TA-6.7 #7).** Add `SendCollectionSubmissionEmailHandler : IEmailEventHandler` in `wa.application/UseCases/Collections` (onion rule: application layer, ports only). The collector is the collection owner, so this is the first *owner-notification* email. TA-6.7 #7 says: "No owner-notification email exists yet; a new one must call the gate before sending." The handler therefore takes `OwnerNotificationGate` (`src/wa.application/UseCases/EmailSettings/OwnerNotificationGate.cs:24`) and calls `MaySendAsync(ownerAppUserId)` before sending. `EmailAudienceClassificationTests` pins this: an `Owner` handler must take the gate (`:94-102`).
- **D2. Suppression ("suppressed by the same mechanism", FR-029-5/7).** The status handler checks `(address = contributor, sender = collector email)` (`SendCollectionStatusEmailHandler.cs:126`). For the collector the address *is* the collector email. The check is `GetSuppressedAddressesAsync([OwnerEmail], OwnerEmail)`. A general suppression (`SenderEmail == null`) also counts (`EmailStore.cs:64-66`). The unsubscribe link uses the same pair: `UnsubscribeToken.Create(OwnerEmail, OwnerEmail, key)` (`UnsubscribeToken.cs:18`). Every collection email has an unsubscribe link (FR-029-5). This needs no new scheme and no schema change.
- **D3. Dedup: one email per entry (TA-5.2).** Use a durable JobRun marker through the existing `ICollectionEmailStore.WasNotifiedAsync` and `MarkNotifiedAsync`. This is the same reason TA-6.7 #8 gives: the in-memory deduplicator would lose the email when Service Bus redelivers after a transient failure. The key is per entry: `collection-new-submission:{entryId:n}` (58 chars, within JobKey 64). An entry has exactly one created event, so this is "dedup by event". It also holds if an outbox re-publish ever mints a new envelope. The marker is written after a successful send, never on a skip (same as `:170-171`).
- **D4. Context read.** Add `CollectionSubmissionEmailContext(Guid EntryId, string? ContributorName, string CollectionTitle, Guid OwnerAppUserId, string OwnerEmail)` and `ICollectionEmailStore.GetSubmissionAsync(collectionId, entryId, ct)`. Implement it in `CollectionEmailStore` with the same join as `GetAsync` (`CollectionEmailStore.cs:28-34`). The name comes from the row, not the payload: the payload has no name, and the producer is not changed. The existing `CollectionEntryEmailContext` stays unchanged, so the status handler is not touched.
- **D5. Copy (FR-029-7, UI-Reference calm tone, no "!").** Subject with a name: `New submission to {title} from {name}`. Subject without a name: `New submission to {title}`. Both have no trailing period and follow the FR text verbatim. "Without a name" means `string.IsNullOrWhiteSpace(ContributorName)`. The contributor email is never used as a name fallback, so the subject carries less PII. Control characters in the name and the title become spaces in the subject (defensive single-line subject). CTA: `{Wa:Url:Public}/collections/{collectionId:n}`, the owner dashboard (`collectionsRoute.ts:33`, `:41-43`). Reply-To stays null (TA-6.7 #8). The template is English only.
- **D6. Template.** The folder is `collection-new-submission` and the kind is `collection_new_submission` (name from F-COL-005 Technical notes). Placeholders: `{{CollectionTitle}}`, `{{ContributorName}}` inside `{{#Name}}…{{/Name}}`, `{{CtaUrl}}`, and `{{#Unsubscribe}}…{{/Unsubscribe}}`. Render the sections first, then the URLs. Replace the two user strings last in ONE regex pass, so neither string can inject the other placeholder.
- **D7. Observables (TA-10.2 closed list, TA-9.4).** Same calls as the status handler: `TelemetryEvents.EmailSent`, `TelemetryEvents.DlqCount`, `_telemetry.EmailFailures1h()`. email.sent / email.failed payloads: `{ collectionId, entryId, to = OwnerEmail, attempt, kind }`. This matches the existing outbox payload pattern; it is an event payload, not telemetry. Log messages carry only `EventId` / `EntryId` / `Attempt`: no address, no name, no title. A skip because of the gate is logged by the gate (owner id only).
- **D8. Collect-page confirmation wording: keep it unchanged (no escalation).** The page says "Your files were delivered to {name}." / "Your files were delivered." (`en.json:551-552`). That stays true in every case: suppressed address, muted setting, send failure, dead-letter. A "the collector was notified" sentence would be false in those cases. The page also cannot know the outcome at submit time, because f-email decides asynchronously after the finalize response. The owner decision of 2026-12-14 (`docs/Open-Decisions-and-Constants.md:190`) requires copy that is true for the reader, so the current wording is the answer. No locale change. Only the stale doc comment in `SubmissionConfirmation.tsx:6-9` ("no such email exists yet") is corrected.

Order of checks in `HandleAsync`: parse payload, then load context, then the marker, then the gate, then suppression, then render and send, then mark, email.sent, telemetry.

## 3. Implementation Plan

1. **Port + context.** Create `CollectionSubmissionEmailContext.cs`. Add `GetSubmissionAsync` to `ICollectionEmailStore`, with XML docs in the style of `:6-11`. Update `StubCollectionEmailStore` in `SendCollectionStatusEmailHandlerTests.cs:381` with `=> throw new NotSupportedException();`.
2. **Store.** Implement `CollectionEmailStore.GetSubmissionAsync`: the same three-way join as `GetAsync`, projecting `new CollectionSubmissionEmailContext(e.Id, e.SenderName, c.Title, c.OwnerAppUserId, u.Email)`. No `DeletedAtUtc` predicate (same rule, `:27`).
3. **Templates.** Create `src/wa.workers/Emails/templates/collection-new-submission/en.html` and en.txt, modelled on `collection-done/en.*` (same HTML table and styles).
   - Title tag / h1 `Hi,`.
   - Paragraph: `There is a new submission to {{CollectionTitle}}{{#Name}} from {{ContributorName}}{{/Name}}.`
   - Paragraph: `You can see the files on the collection page.`
   - Button: `Open {{CollectionTitle}}` linking to `{{CtaUrl}}`.
   - Then the `{{#Unsubscribe}}` block, copied from `collection-done`.
   - The `.txt` file has the same lines, with `Open {{CollectionTitle}}:\n{{CtaUrl}}`.
   - No `!`.
   - The csproj globs (`wa.workers.csproj:14`, `wa.api.integration.csproj:17`) copy the folder automatically.
4. **Handler.** Create `SendCollectionSubmissionEmailHandler.cs` (skeleton in FILES FOR CODER). Expose `public const string Kind = "collection_new_submission"`, `public const string Folder = "collection-new-submission"` and `public static string NotifiedJobKey(Guid entryId) => $"collection-new-submission:{entryId:n}"`. The constructor loads the templates and throws `InvalidOperationException` when they are missing (copy `LoadTemplates`, `:71-82`).
5. **Unit tests**: `tests/wa.application.unit/Collections/SendCollectionSubmissionEmailHandlerTests.cs`. Copy the rig pattern from `SendCollectionStatusEmailHandlerTests.cs:26-83` and the stubs from `:381-445`. Build the gate as `new OwnerNotificationGate(new StubEmailNotificationsStore(), flags, NullLogger…)`; `StubEmailNotificationsStore` is public, in `tests/wa.application.unit/EmailSettings/StubEmailNotificationsStore.cs`. Use a private `StubFlagResolver` (copy `OwnerNotificationGateTests.cs:105-115`). Facts:
   - `NewEntry_WithName_SendsOneEmailToCollector`: To = owner, From = `no-reply@protodrop.com`, ReplyTo null, Subject `New submission to Client onboarding from Maria`, the HTML contains `https://protodrop.com/collections/{collectionId:n}` and `/unsubscribe/`. The marker `NotifiedJobKey(entryId)` is set. One email.sent with `kind = collection_new_submission`, `entryId`, `collectionId`, `attempt = 1`. No `!` in the subject or the text. (FR-029-7)
   - `NewEntry_WithoutName_UsesNoNameSubject`: name null and name `"  "` (Theory). Subject `New submission to Client onboarding`. The body does not contain ` from `.
   - `Replay_SameEnvelope_SendsExactlyOnce`, and `SecondEventForSameEntry_SendsNothing` (new EventId, same entry). Each sends 1 email in total. (TA-5.2 dedup)
   - `SuppressedCollector_SendsNothing_NoMarker`: `StubEmailStore.SuppressedFor = Owner`. Assert `LastSenderEmail == Owner`, nothing sent, nothing marked, nothing published. (FR-029-5)
   - `OwnerMutedNotifications_SendsNothing`: flag `feature.emailSettings` true, stored false for the owner. Nothing sent, nothing marked. Variant: flag on and stored true, then 1 sent. (TA-6.7 #7)
   - `EntryNotFound_LogsIdOnly`, and `InvalidPayload_SendsNothing` (missing entryId).
   - `NameAndTitle_CannotInjectPlaceholders`: name `{{CollectionTitle}}`, then the body contains the literal `{{CollectionTitle}}`. Name `<b>x</b>`, then the HTML has `&lt;b&gt;`. Name with `\r\n`, then the subject has no CR or LF.
   - `SendFails_BeforeFinalAttempt_Rethrows_NoMarker_NoEvents`; `SendFails_FinalAttempt_PublishesEmailFailed_ThenRethrows` (`kind`, `attempt = 5`).
   - `Logs_NeverCarryAddressOrName`: run the happy path and the final-failure path, then `Assert.False(rig.Log.Mentions(Owner))`, `Mentions("Maria")` false, `Mentions("Client onboarding")` false.
   - `MissingTemplates_CtorThrows`.
   - Verify: run dotnet test tests/wa.application.unit with the test filter FullyQualifiedName~Collections.
6. **Dispatcher + DI.** In `EmailEnvelopeDispatcher`, add the constructor parameter `SendCollectionSubmissionEmailHandler collectionSubmissionHandler` after `collectionStatusHandler`, a field, the switch arm `EventType.CollectionEntryCreated => _collectionSubmissionHandler,`, and the summary and param doc lines. In `WorkerServices.cs`, register the handler after `:233-241` (see FILES FOR CODER), and pass it to the dispatcher at `:244-248`.
7. **Worker tests.**
   - `EmailAudienceClassificationTests`: `Handlers` gets `[typeof(SendCollectionSubmissionEmailHandler)] = Owner`. `TemplateFolders` gets `["collection-new-submission"] = Owner`. `EventTypes[EventType.CollectionEntryCreated] = Owner`. In `EveryEventType_IsClassified`, replace `Assert.DoesNotContain(Owner, EventTypes.Values)` with `Assert.Equal([EventType.CollectionEntryCreated], EventTypes.Where(kv => kv.Value == Owner).Select(kv => kv.Key));`. Update the `Owner` const comment to `// must call OwnerNotificationGate.MaySendAsync (FR-046-3)`.
   - `EmailTriggersTests.cs:134`: add one more `null!` argument.
   - `WorkerServicesTests`: add `SendCollectionSubmissionEmailHandler_Resolves`, a copy of `:131-140`.
   - Verify: `dotnet test tests/wa.workers.unit`.
8. **Integration**: `tests/wa.api.integration/CollectionSubmissionEmailIntegrationTests.cs`. Copy the container, seed, rig and stubs from `CollectionStatusEmailIntegrationTests.cs` (`:20-41`, `:150-275`). The handler is composed with the real `CollectionEmailStore`, `EmailStore` and the real templates. The gate is `new OwnerNotificationGate(new EmailNotificationsStore(factory), new AlwaysTrueFlags(), NullLogger…)`; copy the stub from `EmailNotificationsSettingTests.cs:175`. The envelope copies the producer payload (`FinalizeSubmissionHandler.cs:190`), round-tripped through JSON. Facts:
   - (a) A named entry gets 1 email to the owner. Handling the same envelope twice and then a new envelope still gives 1 email. `JobRun` count for the key = 1.
   - (b) An entry with `SenderName = null` gets the no-name subject.
   - (c) An `EmailSuppression { Address = owner, SenderEmail = owner }` row means 0 sent and 0 markers.
   - (d) `EmailNotificationsEnabled = false` on the owner means 0 sent.
   - Verify (affected classes only, nightly rule): run dotnet test tests/wa.api.integration with the test filter "FullyQualifiedName~CollectionSubmissionEmailIntegrationTests|FullyQualifiedName~CollectionStatusEmailIntegrationTests" (Docker must be running).
9. **Web comment.** `SubmissionConfirmation.tsx:6-9`: replace the last sentence of the doc comment (see FILES FOR CODER). No behaviour or copy change.
10. **Gate.** Run `docs/AGENT.md` §4 in full (domain, application, workers unit tests; affected integration classes; web lint/test/build; theme, contrast and PII scripts). `check-telemetry-pii.mjs` must pass: the logs carry ids only.

AC/EC coverage: FR-029-7 (steps 5, 8a/b), FR-029-5 suppression and unsubscribe link (5, 8c), TA-5.2 dedup (5, 8a), TA-6.7 #7 owner gate (5, 7, 8d), TA-9.4 no PII in logs (5). The issue's "Done" list is covered: one email per entry, replayed event, suppressed address, submission without a name.

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `src/wa.application/UseCases/Collections/CollectionSubmissionEmailContext.cs` | CREATE | Record from D4, with XML docs (name and owner email marked PII, TA-9.4) |
| `src/wa.application/UseCases/Collections/Interfaces/ICollectionEmailStore.cs` | MODIFY | Add `GetSubmissionAsync` |
| `src/wa.infrastructure/Persistence/CollectionEmailStore.cs` | MODIFY | Implement `GetSubmissionAsync` |
| `src/wa.application/UseCases/Collections/SendCollectionSubmissionEmailHandler.cs` | CREATE | The handler (D1-D7) |
| `src/wa.workers/Emails/templates/collection-new-submission/en.html` | CREATE | HTML template (step 3) |
| `src/wa.workers/Emails/templates/collection-new-submission/en.txt` | CREATE | Text template (step 3) |
| `src/wa.workers/EmailEnvelopeDispatcher.cs` | MODIFY | Constructor parameter, field, `CollectionEntryCreated` arm, docs |
| `src/wa.workers/WorkerServices.cs` | MODIFY | Register the handler; pass it to the dispatcher |
| `src/wa.web/src/features/collections/SubmissionConfirmation.tsx` | MODIFY | Doc comment only (D8) |
| `tests/wa.application.unit/Collections/SendCollectionSubmissionEmailHandlerTests.cs` | CREATE | Step 5 facts |
| `tests/wa.application.unit/Collections/SendCollectionStatusEmailHandlerTests.cs` | MODIFY | Stub implements `GetSubmissionAsync` (throw `NotSupportedException`) |
| `tests/wa.workers.unit/Email/EmailAudienceClassificationTests.cs` | MODIFY | Owner classification (step 7) |
| `tests/wa.workers.unit/Email/EmailTriggersTests.cs` | MODIFY | Sixth `null!` constructor argument at :134 |
| `tests/wa.workers.unit/WorkerServicesTests.cs` | MODIFY | `SendCollectionSubmissionEmailHandler_Resolves` |
| `tests/wa.api.integration/CollectionSubmissionEmailIntegrationTests.cs` | CREATE | Step 8 facts |

**Handler skeleton** (`SendCollectionSubmissionEmailHandler.cs`, `public sealed partial class`). Usings are the same as `SendCollectionStatusEmailHandler.cs:1-13`, plus `System.Text.RegularExpressions` and `wa.application.UseCases.EmailSettings`.

```csharp
public SendCollectionSubmissionEmailHandler(
    ICollectionEmailStore store, IEmailStore suppressions, OwnerNotificationGate ownerGate,
    IEmailSender emailSender, IEventPublisher eventPublisher, IConfiguration config,
    WaTelemetryReporter telemetry, ILogger<SendCollectionSubmissionEmailHandler> logger,
    string templateRoot, TimeProvider timeProvider)

public async Task HandleAsync(EventEnvelope envelope, int attempt, int maxDeliveryCount, CancellationToken ct)
{
    // parse collectionId + entryId exactly like :87-98 (TryGetGuid); invalid -> LogInvalidPayload(eventId); return
    var context = await _store.GetSubmissionAsync(collectionId, entryId, ct);
    if (context is null) { LogEntryNotFound(_logger, entryId); return; }
    if (string.IsNullOrWhiteSpace(context.OwnerEmail)) return;
    var markerKey = NotifiedJobKey(entryId);
    if (await _store.WasNotifiedAsync(markerKey, ct)) { LogAlreadyNotified(_logger, entryId); return; }
    if (!await _ownerGate.MaySendAsync(context.OwnerAppUserId, ct)) return;          // TA-6.7 #7 (gate logs owner id)
    var suppressed = await _suppressions.GetSuppressedAddressesAsync([context.OwnerEmail], context.OwnerEmail, ct);
    if (suppressed.Count > 0) return;                                                  // FR-029-5/7
    var name = string.IsNullOrWhiteSpace(context.ContributorName) ? null : context.ContributorName.Trim();
    var subject = name is null
        ? $"New submission to {SingleLine(context.CollectionTitle)}"
        : $"New submission to {SingleLine(context.CollectionTitle)} from {SingleLine(name)}";
    var ctaUrl = $"{publicOrigin}/collections/{collectionId:n}";
    // unsubscribeUrl: as :132-135 but UnsubscribeToken.Create(context.OwnerEmail, context.OwnerEmail, key)
    // send / catch / final-failure / MarkNotifiedAsync / email.sent / telemetry: copy :140-184,
    // with to = context.OwnerEmail, kind = Kind, LogSendFailed(_logger, ex, entryId, attempt)
}

private static string SingleLine(string s) => string.Concat(s.Select(c => char.IsControl(c) ? ' ' : c));

private static string Render(string template, string title, string? name, string ctaUrl, string? unsubscribeUrl, Func<string, string> encode)
{
    var body = Section(Section(template, "Name", name is not null), "Unsubscribe", unsubscribeUrl is not null)
        .Replace("{{CtaUrl}}", encode(ctaUrl), StringComparison.Ordinal)
        .Replace("{{UnsubscribeUrl}}", encode(unsubscribeUrl ?? ""), StringComparison.Ordinal);
    // one pass: neither user string can inject the other placeholder
    return UserPlaceholders().Replace(body, m => encode(m.Groups[1].Value == "CollectionTitle" ? title : name ?? ""));
}

[GeneratedRegex(@"\{\{(CollectionTitle|ContributorName)\}\}")]
private static partial Regex UserPlaceholders();
```

Copy `Section` from `SendCollectionStatusEmailHandler.cs:201-211`, keeping the same open/close `{{#X}}`/`{{/X}}` semantics. Copy the `[LoggerMessage]` partials from `:213-226` with "submission email" wording: ids only, never `OwnerEmail`, the name or the title.

**`ICollectionEmailStore.cs`.** Add this after `GetAsync` (`:11`):
```csharp
    /// <summary>Loads what the collector "new submission" email needs (FR-029-7).</summary>
    /// <param name="collectionId">Collection the entry must belong to.</param>
    /// <param name="entryId">The entry.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The context; null when the entry is not in that collection or the owner row is missing.</returns>
    Task<CollectionSubmissionEmailContext?> GetSubmissionAsync(Guid collectionId, Guid entryId, CancellationToken ct);
```
Implementers: only `CollectionEmailStore` (src) and `StubCollectionEmailStore` (`SendCollectionStatusEmailHandlerTests.cs:381-400`). `CollectionStatusEmailIntegrationTests` uses the real store.

**`CollectionEmailStore.cs` `:22-35`** (current `GetAsync`; copy it as `GetSubmissionAsync`, changing only the projection):
```csharp
    public async Task<CollectionEntryEmailContext?> GetAsync(Guid collectionId, Guid entryId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        // Same rule as CollectionEntryZipSource: no DeletedAtUtc predicate.
        return await (
            from e in db.Set<CollectionEntry>().AsNoTracking()
            join c in db.Set<Collection>().AsNoTracking() on e.CollectionId equals c.Id
            join u in db.Set<AppUser>().AsNoTracking() on c.OwnerAppUserId equals u.Id
            where e.Id == entryId && e.CollectionId == collectionId
            select new CollectionEntryEmailContext(e.Id, e.SenderEmail, e.Status, c.Title, c.LinkId, u.Email))
            .FirstOrDefaultAsync(ct);
    }
```
Also extend the class summary (`:8-11`) to mention the submission email.

**`EmailEnvelopeDispatcher.cs`.**
- `:20`: add the doc line `/// CHORE-collector-new-submission-email (FR-029-7): CollectionEntryCreated → SendCollectionSubmissionEmailHandler (collector email, owner audience).`
- `:26`: add `/// <param name="collectionSubmissionHandler">Handler for the collector email on a new collection entry.</param>`.
- `:28-44`: the primary constructor and fields. Insert the parameter after `SendCollectionStatusEmailHandler collectionStatusHandler,` and add the field `private readonly SendCollectionSubmissionEmailHandler _collectionSubmissionHandler = collectionSubmissionHandler;`.
- `:63-70` switch: add `EventType.CollectionEntryCreated => _collectionSubmissionHandler,` after the `CollectionEntryStatusChanged` arm.

The constructor is called at `WorkerServices.cs:244` and `EmailTriggersTests.cs:134` (positional `null!` ×5 → ×6). `EmailAudienceClassificationTests.EmailEnvelopeDispatcher_DispatchesExactlyTheClassifiedHandlers` (`:104-112`) reads the constructor by reflection, so it is covered by step 7.

**`WorkerServices.cs` `:231-248`.** Insert after the status handler registration (`:233-241`). `OwnerNotificationGate` is already registered at `:177-180` and `IEmailStore` is already registered:
```csharp
        // CHORE-collector-new-submission-email (FR-029-7): collector email on collection.entry.created — owner audience, takes the gate (TA-6.7 #7).
        services.AddSingleton<SendCollectionSubmissionEmailHandler>(sp => new SendCollectionSubmissionEmailHandler(
            sp.GetRequiredService<ICollectionEmailStore>(),
            sp.GetRequiredService<IEmailStore>(),
            sp.GetRequiredService<OwnerNotificationGate>(),
            sp.GetRequiredService<IEmailSender>(),
            sp.GetRequiredService<IEventPublisher>(),
            sp.GetRequiredService<IConfiguration>(),
            sp.GetRequiredService<wa.application.Telemetry.WaTelemetryReporter>(),
            sp.GetRequiredService<ILogger<SendCollectionSubmissionEmailHandler>>(),
            Path.Combine(AppContext.BaseDirectory, "Emails", "templates"), sp.GetRequiredService<TimeProvider>()));
```
Then the dispatcher constructor (`:244-248`) gets `sp.GetRequiredService<SendCollectionSubmissionEmailHandler>(),` after the status handler. Check that the file already has `using wa.application.UseCases.EmailSettings;`; add it if it is missing.

**`EmailAudienceClassificationTests.cs`.** Current lines `:22`, `:25-32`, `:34-44`, `:63` and `:124-129` are quoted in step 7. Change only those lines. Add `using` lines only if a new namespace is needed; `wa.application.UseCases.Collections` is already imported (`:6`).

**`SubmissionConfirmation.tsx` `:6-9`.** Current text: `It never says the collector was notified: no such email exists yet (owner decision 2026-12-14).` Replace it with: `It never says the collector was notified: the collector email (FR-029-7) is sent later by f-email and may be muted or suppressed, so only delivery is certain (owner decision 2026-12-14).`

## 4. Open Questions / Risks

- **Suppression pair (D2).** An unsubscribe from this email inserts `EmailSuppression(owner, owner)`. That row would also mute a transfer the owner sends to their own address with the same sender email. This is a rare self-send edge case, and FR-029-5 defines the pair literally. The owner can also mute through the email setting (gate).
- **Owner gate default.** With `feature.emailSettings` off, the gate always returns true (`OwnerNotificationGate.cs:28-29`). Only EmailSuppression then applies. This is expected (FR-046-6).
- **Docs close-out (orchestrator, not the Coder).**
  - TA-6.7 #7: the "No owner-notification email exists yet" sentence becomes false.
  - TA-6.7: add a #9 line for this handler.
  - `pitfalls.md:91`: update the audience list.
  - F-COL-005 status.
  - Log D8 (keep the confirmation wording) in Open-Decisions Part 3.
- **Out of scope.** The contributor email `collection_received` (AC-026-4) and the producer payload are not changed.
