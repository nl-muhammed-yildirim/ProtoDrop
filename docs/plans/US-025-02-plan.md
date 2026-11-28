# US-025-02 plan — Get a link I can send to people (F-COL-001, T-041 slice 2)

## 1. Goal

The create confirmation shows the collection link `{origin}/collect/{linkId}` in the transfer copy field (UI-Reference §4.4), and anyone who opens that link, signed in or not, gets a read-only guest page "Files for {title}" with the description. Unknown links and a switched-off gate show the SPA not-found screen.
**Exit check:** AC-025-2 and AC-025-3 (client half) pass in vitest (`CollectPage.test.tsx`, `collectionsRoute.test.ts`). The server half of AC-025-2 (anonymous read exposes only title + description) and EC-025-1 (double collision → 500 `INTERNAL`, no row, no event) pass in `tests/wa.api.integration/CreateCollectionEndpointTests.cs`. Then run the AGENT.md §4 gate (web part, plus the filtered integration class).

## 2. Design & Decisions

**What already exists (US-025-01, commits 88669a9 / 82e197b), so this task adds no backend code:**
- Minting: `LinkId.Mint()` with retry-once (`src/wa.application/UseCases/Collections/CreateCollectionHandler.cs:49-56`). This is FR-025-2's "same generator + collision rule".
- Anonymous read: `GET /api/v1/public/collections/{linkId}` sits behind `RequireFeature(FeatureGates.Collect)`. Its body is `{ title, description }`. A malformed or unknown id → 404 `NOT_FOUND`; gate off → 404 `FEATURE_DISABLED`.
- The created view already prints `collectUrl(linkId)` as plain text (`src/wa.web/src/features/collections/CreateCollectionPage.tsx:98-110`).

**EC-025-1 telemetry: mirror the transfer rule as built. No new name, so no DECISION is needed.**
- What F-TRF-002 "500 + `INTERNAL` telemetry" means in code:
  - `FinalizeTransferHandler` and `ResendTransferHandler` throw InvalidOperationException on the second collision (`src/wa.application/UseCases/Transfers/FinalizeTransferHandler.cs:70-76`, `src/wa.application/UseCases/Transfers/ResendTransferHandler.cs:55-61`).
  - `GlobalErrorMiddleware` catches it and writes the Error-level `LogUnhandledException` with the route template and stack (`src/wa.api/Middleware/GlobalErrorMiddleware.cs:34-39`, `:56-57`).
  - It then answers 500 `INTERNAL` with a correlationId. In Azure, that Error log plus the exception is the App Insights exception telemetry (TA-10.5).
- `CreateCollectionHandler` already throws the same exception (`:55`). So collections already follow the rule exactly.
- What is missing is an end-to-end proof. This task adds one integration fact, with an always-colliding `ICollectionStore` swapped in through the test factory.
- A dedicated TA-10.2 name (for example a link-collision event) would be a new closed-set member. Neither transfers nor the spec has one, so it is **not** added (see Open Questions).

**AC-025-2 server half.**
- One new fact creates a collection, then GETs the public URL with no cookie. It asserts that the JSON object has exactly the two properties `title` and `description`: no id, no owner, no linkId echo. This pins "the link is the only identifier" (story edge case) and the TA-9.4 no-PII-to-guest rule.

**Guest route `/collect/{linkId}` (TA-4.3 extension, TA-8.2 feature-folder layout).**
- Matcher: `matchCollectPath(pathname): string | null` goes in the existing `src/wa.web/src/features/collections/collectionsRoute.ts`, which already holds the collections path matchers.
  - Regex `^\/collect\/([0-9a-hjkmnpqrstvwxyz]{8})$` uses the same character class as RECIPIENT_PATH_RE (`src/wa.web/src/features/recipient/recipientRoute.ts:12`).
  - A drift-guard test reads `LinkId.cs` (the `src/wa.web/src/features/recipient/recipientRoute.test.ts:10-15` idiom).
  - Malformed paths fall through to the existing SPA 404 branch (`src/wa.web/src/App.tsx:191-198`). They never trigger a bogus fetch.
- App branch: `collectLinkId !== null ? <CollectPage linkId={collectLinkId} />`, placed immediately before the `linkId !== null` recipient branch (`src/wa.web/src/App.tsx:181`). It does not depend on `session`, because AC-025-2 says no account is required. The paths do not overlap any earlier branch.
- Data client `publicCollection.ts`: GET `${API_BASE}/public/collections/${linkId}`.
  - It sends **no** `credentials` (the guest needs no cookie, TA-4.2) and adds the traceparent header (`src/wa.web/src/features/recipient/RecipientStore.ts:31`, `:212` precedent).
  - 200 → `found`.
  - 404 → `notFound`, whether the code is `NOT_FOUND` or `FEATURE_DISABLED`. Gate-off is "absent, never disabled" (`src/wa.web/src/core/features/featureGates.ts:7`), with no enumeration signal and no separate `/features` round-trip.
  - Any other status → `error` with the correlationId from `parseProblem` (`src/wa.web/src/core/api/errorMap.ts:20`).
  - A thrown fetch → `error` without a correlationId.
- `CollectPage.tsx` phases are `loading | found | notFound | error`:
  - `found`: section `.cp` > card `.cp-card` with h1 collect.guest.heading "Files for {{title}}" (i18next `escapeValue: false`, `src/wa.web/src/core/i18n/init.ts:87`; React escapes the text). The description, when present, goes in a `<p className="cp-description">` with `white-space: pre-line`, because the description keeps LF per EC-025-3. The section gets `tabIndex={-1}` and is focused on found (EC-016-3 focus precedent, `src/wa.web/src/features/recipient/RecipientPage.tsx:100-106`).
  - `notFound`: `<ErrorScreen titleKey="notFoundTitle" actionLabelKey="goHome">` → pushState '/'.
  - `error`: `<ErrorScreen titleKey="somethingWrongTitle" actionLabelKey="tryAgain" correlationId>`; the action re-fetches.
  - `loading`: `<p role="status">` with collect.guest.loading.
  - The per-field setup (AC-025-2's "with the per-field setup rendered") and the upload UX belong to US-025-03 and F-COL-002. This page is the minimal shell they extend.

**Copy field (UI-Reference §4.4, "verbatim from transfers").**
- New `CollectLinkField.tsx` renders the exact LinkScreen markup and classes (`src/wa.web/src/features/sender/LinkScreen.tsx:310-319`):
  - `div.ls-field` > `span.ls-url` + `button.ls-copy-btn`;
  - the button text is link.ready.copy / link.ready.copied for 2 s;
  - a `p.ls-copy-success[role=status]` appears while copied.
- Reusing the `.ls-*` rules (`src/wa.web/src/index.css:390-427`, phone 44 px at `:1800`) and the existing i18n keys gives identical visuals and copy across products, with no new CSS for the field.
- The clipboard logic moves into a small deep helper, `src/wa.web/src/core/ui/copyText.ts` (`copyText(text): Promise<boolean>`: navigator.clipboard.writeText, then the hidden-textarea + execCommand fallback). It is copied verbatim from `LinkScreen.tsx:107-129`.
- LinkScreen and FilesPage keep their own inline copies. Switching them is a drive-by refactor (Open Questions).
- `autoFocus` prop: the created view focuses Copy on mount, because Copy is the primary action there (T-016-03 D-7 precedent, `LinkScreen.tsx:59-61`).
- In `CreateCollectionPage`, the created view replaces `<p className="cc-link">` with `<CollectLinkField url={collectUrl(created.linkId)} autoFocus />`. The now-unused `.cc-link` rule is removed (`src/wa.web/src/index.css:1259-1264`).

**i18n.** Two new keys in all 8 locales (key parity is pinned by `src/wa.web/src/core/i18n/init.test.ts:52`):
- collect.guest.heading "Files for {{title}}";
- collect.guest.loading "Loading…".

Everything else reuses existing keys.

**Not touched:**
- no new API, schema, env var, package, limit, ProblemCode or telemetry name;
- REPO-FACTS has no closed-set change;
- My Collections list (endpoint 26, T-042);
- contributor upload (US-026-*).

Tradeoff: the guest page makes no request to `/features`. A gate-off 404 and an unknown link render the same not-found screen, which is intended.

## 3. Implementation Plan

1. **Integration facts** (`tests/wa.api.integration/CreateCollectionEndpointTests.cs`).
   - `TestFactory` gets a constructor `TestFactory(bool collideAlways = false)`. When the flag is true, `ConfigureServices` also runs `services.RemoveAll<ICollectionStore>(); services.AddSingleton<ICollectionStore>(new AlwaysCollidingStore());`. Add `using wa.application.UseCases.Collections;`.
   - `StartAsync(bool gateOn, bool collideAlways = false)` passes the flag through.
   - New nested `private sealed class AlwaysCollidingStore : ICollectionStore`:
     - `LinkIdExistsAsync` → `Task.FromResult(true)`;
     - `AddAsync` → throw InvalidOperationException("AddAsync must not run after a double collision");
     - `FindByLinkIdAsync` → `Task.FromResult<Collection?>(null)`.
   - Facts:
     - `PublicGet_NoCookie_ExposesOnlyTitleAndDescription()` (AC-025-2 server half): gate on, Pro POST `{"title":"Client onboarding","description":"Line one\nLine two"}`, then GET `/api/v1/public/collections/{linkId}` with no cookie → 200. `EnumerateObject()` names, sorted, equal `["description","title"]`; the description comes back with its LF intact.
     - `DoubleCollision_Returns500Internal_NoRowNoEvent()` (EC-025-1): `StartAsync(gateOn: true, collideAlways: true)`, then Pro POST `{"title":"T"}`. Expect 500; body `code == "INTERNAL"`; `correlationId` a non-empty string; `RowCountAsync() == 0`; `_factory.Publisher.Published` empty.
   - Verify (Docker running): `dotnet test tests/wa.api.integration` filtered to FullyQualifiedName~CreateCollectionEndpointTests → 9/9.

2. **Clipboard helper.**
   - Create `src/wa.web/src/core/ui/copyText.ts`, with the body verbatim from `LinkScreen.tsx:107-124` and a JSDoc citing UI-Reference §4.4. It returns `ok`.
   - Test `src/wa.web/src/core/ui/copyText.test.ts` (jsdom; stub idiom `src/wa.web/src/features/sender/LinkScreen.test.tsx:49`):
     - writeText resolves → true and called with the text;
     - writeText rejects + execCommand stub returns true → true, and no textarea is left in the body;
     - both fail → false.

3. **Route matcher.**
   - In `collectionsRoute.ts` add COLLECT_PATH_RE and `matchCollectPath`, plus a comment that the class must equal LinkId.Charset.
   - Extend `collectionsRoute.test.ts`:
     - every LinkId.cs charset char routes (read the file as in `recipientRoute.test.ts:10-15`);
     - i/l/o/u, uppercase, 7 and 9 chars, `/collect/abcd2345/x` and `/collect/` → null;
     - `/collections/new` still does not match `matchCollectPath`.

4. **Public client.**
   - Create `src/wa.web/src/features/collections/publicCollection.ts`:
     ```ts
     export type PublicCollectionOutcome =
       | { kind: 'found'; title: string; description: string | null }
       | { kind: 'notFound' }
       | { kind: 'error'; correlationId?: string }
     export async function fetchPublicCollection(linkId: string): Promise<PublicCollectionOutcome>
     ```
     Mapping is as in §2. The body parse failure on a non-ok response is caught → `error`.
   - Test `publicCollection.test.ts`: URL equals API_BASE + '/public/collections/abcd2345'; the init has no credentials field; traceparent header present; 200 → found (description null kept); 404 NOT_FOUND and 404 FEATURE_DISABLED → notFound; 500 with correlationId 'abcd1234' → error carrying it; fetch throws → error.

5. **Copy field component.**
   - Create `src/wa.web/src/features/collections/CollectLinkField.tsx`: props `{ url: string; autoFocus?: boolean }`; the markup from §2; a COPIED_MS of 2000 with a comment citing UI-Reference §4.4; the timer cleared on unmount (`LinkScreen.tsx:100-104` idiom); `copyText` from step 2.
   - Test `CollectLinkField.test.tsx`: renders the url in `.ls-url`; click → writeText(url), button text "Copied ✓" and a status line; after `vi.advanceTimersByTime(2000)` it is back to "Copy"; autoFocus → `document.activeElement` is the button.

6. **Created view.**
   - In `CreateCollectionPage.tsx:103-105`, replace the `cc-link` paragraph with `<CollectLinkField url={collectUrl(created.linkId)} autoFocus />` (keep the label span). Remove the `.cc-link` rule from `index.css`.
   - Update `CreateCollectionPage.test.tsx:105-116`: keep the textContent assertion; add that `.ls-copy-btn` exists and is `document.activeElement`; clicking it with a clipboard stub writes `${window.location.origin}/collect/abcd2345`.

7. **Guest page.**
   - Create `src/wa.web/src/features/collections/CollectPage.tsx` (§2 phases). Load in `useEffect` keyed on `[linkId, attempt]` with a `cancelled` flag; the retry bumps `attempt`.
   - Create `CollectPage.test.tsx` (jsdom, fetch stubbed by URL; render idiom `CreateCollectionPage.test.tsx:34-40`):
     - AC-025-2: 200 → h1 "Files for Client onboarding", the description is shown, and the stub saw no `credentials` (no account/cookie needed);
     - AC-025-3: render linkId 'abcd2345' (title A), unmount, render 'wxyz6789' (title B). Each fetch URL carries its own id and each page shows its own title;
     - 404 NOT_FOUND → "Oops — this page moved."; 404 FEATURE_DISABLED → same screen; click Go to home → pathname '/';
     - 500 with correlationId → "Something went wrong." + Ref; click Try again → a second fetch, then 200 → found;
     - description null → no `.cp-description`; loading state has role=status.
   - Verify: `npx vitest run src/features/collections` (from src/wa.web).

8. **Wiring + styles + copy.**
   - `App.tsx`:
     - import `CollectPage` and `matchCollectPath` (extend the existing import at `:27`);
     - add `const collectLinkId = matchCollectPath(pathname)` next to `:77`;
     - insert the branch before `:181` with the comment "US-025-02 (AC-025-2): guest collection page — no session needed".
   - `index.css`: after the `.cc-gate` / `.cc-created-title` block, add these rules (existing tokens only):
     - `.cp { width: 100%; max-width: 560px; }`;
     - `.cp-card`: same declarations as `.cc-card`;
     - `.cp-heading`: same font-size/color tokens as `.cc-heading`, margin 0, line-height 1.3, overflow-wrap anywhere;
     - `.cp-description`: margin 0, font-size `var(--fs-body)`, the muted foreground color token used by `.mf-collections-tagline`, white-space pre-line, overflow-wrap anywhere;
     - `.cp:focus { outline: none; }` is **not** added (the focus ring stays).
   - Locales: add collect.guest.heading and collect.guest.loading after collect.created.backToFiles (`:306` in each file), with a trailing comma fix on the previous line:
     - en "Files for {{title}}" / "Loading…";
     - nl "Bestanden voor {{title}}" / "Laden…";
     - de "Dateien für {{title}}" / "Wird geladen…";
     - tr "{{title}} için dosyalar" / "Yükleniyor…";
     - fr "Fichiers pour {{title}}" / "Chargement…";
     - es "Archivos para {{title}}" / "Cargando…";
     - pt "Arquivos para {{title}}" / "Carregando…";
     - it "File per {{title}}" / "Caricamento…".
   - Verify (src/wa.web): `npm run lint && npm run test:run && npm run build`; from the repo root `node scripts/check-theme-tokens.mjs`, `node scripts/check-contrast.mjs` and the PII guard + selftest (all unchanged, so they must stay clean).

9. **Docs, in the feat commit.** `docs/03-technical-architecture.md` TA-4.3: add the row `/collect/{linkId}` | guest collection page (F-COL-001 US-025-02; no account; the contributor upload is F-COL-002) | public GET collections. REPO-FACTS is unchanged (no closed set or API change).

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `tests/wa.api.integration/CreateCollectionEndpointTests.cs` | MODIFY | collideAlways factory flag + AlwaysCollidingStore + 2 facts (AC-025-2 server half, EC-025-1) |
| `src/wa.web/src/core/ui/copyText.ts` | CREATE | clipboard + execCommand fallback → boolean |
| `src/wa.web/src/core/ui/copyText.test.ts` | CREATE | 3 paths |
| `src/wa.web/src/features/collections/collectionsRoute.ts` | MODIFY | + COLLECT_PATH_RE, matchCollectPath |
| `src/wa.web/src/features/collections/collectionsRoute.test.ts` | MODIFY | LinkId.cs drift guard + rejects |
| `src/wa.web/src/features/collections/publicCollection.ts` | CREATE | guest GET client (found / notFound / error) |
| `src/wa.web/src/features/collections/publicCollection.test.ts` | CREATE | outcomes, no credentials |
| `src/wa.web/src/features/collections/CollectLinkField.tsx` | CREATE | §4.4 copy field, LinkScreen markup |
| `src/wa.web/src/features/collections/CollectLinkField.test.tsx` | CREATE | copy, 2 s revert, autoFocus |
| `src/wa.web/src/features/collections/CollectPage.tsx` | CREATE | guest page /collect/{linkId} |
| `src/wa.web/src/features/collections/CollectPage.test.tsx` | CREATE | AC-025-2, AC-025-3, 404 / gate-off / 500 |
| `src/wa.web/src/features/collections/CreateCollectionPage.tsx` | MODIFY | created view uses CollectLinkField |
| `src/wa.web/src/features/collections/CreateCollectionPage.test.tsx` | MODIFY | copy button focus + clipboard |
| `src/wa.web/src/App.tsx` | MODIFY | /collect/{linkId} branch |
| `src/wa.web/src/index.css` | MODIFY | + `.cp*`, − `.cc-link` |
| `src/wa.web/src/core/i18n/locales/en.json` | MODIFY | 2 keys |
| `src/wa.web/src/core/i18n/locales/nl.json` | MODIFY | 2 keys |
| `src/wa.web/src/core/i18n/locales/de.json` | MODIFY | 2 keys |
| `src/wa.web/src/core/i18n/locales/tr.json` | MODIFY | 2 keys |
| `src/wa.web/src/core/i18n/locales/fr.json` | MODIFY | 2 keys |
| `src/wa.web/src/core/i18n/locales/es.json` | MODIFY | 2 keys |
| `src/wa.web/src/core/i18n/locales/pt.json` | MODIFY | 2 keys |
| `src/wa.web/src/core/i18n/locales/it.json` | MODIFY | 2 keys |

Docs in the same commit: docs/03-technical-architecture.md (TA-4.3 row, step 9).

#### Existing code the Coder changes

`tests/wa.api.integration/CreateCollectionEndpointTests.cs:76-83` and `:218-230`:
```csharp
    private async Task StartAsync(bool gateOn)
    {
        var flag = await _db.Set<FeatureFlag>().FirstAsync(f => f.Key == FeatureGates.Collect);
        flag.Value = gateOn ? "true" : "false";
        await _db.SaveChangesAsync();
        _factory = new TestFactory();
        _client = _factory.CreateClient();
    }
...
    private sealed class TestFactory : WebApplicationFactory<Program>
    {
        public RecordingPublisher Publisher { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IEventPublisher>();
                services.AddSingleton<IEventPublisher>(Publisher);
            });
        }
    }
```
The production registration that is replaced is a singleton factory lambda (`src/wa.api/ApiServices.cs:63`), so `RemoveAll<ICollectionStore>()` then `AddSingleton` is enough. ProblemWriter always writes `correlationId` (`src/wa.api/Middleware/ProblemWriter.cs:36`). Use the existing `Post(...)` and `JsonOf(...)` helpers.

`src/wa.web/src/features/collections/collectionsRoute.ts:6-10`:
```ts
export const NEW_COLLECTION_PATH = '/collections/new'

export function matchNewCollectionPath(pathname: string): boolean {
  return pathname === NEW_COLLECTION_PATH
}
```

`src/wa.web/src/features/sender/LinkScreen.tsx:107-129` (copy source for `copyText`; LinkScreen itself is NOT modified):
```tsx
  const handleCopy = async (): Promise<void> => {
    let ok = false
    try {
      await navigator.clipboard.writeText(url)
      ok = true
    } catch {
      // Fallback: temporary textarea + execCommand (non-secure contexts).
      const ta = document.createElement('textarea')
      ta.value = url
      ta.style.position = 'fixed'
      ta.style.opacity = '0'
      document.body.appendChild(ta)
      ta.select()
      try {
        ok = document.execCommand('copy')
      } finally {
        document.body.removeChild(ta)
      }
    }
    if (ok) {
      setCopied(true)
      timeoutRef.current = window.setTimeout(() => setCopied(false), 2000)
    }
  }
```
Markup to reproduce (`LinkScreen.tsx:310-319`):
```tsx
            <div className="ls-field">
              <span className="ls-url">{url}</span>
              <button type="button" className="ls-copy-btn" ref={copyBtnRef} onClick={() => void handleCopy()}>
                {copied ? i18n.t('link.ready.copied') : i18n.t('link.ready.copy')}
              </button>
            </div>
            {copied && (
              <p className="ls-copy-success" role="status">{i18n.t('link.ready.copied')}</p>
            )}
```
jsdom has no execCommand by default. Stub it in tests with `document.execCommand = vi.fn(() => true)` and restore it afterwards.

`src/wa.web/src/features/collections/CreateCollectionPage.tsx:98-110`:
```tsx
  if (phase === 'created' && created) {
    return (
      <div className="cc">
        <div className="cc-card">
          <h1 className="cc-heading">{i18n.t('collect.created.heading')}</h1>
          <p className="cc-created-title">{created.title}</p>
          <span className="pf-label">{i18n.t('collect.created.linkLabel')}</span>
          <p className="cc-link">{collectUrl(created.linkId)}</p>
          <button type="button" className="mf-new-btn" onClick={() => navigate(FILES_PATH)}>{i18n.t('collect.created.backToFiles')}</button>
        </div>
      </div>
    )
  }
```
`.cc-card > div { width: 100% }` (`src/wa.web/src/index.css:1224`) already stretches the `.ls-field` div to full width. `CollectPage` can reuse the local `navigate` helper shape (`CreateCollectionPage.tsx:16-19`) as its own private function, which is the accepted US-025-01 precedent.

`src/wa.web/src/index.css:1259-1264` (delete):
```css
.cc-link {
  margin: 0;
  font-size: var(--fs-small);
  color: …;  /* foreground token, index.css:1262 */
  word-break: break-all;
}
```

`src/wa.web/src/App.tsx:174-182`, insert the new branch before `linkId !== null`:
```tsx
          ) : matchNewCollectionPath(pathname) ? (
            // US-025-01 (F-COL-001): create-collection screen; a signed-out visitor gets the sign-in card.
            session ? <CreateCollectionPage /> : <AuthPage onSignedIn={handleSignedIn} />
          ) : matchAccountPath(pathname) ? (
            ...
            <AuthPage onSignedIn={handleSignedIn} />
          ) : linkId !== null ? (
            <RecipientPage linkId={linkId} />
```
`App.tsx` is a P0 file for `scripts/check-tap-targets.mjs` (`:27`), but the branch adds no interactive element there. `features/collections` is not in the P0 set.

Locale tail (`src/wa.web/src/core/i18n/locales/en.json:304-306`; the other 7 files have the same keys at the same lines):
```json
  "collect.created.heading": "Collection created",
  "collect.created.linkLabel": "Link to send",
  "collect.created.backToFiles": "Back to My Files"
```

## 4. Open Questions / Risks

1. **No dedicated collision telemetry name.** EC-025-1's "telemetry" is satisfied the way F-TRF-002 does it: an Error log plus the exception through GlobalErrorMiddleware, which becomes App Insights exception telemetry, and 500 `INTERNAL`. A named TA-10.2 event (for example a link-collision counter shared by transfers and collections) would need an owner decision and a closed-set change. It is not proposed here because it is astronomically rare and transfers have none.
2. **AC-025-2 "per-field setup rendered".** The guest page shows only the title and description. The field toggles arrive with US-025-03 and the upload UX with F-COL-002, and both extend `CollectPage`.
3. **Clipboard duplication.** `copyText` is new, but `LinkScreen.tsx:107` and `src/wa.web/src/features/files/FilesPage.tsx:259` keep inline copies. Switching them to the helper is a separate chore, not part of this task.
4. **"Link shown in My Collections"** (story edge case) depends on the list (endpoint 26 + UI), which is T-042 / a later story.
5. **Closed collections.** The public GET returns any status today. Closed / past-due guest behavior belongs to F-COL-004.
6. **Branch base.** This branch is cut from feature/US-025-01 (PR #730). When it is rebased onto origin/develop after the merge, the cited line numbers stay valid, because PR #730 is the content they cite.
