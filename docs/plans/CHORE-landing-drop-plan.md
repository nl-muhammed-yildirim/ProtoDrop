# CHORE-landing-drop plan — dropping files anywhere on the landing page stages them

## 1. Goal

Files dropped anywhere in the window while `DropZone` is mounted are staged exactly once and never make the browser navigate away. **Exit check:** the two new test files fail on 29fa43b and pass after the change; wa.web gate green.

Root cause: nothing cancels `dragover`, so a real browser never fires `drop` (the existing e2e specs dispatch a synthetic `drop`, so they never noticed).

## 2. Design & Decisions

- **D1 Window listeners in DropZone** (FR-001-1 full-viewport surface; TA-8.2, TA-8.3 unchanged). One mount effect adds `dragenter`, `dragover`, `dragleave`, `drop` on window (bubble phase) and removes them on unmount; the React drag props on `.dz` go away, so a drop is handled once. Events reach window from any element, including a full-viewport backdrop such as `.tb-menu-backdrop`; TopBar is not touched.
- **D2 File drags only:** `dataTransfer.types` includes `Files`. Anything else returns before any preventDefault, highlight or staging (text drags into the collect name/email inputs keep working).
- **D3 Nested targets:** React 18 handlers run at the root before window, so an event that is already defaultPrevented is left alone (no dropEffect, no staging). A drop always clears the highlight first. No nested target exists today: the only other drop target, `src/wa.web/src/features/profile/OrgLogoSection.tsx:141`, is on the profile route.
- **D4 Highlight without flicker:** remember the last entered/hovered target; clear only on a dragleave whose target is that one. Browsers fire the child's dragenter before the parent's dragleave, so child moves never clear. Preferred to a depth counter (drifts when a hovered node is removed or enter repeats) and to relatedTarget === null (unreliable in older WebKit). dragover re-sets it, so it self-heals.
- **D5 No modal code.** Evidence: the only dialogs are in AdminTransfersPage, AdminUsersPage, DoneConfirmDialog (used only by CollectionDashboardPage), FilesPage and DangerZone (profile); no portal and no native dialog exists. App renders exactly one route branch (`src/wa.web/src/App.tsx:169-217`), and DropZone mounts only in the `/` branch and in `src/wa.web/src/features/collections/CollectPage.tsx:146`. The active-transfers paywall in StagingList is inline.
- **D6 While/after sending:** a drop calls the same `addFiles` as the picker, so mid-send behaviour is identical on both mounts. After finalize App unmounts DropZone; the collect confirmation unmounts it too, removing the listeners.
- **D7 Existing e2e:** the two synthetic empty-folder drops lack `types` and would be ignored by D2; add `types: ['Files']` to their stub. The handler is not loosened for them.

## 3. Implementation Plan

1. CREATE the jsdom test; run `npx vitest run src/features/landing/DropZone.drag.test.tsx` and see it fail.
2. MODIFY DropZone per the snippet; same command passes.
3. Fix the two e2e stubs (D7); CREATE the Playwright spec.
4. Gate, from the wa.web folder: `npm run lint && npm run test:run && npm run build`, then `node ../../scripts/check-theme-tokens.mjs`, `node ../../scripts/check-contrast.mjs`, `node ../../scripts/check-telemetry-pii.mjs` and the last one again with `selftest`. One `fix:` commit. Never use port 5173.
5. Orchestrator runs Playwright. The repo config cannot be used as is: setting E2E_BASE_URL selects only the remote projects, and without it the base URL is port 5173 and globalSetup needs Azurite. Use a throwaway config in the session scratchpad (never in the repo, no imports) and run `npx playwright test -c <scratch>/pw.config.mjs` from the wa.web folder:

```js
export default { testDir: '<worktree>/src/wa.web/e2e', testMatch: /(landing-drop|ariaLive|staging)\.spec\.ts/, grep: /landing drop|AC-001-4|toast roles in DOM/, outputDir: '<scratch>/pw-out', workers: 1, use: { baseURL: 'http://localhost:5199', browserName: 'chromium' } }
```

The grep also re-checks both D7 stubs. Red proof: run only landing-drop with DropZone at 29fa43b.

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `src/wa.web/src/features/landing/DropZone.tsx` | MODIFY | Window drag effect replaces the `drop` function and the three React drag props |
| `src/wa.web/src/features/landing/DropZone.drag.test.tsx` | CREATE | jsdom behaviour tests |
| `src/wa.web/e2e/landing-drop.spec.ts` | CREATE | CDP trusted-drag spec |
| `src/wa.web/e2e/ariaLive.spec.ts` | MODIFY | `types: ['Files']` in the synthetic drop stub (line 104) |
| `src/wa.web/e2e/staging.spec.ts` | MODIFY | `types: ['Files']` in the synthetic drop stub (line 127) |

**DropZone.tsx.** Existing code to remove:

```tsx
import type { DragEvent as ReactDragEvent, FormEvent } from 'react' // keep FormEvent only

function drop(e: ReactDragEvent<HTMLElement>): void { /* whole function */ }

onDragEnter={(e) => { if (e.dataTransfer) setDragOver(true) }}
onDragLeave={() => setDragOver(false)}
onDrop={drop}
```

Paste effect, toast effect, `browse` and click handlers stay. Add `isFileDrag` at module level and the effect after the paste effect:

```tsx
/** A drag that carries files; text and link drags keep the browser default. */
function isFileDrag(e: DragEvent): boolean {
  return e.dataTransfer?.types?.includes('Files') ?? false
}

// FR-001-1: the whole window is the drop surface. Browsers fire drop only when dragover was cancelled, and a file dropped on an
// uncancelled spot (or on an overlay such as an open menu's backdrop) would navigate away and lose the staged rows.
useEffect(() => {
  let lastTarget: EventTarget | null = null // a child's dragenter precedes its parent's dragleave: only leaving the last target leaves the window
  function onDragOver(e: DragEvent): void { // dragenter and dragover
    if (!isFileDrag(e)) return
    lastTarget = e.target
    setDragOver(true)
    if (e.defaultPrevented) return // a nested drop target owns this spot
    e.preventDefault()
    if (e.dataTransfer) e.dataTransfer.dropEffect = 'copy'
  }
  function onDragLeave(e: DragEvent): void {
    if (e.target !== lastTarget) return
    lastTarget = null
    setDragOver(false)
  }
  function onDrop(e: DragEvent): void {
    lastTarget = null
    setDragOver(false)
    if (e.defaultPrevented || !isFileDrag(e) || !e.dataTransfer) return
    e.preventDefault()
    const result = collectFiles(e.dataTransfer) // DataTransfer is structurally a DropSource (no cast).
    stageFiles(result.entries)
    if (result.skipped > 0) setLocalToast(i18n.t('landing.dropzone.skipToast'))
  }
  window.addEventListener('dragenter', onDragOver)
  window.addEventListener('dragover', onDragOver)
  window.addEventListener('dragleave', onDragLeave)
  window.addEventListener('drop', onDrop)
  return () => { /* the four matching removeEventListener calls */ }
}, [])
```

**DropZone.drag.test.tsx.** First line `// @vitest-environment jsdom`; setup as in `src/wa.web/src/features/landing/StagingList.test.tsx:1-27` (IS_REACT_ACT_ENVIRONMENT, createRoot + act), but keep root and host mounted; afterEach unmounts, resets the upload store, removes extra nodes. Helper: `new Event(type, { bubbles: true, cancelable: true })`, defineProperty `dataTransfer` = `{ types, files, dropEffect: 'none' }`, dispatched inside act; returns the event. Cases:
1. File dragenter and dragover on `.dz`: defaultPrevented, dropEffect copy; same on an element outside the mount host.
2. Drop on `.dz`, on the Choose files button and on an outside element: defaultPrevented, exactly one row each with name and size, its File in `stagedHandles`.
3. Drop on a fixed full-viewport sibling div with class `tb-menu-backdrop` on body: one row.
4. Types `['text/plain']`: dragenter/dragover/drop not prevented, no highlight, no row.
5. An inner element whose listener preventDefaults dragover/drop: dropEffect untouched, no row.
6. Highlight: enter `.dz` on; enter child button then leave `.dz` still on; leave button off; enter an outside element on; drop off.
7. Unmount: spies show the same handlers passed to window removeEventListener for all four types; a later file dragover/drop is not prevented, no row.
8. Empty-folder shape (`files: []`, `entries: [{}]`, types Files): skip toast, no row.

**landing-drop.spec.ts.** Imports as in `src/wa.web/e2e/topbar-nav.spec.ts:1-2`, plus `makeSparseFiles` from `./helpers` (one small file; cleanup in finally). Describe title `landing drop`. Helper (gives trusted events):

```ts
async function drag(page: Page, x: number, y: number, path: string, types: Array<'dragEnter' | 'dragOver' | 'drop'>): Promise<void> {
  const cdp = await page.context().newCDPSession(page)
  for (const type of types) await cdp.send('Input.dispatchDragEvent', { type, x, y, data: { items: [], files: [path], dragOperationsMask: 1 } })
  await cdp.detach()
}
```

Four tests: `.dz`; `.dz-button`; outside the zone (x = 5, mid viewport height); an injected position:fixed, inset 0, z-index 9999 div, dropped at the `.dz` centre (assert elementFromPoint there is that div). Coordinates are the bounding-box centre of the target. Each: goto `/`, `.dz` visible, dragEnter + dragOver, `.dz-dragover` count 1, drop, `.sl-row` count 1 containing the file name, `.dz-dragover` count 0, page URL unchanged. No API, no seeding. The file stays directly under the e2e folder: the staging projects match only its remote subfolder (`src/wa.web/playwright.config.ts:26-30`), so they can never pick it up.

**Existing e2e stubs**, same line in both files: `value: { files: [], entries: [{}] }` becomes `value: { types: ['Files'], files: [], entries: [{}] }`; update the trailing comment (the handler also reads types).

## 5. Open Questions / Risks

- Follow-up, out of scope: folder drops. DataTransfer has no `entries`; real browsers put the folder in `files` as a pseudo-file, so a real folder drop (which did nothing before, because drop never fired) now stages a row that cannot upload. The AC-001-4 skip toast is only reachable synthetically.
- Follow-up, out of scope: screens without DropZone (link screen, profile) still let the browser open a missed file.
- Chromium also reports `Files` for an in-page image drag; neither mounting route renders an img today.
