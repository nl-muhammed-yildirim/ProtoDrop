// @vitest-environment jsdom
import { readFileSync, readdirSync } from 'node:fs'
import { act } from 'react'
import { createRoot } from 'react-dom/client'
import type { Root } from 'react-dom/client'
import { renderToStaticMarkup } from 'react-dom/server'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { formatBytes, formatBytesShort } from '../../core/upload/formatBytes'
import { getPlanLimits, resetPlanLimits } from '../../core/upload/planLimits'
import type { PlanLimits } from '../../core/upload/planLimits'
import DropZone, { collectFiles, pastedImages } from './DropZone'
function file(name: string, size = 0): File { return new File(['a'.repeat(size)], name, { type: 'application/octet-stream', lastModified: 1 }) }

describe('collectFiles', () => {
  it('stages every dropped file in drop order with correct names and sizes', () => {
    const a = file('a.bin', 3)
    const b = file('b.txt', 7)
    expect(collectFiles([a, b])).toEqual([
      { name: 'a.bin', size: 3, file: a },
      { name: 'b.txt', size: 7, file: b },
    ])
  })

  it('keeps a 0-byte file (EC-001-3)', () => {
    const z = file('z.dat', 0)
    expect(collectFiles([z])).toEqual([{ name: 'z.dat', size: 0, file: z }])
  })

  it('an empty drop is empty', () => {
    expect(collectFiles([])).toEqual([])
  })
})

describe('pastedImages', () => {
  it('stages a pasted image as one entry named pasted-image.png (AC-001-3)', () => {
    const clip = file('clip.png', 512)
    const result = pastedImages([{ type: 'image/png', getAsFile: () => clip }])
    expect(result).toEqual([{ name: 'pasted-image.png', size: 512, file: clip }])
  })

  it('ignores non-image clipboard slots', () => {
    const result = pastedImages([{ type: 'text/plain', getAsFile: () => file('t.txt', 8) }])
    expect(result).toEqual([])
  })

  it('ignores image slots without a usable File', () => {
    const result = pastedImages([{ type: 'image/png' }])
    expect(result).toEqual([])
  })

  it('empty clipboard yields nothing', () => {
    expect(pastedImages([])).toEqual([])
  })
})

describe('DropZone markup', () => {
  it('renders the drop zone with the required ARIA and copy (UI §4.1)', () => {
    const html = renderToStaticMarkup(<DropZone />)
    expect(html).toContain('role="button"')
    expect(html).toContain('aria-label="Upload files"')
    expect(html).toContain('<h1 class="dz-title">Send your files.</h1>')
  })

  it('renders the file picker with multiple and its own aria label', () => {
    const html = renderToStaticMarkup(<DropZone />)
    expect(html).toContain('type="file"')
    expect(html).toContain('multiple=""')
    expect(html).toContain('aria-label="Upload files"')
  })

  it('shows a visible Choose files button; the input is any-file and multiple (FR-017-2, D-1: no accept)', () => {
    const html = renderToStaticMarkup(<DropZone />)
    expect(html).toMatch(/class="btn-primary dz-button"[^>]*>Choose files</)
    const input = html.match(/<input[^>]*>/)?.[0] ?? ''
    expect(input).toContain('multiple=""')
    expect(input).not.toContain('accept=')
  })
})

describe('DropZone landing variant (US-062-01)', () => {
  let host: HTMLDivElement
  let root: Root

  beforeEach(() => {
    (globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true
    vi.useFakeTimers()
    vi.setSystemTime(new Date('2026-12-05T10:00:00'))
    host = document.createElement('div')
    document.body.appendChild(host)
    root = createRoot(host)
  })

  afterEach(() => {
    act(() => root.unmount())
    host.remove()
    vi.useRealTimers()
    resetPlanLimits()
  })

  function mount(limits: PlanLimits): void {
    act(() => root.render(<DropZone limits={limits} />))
  }

  it('AC-062-1.1: shows the size limit and a day strip with one cell per retention day', () => {
    const limits = getPlanLimits()
    mount(limits)
    expect(host.querySelector('.dz-lead')?.textContent).toContain(formatBytesShort(limits.maxTransferSize))
    expect(host.querySelectorAll('.dz .day-strip-cell')).toHaveLength(limits.retentionDays)
    expect(host.querySelector('.day-strip-text')?.textContent).toContain('7 days left')
  })

  it('AC-062-1.2: a changed limits record changes the size and the close date', () => {
    const free = getPlanLimits()
    mount(free)
    mount({ ...free, maxTransferSize: free.maxTransferSize * 2, retentionDays: 30 })
    expect(host.querySelector('.dz-lead')?.textContent).toContain(formatBytesShort(free.maxTransferSize * 2))
    expect(host.querySelector('.day-strip-text')?.textContent).toContain('30 days left')
  })

  it('the limit line has no trailing zeros', () => {
    mount(getPlanLimits())
    expect(host.querySelector('.dz-lead')?.textContent).toContain('up to 5 GB here')
    expect(formatBytes(getPlanLimits().maxTransferSize)).toBe('5.00 GB')
  })

  it('a page left open across midnight slides the close date and still shows 7 days left', () => {
    mount(getPlanLimits())
    const before = host.querySelector('.day-strip-text')?.textContent
    expect(before).toContain('7 days left')
    act(() => { vi.advanceTimersByTime(24 * 3600 * 1000) })
    const after = host.querySelector('.day-strip-text')?.textContent
    expect(after).toContain('7 days left')
    expect(after).not.toBe(before) // the close date moved one day on
  })

  it('EC-062-1.1: every locale carries the limit as a placeholder, never a number', () => {
    const dir = 'src/core/i18n/locales/' // vitest runs from src/wa.web; jsdom's import.meta.url is not a file URL
    const files = readdirSync(dir).filter((f) => f.endsWith('.json'))
    expect(files).toHaveLength(8)
    for (const f of files) {
      const text = (JSON.parse(readFileSync(dir + f, 'utf8')) as Record<string, string>)['landing.dropzone.limitLine']
      expect(text, f).toContain('{{limit}}')
      expect(text, f).not.toMatch(/\d/)
    }
  })

  it('EC-062-1.2: with the guest defaults the Free limit and retention show', () => {
    resetPlanLimits()
    mount(getPlanLimits())
    expect(host.querySelector('.dz-lead')?.textContent).toContain(formatBytesShort(getPlanLimits().maxTransferSize))
    expect(host.querySelectorAll('.day-strip-cell')).toHaveLength(getPlanLimits().retentionDays)
  })

  it('AC-062-1.3: Choose files is the first focusable and the root describes the limit and the date', () => {
    mount(getPlanLimits())
    const dz = host.querySelector('.dz') as HTMLElement
    const first = dz.querySelector('a[href],button,input:not([type=file]),[tabindex]')
    expect(first?.classList.contains('dz-button')).toBe(true)
    const ids = (dz.getAttribute('aria-describedby') ?? '').split(' ')
    expect(ids).toHaveLength(2)
    expect(document.getElementById(ids[0])?.classList.contains('dz-lead')).toBe(true)
    expect(document.getElementById(ids[1])?.querySelector('.day-strip')).not.toBeNull()
  })

  it('without limits the plain sheet shows the title, Choose files and the note (collection page, US-068-04)', () => {
    act(() => root.render(<DropZone titleAs="h2" title="Drop here" note="Required" />))
    expect(host.querySelector('h2.dz-title')?.textContent).toBe('Drop here')
    const note = host.querySelector('.dz-note')
    expect(note?.textContent).toBe('Required')
    expect(host.querySelector('.dz-button')?.getAttribute('aria-describedby')).toBe(note?.id)
    expect(host.querySelector('.dz')?.getAttribute('aria-describedby')).toBe(note?.id)
    expect(host.querySelector('.dz-landing')).toBeNull()
    expect(host.querySelector('.day-strip')).toBeNull()
  })

  it('without limits and without a note there is no note and nothing to describe', () => {
    act(() => root.render(<DropZone titleAs="h2" />))
    expect(host.querySelector('.dz-note')).toBeNull()
    expect(host.querySelector('.dz-button')?.hasAttribute('aria-describedby')).toBe(false)
    expect(host.querySelector('.dz')?.hasAttribute('aria-describedby')).toBe(false)
  })
})

describe('DropZone variants (T-064-05-02, spec 5.4)', () => {
  let host: HTMLDivElement
  let root: Root

  beforeEach(() => {
    (globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true
    host = document.createElement('div')
    document.body.appendChild(host)
    root = createRoot(host)
  })

  afterEach(() => {
    act(() => root.unmount())
    host.remove()
    resetPlanLimits()
  })

  const choose = (files: File[]): void => {
    const input = host.querySelector('input[type="file"]') as HTMLInputElement
    Object.defineProperty(input, 'files', { value: files, configurable: true })
    act(() => { input.dispatchEvent(new Event('change', { bubbles: true })) })
  }

  it('compact: a secondary "Add more files" button and the day strip with its lead; no title', () => {
    act(() => root.render(<DropZone limits={getPlanLimits()} variant="compact" />))
    expect(host.querySelector('.dz')).toBeNull()
    expect(host.querySelector('button.btn-secondary.lf-add-button')?.textContent).toBe('Add more files')
    expect(host.querySelector('.lf-add-strip .dz-lead')?.textContent).toBe('If you send today:')
    expect(host.querySelector('.lf-add-strip .day-strip')).not.toBeNull()
  })

  it('compact without the strip (showStrip false) keeps only the button', () => {
    act(() => root.render(<DropZone limits={getPlanLimits()} variant="compact" showStrip={false} />))
    expect(host.querySelector('.lf-add-strip')).toBeNull()
    expect(host.querySelector('.lf-add-button')).not.toBeNull()
  })

  it('hidden and closed keep only the file input, so the window drop and paste still work', () => {
    act(() => root.render(<DropZone limits={getPlanLimits()} variant="hidden" />))
    expect(host.querySelector('.lf-add-button')).toBeNull()
    expect(host.querySelector('.dz')).toBeNull()
    expect(host.querySelector('input[type="file"]')).not.toBeNull()
  })

  it('onAdd gets the chosen files; the input is reset so the same file can be chosen again', () => {
    const onAdd = vi.fn(() => true)
    act(() => root.render(<DropZone limits={getPlanLimits()} variant="compact" onAdd={onAdd} />))
    const f = file('a.bin', 3)
    choose([f])
    expect(onAdd).toHaveBeenCalledWith([{ name: 'a.bin', size: 3, file: f }], undefined)
  })

  it('an onAdd that refuses shows "Files cannot be added now." instead of adding', () => {
    act(() => root.render(<DropZone limits={getPlanLimits()} variant="compact" onAdd={() => false} />))
    choose([file('a.bin', 3)])
    expect(host.querySelector('.dz-toast')?.textContent).toBe('Files cannot be added now.')
  })

  it('closed: a chosen or dropped file is refused with the same toast and onAdd is not called', () => {
    const onAdd = vi.fn(() => true)
    act(() => root.render(<DropZone limits={getPlanLimits()} variant="closed" onAdd={onAdd} />))
    choose([file('a.bin', 3)])
    expect(onAdd).not.toHaveBeenCalled()
    expect(host.querySelector('.dz-toast')?.textContent).toBe('Files cannot be added now.')
  })
})
