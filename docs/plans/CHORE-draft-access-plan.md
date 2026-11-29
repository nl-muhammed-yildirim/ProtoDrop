# CHORE-draft-access plan — sent-transfer contract for public links

## 1. Goal

A public transfer link resolves once its transfer has been sent; before that it answers like an unknown link. An owned draft is sent by its owner. The pre-send form hands out the link only as part of sending it.
**Exit check:** the tests in §3 pass; responses for Active, Scheduled, Expired, DownloadLimit, Deleted and unknown links are byte-for-byte unchanged (after CHORE-recipient-gate).

## 2. Design & Decisions

No schema, package, env var, limit, ProblemCode, telemetry name, TTL or locale string changes. **Coding starts only after the owner confirms decisions 1–4** (working assumptions; nothing in them is confirmed yet).

```
DECISION 1: Does a public link answer like an unknown link until its transfer is sent?
CONTEXT: FR-002-1 mints the link at finalize; FR-002-3 shows it before send. Applies to endpoints 4, 5, 6 and 7.
OPTIONS:
  A) Yes: 404 with the unknown-link body (FR-003-9) — one rule for every public route; links work only after send
  B) No: keep resolving before send — no change for senders who share early
RECOMMEND: A — password, note, expiry and download cap are all stamped at send.
BLOCKS: CHORE-draft-access

DECISION 2: Remove the plain Copy button and copy field from the pre-send form?
CONTEXT: amends FR-002-3 and UI-Reference §5.2 ("copy field"). "Copy link only" and the sent screen's Copy stay.
OPTIONS:
  A) Remove both; "Copy link only" sends first, then copies — no new strings; heading "Your link is ready" stays
  B) Keep them — the form would offer a link that does not resolve yet (only coherent with 1B)
RECOMMEND: A — follows from 1A.
BLOCKS: CHORE-draft-access

DECISION 3: Who may send a draft that carries an owner?
CONTEXT: FR-008-7 stamps OwnerAppUserId at finalize and at re-send; guest drafts carry none.
OPTIONS:
  A) Only that owner; anyone else or no session gets the unknown-transfer 404. Guest drafts unchanged, including a guest who signs in before sending
  B) A, plus a separate guest send credential — needs a new token or cookie
RECOMMEND: A — no new credential; the guest id is never published before send once 1A holds.
BLOCKS: CHORE-draft-access

DECISION 4: What happens to existing drafts at deploy?
CONTEXT: drafts have no expiry job (§2.4); a link shared before send stops resolving on deploy. The owner can size this with the read-only query in §2.4.
OPTIONS:
  A) Change no data — an owner re-sends the row from My files; a guest with the tab still open can still send
  B) A, plus contacting the owners of affected drafts
  C) A one-off activation of affected drafts — a data change that would publish transfers their senders never sent
RECOMMEND: A, or B if the count is material. Never C without a separate decision.
BLOCKS: release, not coding
```

### 2.1 One enforcement point (TA-2.3, TA-4.2a, golden rule 8)

Consumers of `GetByLinkIdAsync`, the only linkId → transfer read on a public route: endpoint 4 (`src/wa.application/UseCases/Transfers/GetPublicTransferHandler.cs:59`), 5 (`src/wa.application/UseCases/Transfers/UnlockTransferHandler.cs:37`), 6 (`src/wa.application/UseCases/Transfers/GetFileDownloadUrlHandler.cs:40`), 7 (`src/wa.application/UseCases/Transfers/GetDownloadAllUrlHandler.cs:46`). Each repeats the same well-formed filter and status ladder. Replace the four copies with one application-layer function, `PublicTransferLookup.ResolveAsync(store, linkId, ct)`.

| Status | State |
|---|---|
| Active (1), Scheduled (5) | Active |
| Expired (2) | Expired |
| DownloadLimit (3) | DownloadLimit |
| Draft (0), Deleted (4), any other value, no row, malformed linkId | NotFound |

- **Allow-list:** the `_` arm is NotFound, so a status added later is not public until someone lists it.
- **NotFound carries no row and no files**, so a handler cannot use them by mistake; `transfer is null` is the compile-time null proof.
- **Order unchanged:** lookup/status, then (endpoint 6) fileId, then token, then counters. No DownloadEvent row, DownloadsCount change or zip trigger for NotFound.
- **Telemetry unchanged:** `transfer_page_viewed` on every endpoint 4 load; `transfer_not_found` on its NotFound (now also before send).
- **Timing:** the store loads file rows only for a row that resolves publicly, so NotFound is one query in every case. This is an optimisation in the adapter; the rule stays in the lookup. Both use `TransferStatus.IsPublic`.

Other by-id/by-linkId readers, no change:

| Reader | Why |
|---|---|
| f-zip (`src/wa.workers/ZipFunction.cs:74`) | By transfer id, behind the signed x-zip-sign header; only endpoint 7 triggers it, after the lookup |
| f-email | By transfer id from transfer.created, published only by send and by the scheduled flip; `ScheduledSend.MayNotify` already gates |
| Unsubscribe | Token carries addresses, no transfer |
| Ads, branding | Called by endpoint 4 after the lookup |
| Detail, analytics, re-send, delete | Session owner only |
| Admin search/delete | Admin session; View on a draft row shows the unknown-link screen, which is accurate |
| `TransferExistsByLinkIdAsync` | LinkId collision check only |
| Public collections | Different entity, no draft status |

### 2.2 Send authorization (TA-9.1, FR-008-7)

`SendTransferHandler`, directly after the load and before the status check: an owned draft whose owner is not the session user returns null, which the endpoint already maps to 404 `NOT_FOUND` (same body as an unknown id, `src/wa.api/Endpoints/TransferWriteEndpoints.cs:109`).

| Draft | Caller | Result |
|---|---|---|
| owned | owner | sends |
| owned | other user / no or expired session | 404, row untouched |
| guest | guest | sends, stays unowned |
| guest | signed-in user | sends, attributed at send (the T-008-08 comment; `Handle_DraftGuest_SentSignedIn_AttributesToSessionUser` stays green) |

- **Re-send drafts** carry the original's owner (`src/wa.application/UseCases/Transfers/ResendTransferHandler.cs:84`) and only that owner can create one, so they follow the owned rows.
- **Session lost between finalize and send:** the form keeps its values and shows the existing "Sending failed. Please try again." Signing in again in another tab and retrying works (fetch sends credentials; a failed send is not stored under its key, and each click uses a fresh key).
- **Account deleted in between:** the erase re-homes drafts to no owner, so they follow the guest rows.
- **Finalize:** the staging draft is stateless (no row, no creator); the owner is the session at finalize. Holding the draft id plus file ids is the existing capability. No change.
- **Idempotency:** the middleware stores 2xx only, so this 404 is never replayed. Replay is by key alone and precedes the session (Program.cs order); a replay returns a stored body and runs no handler, so it cannot send anything. Keys are fresh UUIDs per click. No change here.

### 2.3 Web

- `LinkScreen` form: drop the URL field, its Copy button and its success line. `sendTransfer` already returns a success flag; `handleCopyLinkOnly` sends first and copies only on true.
- **Clipboard after an await:** Safari (and any browser after its activation window) may reject the write, and execCommand may return false. The sent screen is already showing with the URL and a focused Copy button, so one Enter/tap finishes the job. "Copied" shows only when a copy really happened. The ClipboardItem-with-promise form is not used: uneven support and it would start a clipboard write before the outcome is known.
- Use the shared `copyText` (`src/wa.web/src/core/ui/copyText.ts:5`) instead of the inline copy of it: it already handles a throwing execCommand. Its fallback moves focus to a temporary textarea, so `handleCopy` re-focuses the sent Copy button afterwards.
- **Mount focus (T-016-03 D-7):** the Copy target is gone; focus goes to the heading, `h1.ls-heading` with `tabIndex={-1}` (route-change heading focus, the `h1.cd-heading` precedent). Focusing the textarea would open the phone keyboard. Sent-phase focus (T-016-04 D-3) is unchanged.
- **Strings:** none added. All keys stay used (the link.ready copy and copied keys on the sent screen and in `CollectLinkField`), so the 8 locale files are untouched.
- **CSS / tap targets:** `.ls-field`, `.ls-url`, `.ls-copy-btn` stay used by the sent screen and `CollectLinkField`; `touchTargets.test.ts` and `scripts/check-tap-targets.mjs` need no edit.
- **ReSendScreen:** reuses LinkScreen with the new draft's linkId; nothing to change.
- **My files:** the unfiltered list includes drafts (`statuses == null`, `src/wa.infrastructure/Persistence/TransferStore.cs:79`). Hide **Copy** and **View** for status 0; Re-send and Delete stay, and Re-send is how an owner activates a left-over draft. Hiding avoids a new string.

### 2.4 Existing drafts

Nothing expires a draft: f-expire takes Active/Scheduled only (`src/wa.infrastructure/Persistence/ExpiryStore.cs:43`), f-delete takes Expired/DownloadLimit only (`src/wa.infrastructure/Persistence/ExpiryDeletionStore.cs:43`). Draft `ExpiresAtUtc` (finalize + 30 days) is overwritten at send and read by no job. The blobs go through the storage lifecycle rule 30 days after modification (infra storage module, transfers-30d-safety-net), so an older draft row has no files.

Read-only sizing query (counts downloads; page views are not stored):

```sql
SELECT
    CASE WHEN t.OwnerAppUserId IS NULL THEN 'guest' ELSE 'owned' END AS Kind,
    COUNT(DISTINCT t.Id) AS DraftsWithDownloads,
    COUNT(DISTINCT CASE WHEN t.CreatedAtUtc >= DATEADD(day, -30, SYSUTCDATETIME()) THEN t.Id END) AS CreatedLast30Days,
    MAX(e.CreatedAtUtc) AS LastDownloadUtc
FROM [Transfer] AS t
INNER JOIN [DownloadEvent] AS e ON e.TransferId = t.Id
WHERE t.Status = 0
GROUP BY CASE WHEN t.OwnerAppUserId IS NULL THEN 'guest' ELSE 'owned' END;
```

### 2.5 URLs already issued

Recipient file and zip URLs are 30-minute reads (`src/wa.infrastructure/Blob/BlobSasMinter.cs:45`), so any issued just before deploy ends at most 30 minutes after it; a transfer in progress at that moment completes. A zip blob already built stays in storage, is readable only through a new URL, and is valid after send (same files).

### 2.6 Release order

Web first, then API. New web + old API: fully works. Old web + new API: sending works (credentials are already sent); the form's plain Copy yields a link that resolves only after send, and "Copy link only" copies before it knows the result. An old tab behaves that way until reload. `cd-staging` updates both container apps in one deployment, so a combined release has only a short overlap plus old tabs; both are acceptable. Strict web-first needs two releases.

### 2.7 Relation to CHORE-recipient-gate

Both edit `GetPublicTransferHandler.cs`, `GetPublicTransferHandlerTests.cs` and `UnlockEndpointTests.cs`, in different places: that plan replaces the code below the `passwordRequired` line, this one replaces the code above it. **No change to that plan is needed.** Its tests never use status 0. Order: recipient-gate commit first, then this task as two commits: **web first (Steps 4-6), then API (Steps 1-3)**, so the web half can be released first. Step 3 here uses helpers the first plan adds (`SeedGateAsync`, `GateNote`).

## 3. Implementation Plan

### Step 1 — domain + lookup
`TransferStatus.cs`, append:

```csharp
    /// <summary>Decides whether a transfer in this status has a public page: sent, and not deleted. Allow-list: an unlisted value is not public.</summary>
    /// <param name="status">The raw status value.</param>
    /// <returns><see langword="true"/> when the public link resolves to a page (live or terminal).</returns>
    public static bool IsPublic(byte status) => status is Active or Scheduled or Expired or DownloadLimit;
```

Create `PublicTransferLookupResult.cs`:

```csharp
using wa.domain;

namespace wa.application.UseCases.Transfers;

/// <summary>Outcome of resolving a public link id.</summary>
/// <param name="State">Public state of the link.</param>
/// <param name="Transfer">The transfer; null exactly when the state is <see cref="PublicTransferState.NotFound"/>.</param>
/// <param name="Files">The transfer's files in display order; empty when not found.</param>
public sealed record PublicTransferLookupResult(PublicTransferState State, Transfer? Transfer, IReadOnlyList<PublicFileItem> Files);
```

Create `PublicTransferLookup.cs`:

```csharp
using wa.domain;
using wa.domain.ValueObjects;

namespace wa.application.UseCases.Transfers;

/// <summary>
/// The single link id → transfer rule of the public routes (TA-4.2#4–7): a link resolves once its transfer has been sent.
/// Every other case (draft, deleted, unknown or malformed link, unlisted status) is one indistinguishable NotFound (FR-003-9).
/// </summary>
public static class PublicTransferLookup
{
    /// <summary>Resolves a link id to its public state.</summary>
    /// <param name="store">Store that reads the transfer.</param>
    /// <param name="linkId">Link id from the route.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The state with the transfer and its files, or NotFound with neither.</returns>
    public static async Task<PublicTransferLookupResult> ResolveAsync(IPublicTransferStore store, string linkId, CancellationToken ct)
    {
        var (transfer, files) = await store.GetByLinkIdAsync(linkId, ct);
        var state = transfer is null || !LinkId.IsWellFormed(linkId)
            ? PublicTransferState.NotFound
            : transfer.Status switch
            {
                TransferStatus.Active or TransferStatus.Scheduled => PublicTransferState.Active,
                TransferStatus.Expired => PublicTransferState.Expired,
                TransferStatus.DownloadLimit => PublicTransferState.DownloadLimit,
                _ => PublicTransferState.NotFound
            };
        return state == PublicTransferState.NotFound
            ? new PublicTransferLookupResult(state, null, [])
            : new PublicTransferLookupResult(state, transfer, files);
    }
}
```
`PublicTransferState.cs` docs: the type summary and the NotFound member read "missing rows, malformed linkIds, transfers not sent yet, deleted transfers".

`PublicTransferStore.cs`, `GetByLinkIdAsync`: replace `if (transfer is null) return (null, []);` with

```csharp
        if (transfer is null) return (null, []);
        if (!TransferStatus.IsPublic(transfer.Status)) return (transfer, []); // no page → no file rows needed (PublicTransferLookup decides)
```

### Step 2 — the four handlers
In each, replace from the `GetByLinkIdAsync` line through the three status `if`s, delete the private `IsWellFormedLinkId`, and drop the using for `wa.domain.ValueObjects` when the compiler reports it unused.

```csharp
// GetPublicTransferHandler (keep the page-viewed line above)
        var (state, transfer, files) = await PublicTransferLookup.ResolveAsync(_store, request.LinkId, cancellationToken);
        if (transfer is null)
        {
            // transfer_not_found only on the 404 case (AC-003-4).
            _telemetry.LogEvent(TelemetryEvents.TransferNotFound);
            return new GetPublicTransferResult(PublicTransferState.NotFound, SenderEmail: null);
        }

        if (state is PublicTransferState.Expired or PublicTransferState.DownloadLimit)
            return new GetPublicTransferResult(state, SenderEmail: transfer.SenderEmail);

// GetFileDownloadUrlHandler (DownloadAll: same with DownloadAllResult/DownloadAllState and `var (state, transfer, _)`)
        // D6: status wins over credentials.
        var (state, transfer, files) = await PublicTransferLookup.ResolveAsync(_store, request.LinkId, cancellationToken);
        if (transfer is null)
            return new FileDownloadResult(FileDownloadState.NotFound, SenderEmail: null); // FR-003-9 same body as unknown linkId
        if (state == PublicTransferState.Expired)
            return new FileDownloadResult(FileDownloadState.Expired, SenderEmail: transfer.SenderEmail);
        if (state == PublicTransferState.DownloadLimit)
            return new FileDownloadResult(FileDownloadState.DownloadLimit, SenderEmail: transfer.SenderEmail);

// UnlockTransferHandler
        var (state, transfer, _) = await PublicTransferLookup.ResolveAsync(_store, request.LinkId, cancellationToken);
        if (transfer is null)
            return new UnlockTransferResult(UnlockState.NotFound);
        if (state == PublicTransferState.Expired)
            return new UnlockTransferResult(UnlockState.Expired, SenderEmail: transfer.SenderEmail);
        if (state == PublicTransferState.DownloadLimit)
            return new UnlockTransferResult(UnlockState.DownloadLimit, SenderEmail: transfer.SenderEmail);
```
`SendTransferHandler.cs`, replace `if (transfer is null) return null;` in step 1 with:

```csharp
        // FR-008-7: an owned draft is sent by its owner; anyone else gets the unknown-transfer answer. Guest drafts have no owner to match.
        if (transfer is null || (transfer.OwnerAppUserId is { } draftOwner && draftOwner != request.OwnerAppUserId))
            return null;
```
Verify: `dotnet build src/wa.slnx`.

### Step 3 — .NET tests
Existing edits:
- `SendTransferSupersedeTests`: all three sends use a draft with an owner; pass it: `new SendTransferCommand(draftId, null, null, null, [], null, ownerId)`.
- No other suite sends an owned draft without its session: SendTransferFilesGoneTests, SendEndpointTests, FlagOverride, ApplyAtFinalize and DegradedEmailSeam use guest drafts; ScheduledSend, ResendSendDetach and FinalizeAccountLimits use the same cookie for both calls; EmailLogSenderE2E attaches the owner after the send. Public-route suites seed status 1 or an explicit status.

New unit file `PublicTransferLookupTests.cs` (stub store: `Transfer` property, two files, `NotSupportedException` for the two Record methods):

```csharp
    [Theory]
    [InlineData(1, PublicTransferState.Active)]
    [InlineData(5, PublicTransferState.Active)]
    [InlineData(2, PublicTransferState.Expired)]
    [InlineData(3, PublicTransferState.DownloadLimit)]
    [InlineData(0, PublicTransferState.NotFound)]
    [InlineData(4, PublicTransferState.NotFound)]
    [InlineData(6, PublicTransferState.NotFound)]
    [InlineData(255, PublicTransferState.NotFound)]
    public async Task Resolve_MapsEveryStatus(int status, PublicTransferState expected)
    {
        var store = new StubStore { Transfer = new Transfer { Id = Guid.NewGuid(), LinkId = "abcdefgh", SenderName = "Alice", Status = (byte)status } };

        var result = await PublicTransferLookup.ResolveAsync(store, "abcdefgh", CancellationToken.None);

        Assert.Equal(expected, result.State);
        Assert.Equal(expected == PublicTransferState.NotFound, result.Transfer is null);
        Assert.Equal(expected == PublicTransferState.NotFound ? 0 : 2, result.Files.Count);
        Assert.Equal(expected != PublicTransferState.NotFound, TransferStatus.IsPublic((byte)status));
    }
```
plus one fact each for no row and a malformed linkId (`"abcdefg!"`, row present) → NotFound.

`GetPublicTransferHandlerTests`: add `[InlineData(0, PublicTransferState.NotFound)]` and `[InlineData(6, PublicTransferState.NotFound)]` to `Handle_EachState_EmitsPageViewedAndOnlyNotFoundEmitsTransferNotFound`, and change its last assertion to `Assert.Equal(expectedState == PublicTransferState.NotFound, emittedNotFound);`.

`SendTransferHandlerTests`, add:

```csharp
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Handle_OwnedDraft_OtherCaller_ReturnsNull_NothingChanged(bool signedIn)
    {
        var transferId = Guid.NewGuid();
        _store.Transfer = NewDraftTransfer(transferId);
        _store.Transfer.OwnerAppUserId = Guid.NewGuid();

        var result = await _handler.Handle(
            new SendTransferCommand(transferId, "X", null, "note", ["a@x.com"], "pw", signedIn ? Guid.NewGuid() : null), CancellationToken.None);

        Assert.Null(result);
        Assert.Equal(0, _store.Transfer.Status);
        Assert.Equal("Guest", _store.Transfer.SenderName);
        Assert.Null(_store.Transfer.PasswordHash);
        Assert.Empty(_eventPublisher.Published);
    }
```
Owner-sends, guest-sends and guest-then-signed-in are already pinned by the StorageBytesActive and T-008-08 facts.

`UnlockEndpointTests`, add:

```csharp
    // ---- Sent-transfer contract: every public route × every status ----

    [Theory]
    [InlineData(0, 404)]
    [InlineData(4, 404)]
    [InlineData(6, 404)]
    [InlineData(1, 200)]
    [InlineData(5, 200)]
    [InlineData(2, 410)]
    [InlineData(3, 410)]
    public async Task PublicRoutes_AnswerByStatus_NotFoundBodyEqualsUnknownLink(int status, int expected)
    {
        const string linkId = "s4t5e6a1";
        var (first, _) = await SeedGateAsync(linkId, "right-pass", status);
        var token = _factory.Services.GetRequiredService<IUnlockTokenMinter>().Mint(linkId);
        var unknownToken = _factory.Services.GetRequiredService<IUnlockTokenMinter>().Mint("zzz99999");

        async Task<(int Status, string Body)> CallAsync(HttpMethod method, string path)
        {
            using var request = new HttpRequestMessage(method, "/api/v1/public/transfers/" + path);
            request.Headers.Add("traceparent", "00-aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa-bbbbccccddeeff01-01");
            if (method == HttpMethod.Post)
                request.Content = new StringContent("{\"password\":\"right-pass\"}", Encoding.UTF8, "application/json");
            using var response = await _client.SendAsync(request);
            return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
        }

        (HttpMethod Method, string Suffix)[] routes =
        [
            (HttpMethod.Get, ""), (HttpMethod.Get, "?t={t}"), (HttpMethod.Post, "/unlock"),
            (HttpMethod.Get, $"/files/{first:n}/download-url"), (HttpMethod.Get, $"/files/{first:n}/download-url?t={{t}}"),
            (HttpMethod.Get, "/download-all-url"), (HttpMethod.Get, "/download-all-url?t={t}")
        ];
        foreach (var (method, suffix) in routes)
        {
            var actual = await CallAsync(method, linkId + suffix.Replace("{t}", token));
            var unknown = await CallAsync(method, "zzz99999" + suffix.Replace("{t}", unknownToken));
            if (expected == 404)
                Assert.Equal(unknown, actual);
            else if (expected == 410)
                Assert.Equal(410, actual.Status);
            else if (suffix.StartsWith('/') && method == HttpMethod.Get && !suffix.Contains("?t=", StringComparison.Ordinal))
                Assert.Equal(401, actual.Status); // download routes need the unlock token
            else
                Assert.Contains(actual.Status, new[] { 200, 202 }); // 202 = zip being prepared
            Assert.Equal(404, unknown.Status);
        }

        var row = await _db.Set<Transfer>().AsNoTracking().SingleAsync(t => t.LinkId == linkId);
        Assert.Equal(expected == 200 ? 3 : 2, row.DownloadsCount); // seeded 2; only the one permitted single-file mint counts
        Assert.Equal(expected == 200 ? 1 : 0, await _db.Set<DownloadEvent>().CountAsync(e => e.TransferId == row.Id));
        if (expected == 404)
            Assert.Equal(status, row.Status);
    }
```
The interpolated row keeps a literal `{t}` by doubling the braces, as written. Add to this class also a body-equality fact for a **guest draft without password** (status 0, `SeedGateAsync("s4t5e6a2", null, 0)`): endpoint 4, unlock, download-url and download-all-url without token each equal the unknown link's status and body, and none contains "first-gate.txt" or `GateNote`.

`FinalizeAccountLimitsTests` (has owner seed, cookie and finalize helpers), add:

```csharp
    [Theory]
    [InlineData("owner", 201)]
    [InlineData("other", 404)]
    [InlineData("none", 404)]
    public async Task Send_OwnedDraft_OnlyOwnerMaySend(string caller, int expected)
    {
        var ownerId = await SeedOwnerAsync();
        var (draftId, fileId) = await SetupDraftAndStagedBlobAsync("owned-send.txt");
        using var finalize = await PostFinalizeAsync(draftId, fileId, $"own-{Guid.NewGuid():N}", CookieValueFor(ownerId));
        Assert.Equal(HttpStatusCode.Created, finalize.StatusCode);
        using var doc = JsonDocument.Parse(await finalize.Content.ReadAsByteArrayAsync());
        var transferId = new Guid(doc.RootElement.GetProperty("id").GetString()!);
        var cookie = caller switch
        {
            "owner" => CookieValueFor(ownerId),
            "other" => CookieValueFor(await SeedOwnerAsync()),
            _ => null
        };

        using var sent = await PostSendAsync(transferId, cookie);
        Assert.Equal(expected, (int)sent.StatusCode);
        var row = await _db.Set<Transfer>().AsNoTracking().SingleAsync(t => t.Id == transferId);
        Assert.Equal(expected == 201 ? 1 : 0, row.Status);
        Assert.Equal(ownerId, row.OwnerAppUserId);
        if (expected == 404)
        {
            using var unknown = await PostSendAsync(Guid.NewGuid(), cookie);
            Assert.Equal(404, (int)unknown.StatusCode);
            using var a = JsonDocument.Parse(await sent.Content.ReadAsByteArrayAsync());
            using var b = JsonDocument.Parse(await unknown.Content.ReadAsByteArrayAsync());
            foreach (var name in new[] { "type", "title", "status", "code", "details" })
                Assert.Equal(b.RootElement.GetProperty(name).ToString(), a.RootElement.GetProperty(name).ToString());
        }
    }

    [Fact]
    public async Task Send_GuestDraft_SignedInBeforeSend_Attributed()
    {
        var ownerId = await SeedOwnerAsync();
        var (draftId, fileId) = await SetupDraftAndStagedBlobAsync("guest-then-user.txt");
        using var finalize = await PostFinalizeAsync(draftId, fileId, $"gst-{Guid.NewGuid():N}", null);
        using var doc = JsonDocument.Parse(await finalize.Content.ReadAsByteArrayAsync());
        var transferId = new Guid(doc.RootElement.GetProperty("id").GetString()!);

        using var sent = await PostSendAsync(transferId, CookieValueFor(ownerId));
        Assert.Equal(HttpStatusCode.Created, sent.StatusCode);
        Assert.Equal(ownerId, (await _db.Set<Transfer>().AsNoTracking().SingleAsync(t => t.Id == transferId)).OwnerAppUserId);
    }
```
Guest-for-guest is `Send_Guest_UnderSameSeededLoad_Succeeds_SkipsActiveTransfersCheck`.
In `ResendSendDetachTests`, between re-send and send, assert `GET /api/v1/public/transfers/{linkId}` is 404 (it already asserts 200 after send).
Verify: domain, application and workers unit projects; integration filtered to `FullyQualifiedName~Unlock|FullyQualifiedName~FinalizeAccountLimits|FullyQualifiedName~Resend|FullyQualifiedName~Send|FullyQualifiedName~PublicTransfer|FullyQualifiedName~Download`, then full.
Second commit (API): `feat: CHORE-draft-access sent-transfer contract for public links`.

### Step 4 — web
`LinkScreen.tsx`:
1. Replace the copyBtnRef block with:

```tsx
  // T-016-03 (D-7): route-change focus — the form's heading; the link itself is offered on the sent screen.
  const headingRef = useRef<HTMLHeadingElement>(null)
  useEffect(() => { headingRef.current?.focus() }, [])
```
2. Replace `handleCopy` and `handleCopyLinkOnly`, and import `copyText` from `'../../core/ui/copyText'`:

```tsx
  // Sent phase only. A browser may refuse the write once the click's activation is gone: the sent screen then keeps Copy focused.
  const handleCopy = async (): Promise<void> => {
    const ok = await copyText(url)
    sentCopyBtnRef.current?.focus() // copyText's fallback moves focus to a temporary textarea
    if (ok) {
      setCopied(true)
      timeoutRef.current = window.setTimeout(() => setCopied(false), 2000)
    }
  }

  // T-002-08 (FR-002-6): "Copy link only" — activate, then copy; nothing is copied when the send failed.
  const handleCopyLinkOnly = async (): Promise<void> => {
    if (sending || blockReason !== null) return
    // Whitespace-only recipients ⇒ [] — the same link-only path.
    if (await sendTransfer(parseRecipients(recipientsRaw))) await handleCopy()
  }
```
3. Form branch: heading becomes `<h1 className="ls-heading" ref={headingRef} tabIndex={-1}>`; delete the `ls-field` div and the copied paragraph below it (form branch only; the sent branch keeps both).
4. Component doc comment: the copy field belongs to the sent state.

`FilesPage.tsx`: wrap the Copy and View buttons of the row in `{row.status !== 0 && (<> … </>)}` with the comment `// not sent yet: the link resolves after send`.

### Step 5 — web tests
`LinkScreen.test.tsx`:
- First fact: expects the heading, and that the form does NOT contain the URL, `.ls-url` or `.ls-copy-btn`.
- "clicking Copy", "Copied for 2 seconds" and "the URL has no query parameters": first reach the sent phase (stub a 201 send, click Send transfer), then keep the assertions against the sent screen. `stubSendFetch`/`findButton` are declared further down: move those helpers to the top of the describe.
- "mount focuses" → active element is `.ls-heading`.
- AC-002-3 fact: also assert order, with a shared log pushed to by fetch and writeText: `['send', 'copy']`, and the sent Copy shows "Copied ✓".
- Failed send (404), fetch rejection and the 409 facts: add `expect(writeText).not.toHaveBeenCalled()`.
- New fact: send ok, writeText rejects, execCommand returns false (assign `document.execCommand = vi.fn(() => false)` with the cast used by `copyText.test.ts`, restore afterwards) → sent screen, no `.ls-copy-success`, active element is the sent `.ls-copy-btn`, no textarea left.
- New fact: writeText rejects, execCommand returns true → "Copied ✓" and the same focus.
- Focus facts need the host attached (renderClient does that).

`FilesPage.test.tsx`: new fact, row `{ ...T6_BASE_ROW, status: 0 }` → no "Copy link" and no "View" button, Re-send and Delete present; rows with status 1, 2, 3, 5 keep both.
`ReSendScreen.test.tsx` asserts textarea and banner only: no edit. `RecipientPage` already renders the unknown-link screen for 404: no edit.
Verify in the wa.web folder: npm run lint, npm run test:run, npm run build.

### Step 6 — e2e
- `focusRing.spec.ts` (ready-state test): drop the three copyBtn lines and the `.ls-copy-btn` ring check; add `await expectRing(page, '.ls-copyonly-btn')`; retitle "recipients, send, copy link only".
- `keyboard.spec.ts`: before send, `.ls-copy-btn` count is 0; replace the focus poll with `page.evaluate(() => document.activeElement?.classList.contains('ls-heading'))` toBe true; `tabTo(page, '#recipients-textarea', 4)` is then the next stop. The sent-state part stays. FOCUS_STOPS stays.
- `mobile.spec.ts` AC-017-1: after the ready heading, tap `.ls-copyonly-btn`, expect the sent heading, read `.ls-url`, then tap `.ls-copy-btn`, expect Copied and the clipboard check as today.
- No edit: `recipient.spec.ts`, `lifecycle.spec.ts`, `seed-transfer.ts`, remote `api.ts` (all seed through send; owned remote seeds pass the same session to finalize and send), remote `guest-loop.spec.ts` (reads the URL on the sent screen), `my-files.spec.ts`, `password.spec.ts`, `expiry-flag.spec.ts`.
- Load scripts, no edit: `seedSmallTransfer` sends with the same token; `seedDraftTransfer`/email-burst are guest drafts and are only sent; upload-5gb never reads the link; recipient-ttfb and api-latency use sent seeds.

First commit (web): `feat: CHORE-draft-access link is offered after send`. After both commits: the full AGENT.md §4 gate.

### Docs close-out (orchestrator, own docs commit; not the Coder)
- TA-4.2 row 4–7 note: "a link resolves once its transfer has been sent; before that: unknown-link 404". Row 3: "an owned draft: its owner only, else 404".
- FR-002-3 (feature plan and F-TRF-002 spec), UI-Reference §5.2: no copy field before send; "Copy link only" sends, then copies.
- T-016-03 D-7 mount focus: heading. QA-SCRIPTS lines 35, 51 and 116: copy after send.
- Log confirmed decisions 1–4 in the Open-Decisions Part 3 with the next free D-number. Neutral wording throughout.

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `src/wa.domain/TransferStatus.cs` | MODIFY | Step 1 |
| `src/wa.application/UseCases/Transfers/PublicTransferLookup.cs` | CREATE | Step 1 |
| `src/wa.application/UseCases/Transfers/PublicTransferLookupResult.cs` | CREATE | Step 1 |
| `src/wa.application/UseCases/Transfers/PublicTransferState.cs` | MODIFY | Step 1, docs |
| `src/wa.infrastructure/Persistence/PublicTransferStore.cs` | MODIFY | Step 1 |
| `src/wa.application/UseCases/Transfers/GetPublicTransferHandler.cs` | MODIFY | Step 2 |
| `src/wa.application/UseCases/Transfers/GetFileDownloadUrlHandler.cs` | MODIFY | Step 2 |
| `src/wa.application/UseCases/Transfers/GetDownloadAllUrlHandler.cs` | MODIFY | Step 2 |
| `src/wa.application/UseCases/Transfers/UnlockTransferHandler.cs` | MODIFY | Step 2 |
| `src/wa.application/UseCases/Transfers/SendTransferHandler.cs` | MODIFY | Step 2 |
| `tests/wa.application.unit/Transfers/PublicTransferLookupTests.cs` | CREATE | Step 3 |
| `tests/wa.application.unit/Transfers/GetPublicTransferHandlerTests.cs` | MODIFY | Step 3 |
| `tests/wa.application.unit/Transfers/SendTransferHandlerTests.cs` | MODIFY | Step 3 |
| `tests/wa.application.unit/Transfers/SendTransferSupersedeTests.cs` | MODIFY | Step 3 |
| `tests/wa.api.integration/UnlockEndpointTests.cs` | MODIFY | Step 3 |
| `tests/wa.api.integration/FinalizeAccountLimitsTests.cs` | MODIFY | Step 3 |
| `tests/wa.api.integration/ResendSendDetachTests.cs` | MODIFY | Step 3 |
| `src/wa.web/src/features/sender/LinkScreen.tsx` | MODIFY | Step 4 |
| `src/wa.web/src/features/files/FilesPage.tsx` | MODIFY | Step 4 |
| `src/wa.web/src/features/sender/LinkScreen.test.tsx` | MODIFY | Step 5 |
| `src/wa.web/src/features/files/FilesPage.test.tsx` | MODIFY | Step 5 |
| `src/wa.web/e2e/focusRing.spec.ts` | MODIFY | Step 6 |
| `src/wa.web/e2e/keyboard.spec.ts` | MODIFY | Step 6 |
| `src/wa.web/e2e/mobile.spec.ts` | MODIFY | Step 6 |

Existing code at the edit points:

```csharp
// all four handlers (variations in result type only)
var (transfer, files) = await _store.GetByLinkIdAsync(request.LinkId, cancellationToken);
if (transfer is not null && !IsWellFormedLinkId(request.LinkId))
    transfer = null;
if (transfer is null || transfer.Status == 4) { ... NotFound }
if (transfer.Status == 2) ... Expired
if (transfer.Status == 3) ... DownloadLimit

// SendTransferHandler step 1
var transfer = await _store.FindByIdAsync(request.TransferId, cancellationToken);
if (transfer is null)
    return null;
```

```tsx
// LinkScreen.tsx form branch — delete the field and the paragraph
<h1 className="ls-heading">{i18n.t('link.ready.linkReady')}</h1>
<div className="ls-field">
  <span className="ls-url">{url}</span>
  <button type="button" className="ls-copy-btn" ref={copyBtnRef} onClick={() => void handleCopy()}>…</button>
</div>
{copied && (<p className="ls-copy-success" role="status">{i18n.t('link.ready.copied')}</p>)}

// handleCopyLinkOnly today
await handleCopy()
await sendTransfer(parseRecipients(recipientsRaw))
```
Constructors, ports and DI are unchanged; the three `IPublicTransferStore` stubs compile as they are. Handler stubs whose store returns files for a draft still get NotFound, because the rule is in the lookup.

## 5. Open Questions / Risks

- Decisions 1–4 need the owner before coding (4 only before release).
- "Copy link only" may need a second tap on Safari; accepted under decision 2A.
- "Your link is ready" stays as the form heading although the URL appears after send; rewording would touch 8 locales and is left to the owner.
- A draft row in My files still shows the raw status number as its chip (existing behaviour); not changed.
- Rollback: the API and web commits revert independently; reverting only the API half is safe; reverting only the web half brings back the §2.6 old-web behaviour, so revert API with it.
