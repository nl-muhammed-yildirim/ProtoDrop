# CHORE-recipient-gate plan — unlock contract for the recipient page

## 1. Goal

Endpoint 4 (TA-4.2#4) answers an Active/Scheduled password-protected transfer with a **gate view** (the fields the password card renders) until a valid `?t=` unlock token is presented, then with the full view (FR-003-6, AC-003-2).
**Exit check:** the unit, integration and web tests below pass; full-view, ungated and terminal responses are byte-for-byte unchanged.

## 2. Design & Decisions

No schema, package, env var, limit, ProblemCode, telemetry name or token lifetime changes. No DECISION needed: the gate view follows FR-003-6, US-003-04 and the shipped gate screen.

**Gate view** — same ten property names in the same order:

| Property | Gate value | Reason |
|---|---|---|
| `from` | sender name | Gate heading and aria-label (password branch of `src/wa.web/src/features/recipient/RecipientPage.tsx`), US-003-04 step 1 |
| `orgName`, `orgLogoUrl` | resolved as today | Gate heading renders both (FR-021-1 page header; web test "shows the org on the password gate heading too") |
| `passwordRequired` | `true` | Selects the gate screen |
| `note` | `null` | Not rendered by the gate |
| `files` | `[]` | Not rendered; an array keeps the store's `files: RecipientFile[]` type |
| `hasDownloadAll` | `false` | Not rendered; it depends on the file list |
| `downloadsLeft` | `null` | Not rendered (FR-003-5 belongs to the list) |
| `scheduledSendAt` | `null` | The gate renders no scheduled line (web test "password gate + future due"); delivery detail belongs to the full view |
| `adsEnabled` | `false` | No slot before unlock (AC-024-5) |

- **Wire shape: `files: []`, all keys kept.** `src/wa.web/src/features/recipient/RecipientStore.ts:248` assigns the body's files verbatim, and other code calls every/reduce/map on it; `null` or an omitted key would put a non-array in state. With `[]` the deployed client needs no change and no release ordering.
- **Enforcement point: the handler** (TA-2.3, TA-4.2a). `GetPublicTransferHandler` returns early with a gate-view result, before limits and ads are resolved. The endpoint only maps, and becomes null-safe on `Files`.
- **Store call unchanged.** `GetByLinkIdAsync` is shared by endpoints 4–7 and returns the row and its files together (`src/wa.infrastructure/Persistence/PublicTransferStore.cs:25`). Skipping the file query would need a new port member and every stub; the rows stay inside the handler, whose only telemetry is the linkId hash, `transfer_not_found` and `branding_logo_missing`.
- **Telemetry unchanged:** `transfer_page_viewed` once per load, gated or not.
- **Token rule unchanged:** Verify checks signature, sub = linkId, pwd and exp (`src/wa.application/UseCases/Transfers/UnlockTokenService.cs:47`). Absent, junk, other-link and expired tokens all give the same gate view (TA-9.6).
- **Client re-query and caching.** `unlock()` stores the token in sessionStorage and awaits `load()`, which resets to the loading shape and re-fetches with `?t=` (`src/wa.web/src/features/recipient/RecipientStore.ts:296`). Only the token is persisted, never a response. The API sets no Cache-Control/ETag/Last-Modified, there is no output cache and no service worker, and the Front Door bicep declares no route caching. Full and gate views also differ in URL. The downloads-left announcement effect sees null before the first full load, so nothing extra is announced. No header change.

**Related routes**, confirmed, no change: endpoint 6 (`src/wa.application/UseCases/Transfers/GetFileDownloadUrlHandler.cs:64`) and endpoint 7 (`src/wa.application/UseCases/Transfers/GetDownloadAllUrlHandler.cs:63`) answer 401 `UNAUTHENTICATED` without a valid token. Terminal status is decided before the token in all of them (D6).

## 3. Implementation Plan

### Step 1 — handler
In `src/wa.application/UseCases/Transfers/GetPublicTransferHandler.cs` replace everything from the line `// Active — full metadata payload; ...` through the end of the final `return new GetPublicTransferResult(...);` with:

```csharp
        // The sender heading (name + org branding) is shown on both the password card and the full page.
        var branding = await SenderBranding.ResolveAsync(_branding, _features, transfer.OwnerAppUserId, cancellationToken);
        string? logoUrl = null;
        if (branding.HasLogo && transfer.OwnerAppUserId is { } ownerId)
        {
            if (await _blobs.ExistsAsync(BlobPaths.OrgLogo(ownerId), cancellationToken))
                logoUrl = _logoMinter.MintOrgLogo(ownerId).ToString();
            else
                _telemetry.LogEvent(TelemetryEvents.BrandingLogoMissing); // EC-021-2: graceful fallback to the name-only header
        }

        // FR-003-6 gate view: the sender heading only. Single enforcement point — the endpoint just maps this result.
        if (passwordRequired)
        {
            return new GetPublicTransferResult(
                PublicTransferState.Active,
                From: transfer.SenderName,
                Files: [],
                PasswordRequired: true,
                OrgName: branding.OrgName,
                OrgLogoUrl: logoUrl);
        }

        // Full view — no file SAS minted at page view, no download consumed.
        var limits = await _limits.Resolve(ILimitsProvider.GuestPlanCode, cancellationToken); // no auth on this endpoint → guest/free plan (TA-3.4: never a literal).
        var adsEnabled = await RecipientAds.ResolveAsync(_flags, _users, _features, transfer.OwnerAppUserId, cancellationToken);

        return new GetPublicTransferResult(
            PublicTransferState.Active,
            From: transfer.SenderName,
            Note: transfer.Note,
            Files: files,
            HasDownloadAll: transfer.FileCount >= 2 && transfer.TotalBytes <= limits.MaxZipSize,
            // T-007-01: -1 sentinel means infinite cap for THIS transfer (FR-003-5 hides the line).
            DownloadsLeft: transfer.MaxDownloads < 0 ? null : transfer.MaxDownloads - transfer.DownloadsCount,
            PasswordRequired: false,
            OrgName: branding.OrgName,
            OrgLogoUrl: logoUrl,
            ScheduledSendAtUtc: transfer.Status == wa.domain.TransferStatus.Scheduled ? transfer.ScheduledSendAtUtc : null,
            AdsEnabled: adsEnabled);
```
Keep the `gated` / `passwordRequired` lines above it as they are.

### Step 2 — result docs and endpoint
`GetPublicTransferResult.cs`: XML docs only. Start the Note, HasDownloadAll, DownloadsLeft, ScheduledSendAtUtc and AdsEnabled params with `Full view only (after unlock when a password is set).`, replacing `Active only` and keeping the rest of each text. Files becomes `Full view only; empty on the gate view, null on terminal states.` The other params keep their text.
`PublicTransferEndpoints.cs`, endpoint 4 only:

```csharp
                    files = (result.Files ?? []).Select(f => new { fileId = f.FileId.ToString("n"), name = f.Name, sizeBytes = f.SizeBytes }),
```
Verify: `dotnet build src/wa.slnx`.

### Step 3 — application unit tests (`GetPublicTransferHandlerTests.cs`)
1. `Handle_Active_FiniteCap_ReturnsFilesDownloadsLeftPasswordRequired` is the one existing fact whose setup changes: rename to `Handle_Active_FiniteCap_ReturnsFullView`, seed `passwordHash: null`, assert `False(result.PasswordRequired)`; every other assertion stays.
2. `CreateHandler`: add a third parameter `IUnlockTokenMinter? tokens = null` and pass `tokens ?? _minter` as the fourth constructor argument.
3. Add these members above the Stubs section (real token service, so link binding and expiry are exercised):

```csharp
    // ---- FR-003-6 / AC-003-2: gate view until a valid unlock token is presented ----

    private static readonly byte[] TokenKey = System.Text.Encoding.UTF8.GetBytes("unit-test-key");

    private static UnlockTokenService Tokens(int dayOffset = 0) =>
        new(TokenKey, () => new DateTimeOffset(2026, 1, 15, 0, 0, 0, TimeSpan.Zero).AddDays(dayOffset));

    private static string? TokenFor(string kind) => kind switch
    {
        "none" => null,
        "empty" => "",
        "garbage" => "garbage.token.here",
        "otherLink" => Tokens().Mint("bcdefghj"),
        "expired" => Tokens(-8).Mint("abcdefgh"),
        "valid" => Tokens().Mint("abcdefgh"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    [Theory]
    [InlineData("none", 1)]
    [InlineData("empty", 1)]
    [InlineData("garbage", 1)]
    [InlineData("otherLink", 1)]
    [InlineData("expired", 1)]
    [InlineData("none", 5)]
    public async Task Handle_Gated_NotUnlocked_ReturnsGateViewOnly(string kind, int status)
    {
        _flags.Values[FeatureGates.Ads] = true;
        _branding.Row = new SenderBrandingRow("pro", "Studio Nova", LogoPath);
        _blobs.Exists = true;
        _store.SetupStatus(status, files: [new PublicFileItem(Guid.NewGuid(), "a.txt", 100), new PublicFileItem(Guid.NewGuid(), "b.txt", 200)],
            maxDownloads: 100, downloadsCount: 13, passwordHash: "hash", ownerAppUserId: BrandingOwner, scheduledSendAtUtc: DateTime.UtcNow.AddHours(2));
        var handler = CreateHandler(maxZipSize: 4294967296, maxDownloads: 100, tokens: Tokens());

        var result = await handler.Handle(new GetPublicTransferQuery("abcdefgh", TokenFor(kind)), CancellationToken.None);

        Assert.Equal(PublicTransferState.Active, result.State);
        Assert.True(result.PasswordRequired);
        Assert.Equal("Alice", result.From);
        Assert.Equal("Studio Nova", result.OrgName);
        Assert.NotNull(result.OrgLogoUrl);
        Assert.Empty(result.Files!);
        Assert.Null(result.Note);
        Assert.False(result.HasDownloadAll);
        Assert.Null(result.DownloadsLeft);
        Assert.Null(result.ScheduledSendAtUtc);
        Assert.False(result.AdsEnabled);
        Assert.Null(result.SenderEmail);
        Assert.Equal(0, _flags.Calls); // full-view inputs are not resolved for the gate view
        Assert.Single(_telemetryLogger.Entries, e => e.RenderedText.StartsWith(TelemetryEvents.TransferPageViewed));
    }

    [Theory]
    [InlineData("hash", "valid")]
    [InlineData(null, "none")]
    [InlineData(null, "garbage")]
    public async Task Handle_UnlockedOrUngated_ReturnsFullView(string? passwordHash, string kind)
    {
        var due = DateTime.UtcNow.AddHours(2);
        PublicFileItem[] files = [new(Guid.NewGuid(), "a.txt", 100), new(Guid.NewGuid(), "b.txt", 200)];
        _flags.Values[FeatureGates.Ads] = true;
        _store.SetupStatus(5, files: files, maxDownloads: 100, downloadsCount: 13, passwordHash: passwordHash, scheduledSendAtUtc: due);
        var handler = CreateHandler(maxZipSize: 4294967296, maxDownloads: 100, tokens: Tokens());

        var result = await handler.Handle(new GetPublicTransferQuery("abcdefgh", TokenFor(kind)), CancellationToken.None);

        Assert.False(result.PasswordRequired);
        Assert.Equal(files, result.Files!.ToArray());
        Assert.Equal("Hello there", result.Note);
        Assert.True(result.HasDownloadAll);
        Assert.Equal(87, result.DownloadsLeft);
        Assert.Equal(due, result.ScheduledSendAtUtc);
        Assert.True(result.AdsEnabled);
    }

    [Theory]
    [InlineData(2, PublicTransferState.Expired)]
    [InlineData(3, PublicTransferState.DownloadLimit)]
    [InlineData(4, PublicTransferState.NotFound)]
    public async Task Handle_Terminal_Gated_NoToken_ReturnsTerminalState(int status, PublicTransferState expected)
    {
        _store.SetupStatus(status, senderEmail: "alice@example.com", passwordHash: "hash");

        var result = await _handler.Handle(new GetPublicTransferQuery("abcdefgh"), CancellationToken.None);

        Assert.Equal(expected, result.State);
        Assert.False(result.PasswordRequired);
        Assert.Null(result.Files);
    }
```
Verify: `dotnet test tests/wa.application.unit`.

### Step 4 — integration tests (`UnlockEndpointTests.cs`, Docker required)
1. In `CorrectPassword_ReturnsToken_WithExactClaimSet_AndEndpoint4AcceptsIt`, replace the comment above the endpoint 4 call with `// Endpoint 4 with ?t= → passwordRequired false and the full view (FR-003-6).` and the trailing comment on the last assertion with `// full view after unlock`. Assertions unchanged.
2. `SeedTransferAsync`: append parameter `string? note = null` and set `Note = note`.
3. Add before the Helpers section:

```csharp
    // ---- FR-003-6 / AC-003-2: gate view until unlocked, full view after ----

    private const string GateNote = "gate-note-7f3a";

    private const string GateBody =
        "{\"from\":\"Alice\",\"note\":null,\"files\":[],\"hasDownloadAll\":false,\"downloadsLeft\":null,\"passwordRequired\":true,"
        + "\"orgName\":null,\"orgLogoUrl\":null,\"scheduledSendAt\":null,\"adsEnabled\":false}";

    private static string FullBody(Guid first, Guid second) =>
        "{\"from\":\"Alice\",\"note\":\"" + GateNote + "\",\"files\":["
        + "{\"fileId\":\"" + first.ToString("n") + "\",\"name\":\"first-gate.txt\",\"sizeBytes\":734003},"
        + "{\"fileId\":\"" + second.ToString("n") + "\",\"name\":\"second-gate.txt\",\"sizeBytes\":421117}],"
        + "\"hasDownloadAll\":true,\"downloadsLeft\":3,\"passwordRequired\":false,"
        + "\"orgName\":null,\"orgLogoUrl\":null,\"scheduledSendAt\":null,\"adsEnabled\":false}";

    private async Task<(Guid First, Guid Second)> SeedGateAsync(string linkId, string? password, int status = 1)
    {
        var transferId = await SeedTransferAsync(status, linkId, maxDownloads: 5, downloadsCount: 2, password: password, note: GateNote);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        await SeedFileItemsAsync(transferId, [(first, "first-gate.txt", 734003L), (second, "second-gate.txt", 421117L)]);
        return (first, second);
    }

    [Theory]
    [InlineData("none")]
    [InlineData("garbage")]
    [InlineData("otherLink")]
    [InlineData("expired")]
    public async Task GatedTransfer_NotUnlocked_ReturnsGateViewBody(string kind)
    {
        const string linkId = "g4t5e6a1";
        var (first, second) = await SeedGateAsync(linkId, "right-pass");
        var query = kind switch
        {
            "none" => "",
            "garbage" => "?t=garbage.token.here",
            "otherLink" => "?t=" + _factory.Services.GetRequiredService<IUnlockTokenMinter>().Mint("b1c2d3e4"),
            _ => "?t=" + new UnlockTokenService(Encoding.UTF8.GetBytes(TestSecret), () => DateTimeOffset.UtcNow.AddDays(-8)).Mint(linkId)
        };

        using var response = await _client.GetAsync($"/api/v1/public/transfers/{linkId}{query}");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(GateBody, body);
        string[] fullViewValues =
        [
            "first-gate.txt", "second-gate.txt", "734003", "421117", "1155120", GateNote,
            first.ToString("n"), second.ToString("n"), first.ToString("D"), second.ToString("D")
        ];
        Assert.All(fullViewValues, value => Assert.DoesNotContain(value, body, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task GatedTransfer_ValidToken_ReturnsFullViewBody()
    {
        const string linkId = "g4t5e6a2";
        var (first, second) = await SeedGateAsync(linkId, "right-pass");
        var token = _factory.Services.GetRequiredService<IUnlockTokenMinter>().Mint(linkId);

        Assert.Equal(FullBody(first, second), await _client.GetStringAsync($"/api/v1/public/transfers/{linkId}?t={token}"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("?t=garbage.token.here")]
    public async Task UngatedTransfer_ReturnsFullViewBody(string query)
    {
        const string linkId = "g4t5e6a3";
        var (first, second) = await SeedGateAsync(linkId, password: null);

        Assert.Equal(FullBody(first, second), await _client.GetStringAsync($"/api/v1/public/transfers/{linkId}{query}"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task TerminalTransfer_GatedAndUngated_SameStatusAndBody(int status)
    {
        await SeedGateAsync("g4t5e6a4", "right-pass", status);
        await SeedGateAsync("g4t5e6a5", password: null, status);

        async Task<(HttpStatusCode Status, string Body)> GetAsync(string linkId)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/public/transfers/{linkId}");
            request.Headers.Add("traceparent", "00-aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa-bbbbccccddeeff01-01"); // same correlationId on both bodies
            using var response = await _client.SendAsync(request);
            return (response.StatusCode, await response.Content.ReadAsStringAsync());
        }

        var gated = await GetAsync("g4t5e6a4");
        Assert.Equal(status == 4 ? HttpStatusCode.NotFound : HttpStatusCode.Gone, gated.Status);
        Assert.Equal(await GetAsync("g4t5e6a5"), gated);
    }
```
Write this step first and run it before Step 1: the valid-token, ungated and terminal tests must already pass (they pin today's bytes); only the not-unlocked theory fails until Step 1.
`PublicTransferEndpointTests`, `PublicTransferBrandingTests` and `PublicTransferAdsTests` use ungated rows and need no edits.
Verify: `dotnet test tests/wa.api.integration` filtered to `FullyQualifiedName~UnlockEndpointTests|FullyQualifiedName~PublicTransfer|FullyQualifiedName~Download`, then the full project (AGENT.md §4).

### Step 5 — web tests (no production web code changes)
`RecipientPage.test.tsx`, describe "T-003-05 — password gate UI":
1. Replace the `gatedBody` helper with the gate-view wire shape:

```ts
  // TA-4.2#4 gate view: the same keys as the full view, sender heading only.
  const gatedBody = (): PublicTransferBody => ({
    from: 'Studio Nova', note: null, files: [], hasDownloadAll: false, downloadsLeft: null,
    passwordRequired: true, orgName: null, orgLogoUrl: null, scheduledSendAt: null,
  })
```
2. Within that describe only, replace `activeBody({ passwordRequired: !hasToken })` with `hasToken ? activeBody() : gatedBody()` and `activeBody({ passwordRequired: !url.includes('?t=tok123') })` with `url.includes('?t=tok123') ? activeBody() : gatedBody()`. Existing assertions stay; they now prove the deployed client renders the gate from this shape and the full list after the re-query.
3. Add to the same describe:

```ts
  it('gate view then unlock: the store holds an empty list while gated and the full view after the re-query', async () => {
    stubDispatchingFetch()
    const host = await renderApp(isGatedActive)
    expect(useRecipientStore.getState().files).toEqual([])
    expect(useRecipientStore.getState().note).toBeNull()

    await act(async () => { await useRecipientStore.getState().unlock(LINK_ID, 'secret') })

    expect(isUngatedActive()).toBe(true)
    expect(useRecipientStore.getState().downloadsLeft).toBe(9)
    expect(host.querySelectorAll('.rp-row')).toHaveLength(2)
    expect(host.querySelector('.rp-note')).not.toBeNull()
    host.remove()
  })
```
E2E specs assert the rendered DOM only (`src/wa.web/e2e/recipient.spec.ts:57`, `src/wa.web/e2e/remote/password.spec.ts:10`) and need no edits.
Verify in the wa.web folder: npm run lint, npm run test:run, npm run build.

### Step 6 — full gate
AGENT.md §4 in full, including the dotnet format check and the theme/contrast/PII scripts. Commit as `feat: CHORE-recipient-gate unlock contract for the recipient page`.

### Docs close-out (orchestrator, own docs commit; not the Coder)
- `docs/03-technical-architecture.md:527` row 4, append to the purpose: "Password set and no valid ?t= → gate view: same keys, only from, orgName, orgLogoUrl and passwordRequired: true carry values; note/downloadsLeft/scheduledSendAt null, files [], hasDownloadAll/adsEnabled false. Valid ?t= or no password → full view."
- `docs/03-technical-architecture.md:588` example: set passwordRequired to false, and add the gate-view JSON under the block.
- `docs/03-technical-architecture.md:742` (TA-7.2 step 1): "files listed only if Active and, when a password is set, unlocked".
- F-TRF-003 feature spec, Technical notes, first bullet: append "with a password set, the full view needs a valid ?t= (gate view otherwise)".

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `src/wa.application/UseCases/Transfers/GetPublicTransferHandler.cs` | MODIFY | Step 1: gate-view early return; full view after it |
| `src/wa.application/UseCases/Transfers/GetPublicTransferResult.cs` | MODIFY | Step 2: XML docs |
| `src/wa.api/Endpoints/PublicTransferEndpoints.cs` | MODIFY | Step 2: null-safe files in endpoint 4 |
| `tests/wa.application.unit/Transfers/GetPublicTransferHandlerTests.cs` | MODIFY | Step 3 |
| `tests/wa.api.integration/UnlockEndpointTests.cs` | MODIFY | Step 4 |
| `src/wa.web/src/features/recipient/RecipientPage.test.tsx` | MODIFY | Step 5 |

Existing code at the edit points:

```csharp
// GetPublicTransferHandler.cs — keep
var gated = transfer.PasswordHash is not null;
var passwordRequired = gated && (_tokens.Verify(request.Token, request.LinkId) == false);
// replace from here to the end of Handle's return statement
// Active — full metadata payload; no SAS minted at page view, no download consumed.
var limits = await _limits.Resolve(ILimitsProvider.GuestPlanCode, cancellationToken); // ...

// PublicTransferEndpoints.cs — endpoint 4, current line
files = result.Files!.Select(f => new { fileId = f.FileId.ToString("n"), name = f.Name, sizeBytes = f.SizeBytes }),

// GetPublicTransferHandlerTests.cs — CreateHandler, current signature; the fourth ctor argument is _minter
private GetPublicTransferHandler CreateHandler(long maxZipSize, int maxDownloads) => new(

// UnlockEndpointTests.cs — current helper signature; the body sets Note = null
private async Task<Guid> SeedTransferAsync(int status, string linkId, string? senderEmail = null, int maxDownloads = 1, int downloadsCount = 0, long totalBytes = 0, string? password = null)
```
No constructor, port or DI change. `BrandingOwner` and `LogoPath` already exist in the unit test class; `UnlockTokenService` is public and in an already-imported namespace. Only the handler builds `GetPublicTransferResult` and only endpoint 4 reads it.

## 5. Open Questions / Risks

- The org logo stays part of the gate heading as a 30-minute inline read URL (FR-021-3), as rendered today.
- A non-browser consumer that reads `files` without unlocking gets an empty list; none exists in the repo.
- Rollout: API-only; old and new web clients both parse the gate view. Rollback is a single revert.
