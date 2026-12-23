# T-035-01 plan — Invite people to my album by email

Issue #399 · story US-035-01 (`docs/features/Phase 2-Collect-Sign-Albums/F-ALB-002/US-035-01-invite-album.md`) · feature F-ALB-002 (`F-ALB-002-share-album.md`) · FR-035-1/3/4/5, AC-035-1/4, EC-035-1/2/4 · branch `feature/T-035-01` off develop a5aa8ae5 (T-036-01…04 merged).

## 1. Goal

The owner's album page gets a Share section (copy field + comma-separated email field + **Invite**). `POST /api/v1/albums/{id}/invite` publishes one album.invited event. f-email sends the `album_invite` email to each address that is not suppressed for this owner. **Exit check:** two invited addresses each get "You're invited to {album}" with a working `/album/{linkId}` link. An address suppressed for (address, owner-email) gets nothing. Integration facts cover both.

## 2. Design & Decisions

What already exists (grounded):
- Owner album detail `GET /api/v1/albums/{id:guid}` and the contributor invite `POST /api/v1/albums/{id}/contributors` in `src/wa.api/Endpoints/AlbumEndpoints.cs:175-207`. The `Guard` mapper is at `AlbumEndpoints.cs:287`.
- The US-036-01 contributor email `SendAlbumContributorInviteEmailHandler`. It already has the f-email shape this story needs: template load, suppression via `IEmailStore.GetSuppressedAddressesAsync(addresses, ownerEmail)`, `UnsubscribeToken.Create(to, ownerEmail, key)`, JobRun marker through `ICollectionEmailStore`, and email.failed + `DlqCount` on the final attempt. This plan copies that pattern.
- The public page `/album/{linkId}` (`src/wa.web/src/features/albums/AlbumPage.tsx`) needs no account (FR-035-4 is already met). It does not show the closed state yet (EC-035-2 gap).
- Address rules (F-TRF-002-5): server `SendTransferHandler.cs:104-117`; client `parseRecipients` / `validateAddress` in `src/wa.web/src/features/sender/recipients.ts:5,25`.
- The §4.4 copy field already exists as `CollectLinkField` (`src/wa.web/src/features/collections/CollectLinkField.tsx`). `CreateAlbumPage.tsx:141` reuses it with `albumUrl(linkId)` (`albums.ts:102`).

Decisions:
- **D1 — Endpoint (TA-4.2 #41, TA-4.1.3).** Route `POST /api/v1/albums/{id}/invite`. It needs the cookie session and owner rights, and sits behind the feature.albums gate (`RequireFeature(FeatureGates.Albums)`). Body `{ emails: string[] }`. Each item may hold several addresses, split on `[\r\n,;\s]+`. Success is **202** `{ id, invited }`, where `invited` = the number of unique addresses accepted. 202 is used because the email is async; the response never says which addresses are suppressed, because suppression state is not exposed (TA-9.4). Errors go through the existing `Guard`: no session → 401; foreign, unknown or malformed id → 404; a bad, empty or too-long list → 400 `VALIDATION` field `emails`. No new ProblemCode.
- **D2 — Normalization (F-TRF-002-5).** Split, trim, lowercase, dedupe in first-seen order. One difference from transfers: an invalid token **rejects the whole send** (400) instead of being dropped silently, so the owner never thinks an invite went out when it did not. The validity rule is the album one, `new MailAddress(e).Address == e` with ≤ `CollectionEntry.SenderEmailMaxLength` (`InviteAlbumContributorHandler.cs` IsValidEmail). The owner's own address is accepted and sent, unlike the transfer self-skip (EC-035-1). It needs no special code: there is simply no self-skip.
- **D3 — MAX_EMAILS per send (EC-035-4, TA-3.4).** The handler checks `IOwnerPlanLimits.ForOwnerAsync(album.OwnerAppUserId)`.MaxEmails with strict `>` (exactly at the limit passes, the same as `SendTransferHandler.cs:119`). There is no literal. The share screen pre-checks the same value: GET /albums/{id} gains limits.maxEmails, an additive field in `GetMyAlbumResult`.
- **D4 — One event per send, per-address delivery (TA-5.2/5.3).** Payload album.invited `{ albumId, emails[] }`, the wire contract in the F-ALB-002 technical notes. Partition key = albumId. The story's "per-address" means one email and one dedup marker per address. There is no recipient table (that would be a schema change outside the spec). The JobRun marker key is `album-invite:{eventId:n}:{index}`: at most 49 characters, which fits JobKey VARCHAR(64) (`JobRunConfiguration.cs:17`). The index is stable across redelivery because the payload is immutable. A redelivered message therefore skips the addresses it already sent. A later send to the same address is a new event, so it is sent again; re-inviting is the owner's choice.
- **D5 — Failure handling (TA-5.1).** One failing address does not block the others. The handler logs the failure and moves on to the next address. On the final attempt it publishes email.failed and logs `DlqCount` + `EmailFailures1h` for that address. After the loop it rethrows the first failure (`ExceptionDispatchInfo`), so Service Bus retries; addresses already sent have markers and are skipped.
- **D6 — Suppression (FR-035-5, F-TRF-006-5).** One batch call, `GetSuppressedAddressesAsync(emails, ownerEmail)`. Suppressed addresses are skipped silently, and every email carries `UnsubscribeToken.Create(to, ownerEmail, key)`. The key is (address, owner-email), so other owners are not affected. The suppression row is also shared with the contributor-invite email from the same owner, which is the same F-TRF-006-5 rule.
- **D7 — Email content (FR-035-3).** Template folder `album-invite`, kind `album_invite`. Subject `You're invited to {title}` (single-lined). Body: heading "You're invited to {{AlbumTitle}}", "From {{OwnerName}}", "No account is needed.", one CTA "Open album" → `{Wa:Url:Public}/album/{linkId}`, and an unsubscribe link. OwnerName = `AppUser.DisplayName.Trim()`, falling back to the part of the email before the @ (the rule in `SendTransferHandler.cs:248-254`). Org branding is **out of scope** (US-035-03). Title and name are user input. They are HTML-encoded and replaced **last, in one regex pass**, so neither can inject a placeholder (the pattern in `SendAlbumContributorInviteEmailHandler.cs:198-210`). Only English, like the contributor invite. Invitees have no account and so no language preference.
- **D8 — New handler instead of extending the contributor one.** `SendAlbumShareEmailHandler` with its own port `IAlbumShareEmailStore` (query by albumId). `IAlbumInviteEmailStore` stays unchanged, so its two hand-rolled test stubs stay untouched. Audience = Recipient: no `OwnerNotificationGate` (FR-046-4, pinned by `EmailAudienceClassificationTests`).
- **D9 — Closed albums (EC-035-2).** Invites are allowed while the album is closed. Closed means closed to uploads (US-036-04), and the link still shows the album. f-email does not check status. The public page gets a "This album is closed." line under the title when status = closed. Visitors with old links see it.
- **D10 — Telemetry `album_shared` (TA-10.2).** Server-only and property-free. It is logged by `InviteToAlbumHandler` after the publish, through `WaTelemetryReporter.LogEvent`. It is added to the closed set.
- Onion: the command, handler, ports and email handler go in `wa.application`; the EF query in `wa.infrastructure/Persistence`; the route in `wa.api`; DI and dispatch in `wa.workers` (TA-0.2). No NuGet/npm package, no migration, no env var, no new limit.

## 3. Implementation Plan

Run after each backend step: `dotnet build ProtoDrop.slnx -warnaserror` (zero-warning build; use the sln/slnx at repo root).

1. **Domain closed sets.**
   - `src/wa.domain/EventType.cs`: append the 22nd member `AlbumInvited` with `[JsonPropertyName("album.invited")]`, then a summary line ("The 22nd (AlbumInvited) for US-035-01"). Add a comma after `AlbumStatusChanged`.
   - `src/wa.domain/Telemetry/TelemetryEvents.cs`: add `public const string AlbumShared = "album_shared";` after `AlbumItemViewed` (line 76) with a `<summary>` ("US-035-01, F-ALB-002: an owner sent album invites; server-only, carries no properties."). Append it to `Events` (line 101). Change "(40 total)" → "(41 total)" (line 109).
   - Tests: `tests/wa.domain.unit/Events/EnvelopeShapeTests.cs` gets tuple `(EventType.AlbumInvited, "album.invited")`, `21` → `22`, and a comment clause "22nd (AlbumInvited) for US-035-01". `tests/wa.domain.unit/Telemetry/TelemetryEventsTests.cs` gets `"album_shared"` in the expected set, `40` → `41` and the "33 events" comments → 34. `tests/wa.application.unit/Telemetry/WaTelemetryReporterTests.cs:114` gets `40` → `41` and its comment → 34 events.
   - Verify: `dotnet test tests/wa.domain.unit`.
2. **Application — invite use case.**
   - `AlbumValidationException.cs`: add `ForEmailsRequired()` → ("emails", "Add at least one email address."), `ForEmailsInvalid()` → ("emails", "Enter full email addresses, separated by commas.") and `ForTooManyEmails(int max)` → ("emails", $"You can invite at most {max} people at once.").
   - CREATE `src/wa.application/UseCases/Albums/AlbumInviteAddresses.cs`: `internal static partial class` with `Normalize(IReadOnlyList<string?> raw)` → `IReadOnlyList<string>` (D2). The snippet is in §4.
   - CREATE `InviteToAlbumCommand.cs`: `InviteToAlbumCommand(Guid OwnerId, Guid AlbumId, IReadOnlyList<string?> Emails) : IRequest<InviteToAlbumResult>` and `InviteToAlbumResult(Guid AlbumId, int Invited)`, with XML docs.
   - CREATE `InviteToAlbumHandler.cs`, ctor `(IAlbumContributionStore store, IOwnerPlanLimits ownerLimits, IEventPublisher events, WaTelemetryReporter telemetry, TimeProvider time)`. Order: Normalize, then `AlbumContributionAccess.OwnedAsync`, then limits (D3), then publish (D4), then `LogEvent(TelemetryEvents.AlbumShared)`. There is no status check (D9). The snippet is in §4.
   - `GetMyAlbumQuery.cs:20`: append `int MaxEmails` to `GetMyAlbumResult` (with `<param>`). `GetMyAlbumHandler.cs:21`: pass `limits.MaxEmails`.
   - CREATE `tests/wa.application.unit/Albums/InviteToAlbumHandlerTests.cs`. Use `AlbumWorld` plus `new WaTelemetryReporter(<recording ILogger>, new byte[32])` (the Recorder pattern in `GetAlbumItemUrlHandlerTests.cs:133`), and set `_w.Limits.Limits.MaxEmails = 3`. Facts:
     - `TwoAddresses_OneEventWithBoth_AlbumShared` (AC-035-1): `["a@x.com, B@x.com"]` publishes one AlbumInvited event; payload emails `["a@x.com","b@x.com"]`; partition key = album id; result Invited = 2; the logger has `album_shared`.
     - `Duplicates_NormalizedAndDeduped`: `["A@x.com; a@x.com", " a@x.com "]` → emails `["a@x.com"]`.
     - `OwnerOwnAddress_Kept` (EC-035-1): the owner's address stays in the payload. Seed any address; there is no self-skip logic, so the fact pins that nothing filters it.
     - `AtLimit_Passes_OverLimit_400` (EC-035-4): 3 addresses pass. 4 throw field `emails` and nothing is published.
     - Theory `Invalid_FieldEmails`: `[]`, `["  "]`, `["a@x.com, nope"]`, `["Maria <m@x.com>"]` → `AlbumValidationException` field `emails`, nothing published.
     - `NotOwner_NotFound`: `AlbumContributionException` NotFound, nothing published.
     - `ClosedAlbum_StillInvites` (D9).
   - `tests/wa.application.unit/Albums/GetMyAlbumHandlerTests.cs`: in `Owner_GetsCountsAndLimits`, also assert `r.MaxEmails == _w.Limits.Limits.MaxEmails`. Set a non-zero value first.
   - Verify: `dotnet test tests/wa.application.unit` with the test filter "FullyQualifiedName~Albums|FullyQualifiedName~Telemetry".
3. **API route.** In `src/wa.api/Endpoints/AlbumEndpoints.cs`, add the record `InviteToAlbumRequest(List<string?>? Emails)` after `InviteContributorRequest` (line 20). Add the `MapPost("/api/v1/albums/{id}/invite", …)` route in `MapContributionRoutes` right after the contributors route (line 186), as the §4 snippet shows. The `/contributors` mapping is the model. In the GET detail (line 203), add `maxEmails = r.MaxEmails` inside `limits`. Update the class summary with a US-035-01 line.
   - CREATE `tests/wa.api.integration/AlbumInviteEndpointTests.cs : AlbumContributionHost` (the host is at `AlbumContributionEndpointTests.cs:26`; the owner is on the pro plan). A private helper reads the pro plan `maxEmails` from `Plan.LimitsJson` (like `ProQuotaAsync`, line 196). Facts:
     - `AC035_1_TwoAddresses_202_OneEvent`: body `{"emails":["ana@x.com, bo@x.com","Ana@x.com"]}` → 202, `invited` 2. Exactly one AlbumInvited event in `Publisher.Published`; its payload emails are `["ana@x.com","bo@x.com"]` and its albumId is `Album.Id`.
     - `EC035_1_OwnerOwnAddress_Accepted`: `album-owner@x.com` → 202, and it is in the payload.
     - `EC035_4_OverMaxEmails_400_FieldEmails_NoEvent`: maxEmails+1 distinct addresses → 400 `VALIDATION` with `errors[0].field == "emails"` and no event.
     - `InvalidAddress_400_NoEvent`.
     - `ClosedAlbum_StillAccepted` (`SetAlbumAsync(AlbumStatus.Closed)`).
     - `NoSession_401_OtherUser_404_Malformed_404`.
     - `GateOff_FeatureDisabled` (`StartAsync(gateOn: false)`, the same shape as `AlbumStatusEndpointTests.GateOff_Patch_FeatureDisabled`).
     - `Detail_CarriesMaxEmails`: GET `/api/v1/albums/{id}` gives limits.maxEmails = the plan value.
   - Verify (nightly rule: only the affected classes): `dotnet test tests/wa.api.integration` with the test filter "FullyQualifiedName~AlbumInviteEndpointTests|FullyQualifiedName~AlbumStatusEndpointTests" (Docker running).
4. **f-email: store, template, handler.**
   - CREATE `src/wa.application/UseCases/Albums/Interfaces/IAlbumShareEmailStore.cs`: `Task<AlbumShareEmailContext?> GetAsync(Guid albumId, CancellationToken ct)` and `public sealed record AlbumShareEmailContext(string AlbumTitle, string LinkId, string OwnerEmail, string OwnerDisplayName)`. Document OwnerEmail/OwnerDisplayName as PII (TA-9.4).
   - CREATE `src/wa.infrastructure/Persistence/AlbumShareEmailStore.cs`: the same shape as `AlbumInviteEmailStore.cs` (factory per call). Join `Album` to `AppUser` on `OwnerAppUserId` where `a.Id == albumId`, AsNoTracking, `FirstOrDefaultAsync`.
   - CREATE `src/wa.workers/Emails/templates/album-invite/en.html` and en.txt. Copy the layout and inline styles of `album-contributor-invite/en.html` and change the content (D7). Use only these placeholders: `{{AlbumTitle}}`, `{{OwnerName}}`, `{{CtaUrl}}`, `{{UnsubscribeUrl}}`. HTML `<title>You're invited to {{AlbumTitle}}</title>`; h1 "You're invited to {{AlbumTitle}}"; p "From {{OwnerName}}"; p "No account is needed."; button "Open album"; unsubscribe link. The text version has the same lines, plus the CTA URL after "Open the album:" and the unsubscribe URL after "Unsubscribe:". Use the HTML entity `&#39;` or a plain `'` in HTML; both are fine. Both files are copied by the existing `Content Include="Emails\templates\**\*"` (`src/wa.workers/wa.workers.csproj:14`, `tests/wa.api.integration/wa.api.integration.csproj:18`). No csproj change.
   - CREATE `src/wa.application/UseCases/Albums/SendAlbumShareEmailHandler.cs`: `public sealed partial class … : IEmailEventHandler`, `Kind = "album_invite"`, `Folder = "album-invite"`, `public static string NotifiedJobKey(Guid eventId, int index) => $"album-invite:{eventId:n}:{index}";`. The ctor matches `SendAlbumContributorInviteEmailHandler.cs:56-78` with `IAlbumShareEmailStore` in place of `IAlbumInviteEmailStore`. `HandleAsync` follows D4–D7; the outline is in §4. Logs carry only ids and the address index; never the address, title or name. Copy the usings from the contributor handler and add `System.Runtime.ExceptionServices`.
   - CREATE `tests/wa.application.unit/Albums/SendAlbumShareEmailHandlerTests.cs`. Copy the scaffolding of `SendAlbumContributorInviteEmailHandlerTests.cs` (temp template root, Markers/Suppressions/Mail stubs, a stub `IAlbumShareEmailStore`). The Suppressions stub takes a set of suppressed addresses and records the `senderEmail` it was called with. Facts:
     - `TwoAddresses_TwoEmails_LinkSubjectFrom` (AC-035-1): 2 mails. Subject `You're invited to Summer`. The text body contains `https://protodrop.com/album/abcd2345`, `From Ana` and `/unsubscribe/`, and no `{{`.
     - `Suppressed_Skipped_KeyIsOwnerEmail` (AC-035-4): only the other address is sent, and the suppression call used the owner email.
     - `Redelivery_SendsNothingMore`: the same envelope twice → 2 mails in total.
     - `OneFails_OthersStillSent_ThenThrows` (D5): the Mail stub throws for one address on attempt 1. The other is sent, the handler throws, and the failing address has no marker.
     - `FinalAttempt_PublishesEmailFailed` (attempt 5 of 5): an EmailFailed event with `kind = "album_invite"`.
     - `BlankDisplayName_FallsBackToLocalPart`: "From ana" for `ana@example.com`.
     - `TitleCannotInjectPlaceholder`: title `{{OwnerName}}<b>` → HTML has the literal `{{OwnerName}}&lt;b&gt;`, not the name.
     - `MissingAlbum_OrBadPayload_SendsNothing`.
     - `NoSecret_Throws`.
   - Verify: `dotnet test tests/wa.application.unit` with the test filter FullyQualifiedName~SendAlbumShareEmailHandlerTests.
5. **Workers wiring.**
   - `src/wa.workers/WorkerServices.cs`: after line 267, register `IAlbumShareEmailStore` → `AlbumShareEmailStore` (singleton, factory) and the `SendAlbumShareEmailHandler` singleton (the same argument list as lines 258-267). Pass it to the dispatcher (line 274) after the contributor handler.
   - `src/wa.workers/EmailEnvelopeDispatcher.cs`: add the ctor param `SendAlbumShareEmailHandler albumShareHandler` after `albumInviteHandler` (line 40), with a field and a `<param>` doc. Add the arm `EventType.AlbumInvited => _albumShareHandler,` (after line 79) and the summary line "US-035-01: AlbumInvited → SendAlbumShareEmailHandler (album invite, recipient audience)."
   - Tests:
     - `tests/wa.workers.unit/Email/EmailTriggersTests.cs`: the two positional ctor calls at lines 135 and 161 each get one more `null!` **before** the logger (line 161: `…, handler, null!, NullLogger…`). Add the fact `Dispatcher_AlbumInvited_ReachesTheShareHandler`, a copy of lines 150-178 with a recording `IAlbumShareEmailStore`.
     - `tests/wa.workers.unit/Email/EmailAudienceClassificationTests.cs`: `[typeof(SendAlbumShareEmailHandler)] = Recipient`, `["album-invite"] = Recipient`, `[EventType.AlbumInvited] = Recipient`.
     - `tests/wa.workers.unit/WorkerServicesTests.cs`: `SendAlbumShareEmailHandler_Resolves`, a copy of lines 153-162.
   - Verify: `dotnet test tests/wa.workers.unit`.
6. **Email integration (real stores, real templates, SQL).** CREATE `tests/wa.api.integration/AlbumInviteEmailIntegrationTests.cs`, a copy of the `AlbumContributorInviteEmailIntegrationTests.cs` scaffolding (SharedMsSql, `AppDbContextFactory`, `CapturingEmailSender`, `NullPublisher`, real `EmailStore`, `CollectionEmailStore`, and `AlbumShareEmailStore`; template root `AppContext.BaseDirectory/Emails/templates`). Seed: owner `album-owner@example.com`, DisplayName "Ana"; album "Summer", LinkId `abcd2345`. Facts:
   - `AC035_1_TwoInvites_BothSent_WorkingLink_RedeliveryNoop`: the subject, `/album/abcd2345` in both bodies, no `{{`, 2 sent after two deliveries.
   - `AC035_4_SuppressedForThisOwner_NotSent_OtherOwnerUnaffected`: seed `EmailSuppression { Address = "bo@example.com", SenderEmail = "album-owner@example.com" }` and `{ Address = "cy@example.com", SenderEmail = "someone-else@example.com" }`. An invite to bo, cy and ana sends to ana and cy only.
   - Verify: `dotnet test tests/wa.api.integration` with the test filter FullyQualifiedName~AlbumInviteEmailIntegrationTests.
7. **Web — client.** `src/wa.web/src/features/albums/contribution.ts`:
   - Add `maxEmails: number | null` to `MyAlbum` (line 28). In `loadMyAlbum` (lines 100-110), read dto.limits.maxEmails (a positive integer, else null). Change the dto cast to `Omit<MyAlbum, 'limits' | 'maxEmails'>`.
   - Add `export type AlbumInviteOutcome = { kind: 'invited'; count: number } | { kind: 'invalid' } | { kind: 'notFound' } | { kind: 'error' }`.
   - Add `inviteToAlbum(albumId: string, emails: string[])`: POST `${API_BASE}/albums/${albumId}/invite`, `credentials: 'include'`, JSON `{ emails }`, the traceparent header. 202 → `invited` with `count` from body.invited (fallback emails.length); 400 → invalid; 404 → notFound; else or throw → error.
   - Tests in `contribution.test.ts`: an it.each over 202/400/404/500, a fact for body and credentials, and a fact that `loadMyAlbum` reads maxEmails (and gives null when it is absent).
8. **Web — Share section.** CREATE `src/wa.web/src/features/albums/AlbumShareSection.tsx`, props `{ albumId: string; linkId: string; maxEmails: number | null; onNotFound: () => void }`. Render:
   - `<section className="cp-form al-share" aria-labelledby="al-share-title">` with h2 `id="al-share-title"` and `className="mf-collections-heading"` (albums.share.heading).
   - `<CollectLinkField url={albumUrl(linkId)} />`.
   - A `<form noValidate>` with label/input `id="al-share-emails"` (`className="cc-input"`, `type="text"`, `inputMode="email"`, `autoComplete="off"`). The help line `id="al-share-help"` is albums.share.emailHelp. The error line `id="al-share-error"` (`cp-field-error`, `role="alert"`). `aria-describedby` / `aria-invalid` work as in the contributor field at `AlbumDetailPage.tsx:170-174`.
   - A `cp-problem` alert, a `p.al-added role="status"` for the success line, and the submit `btn-secondary` (albums.share.inviteButton, disabled while sending).
   - Submit: `parseRecipients(value)`. Empty, or any `!validateAddress` → emailInvalid. `maxEmails !== null && list.length > maxEmails` → tooMany `{ max }`, with **no request**. Else `inviteToAlbum`. On invited → clear the field and set albums.share.invited with `{ count }`; invalid → emailInvalid; notFound → `onNotFound()`; error → inviteFailed.
   - `AlbumDetailPage.tsx`: render `<AlbumShareSection albumId={id} linkId={album.linkId} maxEmails={album.maxEmails} onNotFound={() => setPhase({ kind: 'notFound' })} />` right after the summary card's closing `</div>` (line 157), **for active and closed albums** (D9). Leave the contributor form ids (`al-email`, `.al-invite`) untouched; the existing tests select them.
   - CREATE `AlbumShareSection.test.tsx` (the jsdom pattern from `AlbumDetailPage.test.tsx:1-30`). Cases:
     - The copy field shows `http://localhost:3000/album/abcd2345`. Use window.location.origin for the expected value; do not hard-code it.
     - Two addresses with a duplicate → one POST with `{ emails: ['a@x.com','b@x.com'] }` and the status "Invites sent to 2 people."
     - More than maxEmails → the tooMany alert and no fetch.
     - An invalid token → emailInvalid and no fetch.
     - A 500 → inviteFailed.
     - A 404 → onNotFound called.
   - `AlbumDetailPage.test.tsx`: the `album()` fixture gains `maxEmails: 20` in limits. Add one fact: the Share heading and `#al-share-emails` render for an active album and **also for a closed one**.
9. **Web — closed note on the public page (EC-035-2).** `AlbumPage.tsx` (line 83): under the `<h1>` add `{phase.status === 'closed' && <p className="rp-sub">{i18n.t('albums.page.closed')}</p>}`. In `AlbumPage.test.tsx`, add one fact: a closed public album shows "This album is closed." and the grid still mounts.
10. **i18n (8 bundles).** Add these keys after albums.detail.reopenedAnnounce, and albums.page.closed after albums.page.loading, in `src/wa.web/src/core/i18n/locales/{en,de,es,fr,it,nl,pt,tr}.json`. Give real translations in each locale: `localeQuality.test.ts` refuses English copies, changed `{{placeholders}}`, and `!`. For albums.page.closed, reuse each locale's existing albums.contribute.closed value. English values:

    | Key | en |
    |---|---|
    | albums.share.heading | Share |
    | albums.share.emailLabel | Email addresses |
    | albums.share.emailHelp | Separate addresses with commas. |
    | albums.share.emailInvalid | Enter full addresses, like name@example.com, separated by commas. |
    | albums.share.tooMany | You can invite up to {{max}} people at once. |
    | albums.share.inviteButton | Invite |
    | albums.share.invited_one | Invite sent to {{count}} person. |
    | albums.share.invited_other | Invites sent to {{count}} people. |
    | albums.share.inviteFailed | The invites could not be sent. Try again. |
    | albums.page.closed | This album is closed. |

    Verify: `cd src/wa.web && npm run lint && npm run test:run && npm run build`.
11. **Docs (same commit).**
    - `docs/03-technical-architecture.md`:
      - TA-4.2: a new row `| 41 | POST /api/v1/albums/{id}/invite | cookie, owner | … |` after row 35 (line 557). Describe the D1 contract (body, 202 `{ id, invited }`, 400 field `emails` incl. MAX_EMAILS, 404, gate) and the emits (album.invited, album_shared).
      - TA-5.3: a row after album.status_changed (line 670): partition key albumId; payload `{ albumId, emails[] }` (normalized, deduped, ≤ MAX_EMAILS; addresses = PII; f-email audience Recipient, one email per address, marker `album-invite:{eventId}:{index}`); emitted by `InviteToAlbumHandler` (F-ALB-002 US-035-01); 22nd member.
      - TA-10.2 events line 891: add `album_shared` (F-ALB-002, server-only, property-free).
    - `docs/REPO-FACTS.md`:
      - §1 Telemetry: add `album_shared` and set the header count to what the source has.
      - §1 Event types: add album.invited and set the header to 22 members.
      - §2: a row `| Albums | /api/v1/albums/{id}/invite (owner, feature.albums gate; body { emails[] }; US-035-01) | POST |` and bump the mapping count by 1.
      - §3 f-email audience line: add `SendAlbumShareEmailHandler` (recipient, folder `album-invite`).
12. **Full gate (AGENT.md §4)**, except the full integration run (nightly rule; steps 3 and 6 ran the affected classes). Also run `node ../../scripts/check-telemetry-pii.mjs` and `node ../../scripts/check-telemetry-pii.mjs selftest` from src/wa.web. Commit once: `feat: T-035-01 Invite people to my album by email`.

AC/EC → test map: AC-035-1 → step 2 `TwoAddresses…`, step 3 `AC035_1…`, step 4 `TwoAddresses…`, step 6 `AC035_1…`, step 8 two-address case. AC-035-4 / FR-035-5 → step 4 `Suppressed…`, step 6 `AC035_4…`. EC-035-1 → steps 2 and 3 owner-address facts. EC-035-2 → step 9 fact (+ step 3 `ClosedAlbum_StillAccepted`). EC-035-4 → step 2 limit fact, step 3 `EC035_4…`, step 8 tooMany case. FR-035-4 → existing `/album/{linkId}` page (no change). Duplicates → step 2, step 3 AC035_1 payload.

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `src/wa.domain/EventType.cs` | MODIFY | 22nd member `AlbumInvited` (wire name album.invited) + summary |
| `src/wa.domain/Telemetry/TelemetryEvents.cs` | MODIFY | `AlbumShared` const, Events array, 41 total |
| `src/wa.application/UseCases/Albums/AlbumValidationException.cs` | MODIFY | `ForEmailsRequired`, `ForEmailsInvalid`, `ForTooManyEmails(int)` (field `emails`) |
| `src/wa.application/UseCases/Albums/AlbumInviteAddresses.cs` | CREATE | `Normalize` (D2) |
| `src/wa.application/UseCases/Albums/InviteToAlbumCommand.cs` | CREATE | Command + result records |
| `src/wa.application/UseCases/Albums/InviteToAlbumHandler.cs` | CREATE | Normalize → owner → MAX_EMAILS → publish → album_shared |
| `src/wa.application/UseCases/Albums/GetMyAlbumQuery.cs` | MODIFY | `GetMyAlbumResult` + `int MaxEmails` |
| `src/wa.application/UseCases/Albums/GetMyAlbumHandler.cs` | MODIFY | Pass `limits.MaxEmails` |
| `src/wa.application/UseCases/Albums/Interfaces/IAlbumShareEmailStore.cs` | CREATE | Port + `AlbumShareEmailContext` |
| `src/wa.application/UseCases/Albums/SendAlbumShareEmailHandler.cs` | CREATE | f-email handler (D4–D7) |
| `src/wa.infrastructure/Persistence/AlbumShareEmailStore.cs` | CREATE | Album ⋈ AppUser by album id |
| `src/wa.workers/Emails/templates/album-invite/en.html` | CREATE | Invite HTML (D7) |
| `src/wa.workers/Emails/templates/album-invite/en.txt` | CREATE | Invite text (D7) |
| `src/wa.workers/EmailEnvelopeDispatcher.cs` | MODIFY | Ctor param + `AlbumInvited` arm |
| `src/wa.workers/WorkerServices.cs` | MODIFY | Register store + handler; pass to dispatcher |
| `src/wa.api/Endpoints/AlbumEndpoints.cs` | MODIFY | `InviteToAlbumRequest`, POST invite route, limits.maxEmails in GET detail |
| `src/wa.web/src/features/albums/contribution.ts` | MODIFY | `MyAlbum.maxEmails`, `AlbumInviteOutcome`, `inviteToAlbum` |
| `src/wa.web/src/features/albums/AlbumShareSection.tsx` | CREATE | Copy field + emails form (step 8) |
| `src/wa.web/src/features/albums/AlbumDetailPage.tsx` | MODIFY | Render the share section (active and closed) |
| `src/wa.web/src/features/albums/AlbumPage.tsx` | MODIFY | Closed note under the title (EC-035-2) |
| `src/wa.web/src/core/i18n/locales/en.json` | MODIFY | 10 keys (step 10) |
| `src/wa.web/src/core/i18n/locales/de.json` | MODIFY | same 10 keys |
| `src/wa.web/src/core/i18n/locales/es.json` | MODIFY | same 10 keys |
| `src/wa.web/src/core/i18n/locales/fr.json` | MODIFY | same 10 keys |
| `src/wa.web/src/core/i18n/locales/it.json` | MODIFY | same 10 keys |
| `src/wa.web/src/core/i18n/locales/nl.json` | MODIFY | same 10 keys |
| `src/wa.web/src/core/i18n/locales/pt.json` | MODIFY | same 10 keys |
| `src/wa.web/src/core/i18n/locales/tr.json` | MODIFY | same 10 keys |
| `tests/wa.domain.unit/Events/EnvelopeShapeTests.cs` | MODIFY | Tuple, 21 → 22, comment |
| `tests/wa.domain.unit/Telemetry/TelemetryEventsTests.cs` | MODIFY | `album_shared`, 40 → 41, 34 events |
| `tests/wa.application.unit/Telemetry/WaTelemetryReporterTests.cs` | MODIFY | 40 → 41 (line 114) |
| `tests/wa.application.unit/Albums/InviteToAlbumHandlerTests.cs` | CREATE | Step 2 facts |
| `tests/wa.application.unit/Albums/GetMyAlbumHandlerTests.cs` | MODIFY | Assert `MaxEmails` |
| `tests/wa.application.unit/Albums/SendAlbumShareEmailHandlerTests.cs` | CREATE | Step 4 facts |
| `tests/wa.workers.unit/Email/EmailTriggersTests.cs` | MODIFY | Two ctor calls + dispatch fact |
| `tests/wa.workers.unit/Email/EmailAudienceClassificationTests.cs` | MODIFY | Handler, folder, event type = Recipient |
| `tests/wa.workers.unit/WorkerServicesTests.cs` | MODIFY | `SendAlbumShareEmailHandler_Resolves` |
| `tests/wa.api.integration/AlbumInviteEndpointTests.cs` | CREATE | Step 3 facts |
| `tests/wa.api.integration/AlbumInviteEmailIntegrationTests.cs` | CREATE | Step 6 facts |
| `src/wa.web/src/features/albums/contribution.test.ts` | MODIFY | `inviteToAlbum` + maxEmails facts |
| `src/wa.web/src/features/albums/AlbumShareSection.test.tsx` | CREATE | Step 8 cases |
| `src/wa.web/src/features/albums/AlbumDetailPage.test.tsx` | MODIFY | Fixture maxEmails + share-section fact |
| `src/wa.web/src/features/albums/AlbumPage.test.tsx` | MODIFY | Closed-note fact |
| `docs/03-technical-architecture.md` | MODIFY | TA-4.2 #41, TA-5.3 row, TA-10.2 name (step 11) |
| `docs/REPO-FACTS.md` | MODIFY | Telemetry, event types, route, f-email audience (step 11) |

**Snippets (shape-valid C#; the Coder may fix details).**

`AlbumInviteAddresses.cs`:
```csharp
internal static partial class AlbumInviteAddresses
{
    /// <summary>F-TRF-002-5: split, trim, lowercase, de-dup in first-seen order. One invalid address refuses the whole send (D2).</summary>
    internal static IReadOnlyList<string> Normalize(IReadOnlyList<string?> raw)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in raw)
        {
            if (string.IsNullOrWhiteSpace(item)) continue;
            foreach (var token in Separators().Split(item))
            {
                if (token.Length == 0) continue;
                var email = token.ToLowerInvariant();
                if (email.Length > CollectionEntry.SenderEmailMaxLength || !IsValidEmail(email)) throw AlbumValidationException.ForEmailsInvalid();
                if (seen.Add(email)) result.Add(email);
            }
        }
        return result.Count == 0 ? throw AlbumValidationException.ForEmailsRequired() : result;
    }

    // Same rule as InviteAlbumContributorHandler.IsValidEmail: the parsed address must equal the input.
    private static bool IsValidEmail(string email) { try { return new MailAddress(email).Address == email; } catch (FormatException) { return false; } }

    [GeneratedRegex(@"[\r\n,;\s]+")]
    private static partial Regex Separators();
}
```

`InviteToAlbumHandler.Handle` body:
```csharp
var emails = AlbumInviteAddresses.Normalize(request.Emails);
var album = await AlbumContributionAccess.OwnedAsync(_store, request.AlbumId, request.OwnerId, cancellationToken);
var limits = await _ownerLimits.ForOwnerAsync(album.OwnerAppUserId, cancellationToken);
if (emails.Count > limits.MaxEmails) throw AlbumValidationException.ForTooManyEmails(limits.MaxEmails); // inclusive cap (TA-3.4)

await _events.PublishAsync(new EventEnvelope
{
    EventId = Guid.NewGuid(),
    Type = EventType.AlbumInvited,
    Version = 1,
    OccurredAtUtc = _time.GetUtcNow().UtcDateTime,
    CorrelationId = AlbumCorrelation.Current(),
    PartitionKey = album.Id.ToString("n"),
    Payload = new { albumId = album.Id, emails = emails.ToArray() }
}, cancellationToken);
_telemetry.LogEvent(TelemetryEvents.AlbumShared);
return new InviteToAlbumResult(album.Id, emails.Count);
```

Route (in `MapContributionRoutes`, after the `/contributors` mapping):
```csharp
// US-035-01 (TA-4.2 #41, FR-035-1): POST /api/v1/albums/{id}/invite — owner only; body { emails[] } -> 202 { id, invited }. Open or closed album (closed = no new uploads).
endpoints.MapPost("/api/v1/albums/{id}/invite", async (string id, InviteToAlbumRequest? req, HttpContext ctx, ISender sender, CancellationToken ct) =>
{
    if (SessionUser(ctx) is not { } userId) return Unauthenticated();
    var albumId = AlbumIdOf(id);
    return await Guard(async () =>
    {
        var r = await sender.Send(new InviteToAlbumCommand(userId, albumId, req?.Emails ?? []), ct);
        return Results.Json(new { id = r.AlbumId.ToString("n"), invited = r.Invited }, statusCode: 202);
    });
}).RequireFeature(FeatureGates.Albums);
```

`SendAlbumShareEmailHandler.HandleAsync` outline:
```csharp
// 1. payload: albumId (Guid string) + emails (array of non-empty strings) — else LogInvalidPayload, return.
// 2. context = await _store.GetAsync(albumId, ct); null -> LogAlbumMissing(albumId), return. No status check (D9).
// 3. secret = _config["Wa:Jwt:Secret"]; empty -> throw InvalidOperationException (retried; the unsubscribe link needs it).
// 4. suppressed = await _suppressions.GetSuppressedAddressesAsync(emails, context.OwnerEmail, ct);
// 5. ownerName = context.OwnerDisplayName.Trim(); if empty -> context.OwnerEmail.Split('@')[0].
//    ctaUrl = $"{publicOrigin}/album/{context.LinkId}"; subject = $"You're invited to {SingleLine(context.AlbumTitle)}".
// 6. Exception? first = null;
//    for (var i = 0; i < emails.Count; i++) {
//        var to = emails[i];
//        if (suppressed.Contains(to)) continue;
//        var key = NotifiedJobKey(envelope.EventId, i);
//        if (await _markers.WasNotifiedAsync(key, ct)) continue;
//        render html/txt with UnsubscribeToken.Create(to, context.OwnerEmail, keyBytes);
//        try { await _emailSender.SendAsync(new EmailMessage(to, subject, html, txt, fromAddress, null), ct); }
//        catch (Exception ex) { LogSendFailed(_logger, ex, albumId, i, attempt);
//            if (attempt == maxDeliveryCount) { publish EmailFailed { albumId, to, attempt = maxDeliveryCount, reason = ex.GetType().Name, kind = Kind } (partition albumId); _telemetry.LogEvent(TelemetryEvents.DlqCount); _telemetry.EmailFailures1h(); }
//            first ??= ex; continue; }
//        await _markers.MarkNotifiedAsync(key, now, ct);
//        publish EmailSent { albumId, to, attempt, kind = Kind } (partition albumId); _telemetry.LogEvent(TelemetryEvents.EmailSent);
//    }
// 7. if (first is not null) ExceptionDispatchInfo.Capture(first).Throw();
// Render: replace {{CtaUrl}} and {{UnsubscribeUrl}} first; then one GeneratedRegex pass over \{\{(AlbumTitle|OwnerName)\}\} with encode(value).
```

**Existing code and context per MODIFY file**

- `src/wa.domain/EventType.cs:116-122`: the last member is `[JsonPropertyName("album.status_changed")] AlbumStatusChanged` with the "21st member" summary. Class summary lines 13-14 list the album members. `EventTypeConverter` maps by reflection, so it needs no change.
- `src/wa.domain/Telemetry/TelemetryEvents.cs:75-76` (`AlbumItemViewed`), `:101` (the end of `Events`), `:109` ("40 total").
- `src/wa.application/UseCases/Albums/AlbumValidationException.cs`: private ctor `(string field, string message)`. Add the factories after `ForStatusInvalid()`.
- `src/wa.application/UseCases/Albums/GetMyAlbumQuery.cs:20`: `public sealed record GetMyAlbumResult(Guid Id, string LinkId, string Title, byte Status, int ItemCount, long SizeBytes, long? MaxSizeBytes, long MaxTransferSize, long MaxSingleFile);`. Its only constructor call is `GetMyAlbumHandler.cs:21`.
- `src/wa.application/UseCases/Albums/GetMyAlbumHandler.cs:21`: `return new GetMyAlbumResult(…, limits.MaxTransferSize, limits.MaxSingleFile);`. `limits` is a `LimitsRecord` (`MaxEmails` at `src/wa.domain/LimitsRecord.cs:34`).
- `src/wa.api/Endpoints/AlbumEndpoints.cs`: records at lines 12-29; the `/contributors` route at 177-186; the GET detail `limits = new { maxTransferSize = r.MaxTransferSize, maxSingleFile = r.MaxSingleFile }` at 203; `Guard` at 287-313 maps `AlbumValidationException` → 400 with `ProblemFieldError(ex.Field, …)` and NotFound → 404.
- `src/wa.workers/EmailEnvelopeDispatcher.cs`: positional primary ctor at 33-42 (`…, SendAlbumContributorInviteEmailHandler albumInviteHandler, ILogger<EmailEnvelopeDispatcher> logger`); fields at 45-53; switch at 72-81. Callers: `WorkerServices.cs:270-275`, `EmailTriggersTests.cs:135` and `:161`.
- `src/wa.workers/WorkerServices.cs:256-275`: the contributor store and handler registration (copy that block), then the dispatcher construction.
- `src/wa.web/src/features/albums/contribution.ts`: `MyAlbum` at 28-37; `loadMyAlbum` at 100-110 (`const dto = (await res.json()) as Omit<MyAlbum, 'limits'> & { limits?: unknown }`); `inviteContributor` at 112-128 is the fetch pattern (API_BASE, getTraceParent are imported at 1-3).
- `src/wa.web/src/features/albums/AlbumDetailPage.tsx`: imports at 1-10; the summary card ends at line 157 (`</div>` after the `al-added` status line); the contributor form at 165-182 is `{!closed && …}`. Add the imports for `AlbumShareSection`.
- `src/wa.web/src/features/albums/AlbumPage.tsx:80-87`: the open-album branch `<section className="rp rp-album"> <h1 className="rp-heading">{phase.title}</h1> <Suspense>…`. phase.status is already in `PublicAlbumOutcome` (`publicAlbum.ts:12`).
- Locale JSON: en albums.page.loading at line 856, albums.contribute.closed at 877, albums.detail.reopenedAnnounce at 898. The other bundles have the same order (line 896 = albums.detail.closedNote in all 8). `init.test.ts` checks key parity and the 3-segment scheme.
- Test files: `EnvelopeShapeTests.cs:42-49`, `TelemetryEventsTests.cs:15-39`, `WaTelemetryReporterTests.cs:114`, `EmailAudienceClassificationTests.cs:26-35/37-49/71-74`, `EmailTriggersTests.cs:135,150-190`, `WorkerServicesTests.cs:153-162`, `GetMyAlbumHandlerTests.cs:14-21`, `AlbumDetailPage.test.tsx:11-13` (the `album()` fixture), `contribution.test.ts:60-71`.
- `docs/03-technical-architecture.md`: TA-4.2 row 35 at line 557; TA-5.3 album.status_changed at line 670; TA-10.2 events at line 891. `docs/REPO-FACTS.md`: telemetry §1 lines 17-23, event types 27-28, §2 header 42 and the album rows 62-64, f-email audience line 94.

## 4. Open Questions / Risks

- **"Per-address event" wording.** The story says "per-address album.invited event", but the F-ALB-002 tech note fixes the payload as `{ albumId, emails[] }`. The plan keeps one event per send and makes delivery and dedup per address (D4). If the owner wants one event per address, only the handler loop and the publish change.
- **Abuse surface.** An owner can send any number of sends, each ≤ MAX_EMAILS. There is no per-owner invite rate limit; the WAF rule covers only `/api/v1/public/*`. The surface is the same as transfers and is Pro-gated. Rate limiting is not in the spec, so it is not added here. Flag it for F-XCT hardening if needed.
- **Not in this task:**
  - The "This link doesn't expire." helper on the share screen and in the email belongs to US-035-02 (FR-035-2, AC-035-3). That story will add one i18n key and one template line.
  - Org name and logo in the email belong to US-035-03.
- **English-only template**, the same as the contributor invite. Recipients have no language preference. If localization is wanted later, it means `TemplateLocaleResolver` with a sender-locale source, which is not defined yet.
- **Shared suppression row.** An address that unsubscribed from this owner's contributor invite is also suppressed for album invites (same key, F-TRF-006-5). That matches the spec rule, but the owner gets no feedback; by design, the 202 does not reveal suppression.
- **REPO-FACTS header counts** were already behind the source (telemetry, event types). Step 11 sets them to the source values, which fixes the stale numbers as a side effect.
