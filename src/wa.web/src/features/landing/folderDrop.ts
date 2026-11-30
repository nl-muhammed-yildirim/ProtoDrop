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
