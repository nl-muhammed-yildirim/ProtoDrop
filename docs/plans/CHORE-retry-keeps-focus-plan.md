# CHORE-retry-keeps-focus — Keep keyboard focus after Retry on a failed upload

**Issue:** #920 (Bug, F-TRF-016 accessibility, shared upload rows). No milestone row, no task file; the issue body is the spec.
**Branch:** `feature/CHORE-retry-keeps-focus` (from `origin/develop` 586ba50).

## 1. Goal

After Retry on a failed file row, keyboard focus lands on a control that is still on the page (never on the page body), and never moves when the user has already moved it. This holds on the landing page and on the contributor page (`/collect/{linkId}`).
**Exit check:** 6 new Vitest tests (4 contributor-page tests, 2 landing tests) pass; the existing U-12 and Remove focus tests stay green; `python scripts/gate.py` web steps green; a manual keyboard pass with visible focus on both pages.

## 2. Design & Decisions

**Root cause** (`src/wa.web/src/features/landing/StagingRows.tsx:54-61`):
- The Retry handler moves focus only `if (onRetry)`. Only the landing passes `onRetry` (`StagingList.tsx:257`). The contributor page renders `<StagingRows files=… overFileIds=… />` with no callbacks (`CollectPage.tsx:185`).
- On the contributor page, the engine's `retry` sets the row to `uploading` (`UploadEngine.ts:263`). That removes Retry (`StagingRows.tsx:54`) and Remove (`StagingRows.tsx:63`, EC-064-1.3). The focused button is gone, so focus falls to the body.
- On the landing, the rAF focus call runs without checking where focus is. If the user moves focus before the next frame, the call takes it away.

**Decision 1: one focus rule for Retry, in StagingRows, for both pages.** The landing's own targets stay in front (spec F-UXR-005 focus table row U-12: "the Remove button of that row (Retry disappears); in Waiting the panel heading", `docs/features/Phase W-Web-Redesign/F-UXR-005/F-UXR-005-send-flow.md:346`). After them comes the same order Remove already uses (`StagingRows.tsx:71-75`, T-016-04 D-2). Resolved on the next frame, after React has rendered the new row state:
1. this row's Remove, if it is still there (landing: `removeWhileUploading`; U-12 Editing);
2. the landing panel heading `.lf-panel-heading`, if present (U-12 Waiting; it does not exist on the contributor page);
3. the Remove of the next row below that has one (EC-064-1.3: rows in flight have no Remove, so skip them);
4. an enabled Send: `.sl-send:not(:disabled), .ls-send-btn:not(:disabled)`. The contributor Send is `.sl-send.cp-submit` (`CollectPage.tsx:224`). It is enabled after an incomplete Send, because `sending` is false again;
5. Choose files `.dz-button` (`DropZone.tsx:246`, `:259`). It always renders while the drop zone is shown.

Tradeoff: there is no "previous row" step. This matches Remove (issue scope: "Keep what Remove does"), and Send or Choose files is always reachable.

**Decision 2: do not take focus away (issue scope bullet 2).** On the frame, move focus only when the Retry button is disconnected and the active element is the body or null. In every other case the user, or another handler, owns focus, so the code does nothing. The contributor page already follows this pattern for Send (`CollectPage.tsx:74`, `document.activeElement === document.body`).

**Decision 3: a retry that fails again.** The row goes back to `failed`, and a new Retry button renders. Focus stays on the target from Decision 1, which is still on the page, so nothing is lost. Focus does not jump back to the new Retry: that would take focus away (Decision 2). The new Retry is one Shift+Tab away, and the row's `aria-live="polite"` failure text (`StagingRows.tsx:39`, T-016-01 pattern) announces the new failure.

**Not changed:** the Remove handler, `UploadEngine`, `sendFlowStore`, CSS and i18n. There are no new tokens, keys, packages or telemetry events. This is a markup-level focus fix like T-016-04 D-2 (no positive tabindex). TA impact: web client only (TA-8.3 upload rows); there is no server or onion-layer change.

## 3. Implementation Plan

**Step 1. Fix the Retry focus in `src/wa.web/src/features/landing/StagingRows.tsx`.**
- Add a module-level (not exported) helper below the imports, with a one-line JSDoc:

```tsx
/** CHORE-retry-keeps-focus: where focus goes when a row's Retry disappears — this row's Remove, the landing panel heading, the next row's Remove, an enabled Send, else Choose files. */
function retryFocusTarget(row: Element | null): HTMLElement | null {
  const live = row?.isConnected ? row : null
  const own = live?.querySelector<HTMLElement>('.sl-remove')
  if (own) return own
  const heading = document.querySelector<HTMLElement>('.lf-panel-heading')
  if (heading) return heading
  for (let next = live?.nextElementSibling ?? null; next; next = next.nextElementSibling) {
    const remove = next.querySelector<HTMLElement>('.sl-remove')
    if (remove) return remove
  }
  return document.querySelector<HTMLElement>('.sl-send:not(:disabled), .ls-send-btn:not(:disabled)') ?? document.querySelector<HTMLElement>('.dz-button')
}
```

- Replace the Retry `onClick` (lines 55-60) with:

```tsx
onClick={(e) => {
  const retry = e.currentTarget
  const row = retry.closest('li')
  void retryFile(f.id)
  // T-064-05-02 (U-12) + CHORE-retry-keeps-focus: Retry goes away, so on the next frame hand focus to a control that is still there.
  // Only when focus fell to the page: a user who already moved focus keeps it.
  requestAnimationFrame(() => {
    const active = document.activeElement
    if (retry.isConnected || (active !== null && active !== document.body)) return
    retryFocusTarget(row)?.focus()
  })
}}
```

- Update the file JSDoc (lines 7-12): add "Retry hands focus the same way (CHORE-retry-keeps-focus)" after the Remove sentence.
- Verify: `cd src/wa.web && npx vitest run src/features/landing/StagingList.test.tsx`. The existing U-12 Editing/Waiting and U-14/U-15 tests must stay green.

**Step 2. Add contributor-page tests to `src/wa.web/src/features/collections/CollectPage.test.tsx`.**
- At the top, next to `realStart` (line 46), add `const realRetry = useUploadEngine.getState().retry`. In `afterEach` (line 50), change the call to `useUploadEngine.setState({ start: realStart, retry: realRetry })`.
- In `describe('focus', …)` (line 1092, inside `CollectPage redesign (US-068-04)`; it can use `reply` and `frame` from line 942/947), add these helpers:
  - `stubRetry(failAgain = false)` sets `useUploadEngine.setState({ retry: async (id) => { … } })`. The stub sets row `id` to `'uploading'` via `useUploadEngine.setState((s) => ({ files: s.files.map(…) }))`. When `failAgain` is true, it then runs `await Promise.resolve()` and sets the row back to `'failed'`.
  - `failRows(...names: string[])` uses act and setState to mark the named rows `'failed'`.
- Tests (each one: `stubFetch({ abcd2345: reply({}) })`, `render`, `await flush()`, `addFiles`, then try/finally cleanup):
  1. `Retry on the only row hands focus to Send` (Done bullet 1): add a.txt, `failRows('a.txt')`, `stubRetry()`. Focus `.sl-retry`, then click it in act. Run `await act(async () => { await frame() })`. Expect `.sl-retry` to be null, `.sl-remove` to be null (EC-064-1.3), and the active element to be `.cp-submit`.
  2. `Retry on one of several rows hands focus to the next row's Remove` (Done bullet 2): add a.txt and b.txt, then set b.txt to `'done'` and a.txt to `'failed'`. Retry a.txt, then frame. Expect the active element to be the `.sl-remove` inside the second `li.sl-row`.
  3. `Retry on the last of several rows hands focus to Send` (Done bullet 2, last-row case): a.txt done, b.txt failed. Retry b.txt, then frame. Expect the active element to be `.cp-submit`.
  4. `Retry leaves focus alone when the contributor moved it` (Done bullet 3): one failed row and `stubRetry()`. Click Retry, then `act(() => { (host.querySelector('#cp-name') as HTMLInputElement).focus() })` before the frame. Run the frame, then expect the active element to be `#cp-name`.
  5. `a Retry that fails again keeps focus on the page` (Done bullet 4): one failed row and `stubRetry(true)`. Click Retry, `await flush()`, then frame. Expect `.sl-retry` not to be null (the row failed again), the active element to be `.cp-submit`, and the active element not to be the body.
- Verify: `cd src/wa.web && npx vitest run src/features/collections/CollectPage.test.tsx`.

**Step 3. Add a landing test to `src/wa.web/src/features/landing/StagingList.test.tsx`.**
- In `describe('landing flow: focus table (spec 5.4)', …)`, directly after the test `U-12: Retry in Waiting moves focus to the panel heading` (around line 413-422), add:
  - `U-12: Retry leaves focus alone when the user moved it` (Done bullet 3, landing). Use the same setup as `U-12: Retry in Editing…` (line 403: `hangFetch`, `mount`, add a.jpg, set the row failed). Then `focusIn(q('.sl-retry'))`, `click(q('.sl-retry'))`, `focusIn(q('#lf-files-heading'))`, and `await act(async () => { await new Promise<void>((r) => { requestAnimationFrame(() => r()) }) })`. Expect `active()?.id` to be `'lf-files-heading'`.
- Verify: `cd src/wa.web && npx vitest run src/features/landing/StagingList.test.tsx`.

**Step 4. Run the gate (web only, no integration run, per the issue and AGENT.md §4).**
- From the repo root: `python scripts/gate.py`. The diff is web-only, so it runs `npm run lint`, `npm run test:run`, `npm run build`, and the theme/contrast/PII scripts. All must be green.
- No `dotnet` or integration classes are affected.

**Step 5. Manual keyboard pass (Done bullet 2; Reviewer or owner, local stack per AGENT.md §5).**
- Landing `/`: add 2 files and fail one upload (DevTools Network "Offline"). Tab to Retry and press Enter. A visible focus ring must be on that row's Remove (Editing) or on the panel heading (Waiting). It must not be on the body.
- Contributor `/collect/{linkId}`: choose a file, press Send while offline, and go back online. Tab to Retry and press Enter. The focus ring must be on the next row's Remove, else on Send, else on Choose files. Press Shift+Tab: it must reach the expected controls.
- Record the result in the PR body. No screenshots are required.

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `src/wa.web/src/features/landing/StagingRows.tsx` | MODIFY | Add the `retryFocusTarget` helper. In the Retry onClick, always schedule the focus hand-off, guarded so focus moves only when it fell to the body. Update the file JSDoc. |
| `src/wa.web/src/features/collections/CollectPage.test.tsx` | MODIFY | Add `realRetry` save/restore, the `stubRetry` and `failRows` helpers, and 5 Retry focus tests in `describe('focus')`. |
| `src/wa.web/src/features/landing/StagingList.test.tsx` | MODIFY | Add 1 test, "U-12: Retry leaves focus alone when the user moved it", after the U-12 Waiting test. |

**`src/wa.web/src/features/landing/StagingRows.tsx`** (the current code to change, lines 54-61):

```tsx
          {f.status === 'failed' && (
            <button type="button" className="sl-retry" aria-label={i18n.t('landing.staging.retryAria', { name: f.name })} onClick={(e) => {
              const row = e.currentTarget.closest('li')
              void retryFile(f.id)
              // T-064-05-02 (focus table U-12): Retry goes away, so focus moves to this row's Remove, or in a waiting panel to its heading.
              if (onRetry) requestAnimationFrame(() => (row?.querySelector<HTMLElement>('.sl-remove') ?? document.querySelector<HTMLElement>('.lf-panel-heading'))?.focus())
            }}>{i18n.t('landing.staging.retryButton')}</button>
          )}
```

Context:
- The callers are `StagingList.tsx:253-260` (landing: `onRetry` goes to `sendFlow.retryRow`, `removeWhileUploading`, `canRemove`) and `CollectPage.tsx:185` (no props, so the engine retry is used). The component's props do not change, so no caller edits are needed.
- After this change, `onRetry` is still used for `retryFile` (line 27). Do not remove the prop.
- The Remove handler (lines 70-76) stays exactly as it is.

**`src/wa.web/src/features/collections/CollectPage.test.tsx`**:

```tsx
const realStart = useUploadEngine.getState().start

afterEach(() => {
  vi.unstubAllGlobals()
  useUploadEngine.setState({ start: realStart }) // fakeUploadDone() replaces it per test
  useUploadEngine.getState().reset()
  useFolderDrop.setState({ reading: 0 })
})
```

Context:
- `StagingRows` reads `useUploadEngine((s) => s.retry)` (`StagingRows.tsx:25`), so `setState({ retry })` replaces it for the test. This is the same pattern as `fakeUploadDone` (line 207).
- `reply`, `frame` and `follows` are defined at lines 942-947. `describe('focus')` starts at line 1092. Model the new tests on `removing the last of two rows focuses Send` (lines 1151-1162).
- `#cp-name` is rendered with `reply({})` (it is used the same way at line 1131).

**`src/wa.web/src/features/landing/StagingList.test.tsx`**: helpers `active`, `focusIn` and `q`/`click`/`mount`/`hangFetch` are already in the file (lines 30, 350-352). Model the new test on the U-12 tests at lines 403-422.

## 5. Open Questions / Risks

- **Send as the target while a file uploads (contributor page):** Send is enabled after an incomplete Send, so a second Enter submits again while the retried file is still uploading. This is existing behavior: the same Send is reachable by Tab today, and `send()` waits for the upload. It does not block this task. If the owner wants Choose files first in that case, the change is one line in `retryFocusTarget`.
- **jsdom vs browser:** jsdom moves the active element to the body when the focused node is removed, as browsers do. The contributor test at `CollectPage.test.tsx:1117` notes one jsdom gap (disabled buttons keep focus). It does not apply here because Retry is unmounted, not disabled.
- **No DECISION needed:** this task has no package, schema, limit, security, environment or cost change.
