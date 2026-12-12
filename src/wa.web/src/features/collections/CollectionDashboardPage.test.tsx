// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import { formatDate } from '../../core/i18n/format'
import CollectionDashboardPage from './CollectionDashboardPage'
import { dueDateToIso } from './dueDate'
import { expectConfirmDialogContract, heldResponses } from '../../test/confirmDialogContract'

/** Real implementation by default; a test sets `blobUrlFailure` to make the Azurite crypto.subtle path reject. */
let blobUrlFailure: Error | null = null
vi.mock('../../core/blob/azuriteSas', async (importActual) => {
  const actual = await importActual<typeof import('../../core/blob/azuriteSas')>()
  return {
    ...actual,
    toBrowserBlobUrl: (url: string, origin?: string) => (blobUrlFailure ? Promise.reject(blobUrlFailure) : actual.toBrowserBlobUrl(url, origin)),
  }
})

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const ID = '0123456789abcdef0123456789abcdef'

type Item = { id: string; senderName: string | null; senderEmail: string | null; fileCount: number; sizeBytes: number; status: string; submittedAt: string; late?: boolean }

function item(n: number, over: Partial<Item> = {}): Item {
  return { id: `e${n}`, senderName: `Sender ${n}`, senderEmail: `s${n}@x.com`, fileCount: 2, sizeBytes: 2048, status: 'received', submittedAt: '2026-11-01T10:00:00Z', ...over }
}

function page(items: Item[], extra: { total?: number; nextCursor?: string | null; status?: string; graceEndsAt?: string | null; closedAt?: string | null } = {}): Response {
  return new Response(JSON.stringify({
    collection: { id: ID, title: 'Client onboarding', linkId: 'abcd2345', status: extra.status ?? 'open', dueAt: null, graceEndsAt: extra.graceEndsAt ?? null, closedAt: extra.closedAt ?? null },
    total: extra.total ?? items.length,
    items,
    nextCursor: extra.nextCursor ?? null,
  }), { status: 200 })
}

function stubFetch(handlers: (() => Response | Promise<Response>)[]): { urls: string[] } {
  const urls: string[] = []
  vi.stubGlobal('fetch', async (input: RequestInfo | URL): Promise<Response> => {
    urls.push(String(input))
    const h = handlers.length > 1 ? handlers.shift()! : handlers[0]
    return h()
  })
  return { urls }
}

function render(): { host: HTMLElement; cleanup: () => void } {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => { root.render(createElement(CollectionDashboardPage, { collectionId: ID })) })
  return { host, cleanup: () => { act(() => root.unmount()); host.remove() } }
}

async function flush(): Promise<void> {
  for (let i = 0; i < 5; i++) await act(async () => { await Promise.resolve() })
}

afterEach(() => { vi.unstubAllGlobals() })

describe('CollectionDashboardPage (US-027-01)', () => {
  it('AC-027-1: lists entries in order with count, Anonymous row, size and chips', async () => {
    stubFetch([() => page([
      item(1, { senderName: 'Maria', senderEmail: 'maria@x.com', status: 'received' }),
      item(2, { senderName: null, senderEmail: null, status: 'accepted', sizeBytes: 1048576 }),
      item(3, { senderName: 'Joe', status: 'declined' }),
    ])])
    const { host, cleanup } = render()
    try {
      await flush()
      const rows = host.querySelectorAll('tbody tr')
      expect(rows).toHaveLength(3)
      expect(host.textContent).toContain('3 submissions')
      expect(host.textContent).toContain('Client onboarding')
      expect(rows[0].textContent).toContain('Maria')
      expect(rows[0].textContent).toContain('maria@x.com')
      expect(rows[1].textContent).toContain('Anonymous')
      expect(rows[1].querySelectorAll('td')[1].textContent).toBe('')
      expect(rows[1].textContent).toContain('1.00 MB')
      expect(rows[0].textContent).toContain('Received')
      expect(rows[1].textContent).toContain('Accepted')
      expect(rows[2].textContent).toContain('Declined')
    } finally { cleanup() }
  })

  it('one entry reads "1 submission"', async () => {
    stubFetch([() => page([item(1)])])
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.textContent).toContain('1 submission')
      expect(host.textContent).not.toContain('1 submissions')
    } finally { cleanup() }
  })

  it('empty state shows the text and Copy link copies the collect URL', async () => {
    stubFetch([() => page([])])
    const writeText = vi.fn().mockResolvedValue(undefined)
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, writable: true, configurable: true })
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.textContent).toContain('No submissions yet.')
      expect(host.querySelector('table')).toBeNull()
      const btn = host.querySelector('.cd-copy') as HTMLButtonElement
      expect(btn.textContent).toBe('Copy link')
      await act(async () => { btn.click() })
      expect(writeText).toHaveBeenCalledWith(`${window.location.origin}/collect/abcd2345`)
      expect(btn.textContent).toBe('Copied')
    } finally { cleanup() }
  })

  it('a closed collection shows the Closed chip and still renders its rows', async () => {
    stubFetch([() => page([item(1)], { status: 'closed' })])
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('.cd-state')?.textContent).toBe('Closed')
      expect(host.querySelectorAll('tbody tr')).toHaveLength(1)
    } finally { cleanup() }
  })

  it('pastDue -> amber Past due chip + banner with the formatted grace date (AC-028-1)', async () => {
    const iso = '2026-12-08T23:59:59.999Z'
    stubFetch([() => page([item(1)], { status: 'pastDue', graceEndsAt: iso })])
    const { host, cleanup } = render()
    try {
      await flush()
      const chip = host.querySelector('.cd-state')!
      expect(chip.textContent).toBe('Past due')
      expect(chip.className).toContain('cd-chip-amber')
      expect(host.querySelector('.due-banner')!.textContent).toBe(`Past due — accepting late submissions until ${formatDate(iso)}.`)
    } finally { cleanup() }
  })

  it('late row -> muted "late" chip after the time (AC-028-2)', async () => {
    stubFetch([() => page([item(1, { late: true }), item(2, { late: false })], { status: 'pastDue', graceEndsAt: '2026-12-08T23:59:59.999Z' })])
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('tr[data-entry-id="e1"] .cd-late')?.textContent).toBe('late')
      expect(host.querySelector('tr[data-entry-id="e2"] .cd-late')).toBeNull()
    } finally { cleanup() }
  })

  it('no late field -> no chip', async () => {
    stubFetch([() => page([item(1)])])
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('.cd-late')).toBeNull()
    } finally { cleanup() }
  })

  it('open with no due date -> Open green chip, no banner (FR-028-5)', async () => {
    stubFetch([() => page([item(1)])])
    const { host, cleanup } = render()
    try {
      await flush()
      const chip = host.querySelector('.cd-state')!
      expect(chip.textContent).toBe('Open')
      expect(chip.className).toContain('cd-chip-green')
      expect(host.querySelector('.due-banner')).toBeNull()
    } finally { cleanup() }
  })

  it('open (re-opened) with a past grace -> no banner', async () => {
    stubFetch([() => page([item(1)], { status: 'open', graceEndsAt: '2026-12-08T23:59:59.999Z' })])
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('.due-banner')).toBeNull()
    } finally { cleanup() }
  })

  it('pages with Prev/Next using the returned cursor', async () => {
    const { urls } = stubFetch([
      () => page([item(1), item(2)], { total: 3, nextCursor: 'CUR1' }),
      () => page([item(3)], { total: 3, nextCursor: null }),
      () => page([item(1), item(2)], { total: 3, nextCursor: 'CUR1' }),
    ])
    const { host, cleanup } = render()
    try {
      await flush()
      const prev = host.querySelector('.cd-prev') as HTMLButtonElement
      const next = host.querySelector('.cd-next') as HTMLButtonElement
      expect(prev.disabled).toBe(true)
      expect(next.disabled).toBe(false)

      await act(async () => { next.click() })
      await flush()
      expect(urls[1]).toContain('cursor=CUR1')
      expect(host.querySelectorAll('tbody tr')).toHaveLength(1)
      expect((host.querySelector('.cd-next') as HTMLButtonElement).disabled).toBe(true)

      await act(async () => { (host.querySelector('.cd-prev') as HTMLButtonElement).click() })
      await flush()
      expect(urls[2]).not.toContain('cursor=')
      expect(host.querySelectorAll('tbody tr')).toHaveLength(2)
      expect((host.querySelector('.cd-prev') as HTMLButtonElement).disabled).toBe(true)
    } finally { cleanup() }
  })

  it('announces a page load through a polite status region and aria-busy', async () => {
    let release: (r: Response) => void = () => {}
    const pending = new Promise<Response>((resolve) => { release = resolve })
    const calls: number[] = []
    vi.stubGlobal('fetch', async (): Promise<Response> => {
      calls.push(1)
      return calls.length === 1 ? page([item(1)], { total: 2, nextCursor: 'CUR1' }) : pending
    })
    const { host, cleanup } = render()
    try {
      await flush()
      const status = host.querySelector('.cd-loading') as HTMLElement
      expect(status.getAttribute('role')).toBe('status')
      expect(status.textContent).toBe('')
      await act(async () => { (host.querySelector('.cd-next') as HTMLButtonElement).click() })
      expect(status.textContent).toBe('Loading submissions…')
      expect(host.querySelector('table')?.getAttribute('aria-busy')).toBe('true')
      await act(async () => { release(page([item(2)], { total: 2 })) })
      await flush()
      expect(status.textContent).toBe('')
      expect(host.querySelector('table')?.getAttribute('aria-busy')).toBe('false')
    } finally { cleanup() }
  })

  it('404 shows the not-found screen', async () => {
    stubFetch([() => new Response('{}', { status: 404 })])
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('table')).toBeNull()
      expect(host.querySelector('button')).not.toBeNull()
      expect(host.textContent).not.toContain('Client onboarding')
    } finally { cleanup() }
  })

  it('500 shows the error screen with the Ref', async () => {
    stubFetch([() => new Response(JSON.stringify({ code: 'INTERNAL', title: 'x', status: 500, correlationId: 'abcd1234' }), { status: 500 })])
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.textContent).toContain('abcd1234')
    } finally { cleanup() }
  })
})

type Patch = { url: string; body: string }

/** Method-aware stub: GET pages are served in order (the last repeats); PATCH is recorded and answered by `patchHandler`. */
function stubApi(gets: (() => Response)[], patchHandler: (n: number) => Promise<Response> | Response): { patches: Patch[]; getCount: () => number } {
  const patches: Patch[] = []
  let getCount = 0
  vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
    if (init?.method === 'PATCH') {
      patches.push({ url: String(input), body: String(init.body) })
      return patchHandler(patches.length)
    }
    getCount++
    const h = gets.length > 1 ? gets.shift()! : gets[0]
    return h()
  })
  return { patches, getCount: () => getCount }
}

const ok = (status: string) => () => new Response(JSON.stringify({ id: 'e1', status }), { status: 200 })

function btn(host: HTMLElement, label: RegExp): HTMLButtonElement {
  const found = Array.from(host.querySelectorAll('button')).find((b) => label.test(b.getAttribute('aria-label') ?? b.textContent ?? ''))
  if (!found) throw new Error(`no button ${label}`)
  return found as HTMLButtonElement
}

function chip(host: HTMLElement): HTMLElement { return host.querySelector('tbody tr .cd-chip') as HTMLElement }
function actionTexts(host: HTMLElement): string[] { return Array.from(host.querySelectorAll('tbody tr .cd-action')).map((b) => b.textContent ?? '') }

describe('CollectionDashboardPage row actions (US-027-03)', () => {
  it('AC-027-4: Decline sends PATCH without a dialog, turns the chip amber and announces', async () => {
    const { patches } = stubApi([() => page([item(1)])], ok('declined'))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(actionTexts(host)).toEqual(['Accept', 'Decline', 'Mark done'])
      await act(async () => { btn(host, /Decline: submission from Sender 1/).click() })
      await flush()
      expect(host.querySelector('[role="dialog"]')).toBeNull()
      expect(patches).toHaveLength(1)
      expect(patches[0].body).toBe('{"status":"declined"}')
      expect(patches[0].url).toContain('/entries/e1')
      expect(chip(host).textContent).toBe('Declined')
      expect(chip(host).className).toContain('cd-chip-amber')
      expect(host.querySelector('.cd-loading')?.textContent).toBe('Status changed to Declined.')
      expect(actionTexts(host)).toEqual(['Accept', 'Mark done'])
    } finally { cleanup() }
  })

  it('Accept shows a blue Accepted chip and no longer offers Accept', async () => {
    stubApi([() => page([item(1)])], ok('accepted'))
    const { host, cleanup } = render()
    try {
      await flush()
      await act(async () => { btn(host, /Accept: submission from/).click() })
      await flush()
      expect(chip(host).textContent).toBe('Accepted')
      expect(chip(host).className).toContain('cd-chip-blue')
      expect(actionTexts(host)).toEqual(['Decline', 'Mark done'])
    } finally { cleanup() }
  })

  it('EC-027-3: a declined row offers Accept and re-accepting works', async () => {
    stubApi([() => page([item(1, { status: 'declined' })])], ok('accepted'))
    const { host, cleanup } = render()
    try {
      await flush()
      expect(actionTexts(host)).toEqual(['Accept', 'Mark done'])
      await act(async () => { btn(host, /Accept: submission from/).click() })
      await flush()
      expect(chip(host).textContent).toBe('Accepted')
    } finally { cleanup() }
  })

  it('AC story 2: Mark done asks first, Confirm sends done, row loses actions and the heading takes focus', async () => {
    const { patches } = stubApi([() => page([item(1)])], ok('done'))
    const { host, cleanup } = render()
    try {
      await flush()
      await act(async () => { btn(host, /Mark done: submission from Sender 1/).click() })
      const dialog = host.querySelector('[role="dialog"]') as HTMLElement
      expect(dialog).not.toBeNull()
      expect(dialog.textContent).toContain('Mark as done?')
      expect(dialog.textContent).toContain('The contributor will be notified.')
      expect(patches).toHaveLength(0)

      const confirm = Array.from(dialog.querySelectorAll('button')).find((b) => b.textContent === 'Mark done') as HTMLButtonElement
      await act(async () => { confirm.click() })
      await flush()
      expect(patches).toHaveLength(1)
      expect(patches[0].body).toBe('{"status":"done"}')
      expect(host.querySelector('[role="dialog"]')).toBeNull()
      expect(chip(host).textContent).toBe('Done')
      expect(chip(host).className).toContain('cd-chip-green')
      expect(host.querySelectorAll('tbody tr .cd-action')).toHaveLength(0)
      expect(document.activeElement).toBe(host.querySelector('h1.cd-heading'))
    } finally { cleanup() }
  })

  it('Cancel, Escape and a backdrop click each close the dialog without a PATCH', async () => {
    const { patches } = stubApi([() => page([item(1)])], ok('done'))
    const { host, cleanup } = render()
    try {
      await flush()
      const open = async () => { await act(async () => { btn(host, /Mark done: submission from/).click() }) }

      await open()
      await act(async () => { (Array.from(host.querySelectorAll('[role="dialog"] button')).find((b) => b.textContent === 'Cancel') as HTMLButtonElement).click() })
      expect(host.querySelector('[role="dialog"]')).toBeNull()

      await open()
      await act(async () => { host.querySelector('[role="dialog"]')!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true })) })
      expect(host.querySelector('[role="dialog"]')).toBeNull()

      await open()
      await act(async () => { (host.querySelector('.pf-modal-backdrop') as HTMLElement).click() })
      expect(host.querySelector('[role="dialog"]')).toBeNull()

      expect(patches).toHaveLength(0)
      expect(chip(host).textContent).toBe('Received')
    } finally { cleanup() }
  })

  it('a failed Done keeps the dialog open with an alert', async () => {
    stubApi([() => page([item(1)])], () => new Response('{}', { status: 500 }))
    const { host, cleanup } = render()
    try {
      await flush()
      await act(async () => { btn(host, /Mark done: submission from/).click() })
      const confirm = Array.from(host.querySelectorAll('[role="dialog"] button')).find((b) => b.textContent === 'Mark done') as HTMLButtonElement
      await act(async () => { confirm.click() })
      await flush()
      const dialog = host.querySelector('[role="dialog"]') as HTMLElement
      expect(dialog).not.toBeNull()
      expect(dialog.querySelector('[role="alert"]')?.textContent).toContain('change the status')
      expect(chip(host).textContent).toBe('Received')
    } finally { cleanup() }
  })

  it('CHORE-dialog-a11y: the Done dialog meets the confirm dialog contract with a delayed response', async () => {
    const held = heldResponses()
    stubApi([() => page([item(1)])], held.respond)
    const { host, cleanup } = render()
    try {
      await flush()
      const trigger = btn(host, /Mark done: submission from/)
      await expectConfirmDialogContract(host, trigger, held)
    } finally { cleanup() }
  })

  it('a rejected Accept shows an alert and refetches the page, so the chip shows the server truth', async () => {
    const { getCount } = stubApi([() => page([item(1)]), () => page([item(1, { status: 'done' })])], () => new Response('{}', { status: 400 }))
    const { host, cleanup } = render()
    try {
      await flush()
      await act(async () => { btn(host, /Accept: submission from/).click() })
      await flush()
      expect(getCount()).toBe(2)
      expect(Array.from(host.querySelectorAll('[role="alert"]')).some((a) => a.textContent?.includes('change the status'))).toBe(true)
      expect(chip(host).textContent).toBe('Done')
    } finally { cleanup() }
  })

  it('disables the row buttons while a PATCH is pending', async () => {
    let release: (r: Response) => void = () => {}
    const pending = new Promise<Response>((resolve) => { release = resolve })
    stubApi([() => page([item(1)])], () => pending)
    const { host, cleanup } = render()
    try {
      await flush()
      await act(async () => { btn(host, /Decline: submission from/).click() })
      const buttons = Array.from(host.querySelectorAll('tbody tr .cd-action')) as HTMLButtonElement[]
      expect(buttons.every((b) => b.disabled)).toBe(true)
      expect(host.querySelector('tbody tr')?.getAttribute('aria-busy')).toBe('true')
      await act(async () => { release(new Response(JSON.stringify({ id: 'e1', status: 'declined' }), { status: 200 })) })
      await flush()
      expect(host.querySelector('tbody tr')?.getAttribute('aria-busy')).toBe('false')
      expect((host.querySelector('tbody tr .cd-action') as HTMLButtonElement).disabled).toBe(false)
    } finally { cleanup() }
  })

  it('a failed Done also refetches the page so the rows show the server truth', async () => {
    const { getCount } = stubApi([() => page([item(1)]), () => page([item(1, { status: 'done' })])], () => new Response('{}', { status: 400 }))
    const { host, cleanup } = render()
    try {
      await flush()
      await act(async () => { btn(host, /Mark done: submission from/).click() })
      const confirm = Array.from(host.querySelectorAll('[role="dialog"] button')).find((b) => b.textContent === 'Mark done') as HTMLButtonElement
      await act(async () => { confirm.click() })
      await flush()
      expect(getCount()).toBe(2)
      expect(host.querySelector('[role="dialog"] [role="alert"]')).not.toBeNull()
      expect(chip(host).textContent).toBe('Done')
    } finally { cleanup() }
  })

  it('focus moves to the row first action after a non-Done change', async () => {
    stubApi([() => page([item(1)])], ok('accepted'))
    const { host, cleanup } = render()
    try {
      await flush()
      const clicked = btn(host, /Accept: submission from/)
      clicked.focus()
      await act(async () => { clicked.click() })
      await flush()
      expect(document.activeElement).toBe(host.querySelector('tr[data-entry-id="e1"] .cd-action'))
      expect((document.activeElement as HTMLElement).textContent).toBe('Decline')
    } finally { cleanup() }
  })

  it('focus returns to the Mark done trigger after Cancel in the dialog', async () => {
    stubApi([() => page([item(1)])], ok('done'))
    const { host, cleanup } = render()
    try {
      await flush()
      const trigger = btn(host, /Mark done: submission from/)
      trigger.focus()
      await act(async () => { trigger.click() })
      expect(document.activeElement).not.toBe(trigger)
      await act(async () => { (Array.from(host.querySelectorAll('[role="dialog"] button')).find((b) => b.textContent === 'Cancel') as HTMLButtonElement).click() })
      expect(host.querySelector('[role="dialog"]')).toBeNull()
      expect(document.activeElement).toBe(trigger)
    } finally { cleanup() }
  })
})

describe('CollectionDashboardPage Done rows (US-029-01)', () => {
  it('US-029-01: Done on a declined row confirms, sends done and dims the row', async () => {
    const { patches } = stubApi([() => page([item(1, { status: 'declined' })])], ok('done'))
    const { host, cleanup } = render()
    try {
      await flush()
      await act(async () => { btn(host, /Mark done: submission from Sender 1/).click() })
      const dialog = host.querySelector('[role="dialog"]') as HTMLElement
      expect(dialog.textContent).toContain('Mark as done?')
      expect(dialog.textContent).toContain('The contributor will be notified.')
      expect(patches).toHaveLength(0)

      const confirm = Array.from(dialog.querySelectorAll('button')).find((b) => b.textContent === 'Mark done') as HTMLButtonElement
      await act(async () => { confirm.click() })
      await flush()
      expect(patches).toHaveLength(1)
      expect(patches[0].body).toBe('{"status":"done"}')
      expect(chip(host).textContent).toBe('Done')
      expect(chip(host).className).toContain('cd-chip-green')
      expect(host.querySelector('tbody tr')!.classList.contains('cd-row-done')).toBe(true)
      expect(chip(host).closest('td')!.classList.contains('cd-status')).toBe(true)
    } finally { cleanup() }
  })

  it('US-029-01: only done rows carry cd-row-done', async () => {
    stubApi([() => page([item(1, { status: 'done' }), item(2, { status: 'declined' })])], ok('done'))
    const { host, cleanup } = render()
    try {
      await flush()
      const e1 = host.querySelector('tr[data-entry-id="e1"]') as HTMLElement
      const e2 = host.querySelector('tr[data-entry-id="e2"]') as HTMLElement
      expect(e1.classList.contains('cd-row-done')).toBe(true)
      expect(e2.classList.contains('cd-row-done')).toBe(false)
      expect(e1.querySelector('.cd-action')).toBeNull()
    } finally { cleanup() }
  })
})

/** URL-aware stub: GETs ending in /download-all-url are zip calls (answered by `zip`, the last handler repeats); every other GET is the page. */
function stubZipApi(items: Item[], zip: (() => Response)[]): { zipUrls: string[] } {
  const zipUrls: string[] = []
  vi.stubGlobal('fetch', async (input: RequestInfo | URL): Promise<Response> => {
    const url = String(input)
    if (url.endsWith('/download-all-url')) {
      zipUrls.push(url)
      const h = zip.length > 1 ? zip.shift()! : zip[0]
      return h()
    }
    return page(items)
  })
  return { zipUrls }
}

/** jsdom cannot navigate: capture window.location.href through a getter/setter (RecipientStore.test.ts idiom). */
function captureNavigation(): { hrefs: string[]; restore: () => void } {
  const hrefs: string[] = []
  const realLocation = window.location as unknown
  const fake: Record<string, unknown> = {}
  Object.defineProperty(fake, 'href', { configurable: true, get: () => '', set: (v: string) => { hrefs.push(v) } })
  const real = window.location as unknown as Location
  Object.defineProperty(fake, 'origin', { configurable: true, get: () => real.origin })
  Object.defineProperty(fake, 'pathname', { configurable: true, get: () => real.pathname })
  Object.defineProperty(window, 'location', { configurable: true, get: () => fake })
  return { hrefs, restore: () => { Object.defineProperty(window, 'location', { configurable: true, value: realLocation }) } }
}

function zipButtons(host: HTMLElement): HTMLButtonElement[] { return Array.from(host.querySelectorAll('tbody tr .cd-zip')) as HTMLButtonElement[] }

const ZIP_URL = 'https://acct.blob.core.windows.net/collections/c/entries/e1/all.zip?sig=x'

describe('CollectionDashboardPage zip (US-027-02)', () => {
  it('AC-027-2: Zip polls through 202, shows the spinner, and navigates to the zip url', async () => {
    vi.useFakeTimers()
    const nav = captureNavigation()
    const { zipUrls } = stubZipApi([item(1)], [
      () => new Response(JSON.stringify({ pollAfterSec: 2 }), { status: 202 }),
      () => new Response(JSON.stringify({ url: ZIP_URL }), { status: 200 }),
    ])
    const { host, cleanup } = render()
    try {
      await flush()
      const zip = btn(host, /Zip: submission from Sender 1/)
      expect(zip.textContent).toBe('Zip')
      await act(async () => { zip.click() })
      await flush()
      expect(zipUrls).toHaveLength(1)
      expect(zipUrls[0]).toContain('/collections/')
      expect(zipUrls[0]).toContain('/entries/e1/download-all-url')
      expect(zip.getAttribute('aria-busy')).toBe('true')
      expect(zip.disabled).toBe(true)
      expect(zip.querySelector('.cd-spinner')).not.toBeNull()
      expect(zip.textContent).toBe('Preparing zip…')
      expect(host.querySelector('.cd-loading')?.textContent).toBe('Preparing zip…')
      expect(nav.hrefs).toHaveLength(0)

      await act(async () => { await vi.advanceTimersByTimeAsync(2000) })
      await flush()

      expect(zipUrls).toHaveLength(2)
      expect(nav.hrefs).toEqual([ZIP_URL])
      expect(zip.getAttribute('aria-busy')).toBe('false')
      expect(zip.disabled).toBe(false)
      expect(zip.textContent).toBe('Zip')
    } finally { cleanup(); nav.restore(); vi.useRealTimers() }
  })

  it('EC-027-1: a one-file row offers Zip; a zero-file row does not', async () => {
    stubZipApi([item(1, { fileCount: 1, sizeBytes: 0 }), item(2, { fileCount: 0, sizeBytes: 0 })], [() => new Response('{}', { status: 404 })])
    const { host, cleanup } = render()
    try {
      await flush()
      const rows = host.querySelectorAll('tbody tr')
      expect(rows[0].querySelector('.cd-zip')).not.toBeNull()
      expect(rows[1].querySelector('.cd-zip')).toBeNull()
    } finally { cleanup() }
  })

  it('Zip does not take part in status-action focus', async () => {
    stubZipApi([item(1)], [() => new Response('{}', { status: 404 })])
    const { host, cleanup } = render()
    try {
      await flush()
      expect(actionTexts(host)).toEqual(['Accept', 'Decline', 'Mark done'])
      const zip = zipButtons(host)[0]
      expect(zip.classList.contains('cd-action')).toBe(false)
      expect(zip.classList.contains('au-ghost-btn')).toBe(true)
    } finally { cleanup() }
  })

  it('every Zip button is disabled while one zip prepares', async () => {
    stubZipApi([item(1), item(2)], [() => new Response(JSON.stringify({ pollAfterSec: 2 }), { status: 202 })])
    const { host, cleanup } = render()
    try {
      await flush()
      expect(zipButtons(host).map((b) => b.disabled)).toEqual([false, false])
      await act(async () => { zipButtons(host)[0].click() })
      await flush()
      expect(zipButtons(host).map((b) => b.disabled)).toEqual([true, true])
      expect(zipButtons(host).map((b) => b.getAttribute('aria-busy'))).toEqual(['true', 'false'])
    } finally { cleanup() }
  })

  it('422 shows the too-large alert and re-enables Zip', async () => {
    stubZipApi([item(1)], [() => new Response(JSON.stringify({ code: 'TRANSFER_SIZE_EXCEEDED', title: 'x', status: 422 }), { status: 422 })])
    const { host, cleanup } = render()
    try {
      await flush()
      await act(async () => { zipButtons(host)[0].click() })
      await flush()
      expect(host.querySelector('[role="alert"]')?.textContent).toBe('This submission is too large to download as one zip.')
      expect(zipButtons(host)[0].disabled).toBe(false)
    } finally { cleanup() }
  })

  it('a failure shows the zip alert and re-enables Zip', async () => {
    stubZipApi([item(1)], [() => new Response(JSON.stringify({ code: 'INTERNAL', title: 'x', status: 500 }), { status: 500 })])
    const { host, cleanup } = render()
    try {
      await flush()
      await act(async () => { zipButtons(host)[0].click() })
      await flush()
      expect(host.querySelector('[role="alert"]')?.textContent).toBe("Couldn't prepare the zip. Try again.")
      expect(zipButtons(host)[0].disabled).toBe(false)
    } finally { cleanup() }
  })

  it('a rejected blob-url rewrite shows the zip alert and re-enables every Zip button', async () => {
    blobUrlFailure = new Error('crypto.subtle unavailable')
    const nav = captureNavigation()
    stubZipApi([item(1), item(2)], [() => new Response(JSON.stringify({ url: ZIP_URL }), { status: 200 })])
    const { host, cleanup } = render()
    try {
      await flush()
      await act(async () => { zipButtons(host)[0].click() })
      await flush()
      expect(host.querySelector('[role="alert"]')?.textContent).toBe("Couldn't prepare the zip. Try again.")
      expect(zipButtons(host).map((b) => b.disabled)).toEqual([false, false])
      expect(nav.hrefs).toHaveLength(0)
    } finally { cleanup(); nav.restore(); blobUrlFailure = null }
  })

  it('unmount aborts the poll: no fetch after unmount', async () => {
    vi.useFakeTimers()
    const { zipUrls } = stubZipApi([item(1)], [() => new Response(JSON.stringify({ pollAfterSec: 2 }), { status: 202 })])
    const { host, cleanup } = render()
    try {
      await flush()
      await act(async () => { zipButtons(host)[0].click() })
      await flush()
      expect(zipUrls).toHaveLength(1)
    } finally { cleanup() }
    await act(async () => { await vi.advanceTimersByTimeAsync(10_000) })
    vi.useRealTimers()
    expect(zipUrls).toHaveLength(1)
  })
})

describe('CollectionDashboardPage (US-027-04)', () => {
  function typeInto(input: HTMLInputElement, value: string): void {
    const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!
    act(() => {
      setter.call(input, value)
      input.dispatchEvent(new Event('input', { bubbles: true }))
    })
  }

  function chooseStatus(select: HTMLSelectElement, value: string): void {
    const setter = Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value')!.set!
    act(() => {
      setter.call(select, value)
      select.dispatchEvent(new Event('change', { bubbles: true }))
    })
  }

  async function tick(ms: number): Promise<void> {
    await act(async () => { await vi.advanceTimersByTimeAsync(ms) })
  }

  it('AC-027-3: debounces typing 300 ms, then replaces rows without the loading screen', async () => {
    vi.useFakeTimers()
    try {
      const { urls } = stubFetch([() => page([item(1), item(2)]), () => page([item(3, { senderName: 'Maria' })], { total: 2 })])
      const { host, cleanup } = render()
      try {
        await tick(0)
        const input = host.querySelector<HTMLInputElement>('.cd-filter-input')!
        typeInto(input, 'maria')
        await tick(299)
        expect(urls.some((u) => u.includes('q='))).toBe(false)
        await tick(1)
        expect(urls).toHaveLength(2)
        expect(urls[1]).toContain('q=maria')
        expect(urls[1]).not.toContain('cursor=')
        expect(host.querySelectorAll('tbody tr')).toHaveLength(1)
        expect(host.querySelector('.cd-filter-input')).toBe(input)
      } finally { cleanup() }
    } finally { vi.useRealTimers() }
  })

  it('status select fetches at once with status', async () => {
    vi.useFakeTimers()
    try {
      const { urls } = stubFetch([() => page([item(1)]), () => page([item(2, { status: 'accepted' })], { total: 1 })])
      const { host, cleanup } = render()
      try {
        await tick(0)
        chooseStatus(host.querySelector<HTMLSelectElement>('.cd-filter-select')!, 'accepted')
        await tick(0)
        expect(urls[1]).toContain('status=accepted')
      } finally { cleanup() }
    } finally { vi.useRealTimers() }
  })

  it('no match for q shows the muted text, no table, total unchanged', async () => {
    vi.useFakeTimers()
    try {
      stubFetch([() => page([item(1), item(2)]), () => page([], { total: 2 })])
      const { host, cleanup } = render()
      try {
        await tick(0)
        typeInto(host.querySelector<HTMLInputElement>('.cd-filter-input')!, 'zzz')
        await tick(300)
        expect(host.textContent).toContain("No submissions match 'zzz'.")
        expect(host.querySelector('table')).toBeNull()
        expect(host.textContent).toContain('2 submissions')
      } finally { cleanup() }
    } finally { vi.useRealTimers() }
  })

  it('status-only no match shows the status text', async () => {
    vi.useFakeTimers()
    try {
      stubFetch([() => page([item(1)]), () => page([], { total: 1 })])
      const { host, cleanup } = render()
      try {
        await tick(0)
        chooseStatus(host.querySelector<HTMLSelectElement>('.cd-filter-select')!, 'done')
        await tick(0)
        expect(host.textContent).toContain('No submissions with this status.')
      } finally { cleanup() }
    } finally { vi.useRealTimers() }
  })

  it('a filter change resets paging to page 0', async () => {
    vi.useFakeTimers()
    try {
      const { urls } = stubFetch([
        () => page([item(1)], { total: 2, nextCursor: 'c1' }),
        () => page([item(2)], { total: 2 }),
        () => page([item(3)], { total: 2 }),
      ])
      const { host, cleanup } = render()
      try {
        await tick(0)
        act(() => { host.querySelector<HTMLButtonElement>('.cd-next')!.click() })
        await tick(0)
        expect(urls[1]).toContain('cursor=c1')
        typeInto(host.querySelector<HTMLInputElement>('.cd-filter-input')!, 'maria')
        await tick(300)
        expect(urls[2]).toContain('q=maria')
        expect(urls[2]).not.toContain('cursor=')
        expect(host.querySelector<HTMLButtonElement>('.cd-prev')!.disabled).toBe(true)
      } finally { cleanup() }
    } finally { vi.useRealTimers() }
  })

  it('a failed filter fetch from page 2 clears stale rows and paging and shows the error', async () => {
    vi.useFakeTimers()
    try {
      stubFetch([
        () => page([item(1)], { total: 3, nextCursor: 'c1' }),
        () => page([item(2)], { total: 3, nextCursor: 'c2' }),
        () => new Response('{}', { status: 500 }),
      ])
      const { host, cleanup } = render()
      try {
        await tick(0)
        act(() => { host.querySelector<HTMLButtonElement>('.cd-next')!.click() })
        await tick(0)
        chooseStatus(host.querySelector<HTMLSelectElement>('.cd-filter-select')!, 'accepted')
        await tick(0)
        expect(host.querySelectorAll('tbody tr')).toHaveLength(0)
        expect(host.querySelector<HTMLButtonElement>('.cd-prev')!.disabled).toBe(true)
        expect(host.querySelector<HTMLButtonElement>('.cd-next')!.disabled).toBe(true)
        expect(host.querySelector('.cd-error[role="alert"]')).not.toBeNull()
        expect(host.querySelector('.cd-no-match')).toBeNull()
      } finally { cleanup() }
    } finally { vi.useRealTimers() }
  })

  it('total 0 shows no filter bar', async () => {
    stubFetch([() => page([], { total: 0 })])
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('.cd-filter')).toBeNull()
      expect(host.querySelector('.cd-empty')).not.toBeNull()
    } finally { cleanup() }
  })

  it('drops a stale response that resolves after a newer one', async () => {
    vi.useFakeTimers()
    try {
      let resolveFirst: (r: Response) => void = () => {}
      const first = new Promise<Response>((resolve) => { resolveFirst = resolve })
      stubFetch([
        () => page([item(1), item(2)]),
        () => first,
        () => page([item(9, { senderName: 'Second' })], { total: 2 }),
      ])
      const { host, cleanup } = render()
      try {
        await tick(0)
        const input = host.querySelector<HTMLInputElement>('.cd-filter-input')!
        typeInto(input, 'ma')
        await tick(300)
        typeInto(input, 'mar')
        await tick(300)
        expect(host.textContent).toContain('Second')
        resolveFirst(page([item(8, { senderName: 'First' })], { total: 2 }))
        await tick(0)
        expect(host.textContent).toContain('Second')
        expect(host.textContent).not.toContain('First')
      } finally { cleanup() }
    } finally { vi.useRealTimers() }
  })
})

describe('CollectionDashboardPage re-open (US-028-03)', () => {
  const CLOSED_AT = '2026-12-10T08:00:00.000Z'
  type Post = { url: string; body: string }

  /** GET pages are served in order (the last repeats); the re-open POST is recorded and answered by `post`. */
  function stubReopen(gets: (() => Response)[], post: () => Response | Promise<Response> = () => new Response(JSON.stringify({ id: ID, status: 'open', dueAt: null, graceEndsAt: null }), { status: 200 })): { posts: Post[]; getCount: () => number } {
    const posts: Post[] = []
    let getCount = 0
    vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
      if (init?.method === 'POST') {
        posts.push({ url: String(input), body: String(init.body) })
        return post()
      }
      getCount++
      const h = gets.length > 1 ? gets.shift()! : gets[0]
      return h()
    })
    return { posts, getCount: () => getCount }
  }

  const closedPage = (items: Item[] = [item(1)]) => () => page(items, { status: 'closed', closedAt: CLOSED_AT })

  function setDate(host: HTMLElement, value: string): void {
    const input = host.querySelector<HTMLInputElement>('#cd-reopen-due')!
    const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!
    act(() => {
      setter.call(input, value)
      input.dispatchEvent(new Event('input', { bubbles: true }))
    })
  }

  const reopenButton = (host: HTMLElement): HTMLButtonElement => host.querySelector<HTMLButtonElement>('.cd-reopen button[type=submit]')!

  it('closed with a date: gray "Closed {date}" chip, Re-open ghost button, date input, rows keep their actions and Zip', async () => {
    stubReopen([closedPage()])
    const { host, cleanup } = render()
    try {
      await flush()
      const chip = host.querySelector('.cd-state')!
      expect(chip.textContent).toBe(`Closed ${formatDate(CLOSED_AT)}`)
      expect(chip.className).toContain('cd-chip-gray')
      expect(reopenButton(host).textContent).toBe('Re-open')
      expect(reopenButton(host).className).toContain('au-ghost-btn')
      expect(host.querySelector('#cd-reopen-due')!.className).toContain('cc-input')
      expect(actionTexts(host)).toEqual(['Accept', 'Decline', 'Mark done'])
      expect(host.querySelector('.cd-zip')).not.toBeNull()
    } finally { cleanup() }
  })

  it.each(['open', 'pastDue'])('%s -> no Re-open control', async (status) => {
    stubReopen([() => page([item(1)], { status, graceEndsAt: status === 'pastDue' ? '2026-12-08T23:59:59.999Z' : null })])
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('.cd-reopen')).toBeNull()
    } finally { cleanup() }
  })

  it('no date: the dialog asks first, Cancel closes it, confirm re-opens with {} and the page updates', async () => {
    const { posts, getCount } = stubReopen([closedPage(), () => page([item(1)], { status: 'open' })])
    const { host, cleanup } = render()
    try {
      await flush()
      await act(async () => { reopenButton(host).click() })
      const dialog = host.querySelector('[role="dialog"]') as HTMLElement
      expect(dialog.textContent).toContain('Re-open this collection?')
      expect(posts).toHaveLength(0)

      const cancel = Array.from(dialog.querySelectorAll('button')).find((b) => b.textContent === 'Cancel') as HTMLButtonElement
      await act(async () => { cancel.click() })
      expect(host.querySelector('[role="dialog"]')).toBeNull()
      expect(posts).toHaveLength(0)

      await act(async () => { reopenButton(host).click() })
      const confirm = Array.from(host.querySelectorAll('[role="dialog"] button')).find((b) => b.textContent === 'Re-open') as HTMLButtonElement
      await act(async () => { confirm.click() })
      await flush()

      expect(posts).toHaveLength(1)
      expect(posts[0].url).toMatch(new RegExp(`/collections/${ID}/reopen$`))
      expect(posts[0].body).toBe('{}')
      expect(host.querySelector('.cd-state')!.textContent).toBe('Open')
      expect(host.querySelector('.cd-state')!.className).toContain('cd-chip-green')
      expect(host.querySelector('[role="dialog"]')).toBeNull()
      expect(host.querySelector('.cd-reopen')).toBeNull()
      expect(host.querySelector('.due-banner')).toBeNull()
      expect(document.activeElement).toBe(host.querySelector('.cd-heading'))
      expect(getCount()).toBe(2)
    } finally { cleanup() }
  })

  it('a future date re-opens at once with that date and no dialog', async () => {
    const { posts } = stubReopen([closedPage(), () => page([item(1)], { status: 'open' })])
    const { host, cleanup } = render()
    try {
      await flush()
      setDate(host, '2099-01-31')
      await act(async () => { reopenButton(host).click() })
      await flush()
      expect(host.querySelector('[role="dialog"]')).toBeNull()
      expect(posts).toHaveLength(1)
      expect(posts[0].body).toBe(JSON.stringify({ dueAt: dueDateToIso('2099-01-31') }))
    } finally { cleanup() }
  })

  it('a past date shows the inline alert, sends nothing and marks the input invalid', async () => {
    const { posts } = stubReopen([closedPage()])
    const { host, cleanup } = render()
    try {
      await flush()
      setDate(host, '2020-01-01')
      await act(async () => { reopenButton(host).click() })
      expect(host.querySelector('.cd-reopen [role="alert"]')!.textContent).toBe('Pick today or a later date.')
      expect(posts).toHaveLength(0)
      expect(host.querySelector('#cd-reopen-due')!.getAttribute('aria-invalid')).toBe('true')
    } finally { cleanup() }
  })

  it('the confirm dialog has no aria-hidden ancestor (finding 2)', async () => {
    stubReopen([closedPage()])
    const { host, cleanup } = render()
    try {
      await flush()
      await act(async () => { reopenButton(host).click() })
      const dialog = host.querySelector('[role="dialog"]')!
      expect(dialog.closest('[aria-hidden]')).toBeNull()
    } finally { cleanup() }
  })

  it('after a failed re-open focus stays inside the dialog and Escape closes it (finding 3)', async () => {
    stubReopen([closedPage()], () => new Response('{}', { status: 500 }))
    const { host, cleanup } = render()
    try {
      await flush()
      await act(async () => { reopenButton(host).click() })
      const dialog = host.querySelector('[role="dialog"]')!
      const confirm = Array.from(dialog.querySelectorAll('button')).find((b) => b.textContent === 'Re-open') as HTMLButtonElement
      confirm.focus()
      await act(async () => { confirm.click() })
      await flush()
      expect(dialog.querySelector('[role="alert"]')).not.toBeNull()
      expect(confirm.hasAttribute('disabled')).toBe(false)
      expect(dialog.contains(document.activeElement)).toBe(true)
      await act(async () => { dialog.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true })) })
      expect(host.querySelector('[role="dialog"]')).toBeNull()
    } finally { cleanup() }
  })

  it('a half-typed date shows the inline date error instead of the dialog (finding 4)', async () => {
    const { posts } = stubReopen([closedPage()])
    const { host, cleanup } = render()
    try {
      await flush()
      const input = host.querySelector<HTMLInputElement>('#cd-reopen-due')!
      Object.defineProperty(input, 'validity', { value: { badInput: true }, configurable: true }) // jsdom never reports badInput
      await act(async () => { reopenButton(host).click() })
      expect(host.querySelector('[role="dialog"]')).toBeNull()
      expect(host.querySelector('.cd-reopen [role="alert"]')!.textContent).toBe('Pick today or a later date.')
      expect(input.getAttribute('aria-invalid')).toBe('true')
      expect(posts).toHaveLength(0)
    } finally { cleanup() }
  })

  it('a date the server refuses (too far ahead) is not answered with "Pick today or a later date." (finding 1)', async () => {
    const { posts } = stubReopen([closedPage()], () => new Response('{"code":"VALIDATION"}', { status: 400 }))
    const { host, cleanup } = render()
    try {
      await flush()
      setDate(host, '9999-12-31')
      await act(async () => { reopenButton(host).click() })
      await flush()
      expect(posts).toHaveLength(1)
      const alert = host.querySelector('.cd-reopen [role="alert"]')!
      expect(alert.textContent).toBe("Couldn't re-open the collection. Try again.")
      expect(alert.textContent).not.toContain('later date')
      expect(host.querySelector('#cd-reopen-due')!.getAttribute('aria-invalid')).toBe('true')
    } finally { cleanup() }
  })

  /** A POST whose answer the test releases by hand, so the pending render is observable on its own (round 2). */
  function delayedPost(): { post: () => Promise<Response>; release: (r: Response) => Promise<void>; sent: () => number } {
    const waiting: ((r: Response) => void)[] = []
    return {
      post: () => new Promise<Response>((resolve) => { waiting.push(resolve) }),
      release: async (r) => { waiting.shift()!(r); await flush() },
      sent: () => waiting.length,
    }
  }
  const fail = (): Response => new Response('{}', { status: 500 })
  const dialogButton = (host: HTMLElement, label: string): HTMLButtonElement =>
    Array.from(host.querySelectorAll('[role="dialog"] button')).find((b) => b.textContent === label) as HTMLButtonElement
  const pressEscape = (host: HTMLElement): Promise<void> =>
    act(async () => { host.querySelector('[role="dialog"]')!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true })) })

  it('round 2: while the re-open is pending Escape, Cancel and the backdrop leave the dialog open', async () => {
    const d = delayedPost()
    const { posts } = stubReopen([closedPage()], d.post)
    const { host, cleanup } = render()
    try {
      await flush()
      await act(async () => { reopenButton(host).click() })
      const confirm = dialogButton(host, 'Re-open')
      confirm.focus()
      await act(async () => { confirm.click() })
      expect(confirm.getAttribute('aria-busy')).toBe('true')
      await pressEscape(host)
      await act(async () => { dialogButton(host, 'Cancel').click() })
      await act(async () => { host.querySelector<HTMLElement>('.pf-modal-backdrop')!.click() })
      expect(host.querySelector('[role="dialog"]')).not.toBeNull()
      expect(posts).toHaveLength(1)
      await d.release(fail())
    } finally { cleanup() }
  })

  it('round 2: after a failure focus is on Re-open and Escape closes the dialog, also after a second failure; focus returns to the trigger', async () => {
    const d = delayedPost()
    stubReopen([closedPage()], d.post)
    const { host, cleanup } = render()
    try {
      await flush()
      const trigger = reopenButton(host)
      for (let round = 0; round < 2; round++) {
        trigger.focus()
        await act(async () => { trigger.click() })
        const confirm = dialogButton(host, 'Re-open')
        confirm.focus()
        await act(async () => { confirm.click() })
        await d.release(fail())
        expect(host.querySelector('[role="dialog"] [role="alert"]')).not.toBeNull()
        expect(document.activeElement).toBe(dialogButton(host, 'Re-open'))
        if (round === 0) {
          await act(async () => { dialogButton(host, 'Re-open').click() }) // retry stays possible and fails again
          await d.release(fail())
          expect(document.activeElement).toBe(dialogButton(host, 'Re-open'))
        }
        await pressEscape(host)
        expect(host.querySelector('[role="dialog"]')).toBeNull()
        expect(document.activeElement).toBe(trigger)
      }
    } finally { cleanup() }
  })

  it('review r1: a mouse open of the Re-open dialog (focus on body) returns focus to the button after Escape and Cancel', async () => {
    stubReopen([closedPage()], () => new Response('{}', { status: 500 }))
    const { host, cleanup } = render()
    try {
      await flush()
      const trigger = reopenButton(host)
      for (const how of ['Escape', 'Cancel']) {
        ;(document.activeElement as HTMLElement | null)?.blur()
        await act(async () => { trigger.click() })
        expect(host.querySelector('[role="dialog"]')).not.toBeNull()
        if (how === 'Escape') await pressEscape(host)
        else await act(async () => { dialogButton(host, 'Cancel').click() })
        expect(host.querySelector('[role="dialog"]')).toBeNull()
        expect(document.activeElement).toBe(trigger)
      }
    } finally { cleanup() }
  })

  it('review r1: Enter in the date field (a synthetic click on Re-open) keeps focus on the field; focus returns there after Escape', async () => {
    stubReopen([closedPage()], () => new Response('{}', { status: 500 }))
    const { host, cleanup } = render()
    try {
      await flush()
      const field = host.querySelector<HTMLInputElement>('#cd-reopen-due')!
      field.focus()
      await act(async () => { reopenButton(host).click() })
      expect(host.querySelector('[role="dialog"]')).not.toBeNull()
      await pressEscape(host)
      expect(host.querySelector('[role="dialog"]')).toBeNull()
      expect(document.activeElement).toBe(field)
    } finally { cleanup() }
  })

  it('round 2: a refused or failed re-open with a date keeps focus on the form button and a double submit sends one POST', async () => {
    const d = delayedPost()
    const { posts } = stubReopen([closedPage()], d.post)
    const { host, cleanup } = render()
    try {
      await flush()
      setDate(host, '2099-01-31')
      const button = reopenButton(host)
      button.focus()
      await act(async () => { button.click() })
      expect(button.hasAttribute('disabled')).toBe(false)
      expect(button.getAttribute('aria-disabled')).toBe('true')
      await act(async () => { button.click() })
      expect(posts).toHaveLength(1)
      await d.release(new Response('{}', { status: 400 }))
      expect(document.activeElement).toBe(button)
      expect(button.getAttribute('aria-disabled')).toBe('false')
    } finally { cleanup() }
  })

  it('a failing re-open shows the alert in the dialog, the dialog stays and the chip stays closed', async () => {
    stubReopen([closedPage()], () => new Response('{}', { status: 500 }))
    const { host, cleanup } = render()
    try {
      await flush()
      await act(async () => { reopenButton(host).click() })
      const confirm = Array.from(host.querySelectorAll('[role="dialog"] button')).find((b) => b.textContent === 'Re-open') as HTMLButtonElement
      await act(async () => { confirm.click() })
      await flush()
      expect(host.querySelector('[role="dialog"] [role="alert"]')!.textContent).toBe("Couldn't re-open the collection. Try again.")
      expect(host.querySelector('.cd-state')!.textContent).toContain('Closed')
    } finally { cleanup() }
  })

  it('zero submissions: the control works and the status region announces the re-open', async () => {
    const { posts } = stubReopen([() => page([], { status: 'closed', closedAt: CLOSED_AT, total: 0 }), () => page([], { status: 'open', total: 0 })])
    const { host, cleanup } = render()
    try {
      await flush()
      expect(host.querySelector('.cd-empty')).not.toBeNull()
      await act(async () => { reopenButton(host).click() })
      const confirm = Array.from(host.querySelectorAll('[role="dialog"] button')).find((b) => b.textContent === 'Re-open') as HTMLButtonElement
      await act(async () => { confirm.click() })
      await flush()
      expect(posts).toHaveLength(1)
      expect(host.querySelector('.cd-empty [role="status"]')!.textContent).toBe('Collection re-opened.')
      expect(host.querySelector('.cd-reopen')).toBeNull()
    } finally { cleanup() }
  })
})
