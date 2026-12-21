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
import { useUploadRun } from './uploadRun'
import { resetFeatureGates, useFeatureGateStore } from '../../core/features/featureGates'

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

  it('StartFailed while Waiting: the alert with the cause and Try again stay under the heading of the files', async () => {
    refuseFetch()
    mount()
    add({ name: 'a.jpg', size: 3 })
    await flush()
    click(q('.lf-sheet .ls-copyonly-btn'))
    expect(useSendFlow.getState().flow.s).toBe('Waiting')
    await flush() // the press asked again; refused again
    expect(q('.lf-cause-text')?.getAttribute('role')).toBe('alert')
    expect(text('.lf-cause-text')).toBe('Check your connection and try again.')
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

// ---- T-064-05-02 review round 1 (M4): the focus table of spec 5.4, the remaining states and the notices ----

/** Every row done, the draft known and idle: the files state is Ready, so a press can finalize. */
function makeReady(): void {
  setStatuses('done')
  act(() => { useUploadRun.setState((s) => ({ drafting: false, draftId: 'd1', fileIds: Object.fromEntries(s.landingIds.map((id, i) => [id, `f${i}`])) })) })
}

interface ApiAnswers { finalize?: () => Response; send?: () => Response }
/** Draft requests never answer; finalize and send answer as given (a made transfer and a sent one by default). */
function stubApi(answers: ApiAnswers = {}): void {
  vi.stubGlobal('fetch', async (input: RequestInfo | URL): Promise<Response> => {
    const url = String(input)
    if (url.endsWith('/finalize')) return answers.finalize?.() ?? new Response(JSON.stringify({ id: 't1', linkId: 'lnk1' }), { status: 201 })
    if (url.endsWith('/send')) {
      return answers.send?.() ?? new Response(JSON.stringify({ expiresAt: '2030-01-01T00:00:00Z', recipients: [] }), { status: 200 })
    }
    return new Promise<Response>(() => {})
  })
}

const active = (): Element | null => document.activeElement
const focusIn = (el: Element | null): void => { act(() => { (el as HTMLElement).focus() }) }
const settle = (): Promise<void> => flush()

describe('landing flow: focus table (spec 5.4)', () => {
  it('U-05: adding files keeps focus on Add more files', () => {
    hangFetch()
    mount()
    add({ name: 'a.jpg', size: 3 })
    focusIn(q('.lf-add-button'))
    add({ name: 'b.jpg', size: 3 })
    expect(active()).toBe(q('.lf-add-button'))
  })

  it('U-06, U-07: Try again hands focus to the heading when it disappears, and stays while it is still there', async () => {
    refuseFetch()
    mount()
    add({ name: 'a.jpg', size: 3 })
    await flush()
    focusIn(q('.lf-cause-retry'))
    stubApi() // the next draft request never answers: the button goes
    click(q('.lf-cause-retry'))
    await vi.waitFor(() => expect(active()?.id).toBe('lf-files-heading'))
    expect(q('.lf-cause-retry')).toBeNull()
  })

  it('U-07: a Try again that fails again does not drop focus to the body', async () => {
    refuseFetch()
    mount()
    add({ name: 'a.jpg', size: 3 })
    await flush()
    focusIn(q('.lf-cause-retry'))
    click(q('.lf-cause-retry'))
    await flush()
    await new Promise((r) => setTimeout(r, 40))
    expect(q('.lf-cause-retry')).not.toBeNull() // the cause is back
    expect(active()?.id).toBe('lf-files-heading')
  })

  it('U-07: Try again in the waiting panel hands focus to the panel heading when it goes', async () => {
    refuseFetch()
    mount()
    add({ name: 'a.jpg', size: 3 })
    await flush()
    click(q('.lf-sheet .ls-copyonly-btn')) // StartFailed press: Waiting, with the cause
    await flush()
    expect(text('.lf-panel-main')).toBe('Try again')
    stubApi()
    focusIn(q('.lf-panel-main'))
    click(q('.lf-panel-main'))
    await vi.waitFor(() => expect(active()).toBe(q('.lf-panel-heading')))
  })

  it('U-12: Retry in Editing moves focus to the Remove of that row', async () => {
    hangFetch()
    mount()
    add({ name: 'a.jpg', size: 3 })
    act(() => { useUploadEngine.setState((s) => ({ files: s.files.map((f) => ({ ...f, status: 'failed' as const })) })) })
    focusIn(q('.sl-retry'))
    click(q('.sl-retry'))
    await vi.waitFor(() => expect(active()).toBe(q('li.sl-row .sl-remove')))
  })

  it('U-12: Retry in Waiting moves focus to the panel heading', async () => {
    hangFetch()
    mount()
    add({ name: 'a.jpg', size: 3 }, { name: 'b.jpg', size: 3 })
    click(q('.lf-sheet .ls-copyonly-btn')) // Waiting
    act(() => { useUploadEngine.setState((s) => ({ files: s.files.map((f, i) => (i === 0 ? { ...f, status: 'failed' as const } : f)) })) })
    focusIn(q('.sl-retry'))
    click(q('.sl-retry'))
    await vi.waitFor(() => expect(active()).toBe(q('.lf-panel-heading')))
  })

  it('U-12: Retry leaves focus alone when the user moved it', async () => {
    hangFetch()
    mount()
    add({ name: 'a.jpg', size: 3 })
    act(() => { useUploadEngine.setState((s) => ({ files: s.files.map((f) => ({ ...f, status: 'failed' as const })) })) })
    focusIn(q('.sl-retry'))
    click(q('.sl-retry'))
    focusIn(q('#lf-files-heading'))
    await act(async () => { await new Promise<void>((r) => { requestAnimationFrame(() => r()) }) })
    expect(active()?.id).toBe('lf-files-heading')
  })

  it('U-14: Remove hands focus to the next Remove; the last row hands it to the main button', async () => {
    hangFetch()
    mount()
    add({ name: 'a.jpg', size: 3 }, { name: 'b.jpg', size: 3 })
    const removes = (): Element[] => Array.from(host.querySelectorAll('.sl-remove'))
    focusIn(removes()[0]!)
    click(removes()[0]!)
    await vi.waitFor(() => expect(active()).toBe(removes()[0]))
    add({ name: 'c.jpg', size: 3 })
    focusIn(removes()[1]!) // the last of two
    click(removes()[1]!)
    await vi.waitFor(() => expect(active()).toBe(q('.lf-sheet .ls-send-btn')))
  })

  it('U-15: removing the last file hands focus to Choose files', async () => {
    hangFetch()
    mount()
    add({ name: 'a.jpg', size: 3 })
    focusIn(q('.sl-remove'))
    click(q('.sl-remove'))
    await vi.waitFor(() => expect(active()).toBe(q('.dz-button')))
    expect(useSendFlow.getState().flow.s).toBe('Editing')
  })

  it('U-16: Upload again hands focus to the files heading', () => {
    hangFetch()
    mount()
    add({ name: 'a.jpg', size: 3 })
    act(() => { useSendFlow.setState({ flow: { ...initialFlow, transfer: { kind: 'unknown' } } }) })
    click(q('.lf-fixed .lf-upload-again'))
    expect(active()?.id).toBe('lf-files-heading')
  })

  it('S-02: Send over the limit moves focus to the limit message', () => {
    hangFetch()
    mount()
    const threeGB = 3 * 1024 ** 3
    add({ name: 'a.bin', size: threeGB }, { name: 'b.bin', size: threeGB })
    click(q('.lf-sheet .ls-send-btn'))
    expect(active()?.id).toBe('lf-limit-msg')
    expect(useSendFlow.getState().flow.s).toBe('Editing')
  })

  it('S-04: an early press moves focus to the panel heading', () => {
    hangFetch()
    mount()
    add({ name: 'a.jpg', size: 3 })
    click(q('.lf-sheet .ls-send-btn'))
    expect(active()).toBe(q('.lf-panel-heading'))
  })

  it('S-07: Change details or files moves focus to "Who is it for?"', () => {
    hangFetch()
    mount()
    add({ name: 'a.jpg', size: 3 })
    click(q('.lf-sheet .ls-copyonly-btn'))
    click(q('.lf-panel-change'))
    expect(active()?.id).toBe('ls-details-heading')
    expect(text('#ls-details-heading')).toBe('Who is it for?')
  })

  it('S-09: files added while Waiting turn the early Send off; focus goes to the main button only from the panel or body', () => {
    hangFetch()
    mount()
    add({ name: 'a.jpg', size: 3 })
    click(q('.lf-sheet .ls-copyonly-btn')) // focus is in the panel
    expect(useSendFlow.getState().flow.s).toBe('Waiting')
    add({ name: 'b.jpg', size: 3 }) // a window drop or paste while Waiting
    expect(useSendFlow.getState().flow.s).toBe('Editing')
    expect(useSendFlow.getState().flow.notice?.kind).toBe('filesAdded')
    expect(text('.lf-notice')).toBe('You added files, so this transfer is no longer sent by itself. Check it and press the button again.')
    expect(active()).toBe(q('.lf-sheet .ls-send-btn'))
    // focus elsewhere stays there
    click(q('.lf-sheet .ls-copyonly-btn'))
    focusIn(q('#lf-files-heading'))
    add({ name: 'c.jpg', size: 3 })
    expect(useSendFlow.getState().flow.s).toBe('Editing')
    expect(active()?.id).toBe('lf-files-heading')
  })

  it('S-11 with Remove: next failed row, else the panel heading', async () => {
    hangFetch()
    mount()
    add({ name: 'a.jpg', size: 3 }, { name: 'b.jpg', size: 3 }, { name: 'c.jpg', size: 3 })
    click(q('.lf-sheet .ls-copyonly-btn')) // Waiting
    act(() => { useUploadEngine.setState((s) => ({ files: s.files.map((f, i) => ({ ...f, status: i < 2 ? ('failed' as const) : ('done' as const) })) })) })
    expect(host.querySelectorAll('.sl-remove')).toHaveLength(2) // Remove only on failed rows while waiting
    focusIn(host.querySelectorAll('.sl-remove')[0]!)
    click(host.querySelectorAll('.sl-remove')[0]!)
    await vi.waitFor(() => expect(active()).toBe(q('.sl-remove')))
    click(q('.sl-remove'))
    await vi.waitFor(() => expect(active()).toBe(q('.lf-panel-heading')))
  })

  it('S-12, S-17: when the files are ready, focus goes to the panel heading if the panel had it, else stays; "Finishing your transfer" is said once, politely', async () => {
    stubApi({ finalize: () => new Response('{}', { status: 502 }) })
    mount()
    add({ name: 'a.jpg', size: 3 })
    click(q('.lf-sheet .ls-copyonly-btn')) // Waiting
    focusIn(q('.lf-panel-change'))
    makeReady()
    await vi.waitFor(() => expect(useSendFlow.getState().flow.s).not.toBe('Waiting'))
    expect(active()).toBe(q('.lf-panel-heading'))
    // the sentence was written to the polite region once, not to the panel text
    const live = host.querySelector('div[role="status"][aria-live="polite"]')!
    expect(live.textContent).toBe('Finishing your transfer')
    expect(q('.lf-panel-text')?.getAttribute('role')).toBeNull()
  })

  it('S-12, S-17: "Finishing your transfer" is said once for Finalizing and then Sending', async () => {
    stubApi({ send: () => new Promise<Response>(() => {}) as unknown as Response }) // finalize answers, the send never does: the flow stays in Sending
    mount()
    add({ name: 'a.jpg', size: 3 })
    click(q('.lf-sheet .ls-copyonly-btn')) // Waiting
    const live = host.querySelector('div[role="status"][aria-live="polite"]')!
    let writes = 0
    const watch = new MutationObserver((list) => { writes += list.filter((r) => r.addedNodes[0]?.textContent === 'Finishing your transfer').length })
    watch.observe(live, { childList: true })
    makeReady()
    await vi.waitFor(() => expect(useSendFlow.getState().flow.s).toBe('Sending'))
    await settle()
    watch.disconnect()
    expect(live.textContent).toBe('Finishing your transfer')
    expect(writes).toBe(1)
  })

  it('S-12: focus elsewhere stays where it is', async () => {
    stubApi({ finalize: () => new Response('{}', { status: 502 }) })
    mount()
    add({ name: 'a.jpg', size: 3 })
    click(q('.lf-sheet .ls-copyonly-btn'))
    focusIn(q('#lf-files-heading'))
    makeReady()
    await vi.waitFor(() => expect(useSendFlow.getState().flow.s).not.toBe('Waiting'))
    expect(active()?.id).toBe('lf-files-heading')
  })

  it('S-27, S-28: Unconfirmed focuses Try again; Try again moves focus to the panel heading', async () => {
    stubApi({ send: () => new Response('{}', { status: 500 }) })
    mount()
    add({ name: 'a.jpg', size: 3 })
    makeReady()
    click(q('.lf-sheet .ls-send-btn'))
    await vi.waitFor(() => expect(useSendFlow.getState().flow.s).toBe('Unconfirmed'))
    expect(active()).toBe(q('.lf-try-again'))
    stubApi() // the repeat is sent
    click(q('.lf-try-again'))
    expect(active()).toBe(q('.lf-panel-heading'))
    await vi.waitFor(() => expect(useSendFlow.getState().flow.s).toBe('Sent'))
  })

  it('S-23: Copy gets focus on the sent screen', async () => {
    stubApi()
    mount()
    add({ name: 'a.jpg', size: 3 })
    makeReady()
    click(q('.lf-sheet .ls-copyonly-btn'))
    await vi.waitFor(() => expect(useSendFlow.getState().flow.s).toBe('Sent'))
    expect(active()).toBe(q('.ls-copy-btn'))
  })

  it('S-29: Send again on the sent screen moves focus to Choose files', async () => {
    stubApi()
    mount()
    add({ name: 'a.jpg', size: 3 })
    makeReady()
    click(q('.lf-sheet .ls-copyonly-btn'))
    await vi.waitFor(() => expect(useSendFlow.getState().flow.s).toBe('Sent'))
    click(q('.ls-sent-actions .ls-send-btn'))
    expect(useSendFlow.getState().flow.s).toBe('Editing')
    expect(active()).toBe(q('.dz-button'))
  })

  it('back on the page with files: the heading of the current state has focus', () => {
    hangFetch()
    mount()
    add({ name: 'a.jpg', size: 3 })
    act(() => root.unmount())
    host.remove()
    mount() // the list is mounted again, the rows are still there
    expect(active()?.id).toBe('lf-files-heading')
  })
})

describe('landing flow: the other states', () => {
  it('Finalizing and Sending: one panel with the heading and its text, no button', async () => {
    stubApi({ finalize: () => new Response('{}', { status: 502 }) })
    mount()
    add({ name: 'a.jpg', size: 3 })
    makeReady()
    act(() => { useSendFlow.setState({ flow: { ...useSendFlow.getState().flow, s: 'Finalizing', intent: 'email' } }) })
    expect(text('.lf-panel-heading')).toBe('Finishing your transfer')
    expect(text('.lf-panel-text')).toBe('Keep this tab open for a moment.')
    expect(host.querySelectorAll('.lf-panel-actions button, .lf-panel-actions a')).toHaveLength(0)
    expect(q('.lf-panel-text')?.getAttribute('role')).toBeNull()
    act(() => { useSendFlow.setState({ flow: { ...useSendFlow.getState().flow, s: 'Sending' } }) })
    expect(text('.lf-panel-heading')).toBe('Finishing your transfer')
    expect(host.querySelectorAll('.lf-panel-actions button, .lf-panel-actions a')).toHaveLength(0)
  })

  function showUnconfirmed(details?: string, wait = false): void {
    mount()
    add({ name: 'a.jpg', size: 3 })
    makeReady()
    act(() => {
      useSendFlow.setState({
        flow: { ...initialFlow, s: 'Unconfirmed', intent: 'email', unknownSend: true, transfer: { kind: 'made', id: 't1', linkId: 'lnk1' }, unconfirmed: { details, wait } },
      })
    })
  }

  it('Unconfirmed: an alert with Try again, "Open the link" in a new tab and the quiet "Start a new transfer"', () => {
    hangFetch()
    showUnconfirmed()
    expect(text('.lf-panel-heading')).toBe('We could not confirm your transfer')
    const alert = q('.lf-panel-text')!
    expect(alert.getAttribute('role')).toBe('alert')
    expect(alert.textContent).toBe('It may already be sent. Try again: it is never sent twice.')
    expect(text('.lf-try-again')).toBe('Try again')
    const open = q<HTMLAnchorElement>('.lf-panel-open')!
    expect(open.textContent).toBe('Open the link')
    expect(open.getAttribute('href')).toMatch(/\/t\/lnk1$/)
    expect(open.getAttribute('target')).toBe('_blank')
    expect(open.getAttribute('rel')).toContain('noopener')
    expect(text('.lf-start-new')).toBe('Start a new transfer')
  })

  it('Unconfirmed after a 429 or another 4xx adds the wait sentence and the Problem text, never a code', () => {
    hangFetch()
    showUnconfirmed('The service is busy.', true)
    expect(text('.lf-panel-text')).toBe('It may already be sent. Try again: it is never sent twice. Wait a minute before you try again. The service is busy.')
    expect(text('.lf-panel-text')).not.toContain('Code')
  })

  it('"Start a new transfer" asks first; Cancel keeps the page, Start new clears it and focuses Choose files', () => {
    hangFetch()
    showUnconfirmed()
    click(q('.lf-start-new'))
    expect(text('.pf-modal')).toContain('Start a new transfer?')
    expect(text('.pf-modal')).toContain('The last one may already be sent. Its files and details are removed from this page.')
    const buttons = Array.from(host.ownerDocument.querySelectorAll('.pf-modal button')).map((b) => b.textContent)
    expect(buttons).toEqual(expect.arrayContaining(['Cancel', 'Start new']))
    click(host.ownerDocument.querySelector('.pf-modal-cancel') ?? Array.from(host.ownerDocument.querySelectorAll('.pf-modal button')).find((b) => b.textContent === 'Cancel')!)
    expect(useSendFlow.getState().flow.s).toBe('Unconfirmed')
    click(q('.lf-start-new'))
    click(Array.from(host.ownerDocument.querySelectorAll('.pf-modal button')).find((b) => b.textContent === 'Start new')!)
    expect(useSendFlow.getState().flow.s).toBe('Editing')
    expect(rows()).toHaveLength(0)
    expect(active()).toBe(q('.dz-button'))
  })

  it('Reading: the heading and the text say the folder is still being read', () => {
    hangFetch()
    mount()
    add({ name: 'a.jpg', size: 3 })
    makeReady()
    act(() => { useFolderDrop.setState({ reading: 1 }) })
    expect(text('#lf-files-heading')).toBe('Adding your folder')
    expect(text('.lf-hint')).toBe('Your files are still being read.')
  })

  it('files are fixed once a transfer exists: Add and Remove give way to the sentence and Upload again', () => {
    hangFetch()
    mount()
    add({ name: 'a.jpg', size: 3 })
    makeReady()
    act(() => { useSendFlow.setState({ flow: { ...initialFlow, transfer: { kind: 'made', id: 't1', linkId: 'lnk1' } } }) })
    expect(text('.lf-fixed .lf-hint')).toBe('These files are fixed now. To change them, upload again.')
    expect(text('.lf-fixed .lf-upload-again')).toBe('Upload again')
    expect(q('.lf-add-button')).toBeNull()
    expect(q('.sl-remove')).toBeNull()
  })
})

describe('landing flow: notices in Editing (spec 5.4 table)', () => {
  const GB = 1024 ** 3
  const cases: Array<[string, string, boolean]> = [
    ['filesAdded', 'You added files, so this transfer is no longer sent by itself. Check it and press the button again.', false],
    ['accountChanged', 'Your account changed, so this transfer is no longer sent by itself. Check it and press the button again.', false],
    ['folderNotAdded', 'You left the page while a folder was being read, so its files were not added. Add the folder again, then press the button.', false],
    ['signedOut', 'You were signed out. Sign in again to keep this transfer in My files, or send it without an account.', false],
    ['storageLimit', 'This transfer does not fit in your storage. Delete a transfer in My files or upgrade, then press the button again.', false],
    ['rateLimit', 'Too many tries. Wait a minute, then press the button again.', false],
    ['filesNotAccepted', 'The uploaded files could not be used. Upload them again.', true],
    ['linkNotMade', 'The files are uploaded, but your link is not ready. Try again. If this keeps failing, upload the files again.', true],
    ['scheduleNotAllowed', 'Your plan does not include scheduled emails. Choose to send now, then press the button again.', false],
    ['planNotChecked', 'We could not check if your plan includes scheduled emails. Press the button again, or choose to send now.', false],
    ['detailsRefused', 'The server did not accept the details. Check the number of recipients and press the button again.', false],
    ['notAvailable', 'This upload belongs to another account. Sign in to that account, or upload the files again.', true],
    ['tooLarge', `These files are over the ${formatBytes(getPlanLimits().maxTransferSize).replace(/\.0+ /, ' ')} limit of your plan. Upload again to change the files.`, true],
  ]

  it.each(cases)('%s: alert text, and Upload again only where the table says so', (kind, expected, uploadAgain) => {
    hangFetch()
    mount()
    add({ name: 'a.jpg', size: 3 })
    act(() => { useSendFlow.setState({ flow: { ...initialFlow, notice: { kind: kind as never } } }) })
    const notice = q('.lf-notice')!
    expect(notice.getAttribute('role')).toBe('alert')
    if (kind === 'tooLarge') expect(notice.textContent).toMatch(/^These files are over the .+ limit of your plan\. Upload again to change the files\.$/)
    else expect(notice.textContent).toBe(expected)
    expect(q('.lf-notice-wrap .lf-upload-again') !== null).toBe(uploadAgain)
    void GB
  })

  it('the Problem text of the answer is added to a refusal notice, and nothing when there is none', () => {
    hangFetch()
    mount()
    add({ name: 'a.jpg', size: 3 })
    act(() => { useSendFlow.setState({ flow: { ...initialFlow, notice: { kind: 'filesNotAccepted', detail: 'The upload is incomplete.' } } }) })
    expect(text('.lf-notice')).toBe('The uploaded files could not be used. Upload them again. The upload is incomplete.')
  })

  it('active limit shows its own component with the Upgrade link', () => {
    hangFetch()
    mount()
    add({ name: 'a.jpg', size: 3 })
    act(() => { useSendFlow.setState({ flow: { ...initialFlow, notice: { kind: 'activeLimit', detail: 'You have 2 active transfers (limit 2). Upgrade to keep sending.' } } }) })
    expect(q('.atl')).not.toBeNull()
    expect(q('.atl-upgrade')).not.toBeNull()
    expect(q('.lf-notice')).toBeNull()
  })
})

describe('landing flow: scheduling read when the form opens (spec 5.3)', () => {
  afterEach(() => { resetFeatureGates() })

  it('the form opening again after "Change details or files" repeats a failed read', async () => {
    const plans: string[] = []
    vi.stubGlobal('fetch', async (input: RequestInfo | URL): Promise<Response> => {
      const url = String(input)
      if (url.endsWith('/billing/plan')) { plans.push(url); return new Response('{}', { status: 503 }) }
      return new Promise<Response>(() => {})
    })
    act(() => { useFeatureGateStore.setState({ 'feature.scheduling': true }) })
    mount()
    add({ name: 'a.jpg', size: 3 })
    await vi.waitFor(() => expect(useSendFlow.getState().scheduling.failed).toBe(true))
    expect(plans).toHaveLength(1)
    click(q('.lf-sheet .ls-copyonly-btn')) // Waiting: the form closes, details are locked; the press itself reads again after a failed read
    expect(useSendFlow.getState().flow.s).toBe('Waiting')
    await vi.waitFor(() => expect(plans).toHaveLength(2))
    await settle() // that read failed too
    click(q('.lf-panel-change')) // S-07: the form opens again
    await vi.waitFor(() => expect(plans).toHaveLength(3))
  })

  it('a failed read is repeated when the form opens again, a success is not', async () => {
    const plans: string[] = []
    let planAnswer = (): Response => new Response('{}', { status: 503 })
    vi.stubGlobal('fetch', async (input: RequestInfo | URL): Promise<Response> => {
      const url = String(input)
      if (url.endsWith('/billing/plan')) { plans.push(url); return planAnswer() }
      return new Promise<Response>(() => {})
    })
    act(() => { useFeatureGateStore.setState({ 'feature.scheduling': true }) })
    const remount = (): void => { act(() => root.unmount()); host.remove(); mount() }
    mount()
    add({ name: 'a.jpg', size: 3 })
    await vi.waitFor(() => expect(plans).toHaveLength(1))
    await vi.waitFor(() => expect(useSendFlow.getState().scheduling.failed).toBe(true))
    remount() // the form opens again: the failed read is repeated
    await vi.waitFor(() => expect(plans).toHaveLength(2))
    planAnswer = () => new Response(JSON.stringify({ planCode: 'pro', features: { scheduling: true }, scheduleWindow: { minMinutes: 5, maxDays: 14 } }), { status: 200 })
    await vi.waitFor(() => expect(useSendFlow.getState().scheduling.failed).toBe(true))
    remount()
    await vi.waitFor(() => expect(useSendFlow.getState().scheduling.allowed).toBe(true))
    expect(plans).toHaveLength(3)
    remount() // a success is kept: no new read
    await settle()
    expect(plans).toHaveLength(3)
  })
})
