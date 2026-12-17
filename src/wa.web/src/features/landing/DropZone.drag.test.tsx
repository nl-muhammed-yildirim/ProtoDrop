// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import type { Root } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import DropZone from './DropZone'
import { stagedHandles, useUploadEngine } from '../../core/upload/UploadEngine'
import { useFolderDrop } from './folderDrop'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

// CHORE-landing-drop (FR-001-1): the whole window is the drop surface while DropZone is mounted.

let host: HTMLDivElement
let root: Root
const extras: HTMLElement[] = []

function mount(): void {
  host = document.createElement('div')
  document.body.appendChild(host)
  root = createRoot(host)
  act(() => { root.render(createElement(DropZone)) })
}

function extra(tag = 'div', className = ''): HTMLElement {
  const el = document.createElement(tag)
  if (className) el.className = className
  document.body.appendChild(el)
  extras.push(el)
  return el
}

interface DtLike { types: string[]; files: File[]; dropEffect: string; items?: ItemLike[] }

// Browser shapes: a folder is a directory entry on its item and a 0-byte pseudo-File (type '') in `files`.
interface EntryLike {
  name: string
  isDirectory: boolean
  file?(ok: (file: File) => void, fail: (error: unknown) => void): void
  createReader?(): { readEntries(ok: (entries: EntryLike[]) => void, fail: (error: unknown) => void): void }
}
interface ItemLike { kind: string; getAsFile(): File | null; webkitGetAsEntry?(): EntryLike | null }

const later = (fn: () => void): void => queueMicrotask(fn)

function fileEntry(name: string, opts: { content?: string; fail?: boolean } = {}): EntryLike {
  return {
    name,
    isDirectory: false,
    file(ok, fail) { later(() => (opts.fail ? fail(new Error('unreadable')) : ok(new File([opts.content ?? 'x'], name)))) },
  }
}

/** A folder whose reader hands out `batchSize` entries per call; `hold` delays the first read until released. */
function dirEntry(name: string, children: EntryLike[], opts: { batchSize?: number; hold?: { release: () => void } } = {}): EntryLike {
  const size = opts.batchSize ?? 100
  const batches: EntryLike[][] = []
  for (let i = 0; i < children.length; i += size) batches.push(children.slice(i, i + size))
  let gate: Promise<void> | null = null
  if (opts.hold) gate = new Promise<void>((resolve) => { opts.hold!.release = resolve })
  return {
    name,
    isDirectory: true,
    createReader() {
      let call = 0
      return {
        readEntries(ok) {
          const index = call++
          const reply = (): void => later(() => ok(batches[index] ?? []))
          if (gate && index === 0) void gate.then(reply)
          else reply()
        },
      }
    },
  }
}

const folderItem = (entry: EntryLike): ItemLike => ({ kind: 'file', getAsFile: () => new File([], entry.name), webkitGetAsEntry: () => entry })
const pseudoFolder = (name: string): File => new File([], name) // what `files` holds for a dropped folder
const fileItem = (file: File, entry: EntryLike | null = fileEntry(file.name)): ItemLike => ({ kind: 'file', getAsFile: () => file, webkitGetAsEntry: () => entry })

/** Lets every queued microtask (the walk) finish, inside act so React flushes the staged rows. */
async function settle(): Promise<void> {
  await act(async () => { await new Promise<void>((resolve) => setTimeout(resolve, 0)) })
}

function fire(target: EventTarget, type: string, dt: Partial<DtLike> = {}): { event: Event; dt: DtLike } {
  const event = new Event(type, { bubbles: true, cancelable: true })
  const dataTransfer: DtLike = { types: ['Files'], files: [], dropEffect: 'none', ...dt }
  Object.defineProperty(event, 'dataTransfer', { value: dataTransfer })
  act(() => { target.dispatchEvent(event) })
  return { event, dt: dataTransfer }
}

const zone = (): HTMLElement => host.querySelector('.dz') as HTMLElement
const rows = () => useUploadEngine.getState().files
const highlighted = (): boolean => zone().classList.contains('dz-dragover')
const rowNames = (): string[] => rows().map((r) => r.name)

beforeEach(() => {
  useUploadEngine.getState().reset()
  mount()
})

afterEach(() => {
  act(() => { root.unmount() })
  host.remove()
  for (const el of extras.splice(0)) el.remove()
  useUploadEngine.getState().reset()
  vi.restoreAllMocks()
})

describe('DropZone window drag and drop', () => {
  it('cancels file dragenter and dragover on the zone and outside it, with dropEffect copy', () => {
    const outside = extra()
    for (const target of [zone(), outside]) {
      for (const type of ['dragenter', 'dragover']) {
        const { event, dt } = fire(target, type)
        expect(event.defaultPrevented, `${type} on ${target.className || 'outside'}`).toBe(true)
        expect(dt.dropEffect).toBe('copy')
      }
    }
  })

  it('stages exactly one row for a drop on the zone, the Choose files button and an outside element', () => {
    const targets = [zone(), host.querySelector('.dz-button') as HTMLElement, extra()]
    targets.forEach((target, i) => {
      const file = new File(['abc'], `f${i}.txt`)
      const { event } = fire(target, 'drop', { files: [file] })
      expect(event.defaultPrevented).toBe(true)
      expect(rows()).toHaveLength(i + 1)
      const row = rows()[i]
      expect(row.name).toBe(`f${i}.txt`)
      expect(row.size).toBe(3)
      expect(stagedHandles.get(row.id)).toBe(file)
    })
  })

  it('stages one row for a drop on a full-viewport backdrop sibling', () => {
    const backdrop = extra('div', 'tb-menu-backdrop')
    backdrop.style.position = 'fixed'
    backdrop.style.inset = '0'
    fire(backdrop, 'drop', { files: [new File(['x'], 'b.txt')] })
    expect(rows()).toHaveLength(1)
  })

  it('ignores non-file drags: nothing prevented, no highlight, no row', () => {
    const types = ['text/plain']
    for (const type of ['dragenter', 'dragover', 'drop']) {
      const { event } = fire(zone(), type, { types, files: [new File(['x'], 't.txt')] })
      expect(event.defaultPrevented, type).toBe(false)
      expect(highlighted(), type).toBe(false)
    }
    expect(rows()).toHaveLength(0)
  })

  it('leaves events a nested target already cancelled alone', () => {
    const inner = extra()
    inner.addEventListener('dragover', (e) => e.preventDefault())
    inner.addEventListener('drop', (e) => e.preventDefault())
    const over = fire(inner, 'dragover')
    expect(over.dt.dropEffect).toBe('none')
    fire(inner, 'drop', { files: [new File(['x'], 'n.txt')] })
    expect(rows()).toHaveLength(0)
  })

  it('highlights without flicker: child moves keep it, leaving the last target clears it, drop clears it', () => {
    const button = host.querySelector('.dz-button') as HTMLElement
    const outside = extra()
    fire(zone(), 'dragenter')
    expect(highlighted()).toBe(true)
    fire(button, 'dragenter')
    fire(zone(), 'dragleave') // child's dragenter precedes the parent's dragleave
    expect(highlighted()).toBe(true)
    fire(button, 'dragleave')
    expect(highlighted()).toBe(false)
    fire(outside, 'dragenter')
    expect(highlighted()).toBe(true)
    fire(outside, 'drop', { files: [new File(['x'], 'h.txt')] })
    expect(highlighted()).toBe(false)
  })

  it('removes the same four window listeners on unmount and stops handling drags', () => {
    act(() => { root.unmount() })
    host.remove()
    const add = vi.spyOn(window, 'addEventListener')
    const remove = vi.spyOn(window, 'removeEventListener')
    mount()
    act(() => { root.unmount() })
    host.remove()
    for (const type of ['dragenter', 'dragover', 'dragleave', 'drop']) {
      const added = add.mock.calls.find(([t]) => t === type)
      expect(added, `add ${type}`).toBeDefined()
      expect(remove.mock.calls.some(([t, h]) => t === type && h === added![1]), `remove ${type}`).toBe(true)
    }
    add.mockRestore()
    remove.mockRestore()
    const outside = extra()
    const over = fire(outside, 'dragover')
    const drop = fire(outside, 'drop', { files: [new File(['x'], 'u.txt')] })
    expect(over.event.defaultPrevented).toBe(false)
    expect(drop.event.defaultPrevented).toBe(false)
    expect(rows()).toHaveLength(0)
    mount() // afterEach unmounts a live root
  })

  it('shows the skip toast and no row for an empty-folder drop', async () => {
    const empty = dirEntry('empty', [])
    fire(zone(), 'drop', { files: [pseudoFolder('empty')], items: [folderItem(empty)] })
    await settle()
    expect(rows()).toHaveLength(0)
    expect(host.querySelector('.dz-toast')).not.toBeNull()
  })

  it('stages the files of a nested folder, by file name only, with their handles', async () => {
    const tree = dirEntry('top', [dirEntry('sub', [fileEntry('b.txt', { content: 'bb' })]), fileEntry('a.txt', { content: 'a' })])
    fire(zone(), 'drop', { files: [pseudoFolder('top')], items: [folderItem(tree)] })
    expect(rows()).toHaveLength(0) // staged after the walk, never the pseudo-File
    await settle()
    expect(rowNames()).toEqual(['a.txt', 'b.txt'])
    expect(await stagedHandles.get(rows()[1].id)!.text()).toBe('bb')
    expect(host.querySelector('.dz-toast')).toBeNull()
  })

  it('stages every file of a folder with more than 100 entries', async () => {
    const children = Array.from({ length: 250 }, (_, i) => fileEntry(`f${String(i).padStart(3, '0')}.bin`))
    fire(zone(), 'drop', { files: [pseudoFolder('big')], items: [folderItem(dirEntry('big', children))] })
    await settle()
    expect(rows()).toHaveLength(250)
    for (const row of rows()) expect(stagedHandles.get(row.id)).toBeInstanceOf(File)
  })

  it('a mixed drop keeps loose files and the folder contents', async () => {
    const loose = new File(['l'], 'loose.txt')
    const tree = dirEntry('d', [fileEntry('inner.txt')])
    fire(zone(), 'drop', { files: [loose, pseudoFolder('d')], items: [fileItem(loose), folderItem(tree)] })
    await settle()
    expect(rowNames()).toEqual(['loose.txt', 'inner.txt'])
    expect(stagedHandles.get(rows()[0].id)).toBe(loose)
  })

  it('an unreadable file keeps its siblings and shows the skip toast', async () => {
    const tree = dirEntry('d', [fileEntry('a.txt'), fileEntry('b.txt', { fail: true }), fileEntry('c.txt')])
    fire(zone(), 'drop', { files: [pseudoFolder('d')], items: [folderItem(tree)] })
    await settle()
    expect(rowNames()).toEqual(['a.txt', 'c.txt'])
    expect(host.querySelector('.dz-toast')).not.toBeNull()
  })

  it('a plain drop whose items are file entries stages synchronously from files', () => {
    const a = new File(['a'], 'a.txt')
    const b = new File(['b'], 'b.txt')
    fire(zone(), 'drop', { files: [a, b], items: [fileItem(a), fileItem(b)] })
    expect(rowNames()).toEqual(['a.txt', 'b.txt'])
    expect(host.querySelector('.dz-toast')).toBeNull()
  })

  it('null entries fall back synchronously to files', () => {
    const a = new File(['a'], 'a.txt')
    fire(zone(), 'drop', { files: [a], items: [fileItem(a, null)] })
    expect(rowNames()).toEqual(['a.txt'])
  })

  it('a plain 0-byte file is staged without a toast (EC-001-3)', () => {
    const z = new File([], 'zero.txt')
    fire(zone(), 'drop', { files: [z], items: [fileItem(z)] })
    expect(rowNames()).toEqual(['zero.txt'])
    expect(host.querySelector('.dz-toast')).toBeNull()
  })

  it('unmounting mid-walk stages nothing, also after a remount', async () => {
    const hold = { release: () => {} }
    const tree = dirEntry('d', [fileEntry('a.txt')], { hold })
    fire(zone(), 'drop', { files: [pseudoFolder('d')], items: [folderItem(tree)] })
    act(() => { root.unmount() })
    host.remove()
    mount()
    hold.release()
    await settle()
    expect(rows()).toHaveLength(0)
    expect(host.querySelector('.dz-toast')).toBeNull()
  })

  it('two overlapping drops both land, in completion order', async () => {
    const hold = { release: () => {} }
    const slow = dirEntry('slow', [fileEntry('slow.txt')], { hold })
    const quick = dirEntry('quick', [fileEntry('quick.txt')])
    fire(zone(), 'drop', { files: [pseudoFolder('slow')], items: [folderItem(slow)] })
    fire(zone(), 'drop', { files: [pseudoFolder('quick')], items: [folderItem(quick)] })
    await settle()
    expect(rowNames()).toEqual(['quick.txt'])
    hold.release()
    await settle()
    expect(rowNames()).toEqual(['quick.txt', 'slow.txt'])
  })

  it('T-064-05-02: a folder walk announces its id, and onFolderCut runs before `reading` drops when the page unmounts mid-walk (S-32)', async () => {
    const order: string[] = []
    const onFolderReadStart = vi.fn((id: number) => { order.push(`start:${id > 0}`) })
    const onFolderCut = vi.fn(() => { order.push(`cut:reading=${useFolderDrop.getState().reading}`) })
    act(() => { root.unmount() })
    host.remove()
    host = document.createElement('div')
    document.body.appendChild(host)
    root = createRoot(host)
    act(() => { root.render(createElement(DropZone, { onFolderReadStart, onFolderCut })) })
    const hold = { release: () => {} }
    fire(zone(), 'drop', { files: [pseudoFolder('d')], items: [folderItem(dirEntry('d', [fileEntry('a.txt')], { hold }))] })
    expect(onFolderReadStart).toHaveBeenCalledTimes(1)
    act(() => { root.unmount() })
    expect(order).toEqual(['start:true', 'cut:reading=1'])
    expect(useFolderDrop.getState().reading).toBe(0)
    host.remove()
    mount() // the afterEach unmounts a live root
  })
})
