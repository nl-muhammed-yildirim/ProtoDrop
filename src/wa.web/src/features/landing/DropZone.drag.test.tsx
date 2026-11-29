// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import type { Root } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import DropZone from './DropZone'
import { stagedHandles, useUploadEngine } from '../../core/upload/UploadEngine'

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

interface DtLike { types: string[]; files: File[]; dropEffect: string; entries?: unknown[] }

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

  it('shows the skip toast and no row for an empty-folder drop', () => {
    fire(zone(), 'drop', { files: [], entries: [{}] })
    expect(rows()).toHaveLength(0)
    expect(host.querySelector('.dz-toast')).not.toBeNull()
  })
})
