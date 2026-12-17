// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import type { Root } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import StagingList from './StagingList'
import { useUploadEngine, setSleepFnForTests } from '../../core/upload/UploadEngine'
import type { FileStatus } from '../../core/upload/UploadEngine'
import { formatBytes } from '../../core/upload/formatBytes'
import { getPlanLimits, resetPlanLimits, setPlanLimits } from '../../core/upload/planLimits'
import { useFolderDrop } from './folderDrop'
import { initialFlow } from './sendFlow'
import { resetSendFlowForTests, sendFlow, useSendFlow } from './sendFlowStore'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

/**
 * T-064-05-02 (spec 5.4): the landing flow as one component. jsdom cannot upload blobs, so these cases drive the files state through the
 * engine rows (queued / uploading / done / failed) after a draft request that is refused or never answered; the real upload and the
 * request order are covered by uploadRun.test.ts and sendFlowStore.test.ts (node environment).
 */

let host: HTMLDivElement
let root: Root

function mount(props: { guest?: boolean } = {}): void {
  host = document.createElement('div')
  document.body.appendChild(host)
  root = createRoot(host)
  act(() => { root.render(createElement(StagingList, props)) })
}

async function flush(): Promise<void> {
  await act(async () => { await new Promise<void>((r) => setTimeout(r, 0)) })
}

/** Draft requests never answer: the rows stay queued and the run stays "Starting". */
function hangFetch(): void {
  vi.stubGlobal('fetch', () => new Promise<Response>(() => {}))
}
/** Draft requests fail with a 500: the rows stay queued, the run is idle ("StartFailed" until the rows are set). */
function refuseFetch(): void {
  vi.stubGlobal('fetch', async () => new Response('{}', { status: 500 }))
}

function setStatuses(status: FileStatus): void {
  act(() => {
    useUploadEngine.setState((s) => {
      const files = s.files.map((f) => ({ ...f, status, progress: status === 'done' ? 1 : f.progress }))
      return { files, overall: { sentBytes: files.reduce((n, f) => n + f.size * f.progress, 0), totalBytes: files.reduce((n, f) => n + f.size, 0) } }
    })
  })
}

function add(...entries: Array<{ name: string; size: number }>): void {
  act(() => { sendFlow.addFiles(entries.map((e) => ({ ...e, file: new File([], e.name) }))) })
}

const q = <T extends Element>(selector: string): T | null => host.querySelector<T>(selector)
const text = (selector: string): string => q(selector)?.textContent ?? ''
const click = (el: Element | null): void => { act(() => { (el as HTMLElement).click() }) }
const rows = (): Element[] => Array.from(host.querySelectorAll('li.sl-row'))

beforeEach(() => {
  setSleepFnForTests(async () => {})
  useUploadEngine.getState().reset()
  resetPlanLimits()
  resetSendFlowForTests()
  useFolderDrop.setState({ reading: 0 })
})

afterEach(() => {
  act(() => root.unmount())
  host.remove()
  vi.unstubAllGlobals()
})

describe('landing flow: Empty', () => {
  it('only the drop zone shows: no files area, no details form', () => {
    mount()
    expect(q('.dz')).not.toBeNull()
    expect(q('.lf-details')).toBeNull()
    expect(q('ul.sl-list')).toBeNull()
  })
})

describe('landing flow: files and the details form side by side', () => {
  it('choosing files starts the run: rows appear and the form shows, with the early Send label', () => {
    hangFetch()
    mount()
    add({ name: 'a.jpg', size: 3 }, { name: 'b.jpg', size: 4 })
    expect(rows()).toHaveLength(2)
    expect(text('#lf-files-heading')).toBe('Uploading 2 files')
    expect(text('.sl-total')).toContain('of') // "x of y" progress line
    expect(q('#recipients-textarea')).not.toBeNull()
    expect(text('.lf-sheet .ls-send-btn')).toBe('Send transfer when upload finishes')
    expect(text('.lf-sheet .ls-copyonly-btn')).toBe('Get a link without emailing')
    expect(q('.sl-send')).toBeNull() // the old sticky Send. bar is gone
    expect(host.innerHTML).not.toContain('sl-footer')
  })

  it('the first row moves focus to the files heading, once', () => {
    hangFetch()
    mount()
    add({ name: 'a.jpg', size: 3 })
    expect(document.activeElement?.id).toBe('lf-files-heading')
    const input = q<HTMLInputElement>('#sender-email')!
    act(() => { input.focus() })
    add({ name: 'b.jpg', size: 3 })
    expect(document.activeElement).toBe(input)
  })

  it('files added later join the same list in order; the drop zone stays as the compact "Add more files" button', () => {
    hangFetch()
    mount()
    add({ name: 'a.jpg', size: 3 })
    add({ name: 'b.jpg', size: 4 })
    expect(host.querySelectorAll('ul.sl-list')).toHaveLength(1)
    expect(Array.from(host.querySelectorAll('li.sl-row .sl-name')).map((n) => n.textContent)).toEqual(['a.jpg', 'b.jpg'])
    expect(text('.lf-add-button')).toBe('Add more files')
    expect(q('.dz')).toBeNull()
  })

  it('every row can be removed, including a row in flight', () => {
    hangFetch()
    mount()
    add({ name: 'a.jpg', size: 3 }, { name: 'b.jpg', size: 4 })
    setStatuses('uploading')
    expect(host.querySelectorAll('.sl-remove')).toHaveLength(2)
    click(q('.sl-remove'))
    expect(rows()).toHaveLength(1)
  })

  it('Ready: the heading says so, nothing is sent yet, Send transfer has its plain label', async () => {
    refuseFetch()
    mount()
    add({ name: 'a.jpg', size: 3 })
    await flush()
    setStatuses('done')
    expect(text('#lf-files-heading')).toBe('Your files are uploaded')
    expect(text('.lf-hint')).toContain('Nothing is sent until you press a button.')
    expect(text('.lf-sheet .ls-send-btn')).toBe('Send transfer')
    expect(text('li.sl-row')).toContain('Uploaded, 3 B')
  })

  it('NeedsYou: a failed row has Retry and Remove; the main button says it retries first', async () => {
    refuseFetch()
    mount()
    add({ name: 'a.jpg', size: 3 }, { name: 'b.jpg', size: 4 })
    await flush()
    setStatuses('done')
    act(() => { useUploadEngine.setState((s) => ({ files: s.files.map((f, i) => (i === 0 ? { ...f, status: 'failed' as const } : f)) })) })
    expect(text('#lf-files-heading')).toBe('Some files did not upload')
    const [a, b] = rows()
    expect(a!.querySelector('.sl-retry')).not.toBeNull()
    expect(a!.querySelector('.sl-failed-msg')?.textContent).toBe('Upload stopped. The other files are not affected.')
    expect(b!.querySelector('.sl-retry')).toBeNull()
    expect(text('.lf-sheet .ls-send-btn')).toBe('Retry failed files and send')
  })

  it('StartFailed: the cause and a Try again button under the heading', async () => {
    refuseFetch()
    mount()
    add({ name: 'a.jpg', size: 3 })
    await flush()
    expect(text('#lf-files-heading')).toBe('The upload did not start')
    expect(text('.lf-cause-text')).toBe('Check your connection and try again.')
    expect(text('.lf-cause-retry')).toBe('Try again')
    expect(text('.lf-sheet .ls-send-btn')).toBe('Try again and send')
  })
})

describe('landing flow: limits', () => {
  it('total over the limit: the message names the exact limit and the heading says the files are too large', () => {
    hangFetch()
    mount()
    const threeGB = 3 * 1024 ** 3
    add({ name: 'a.bin', size: threeGB }, { name: 'b.bin', size: threeGB })
    expect(text('#lf-limit-msg')).toBe(`Transfer size ${formatBytes(6 * 1024 ** 3)} exceeds the ${formatBytes(5368709120)} limit. Remove files to continue.`)
    expect(text('#lf-files-heading')).toBe('These files are too large to send')
    expect(host.querySelectorAll('.sl-row-over')).toHaveLength(0)
  })

  it('a single oversized row is marked and the per-file limit is named', () => {
    hangFetch()
    setPlanLimits({ ...getPlanLimits(), maxTransferSize: 5368709120, maxSingleFile: 4 * 1024 ** 3 })
    mount()
    add({ name: 'big.bin', size: 5 * 1024 ** 3 })
    expect(text('#lf-limit-msg')).toBe(`This file exceeds the ${formatBytes(4 * 1024 ** 3)} per-file limit. Remove it to continue.`)
    expect(host.querySelectorAll('li.sl-row.sl-row-over')).toHaveLength(1)
  })

  it('removing files until the list fits clears the message', () => {
    hangFetch()
    mount()
    const threeGB = 3 * 1024 ** 3
    add({ name: 'a.bin', size: threeGB }, { name: 'b.bin', size: threeGB })
    expect(q('#lf-limit-msg')).not.toBeNull()
    click(host.querySelectorAll('.sl-remove')[1]!)
    expect(q('#lf-limit-msg')).toBeNull()
  })
})

describe('landing flow: early Send and the waiting panel', () => {
  it('link only while files upload: the form is replaced by the waiting panel and nothing is requested', () => {
    hangFetch()
    mount()
    add({ name: 'a.jpg', size: 3 })
    act(() => { useSendFlow.getState().setDetails({ recipientsRaw: 'typed@example.com', fromName: 'Sam', note: 'hello' }) })
    click(q('.lf-sheet .ls-copyonly-btn'))
    expect(useSendFlow.getState().flow.s).toBe('Waiting')
    expect(q('.lf-sheet')).toBeNull()
    expect(text('.lf-panel-heading')).toBe('Your link is not ready yet')
    expect(text('.lf-panel-text')).toContain('your link appears here')
    const summary = text('dl.lf-summary')
    expect(summary).toContain('Sam')
    expect(summary).toContain('hello')
    expect(summary).not.toContain('typed@example.com') // link only never emails the typed recipients
    expect(text('.lf-panel-actions')).toContain('Change details or files')
    expect(q('.lf-add-button')).toBeNull() // the drop zone only keeps its hidden input (window drop and paste) while waiting
  })

  it('email with a recipient: the panel says how many people and When', () => {
    hangFetch()
    mount()
    add({ name: 'a.jpg', size: 3 })
    act(() => { useSendFlow.getState().setDetails({ recipientsRaw: 'a@example.com, b@example.com' }) })
    click(q('.lf-sheet .ls-send-btn'))
    expect(text('.lf-panel-heading')).toBe('Not sent yet')
    expect(text('.lf-panel-text')).toContain('we send your transfer to 2 people')
    expect(text('dl.lf-summary')).toContain('As soon as the upload finishes')
  })

  it('"Change details or files" goes back to the form with the typed values', () => {
    hangFetch()
    mount()
    add({ name: 'a.jpg', size: 3 })
    act(() => { useSendFlow.getState().setDetails({ fromName: 'Sam' }) })
    click(q('.lf-sheet .ls-copyonly-btn'))
    click(q('.lf-panel-change'))
    expect(useSendFlow.getState().flow.s).toBe('Editing')
    expect(q<HTMLInputElement>('#from-name')?.value).toBe('Sam')
  })

  it('an invalid recipient is not sent: the press stays in Editing', () => {
    hangFetch()
    mount()
    add({ name: 'a.jpg', size: 3 })
    act(() => { useSendFlow.getState().setDetails({ recipientsRaw: 'not-an-address' }) })
    click(q('.lf-sheet .ls-send-btn'))
    expect(useSendFlow.getState().flow.s).toBe('Editing')
    expect(document.activeElement?.id).toBe('recipients-textarea')
  })
})

describe('landing flow: sent screen', () => {
  const sent = { recipientCount: 0, scheduledSendAt: null, sentAtMs: Date.UTC(2026, 11, 1), expiresAt: '2026-12-08T00:00:00Z' }
  function showSent(): void {
    act(() => {
      useSendFlow.setState({ flow: { ...initialFlow, s: 'Sent', intent: 'linkOnly', transfer: { kind: 'made', transferId: 't1', linkId: 'lnk1', finalizedKey: 'k' } as never, sent } })
    })
  }

  it('shows the link card with Copy focused; the signed-out invite only for a guest', () => {
    hangFetch()
    mount({ guest: true })
    add({ name: 'a.jpg', size: 3 })
    showSent()
    expect(text('.ls-url')).toContain('/t/lnk1')
    expect(document.activeElement).toBe(q('.ls-copy-btn'))
    expect(q('.ls-invite')).not.toBeNull()
    expect(q('.lf-details')).toBeNull()
  })

  it('no guest prop: no invite', () => {
    hangFetch()
    mount()
    add({ name: 'a.jpg', size: 3 })
    showSent()
    expect(q('.ls-invite')).toBeNull()
  })
})

describe('rows', () => {
  it('type badge: extension uppercased; no extension or dotfile falls back to the svg icon', () => {
    hangFetch()
    mount()
    add({ name: 'photo.jpg', size: 1 }, { name: 'README', size: 1 }, { name: '.env', size: 1 })
    const [jpg, readme, env] = rows()
    expect(jpg!.innerHTML).toContain('aria-hidden="true">JPG</span>')
    expect(readme!.innerHTML).toContain('<svg')
    expect(env!.innerHTML).toContain('<svg')
  })

  it('a 0-byte row shows "0 B"', () => {
    hangFetch()
    mount()
    add({ name: 'empty.txt', size: 0 })
    expect(text('.sl-size')).toContain('0 B')
  })

  it('one status region while uploading; no aria-live in the summary or rows', () => {
    hangFetch()
    mount()
    add({ name: 'a.bin', size: 48 })
    setStatuses('uploading')
    const body = host.querySelector('.lf-files-head')!.innerHTML + host.querySelector('ul.sl-list')!.innerHTML
    expect(body).not.toContain('aria-live')
    expect(body).not.toContain('role="status"')
  })
})
