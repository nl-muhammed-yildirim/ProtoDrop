import { describe, expect, it, vi } from 'vitest'

import { readFolderDrop } from './folderDrop'
import type { DropEntry, DropItem, DropReader, DroppedFile, FolderDropResult } from './folderDrop'

// CHORE-folder-drop (US-001-01, AC-001-4): a drop that contains a folder is flattened into its files.

const later = (fn: () => void): void => queueMicrotask(fn)

function fileOf(name: string, content = 'x'): File { return new File([content], name) }

interface FileEntryStub extends DropEntry { fileCalls: number }

function fileEntry(name: string, opts: { content?: string; fail?: boolean } = {}): FileEntryStub {
  const entry: FileEntryStub = {
    name,
    isDirectory: false,
    fileCalls: 0,
    file(ok, fail) {
      entry.fileCalls += 1
      later(() => (opts.fail ? fail(new Error('unreadable')) : ok(fileOf(name, opts.content ?? 'x'))))
    },
  }
  return entry
}

interface ReaderScript { batches: DropEntry[][]; failAt?: number }

function dirEntry(name: string, children: DropEntry[], opts: { batchSize?: number; failAtBatch?: number; throwOnCreate?: boolean; onRead?: () => void } = {}): DropEntry {
  const size = opts.batchSize ?? 100
  const batches: DropEntry[][] = []
  for (let i = 0; i < children.length; i += size) batches.push(children.slice(i, i + size))
  const script: ReaderScript = { batches, failAt: opts.failAtBatch }
  return {
    name,
    isDirectory: true,
    createReader(): DropReader {
      if (opts.throwOnCreate) throw new Error('no reader')
      let call = 0
      return {
        readEntries(ok, fail) {
          opts.onRead?.()
          const index = call++
          later(() => (script.failAt === index ? fail(new Error('read failed')) : ok(script.batches[index] ?? [])))
        },
      }
    },
  }
}

interface ItemStub extends DropItem { entryCalls: number; fileCalls: number }

function item(entry: DropEntry | null, file: File | null, kind = 'file'): ItemStub {
  const stub: ItemStub = {
    kind,
    entryCalls: 0,
    fileCalls: 0,
    getAsFile() { stub.fileCalls += 1; return file },
    webkitGetAsEntry() { stub.entryCalls += 1; return entry },
  }
  return stub
}

const names = (r: FolderDropResult): string[] => r.entries.map((e: DroppedFile) => e.name)
const run = async (items: DropItem[], signal = new AbortController().signal): Promise<FolderDropResult> => {
  const walk = readFolderDrop({ items }, signal)
  expect(walk).not.toBeNull()
  return walk!
}

describe('readFolderDrop flattening', () => {
  it('flattens a nested folder, depth first, by name', async () => {
    const tree = dirEntry('top', [
      fileEntry('b.txt'),
      dirEntry('sub', [fileEntry('z.txt'), dirEntry('deep', [fileEntry('d.txt')]), fileEntry('a.txt')]),
      fileEntry('a.txt'),
    ])
    const result = await run([item(tree, fileOf('top'))])
    expect(names(result)).toEqual(['a.txt', 'b.txt', 'a.txt', 'd.txt', 'z.txt'])
    expect(result.skipped).toBe(0)
  })

  it('drains a reader that hands out 100 entries per call: 250 files, all sorted', async () => {
    const children = Array.from({ length: 250 }, (_, i) => fileEntry(`f${String(249 - i).padStart(3, '0')}.bin`))
    const result = await run([item(dirEntry('big', children), fileOf('big'))])
    expect(result.entries).toHaveLength(250)
    expect(names(result)).toEqual(Array.from({ length: 250 }, (_, i) => `f${String(i).padStart(3, '0')}.bin`))
    expect(result.skipped).toBe(0)
  })

  it('an empty folder is skipped once', async () => {
    const result = await run([item(dirEntry('empty', []), fileOf('empty'))])
    expect(result.entries).toEqual([])
    expect(result.skipped).toBe(1)
  })

  it('an empty subfolder inside a non-empty folder keeps the files and counts one skip', async () => {
    const tree = dirEntry('top', [fileEntry('a.txt'), dirEntry('hollow', [])])
    const result = await run([item(tree, fileOf('top'))])
    expect(names(result)).toEqual(['a.txt'])
    expect(result.skipped).toBe(1)
  })

  it('keeps the file name only and the real bytes', async () => {
    const tree = dirEntry('top', [dirEntry('sub', [fileEntry('n.txt', { content: 'hello' })])])
    const result = await run([item(tree, fileOf('top'))])
    expect(result.entries[0].name).toBe('n.txt')
    expect(result.entries[0].size).toBe(5)
    expect(await result.entries[0].file.text()).toBe('hello')
  })
})

describe('readFolderDrop mixed drops', () => {
  it('keeps top-level order; loose Files are the DataTransfer Files and their entries are never read', async () => {
    const first = fileOf('first.txt')
    const last = fileOf('last.txt')
    const firstEntry = fileEntry('first.txt')
    const lastEntry = fileEntry('last.txt')
    const tree = dirEntry('mid', [fileEntry('m.txt')])
    const result = await run([item(firstEntry, first), item(tree, fileOf('mid')), item(lastEntry, last)])
    expect(names(result)).toEqual(['first.txt', 'm.txt', 'last.txt'])
    expect(result.entries[0].file).toBe(first)
    expect(result.entries[2].file).toBe(last)
    expect(firstEntry.fileCalls).toBe(0)
    expect(lastEntry.fileCalls).toBe(0)
  })

  it('a null entry beside a folder uses getAsFile; a null file counts as skipped', async () => {
    const loose = fileOf('loose.txt')
    const tree = dirEntry('d', [fileEntry('a.txt')])
    const result = await run([item(null, loose), item(tree, null), item(null, null)])
    expect(names(result)).toEqual(['loose.txt', 'a.txt'])
    expect(result.skipped).toBe(1)
  })

  it('ignores non-file items', async () => {
    const tree = dirEntry('d', [fileEntry('a.txt')])
    const result = await run([item(null, null, 'string'), item(tree, fileOf('d'))])
    expect(names(result)).toEqual(['a.txt'])
    expect(result.skipped).toBe(0)
  })
})

describe('readFolderDrop failures', () => {
  it('an unreadable file is skipped, its siblings stay, and the promise resolves', async () => {
    const tree = dirEntry('d', [fileEntry('a.txt'), fileEntry('b.txt', { fail: true }), fileEntry('c.txt')])
    const result = await run([item(tree, fileOf('d'))])
    expect(names(result)).toEqual(['a.txt', 'c.txt'])
    expect(result.skipped).toBe(1)
  })

  it('a read error on the second batch keeps the first batch', async () => {
    const children = Array.from({ length: 150 }, (_, i) => fileEntry(`f${String(i).padStart(3, '0')}`))
    const result = await run([item(dirEntry('d', children, { failAtBatch: 1 }), fileOf('d'))])
    expect(result.entries).toHaveLength(100)
    expect(result.skipped).toBe(1)
  })

  it('a synchronous throw from createReader counts as skipped and resolves', async () => {
    const tree = dirEntry('top', [dirEntry('bad', [], { throwOnCreate: true }), fileEntry('ok.txt')])
    const result = await run([item(tree, fileOf('top'))])
    expect(names(result)).toEqual(['ok.txt'])
    expect(result.skipped).toBeGreaterThan(0) // the failure and the folder yielding nothing both count; only "any" drives the toast
  })
})

describe('readFolderDrop edge cases', () => {
  it('a 0-byte file is kept and not skipped; duplicate names are kept', async () => {
    const tree = dirEntry('d', [fileEntry('z.txt', { content: '' }), dirEntry('s', [fileEntry('same.txt')]), fileEntry('same.txt')])
    const result = await run([item(tree, fileOf('d'))])
    expect(names(result)).toEqual(['same.txt', 'same.txt', 'z.txt'])
    expect(result.entries.find((e) => e.name === 'z.txt')?.size).toBe(0)
    expect(result.skipped).toBe(0)
  })

  it('reads every item handle once, synchronously, before the first await', async () => {
    const items = [item(dirEntry('d', [fileEntry('a.txt')]), fileOf('d')), item(null, fileOf('loose.txt'))]
    const walk = readFolderDrop({ items }, new AbortController().signal)
    expect(items.map((i) => [i.entryCalls, i.fileCalls])).toEqual([[1, 1], [1, 1]])
    // the browser empties the items once the event handler returns
    for (const i of items) { i.webkitGetAsEntry = () => null; i.getAsFile = () => null }
    const result = await walk!
    expect(names(result)).toEqual(['a.txt', 'loose.txt'])
    expect(result.skipped).toBe(0)
  })
})

describe('readFolderDrop plain drops return null', () => {
  const signal = new AbortController().signal

  it('no items', () => {
    expect(readFolderDrop({}, signal)).toBeNull()
    expect(readFolderDrop({ items: [] }, signal)).toBeNull()
  })

  it('no webkitGetAsEntry', () => {
    const plain: DropItem = { kind: 'file', getAsFile: () => fileOf('a.txt') }
    expect(readFolderDrop({ items: [plain] }, signal)).toBeNull()
  })

  it('all entries null', () => {
    expect(readFolderDrop({ items: [item(null, fileOf('a.txt')), item(null, null)] }, signal)).toBeNull()
  })

  it('file entries only', () => {
    expect(readFolderDrop({ items: [item(fileEntry('a.txt'), fileOf('a.txt'))] }, signal)).toBeNull()
  })
})

describe('readFolderDrop cancellation', () => {
  it('stops calling readEntries once aborted', async () => {
    const controller = new AbortController()
    const reads = vi.fn(() => { if (reads.mock.calls.length === 2) controller.abort() })
    const children = Array.from({ length: 500 }, (_, i) => fileEntry(`f${i}`))
    const walk = readFolderDrop({ items: [item(dirEntry('d', children, { batchSize: 10, onRead: reads }), fileOf('d'))] }, controller.signal)
    await walk
    expect(reads).toHaveBeenCalledTimes(2)
  })
})
