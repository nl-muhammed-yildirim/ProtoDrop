# CHORE-folder-drop plan — dropped folders are flattened into staging

## 1. Goal

A real folder drop stages the files inside (any depth) and reports empty or unreadable folders with the existing skip toast (US-001-01 "Drag a folder", AC-001-4), on the landing and collection pages. **Exit check:** the new tests fail on ae8f41e and pass after; wa.web gate green; trusted-drop Playwright specs green.

Root cause: `collectFiles` reads a DataTransfer property `entries` that no browser has. A folder sits in `files` as a pseudo-File and gets staged. Probed in Chromium with a trusted CDP drop: `items[i].webkitGetAsEntry()` walks real temp folders, `readEntries` batches at 100, nested bytes are readable, and the reader must be drained until an empty batch.

## 2. Design & Decisions

- **D1 New module** folderDrop.ts beside DropZone (TA-8.2; staging stays client-side, TA-8.3). `readFolderDrop(source, signal)` returns null synchronously unless at least one item is a directory; otherwise one promise that never rejects. All `webkitGetAsEntry` and `getAsFile` calls happen synchronously before the walk. Structural types with optional members need no cast and lib.dom satisfies them.
- **D2 Plain drops unchanged:** null means the handler runs the synchronous `files` path. That covers missing `items`, missing `webkitGetAsEntry`, and all-null entries. Folders are recognised by isDirectory only; 0-byte files are staged as today (EC-001-3).
- **D3 Drops with a directory:** one walk, one `addFiles` after it. Order: top-level items in drop order; inside a folder by name (code units), depth first, whatever order readEntries gave. A top-level file, or a null entry, uses its DataTransfer File; without one it counts as skipped. Display name = file name only (FR-004-5: zip entries are top-level, no folder). Duplicate names are kept (EC-001-2).
- **D4 Toast** when a directory at any depth contributes no files, or when anything cannot be read. The spec clause "files inside are flattened; empty folders are skipped with a toast" is unqualified and sits under "Drag a folder", so an empty subfolder counts too. A read error keeps everything already read.
- **D5 Cancel = unmount** (AbortController local to the drop effect). Verified sufficient: App unmounts DropZone once finalized and on every other route; CollectPage swaps DropZone for the loading line on mount and linkId change, and for the confirmation on submit; "Send again" and "Send something else" reset the engine only while DropZone is already gone. An aborted walk stages nothing, sets no state, and stops walking.
- **D6 Overlapping drops** run independently and append in completion order; nothing is lost.
- **D7 Send waits for a walk (in scope: the async walk makes it newly wrong).** Before, a drop was staged before Send could be clicked. Now, Send during a walk could (a) submit a collection whose files are optional without the dropped files and show the confirmation, or (b) append rows while the draft is in flight, which have no minted URL. So a tiny store `useFolderDrop` counts running walks; both pages disable Send and guard `send` on it. Unmount zeroes the count (a single DropZone is mounted at a time). A drop begun after Send was clicked behaves exactly like a late picker add and is out of scope (section 5).
- No AGENT.md section 7 item is touched: no package, schema, limit, PII, env var, i18n key, CSS or telemetry change.

## 3. Implementation Plan

Run from the wa.web folder.
1. Update/write unit tests; `npx vitest run src/features/landing src/features/collections/CollectPage.test.tsx` is red.
2. CREATE folderDrop.ts; MODIFY DropZone, StagingList, CollectPage; same command green.
3. E2E helper and specs.
4. Gate: `npm run lint && npm run test:run && npm run build`; `node ../../scripts/check-theme-tokens.mjs`; `node ../../scripts/check-contrast.mjs`; `node ../../scripts/check-telemetry-pii.mjs`, and again with `selftest`. One `fix: CHORE-folder-drop ...` commit.
5. Orchestrator runs Playwright against a fresh Vite dev server on port 5199 (never 5173), with a throwaway config outside the repo; `npx playwright test -c <scratch>/pw.config.mjs`:

```js
export default { testDir: '<worktree>/src/wa.web/e2e', testMatch: /(landing-drop|folder-drop|ariaLive|staging)\.spec\.ts/, grep: /landing drop|folder drop|AC-001-4|toast roles in DOM/, outputDir: '<scratch>/pw-out', workers: 1, use: { baseURL: 'http://localhost:5199', browserName: 'chromium' } }
```

Red proof: restore only the src/ files to ae8f41e and run folder-drop (and AC-001-4 in staging).

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `src/wa.web/src/features/landing/folderDrop.ts` | CREATE | Walk + running-walk store |
| `src/wa.web/src/features/landing/folderDrop.test.ts` | CREATE | Walk unit tests |
| `src/wa.web/src/features/landing/DropZone.tsx` | MODIFY | Drop handler; remove `entries` and its comment |
| `src/wa.web/src/features/landing/DropZone.test.tsx` | MODIFY | collectFiles tests |
| `src/wa.web/src/features/landing/DropZone.drag.test.tsx` | MODIFY | Case 8 + folder drops |
| `src/wa.web/src/features/landing/StagingList.tsx` | MODIFY | Send waits for a walk |
| `src/wa.web/src/features/landing/StagingList.test.tsx` | MODIFY | Gate test |
| `src/wa.web/src/features/collections/CollectPage.tsx` | MODIFY | Send waits for a walk |
| `src/wa.web/src/features/collections/CollectPage.test.tsx` | MODIFY | Gate test |
| `src/wa.web/e2e/drop-helpers.ts` | CREATE | Trusted drag + temp tree |
| `src/wa.web/e2e/folder-drop.spec.ts` | CREATE | Trusted folder-drop specs |
| `src/wa.web/e2e/landing-drop.spec.ts` | MODIFY | Import shared `drag` and `centre` |
| `src/wa.web/e2e/ariaLive.spec.ts` | MODIFY | Trusted empty-folder drop (around line 104) |
| `src/wa.web/e2e/staging.spec.ts` | MODIFY | Trusted empty-folder drop (around line 127) |

**folderDrop.ts**

```ts
import { create } from 'zustand'

export interface DroppedFile { name: string; size: number; file: File }

/** lib.dom's FileSystemEntry family satisfies this without a cast: file entries have file(), directories createReader(). */
export interface DropEntry {
  name: string
  isDirectory: boolean
  file?(ok: (file: File) => void, fail: (error: unknown) => void): void
  createReader?(): DropReader
}
export interface DropReader { readEntries(ok: (entries: DropEntry[]) => void, fail: (error: unknown) => void): void }
export interface DropItem { kind: string; getAsFile(): File | null; webkitGetAsEntry?(): DropEntry | null }
/** Boundary shape of a drop; lib.dom's DataTransfer satisfies it directly. */
export interface DropSource { items?: ArrayLike<DropItem> }
export interface FolderDropResult { entries: DroppedFile[]; skipped: number }

/** Folder walks still running; Send waits for them so dropped files cannot be left out. */
export const useFolderDrop = create<{ reading: number }>(() => ({ reading: 0 }))

const staged = (file: File): DroppedFile => ({ name: file.name, size: file.size, file })
const byName = (a: DropEntry, b: DropEntry): number => (a.name < b.name ? -1 : a.name > b.name ? 1 : 0)

/**
 * Flattens a drop that contains a folder (US-001-01); null = no folder, use `files`. The items are read before the first await:
 * the browser empties them when the event handler returns. Never rejects; `skipped` counts empty folders and unreadable entries.
 */
export function readFolderDrop(source: DropSource, signal: AbortSignal): Promise<FolderDropResult> | null {
  const slots = Array.from(source.items ?? [])
    .filter((item) => item.kind === 'file')
    .map((item) => ({ entry: item.webkitGetAsEntry?.() ?? null, file: item.getAsFile() }))
  return slots.some((s) => s.entry?.isDirectory) ? walk(slots, signal) : null
}

async function walk(slots: Array<{ entry: DropEntry | null; file: File | null }>, signal: AbortSignal): Promise<FolderDropResult> {
  const result: FolderDropResult = { entries: [], skipped: 0 }
  for (const { entry, file } of slots) {
    if (signal.aborted) break
    if (entry?.isDirectory) await walkFolder(entry, result, signal)
    else if (file) result.entries.push(staged(file))
    else result.skipped += 1
  }
  return result
}

async function walkFolder(folder: DropEntry, result: FolderDropResult, signal: AbortSignal): Promise<void> {
  const before = result.entries.length
  const children: DropEntry[] = []
  try {
    const reader = folder.createReader?.()
    while (reader && !signal.aborted) { // Chromium hands out at most 100 entries per call
      const batch = await new Promise<DropEntry[]>((ok, fail) => reader.readEntries(ok, fail))
      if (!batch.length) break
      children.push(...batch)
    }
  } catch {
    result.skipped += 1 // the batches already read still count
  }
  for (const child of children.sort(byName)) {
    if (signal.aborted) return
    if (child.isDirectory) { await walkFolder(child, result, signal); continue }
    try {
      result.entries.push(staged(await new Promise<File>((ok, fail) => {
        if (child.file) child.file(ok, fail)
        else fail(new Error('entry has no file'))
      })))
    } catch {
      result.skipped += 1
    }
  }
  if (result.entries.length === before) result.skipped += 1
}
```

**DropZone.tsx** — replace the local DropSource interface (with its comment) and collectFiles by:

```tsx
/** The plain-file path: every dropped File, in drop order. */
export function collectFiles(files: ArrayLike<File>): Entry[] {
  return Array.from(files, (file) => ({ name: file.name, size: file.size, file }))
}
```

Existing onDrop tail to replace:

```tsx
const result = collectFiles(e.dataTransfer) // DataTransfer is structurally a DropSource (no cast).
stageFiles(result.entries)
if (result.skipped > 0) setLocalToast(i18n.t('landing.dropzone.skipToast'))
```

New (with `const unmounted = new AbortController()` at the top of the effect):

```tsx
const walk = readFolderDrop(e.dataTransfer, unmounted.signal)
if (!walk) { stageFiles(collectFiles(e.dataTransfer.files)); return } // no folder: stays synchronous
useFolderDrop.setState((s) => ({ reading: s.reading + 1 }))
void walk.then(({ entries, skipped }) => {
  if (unmounted.signal.aborted) return // the page moved on: these rows would land in a later transfer
  stageFiles(entries)
  useFolderDrop.setState((s) => ({ reading: s.reading - 1 }))
  if (skipped > 0) setLocalToast(i18n.t('landing.dropzone.skipToast'))
})
```

The effect cleanup starts with `unmounted.abort(); useFolderDrop.setState({ reading: 0 })`. Only DropZone and DropZone.test.tsx call collectFiles.

**StagingList.tsx** — existing code to change:

```tsx
if (sending || finalized !== null) return
<button type="button" className="btn-primary sl-send" onClick={() => void send()}>   // finalizeError branch
disabled={files.length === 0 || message !== null}                                  // Send
```

Add `const reading = useFolderDrop((s) => s.reading > 0)` beside the other hooks (before any return). Guard: `|| useFolderDrop.getState().reading > 0`. Try again: `disabled={reading}`. Send: `|| reading`.

**CollectPage.tsx** — same hook beside `const overall` (above the early returns). Existing code:

```tsx
if (sending || message !== null || filesMissing) return
disabled={sending || message !== null || filesMissing}
```

Guard with `|| useFolderDrop.getState().reading > 0`; button with `|| reading`.

**folderDrop.test.ts** (hand-built entries; `file()` and `readEntries` reply via queueMicrotask). Cases:
1. Nested; 250 files in batches of 100 (all 250, sorted); empty folder: skipped 1; empty subfolder in a non-empty folder: files and skipped 1.
2. Mixed loose, folder, loose: order kept, top-level Files identical by reference, their entry `file()` never called.
3. `file()` error, readEntries error on the second batch, synchronous throw from createReader: the rest is kept, skipped counted, promise resolves.
4. 0-byte file kept, skipped 0; duplicate names kept.
5. webkitGetAsEntry and getAsFile of every item were called once by the time readFolderDrop returns (make them return null afterwards; the result is still complete).
6. Null for: no items, no webkitGetAsEntry, all-null entries, file entries only. Null entry beside a folder uses getAsFile; a null file counts as skipped.
7. Abort mid-walk stops calling readEntries.

**DropZone.test.tsx** — the collectFiles tests call it with a plain array and expect the array; the `entries`-based test and all skipped assertions go.

**DropZone.drag.test.tsx** — `items` replaces `entries` in DtLike; case 8 becomes an empty-folder item plus its pseudo-File in `files` (flush with async act): toast, no row. Do not import folderDrop here, so these cases fail by behaviour on ae8f41e. Add: nested and over 100 files with handles in `stagedHandles`; mixed; unreadable file keeps its siblings and toasts; a plain drop with file entries in `items` is staged synchronously from `files`; null entries fall back synchronously; unmount mid-walk (held readEntries callback, released after unmount): zero rows, also after a remount; two overlapping drops where the first finishes last: all rows; plain 0-byte file staged, no toast. The plain/fallback/0-byte cases are guards and also pass on ae8f41e.

**StagingList.test.tsx / CollectPage.test.tsx** — with `useFolderDrop.setState({ reading: 1 })` (set after DropZone mounts; reset in afterEach): Send disabled, back at 0 enabled. StagingList also: Try again disabled in the finalizeError state. CollectPage uses `requireName: false, requireFiles: false`, dispatches submit on the form while reading and asserts that no draft request went out.

**drop-helpers.ts** — move `drag` and `centre` here from landing-drop.spec.ts; `drag` takes `paths: string[]` (data.files = paths); landing-drop passes `[path]`. Add `makeTree(tree: Record<string, string | null>): { path(rel: string): string; cleanup(): void }`: mkdtemp; keys are relative paths; a string is file content, null an empty directory; parents are created.

**folder-drop.spec.ts** — describe title `folder drop`; a helper fires dragEnter/dragOver/drop at the `.dz` centre. Landing tests: folder with 250 files (250 rows); nested; empty folder (0 rows, `.dz-toast[role=status]`); mixed loose.txt + nested folder + empty folder (exact row names in order, toast); plain multi-file drop including a 0-byte file (no toast). Bytes check after the rows show, compared with the written contents:

```ts
const texts = await page.evaluate(async (mod) => {
  const { stagedHandles } = await import(mod)
  return Promise.all(Array.from(stagedHandles.values() as Iterable<File>, (f) => f.text()))
}, '/src/core/upload/UploadEngine.ts') // Vite dev serves the app's own module instance
```

Collection page: before goto `/collect/abcd2345`, `page.route('**/api/v1/**', ...)` fulfills every call with headers `access-control-allow-origin: *` and `access-control-allow-headers: *`; the public-collections GET returns `{ title: 'T', requireName: false, requireEmail: false, requireFiles: true }`, anything else 404. Then nested, over 100 files, empty and mixed, with the bytes check where files exist.

**ariaLive.spec.ts / staging.spec.ts** — the page.evaluate synthetic drop becomes a trusted drop of a makeTree empty folder at the `.dz` centre (scroll `.dz` into view first); cleanup in finally; assertions unchanged; fix the "entries present" comment.

## 5. Open Questions / Risks

- **Follow-up, 0-byte files (pre-existing, more visible with folders):** `src/wa.web/src/core/upload/UploadEngine.ts` marks a 0-byte file done without creating a blob, but `src/wa.application/UseCases/Transfers/FinalizeTransferHandler.cs` copies every staging blob, so one such file likely fails the finalize. Read from code, not reproduced. Needs its own task.
- **Follow-up, late adds (pre-existing):** a row added between draft and start gets an empty upload URL; rows added during upload stop the landing finalize. Same for the picker and for a drop begun after Send.
- Duplicate names: draft, finalize and blob paths key on fileId, no unique name index exists, and `src/wa.workers/ZipFunction.cs` appends _1/_2. No issue found.
- Docs close-out: the US-001-01 technical note ("via webkitRelativePath, no webkitGetAsEntry required") is wrong for drops; and its folder text cites EC-001-4, which is the MIME edge case (the folder rule is AC-001-4).
- D4 toasts for an empty subfolder; if the owner wants otherwise, it is the last line of walkFolder plus one test.
- A folder on an unresponsive network drive keeps Send disabled until it answers or the page is left. Thousands of files render as that many rows.
