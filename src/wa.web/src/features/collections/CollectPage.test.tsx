// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import { formatDate } from '../../core/i18n/format'
import { useUploadEngine } from '../../core/upload/UploadEngine'
import { useFolderDrop } from '../landing/folderDrop'
import CollectPage from './CollectPage'
import type { FieldSetup } from './fieldSetup'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

type Handler = () => Response

function stubFetch(byId: Record<string, Handler | Handler[]>): { urls: string[]; inits: (RequestInit | undefined)[] } {
  const urls: string[] = []
  const inits: (RequestInit | undefined)[] = []
  vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
    const url = String(input)
    urls.push(url)
    inits.push(init)
    const id = url.split('/').pop()!
    const h = byId[id]
    const handler = Array.isArray(h) ? (h.length > 1 ? h.shift()! : h[0]) : h
    return handler ? handler() : new Response('', { status: 404 })
  })
  return { urls, inits }
}

function render(linkId: string, resubmit = false): { host: HTMLElement; cleanup: () => void } {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => { root.render(createElement(CollectPage, { linkId, resubmit })) })
  return { host, cleanup: () => { act(() => root.unmount()); host.remove() } }
}

async function flush(): Promise<void> {
  for (let i = 0; i < 5; i++) await act(async () => { await Promise.resolve() })
}

const ok = (title: string, description: string | null, setup?: Partial<FieldSetup>): Handler => () => new Response(JSON.stringify({ title, description, ...setup }), { status: 200 })

const realStart = useUploadEngine.getState().start
const realRetry = useUploadEngine.getState().retry

afterEach(() => {
  vi.unstubAllGlobals()
  useUploadEngine.setState({ start: realStart, retry: realRetry }) // fakeUploadDone() replaces it per test
  useUploadEngine.getState().reset()
  useFolderDrop.setState({ reading: 0 })
})

describe('CollectPage (US-025-02)', () => {
  it('200 -> the title as h1 + description, no credentials sent (AC-025-2)', async () => {
    const { inits } = stubFetch({ abcd2345: ok('Client onboarding', 'Send your ID.') })
    const { host, cleanup } = render('abcd2345')
    try {
      expect(host.querySelector('[role="status"]')).not.toBeNull()
      await flush()
      expect(host.querySelector('h1')!.textContent).toBe('Client onboarding')
      expect(host.querySelector('.cp-description')!.textContent).toBe('Send your ID.')
      expect(inits[0]?.credentials).toBeUndefined()
      expect(document.activeElement).toBe(host.querySelector('section.cp'))
    } finally { cleanup() }
  })

  it('defaults: name required, email optional, files required (US-025-03)', async () => {
    stubFetch({ abcd2345: ok('T', null) })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      expect((host.querySelector('#cp-name') as HTMLInputElement).required).toBe(true)
      expect((host.querySelector('#cp-email') as HTMLInputElement).required).toBe(false)
      expect(host.querySelector('label[for="cp-email"]')!.textContent).toContain('Optional')
      expect(host.querySelector('.dz-note')!.textContent).toContain('Required')
    } finally { cleanup() }
  })

  it('email required -> the email field is shown and marked required (US-025-03 AC 1)', async () => {
    stubFetch({ abcd2345: ok('T', null, { requireEmail: true }) })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      const email = host.querySelector('#cp-email') as HTMLInputElement
      expect(email.required).toBe(true)
      expect(email.getAttribute('aria-required')).toBe('true')
      expect(host.querySelector('label[for="cp-email"]')!.textContent).toContain('Required')
    } finally { cleanup() }
  })

  it('email optional -> shown, not required, nothing blocks an empty email (US-025-03 AC 2, client half)', async () => {
    stubFetch({ abcd2345: ok('T', null, { requireEmail: false }) })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      const email = host.querySelector('#cp-email') as HTMLInputElement
      expect(email.required).toBe(false)
      expect(email.getAttribute('aria-required')).toBe('false')
    } finally { cleanup() }
  })

  it('name and files off -> both marked Optional', async () => {
    stubFetch({ abcd2345: ok('T', null, { requireName: false, requireFiles: false }) })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      expect((host.querySelector('#cp-name') as HTMLInputElement).required).toBe(false)
      expect(host.querySelector('label[for="cp-name"]')!.textContent).toContain('Optional')
      expect(host.querySelector('.dz-note')!.textContent).toContain('Optional')
    } finally { cleanup() }
  })

  it('two links show their own titles (AC-025-3)', async () => {
    const { urls } = stubFetch({ abcd2345: ok('Alpha', null), wxyz6789: ok('Beta', null) })
    const a = render('abcd2345')
    await flush()
    expect(a.host.querySelector('h1')!.textContent).toBe('Alpha')
    a.cleanup()
    const b = render('wxyz6789')
    await flush()
    expect(b.host.querySelector('h1')!.textContent).toBe('Beta')
    b.cleanup()
    expect(urls[0]).toContain('/public/collections/abcd2345')
    expect(urls[1]).toContain('/public/collections/wxyz6789')
  })

  it('pastDue -> past-due line with the grace date and the drop zone still active (US-028-01, AC-026-5)', async () => {
    const iso = '2026-12-08T23:59:59.999Z'
    stubFetch({ abcd2345: () => new Response(JSON.stringify({ title: 'Client onboarding', description: null, status: 'pastDue', graceEndsAt: iso }), { status: 200 }) })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      expect(host.querySelector('.due-banner')!.textContent).toBe(`This collection is past due — you can still submit until ${formatDate(iso)}.`)
      const input = host.querySelector<HTMLInputElement>('input[type=file]')
      expect(input).not.toBeNull()
      expect(input!.disabled).toBe(false)
    } finally { cleanup() }
  })

  it('open -> no past-due line (US-028-01)', async () => {
    stubFetch({ abcd2345: () => new Response(JSON.stringify({ title: 'Client onboarding', description: null, status: 'open', graceEndsAt: '2026-12-08T23:59:59.999Z' }), { status: 200 }) })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      expect(host.querySelector('.due-banner')).toBeNull()
    } finally { cleanup() }
  })

  it('description null -> no description paragraph', async () => {
    stubFetch({ abcd2345: ok('T', null) })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      expect(host.querySelector('.cp-description')).toBeNull()
    } finally { cleanup() }
  })

  it.each(['NOT_FOUND', 'FEATURE_DISABLED'])('404 %s -> not-found screen, Go to home navigates to /', async (code) => {
    stubFetch({ abcd2345: () => new Response(JSON.stringify({ code, status: 404 }), { status: 404 }) })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      expect(host.textContent).toContain('Oops — this page moved.')
      window.history.pushState('', '', '/collect/abcd2345')
      const btn = Array.from(host.querySelectorAll('button')).find((b) => b.textContent === 'Go to home')!
      await act(async () => { btn.click() })
      expect(window.location.pathname).toBe('/')
    } finally { cleanup() }
  })

  it('500 -> error screen with Ref; Try again re-fetches', async () => {
    const { urls } = stubFetch({
      abcd2345: [
        () => new Response(JSON.stringify({ code: 'INTERNAL', status: 500, correlationId: 'abcd1234' }), { status: 500 }),
        ok('Recovered', null),
      ],
    })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      expect(host.textContent).toContain('Something went wrong.')
      expect(host.textContent).toContain('abcd1234')
      const btn = Array.from(host.querySelectorAll('button')).find((b) => b.textContent === 'Try again')!
      await act(async () => { btn.click() })
      await flush()
      expect(urls).toHaveLength(2)
      expect(host.querySelector('h1')!.textContent).toBe('Recovered')
    } finally { cleanup() }
  })
})

// ---- US-026-01 (F-COL-002): submission ----

const LIMITS = { maxTransferSize: 1000, maxSingleFile: 500 }
const withLimits = (title: string): Handler => () => new Response(JSON.stringify({ title, description: null, limits: LIMITS }), { status: 200 })

function typeInto(input: HTMLInputElement, value: string): void {
  const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!
  act(() => {
    setter.call(input, value)
    input.dispatchEvent(new Event('input', { bubbles: true }))
  })
}

function fakeUploadDone(): void {
  useUploadEngine.setState({
    start: async () => { useUploadEngine.setState((s) => ({ files: s.files.map((f) => ({ ...f, status: 'done' as const })) })) },
  })
}

const submitHandlers = (): Record<string, Handler> => ({
  abcd2345: withLimits('Client onboarding'),
  draft: () => new Response(JSON.stringify({ draftId: 'd'.repeat(32), expiresInSec: 7200, files: [{ fileId: 'a'.repeat(32), uploadUrl: 'https://stub.blob.local/x' }] }), { status: 201 }),
  finalize: () => new Response(JSON.stringify({ entryId: 'e', status: 'received', fileCount: 1, sizeBytes: 3, collectorName: 'Ana' }), { status: 201 }),
})

describe('CollectPage resubmit (US-029-03)', () => {
  it('?resubmit -> "Resubmit to {title}" pre-title above the normal heading, nothing pre-filled (AC)', async () => {
    stubFetch({ abcd2345: ok('Client onboarding', null) })
    const { host, cleanup } = render('abcd2345', true)
    try {
      await flush()
      const pre = host.querySelector('.cp-pretitle')!
      const h1 = host.querySelector('h1')!
      expect(pre.textContent).toBe('Resubmit to Client onboarding')
      expect(h1.textContent).toBe('Client onboarding')
      expect(pre.compareDocumentPosition(h1) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
      expect((host.querySelector('#cp-name') as HTMLInputElement).value).toBe('')
    } finally { cleanup() }
  })

  it('no flag -> no pre-title', async () => {
    stubFetch({ abcd2345: ok('Client onboarding', null) })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      expect(host.querySelector('.cp-pretitle')).toBeNull()
    } finally { cleanup() }
  })
})

describe('CollectPage submission (US-026-01)', () => {
  it('a staged file over the owner limit shows the limit message and disables Send (AC-026-3 client)', async () => {
    stubFetch({ abcd2345: withLimits('T') })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      act(() => { useUploadEngine.getState().addFiles([{ name: 'big.bin', size: 2000 }]) })
      expect(host.querySelector('.sl-limit-msg')!.textContent).toContain('500 B')
      expect((host.querySelector('.cp-submit') as HTMLButtonElement).disabled).toBe(true)
    } finally { cleanup() }
  })

  it('Send is disabled while files are required and none are staged', async () => {
    stubFetch({ abcd2345: withLimits('T') })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      expect((host.querySelector('.cp-submit') as HTMLButtonElement).disabled).toBe(true)
      act(() => { useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }]) })
      expect((host.querySelector('.cp-submit') as HTMLButtonElement).disabled).toBe(false)
    } finally { cleanup() }
  })

  it('files staged before the page opened never leak in', async () => {
    useUploadEngine.getState().addFiles([{ name: 'landing.txt', size: 3 }])
    stubFetch({ abcd2345: withLimits('T') })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      expect(host.querySelector('.sl-row')).toBeNull()
    } finally { cleanup() }
  })

  it('a successful submit shows "Your files are in." and "Your files were delivered to {collectorName}." (US-026-01 AC 2)', async () => {
    stubFetch(submitHandlers())
    fakeUploadDone()
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      act(() => { useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }]) })
      typeInto(host.querySelector('#cp-name') as HTMLInputElement, 'Bo')
      await act(async () => { (host.querySelector('.cp-submit') as HTMLButtonElement).click() })
      await flush()
      expect(host.querySelector('h1')!.textContent).toBe('Your files are in.')
      expect(host.textContent).toContain('Your files were delivered to Ana.')
    } finally { cleanup() }
  })

  it.each([null, undefined, '  '])('a finalize reply with collectorName %j shows the nameless delivered sentence; Send something else closes it (US-068-03)', async (collectorName) => {
    stubFetch({
      ...submitHandlers(),
      finalize: () => new Response(JSON.stringify({ entryId: 'e', status: 'received', fileCount: 1, sizeBytes: 3, collectorName }), { status: 201 }),
    })
    fakeUploadDone()
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      act(() => { useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }]) })
      typeInto(host.querySelector('#cp-name') as HTMLInputElement, 'Bo')
      await act(async () => { (host.querySelector('.cp-submit') as HTMLButtonElement).click() })
      await flush()
      const h1 = host.querySelector('h1')!
      expect(h1.textContent).toBe('Your files are in.')
      expect(host.querySelector('.cp-confirm-text')!.textContent).toBe('Your files were delivered.')
      expect(document.activeElement).toBe(h1)

      const another = Array.from(host.querySelectorAll('button')).find((b) => b.textContent === 'Send something else')!
      await act(async () => { another.click() })
      expect(host.querySelector('h1')!.textContent).toBe('Client onboarding')
    } finally { cleanup() }
  })

  it('Send something else -> files cleared, name kept; Done -> /', async () => {
    stubFetch(submitHandlers())
    fakeUploadDone()
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      act(() => { useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }]) })
      typeInto(host.querySelector('#cp-name') as HTMLInputElement, 'Bo')
      await act(async () => { (host.querySelector('.cp-submit') as HTMLButtonElement).click() })
      await flush()

      const another = Array.from(host.querySelectorAll('button')).find((b) => b.textContent === 'Send something else')!
      await act(async () => { another.click() })
      expect(host.querySelector('h1')!.textContent).toBe('Client onboarding')
      expect((host.querySelector('#cp-name') as HTMLInputElement).value).toBe('Bo')
      expect(host.querySelector('.sl-row')).toBeNull()
      expect(document.activeElement).toBe(host.querySelector('section.cp'))

      act(() => { useUploadEngine.getState().addFiles([{ name: 'b.txt', size: 3 }]) })
      await act(async () => { (host.querySelector('.cp-submit') as HTMLButtonElement).click() })
      await flush()
      window.history.pushState('', '', '/collect/abcd2345')
      const done = Array.from(host.querySelectorAll('button')).find((b) => b.textContent === 'Done')!
      await act(async () => { done.click() })
      expect(window.location.pathname).toBe('/')
    } finally { cleanup() }
  })

  it('422 on the draft -> the server message naming the limit is shown (AC-026-3)', async () => {
    stubFetch({ ...submitHandlers(), draft: () => new Response(JSON.stringify({ code: 'TRANSFER_SIZE_EXCEEDED', status: 422, details: 'Transfer size 11.0 GB exceeds the 10.0 GB limit.' }), { status: 422 }) })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      act(() => { useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }]) })
      typeInto(host.querySelector('#cp-name') as HTMLInputElement, 'Bo')
      await act(async () => { (host.querySelector('.cp-submit') as HTMLButtonElement).click() })
      await flush()
      expect(host.querySelector('.cp-problem')!.textContent).toBe('Transfer size 11.0 GB exceeds the 10.0 GB limit.')
    } finally { cleanup() }
  })

  it('403 on the draft -> "This collection is closed." inline, form stays', async () => {
    stubFetch({ ...submitHandlers(), draft: () => new Response(JSON.stringify({ code: 'FORBIDDEN', status: 403 }), { status: 403 }) })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      act(() => { useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }]) })
      typeInto(host.querySelector('#cp-name') as HTMLInputElement, 'Bo')
      await act(async () => { (host.querySelector('.cp-submit') as HTMLButtonElement).click() })
      await flush()
      expect(host.querySelector('.cp-problem')!.textContent).toBe('This collection is closed.')
      expect(host.querySelector('h1')!.textContent).toBe('Client onboarding')
    } finally { cleanup() }
  })

  it('closed -> "This collection is closed.", no form, no file input (AC-028-3)', async () => {
    stubFetch({ abcd2345: () => new Response(JSON.stringify({ title: 'Client onboarding', description: 'Send your ID.', status: 'closed', graceEndsAt: '2026-12-08T23:59:59.999Z' }), { status: 200 }) })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      expect(host.querySelector('.due-banner-closed')!.textContent).toBe('This collection is closed.')
      expect(host.querySelector('form')).toBeNull()
      expect(host.querySelector('input[type=file]')).toBeNull()
      expect(host.querySelector('h1')!.textContent).toBe('Files for Client onboarding')
      expect(document.activeElement).toBe(host.querySelector('section.cp'))
    } finally { cleanup() }
  })

  it('full -> "This collection is full and takes no more files.", no form, no file input (D-37)', async () => {
    stubFetch({ abcd2345: () => new Response(JSON.stringify({ title: 'Client onboarding', description: 'Send your ID.', status: 'open', full: true }), { status: 200 }) })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      expect(host.querySelector('.due-banner-closed')!.textContent).toBe('This collection is full and takes no more files.')
      expect(host.querySelector('form')).toBeNull()
      expect(host.querySelector('input[type=file]')).toBeNull()
    } finally { cleanup() }
  })

  it('closed and full -> the closed line wins (D-37)', async () => {
    stubFetch({ abcd2345: () => new Response(JSON.stringify({ title: 'Client onboarding', description: null, status: 'closed', full: true }), { status: 200 }) })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      expect(host.querySelector('.due-banner-closed')!.textContent).toBe('This collection is closed.')
    } finally { cleanup() }
  })

  it('409 COLLECTION_FULL on the draft -> the page swaps to the full view (D-37)', async () => {
    stubFetch({ ...submitHandlers(), draft: () => new Response(JSON.stringify({ code: 'COLLECTION_FULL', status: 409 }), { status: 409 }) })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      act(() => { useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }]) })
      typeInto(host.querySelector('#cp-name') as HTMLInputElement, 'Bo')
      await act(async () => { (host.querySelector('.cp-submit') as HTMLButtonElement).click() })
      await flush()
      expect(host.querySelector('.due-banner-closed')!.textContent).toBe('This collection is full and takes no more files.')
      expect(host.querySelector('form')).toBeNull()
    } finally { cleanup() }
  })

  it('507 STORAGE_QUOTA_EXCEEDED on finalize -> storage line, form stays (D-37)', async () => {
    stubFetch({ ...submitHandlers(), finalize: () => new Response(JSON.stringify({ code: 'STORAGE_QUOTA_EXCEEDED', status: 507 }), { status: 507 }) })
    fakeUploadDone()
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      act(() => { useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }]) })
      typeInto(host.querySelector('#cp-name') as HTMLInputElement, 'Bo')
      await act(async () => { (host.querySelector('.cp-submit') as HTMLButtonElement).click() })
      await flush()
      expect(host.querySelector('.cp-problem')!.textContent).toBe("This collection can't take more files right now. Let the person who asked for them know.")
      expect(host.querySelector('form')).not.toBeNull()
    } finally { cleanup() }
  })

  it('500 on finalize -> generic retry line', async () => {
    stubFetch({ ...submitHandlers(), finalize: () => new Response(JSON.stringify({ code: 'INTERNAL', status: 500 }), { status: 500 }) })
    fakeUploadDone()
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      act(() => { useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }]) })
      typeInto(host.querySelector('#cp-name') as HTMLInputElement, 'Bo')
      await act(async () => { (host.querySelector('.cp-submit') as HTMLButtonElement).click() })
      await flush()
      expect(host.querySelector('.cp-problem')!.textContent).toBe('Something went wrong. Try again.')
    } finally { cleanup() }
  })
})

// ---- US-026-02 (F-COL-002): required contributor fields ----

const withSetup = (setup: Partial<FieldSetup>): Handler => () =>
  new Response(JSON.stringify({ title: 'Client onboarding', description: null, limits: LIMITS, ...setup }), { status: 200 })

async function openForm(): Promise<{ host: HTMLElement; cleanup: () => void }> {
  const view = render('abcd2345')
  await flush()
  act(() => { useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }]) })
  return view
}

const clickSend = async (host: HTMLElement): Promise<void> => {
  await act(async () => { (host.querySelector('.cp-submit') as HTMLButtonElement).click() })
  await flush()
}

describe('CollectPage required fields (US-026-02)', () => {
  it('email required + invalid address -> inline error, aria wiring, no draft request', async () => {
    const { urls } = stubFetch({ ...submitHandlers(), abcd2345: withSetup({ requireEmail: true }) })
    fakeUploadDone()
    const { host, cleanup } = await openForm()
    try {
      typeInto(host.querySelector('#cp-name') as HTMLInputElement, 'Bo')
      typeInto(host.querySelector('#cp-email') as HTMLInputElement, 'not-an-email')
      await clickSend(host)
      const error = host.querySelector('#cp-email-error')!
      expect(error.textContent).toBe('Enter a full address, like name@example.com.')
      const input = host.querySelector('#cp-email') as HTMLInputElement
      expect(input.getAttribute('aria-invalid')).toBe('true')
      expect(input.getAttribute('aria-describedby')).toBe('cp-email-error')
      expect(document.activeElement).toBe(input)
      expect(urls).toHaveLength(1) // only the GET of the collection
    } finally { cleanup() }
  })

  it('name required + blank -> "Enter your name.", no draft', async () => {
    const { urls } = stubFetch(submitHandlers())
    fakeUploadDone()
    const { host, cleanup } = await openForm()
    try {
      await clickSend(host)
      expect(host.querySelector('#cp-name-error')!.textContent).toBe('Enter your name.')
      expect((host.querySelector('#cp-name') as HTMLInputElement).getAttribute('aria-invalid')).toBe('true')
      expect(urls).toHaveLength(1)
    } finally { cleanup() }
  })

  it('email required + blank -> "Enter your email."', async () => {
    stubFetch({ ...submitHandlers(), abcd2345: withSetup({ requireEmail: true }) })
    fakeUploadDone()
    const { host, cleanup } = await openForm()
    try {
      typeInto(host.querySelector('#cp-name') as HTMLInputElement, 'Bo')
      await clickSend(host)
      expect(host.querySelector('#cp-email-error')!.textContent).toBe('Enter your email.')
    } finally { cleanup() }
  })

  it('typing into the field clears its error', async () => {
    stubFetch(submitHandlers())
    fakeUploadDone()
    const { host, cleanup } = await openForm()
    try {
      await clickSend(host)
      expect(host.querySelector('#cp-name-error')).not.toBeNull()
      typeInto(host.querySelector('#cp-name') as HTMLInputElement, 'B')
      expect(host.querySelector('#cp-name-error')).toBeNull()
      expect((host.querySelector('#cp-name') as HTMLInputElement).getAttribute('aria-invalid')).toBeNull()
    } finally { cleanup() }
  })

  it('a wrongly typed email shows its error on blur', async () => {
    stubFetch(submitHandlers())
    const { host, cleanup } = await openForm()
    try {
      const input = host.querySelector('#cp-email') as HTMLInputElement
      typeInto(input, 'bo@')
      act(() => { input.dispatchEvent(new FocusEvent('focusout', { bubbles: true })) })
      expect(host.querySelector('#cp-email-error')!.textContent).toBe('Enter a full address, like name@example.com.')
    } finally { cleanup() }
  })

  it('name + valid email -> the finalize body carries both, the email lower-cased (AC 1, client half)', async () => {
    const { inits } = stubFetch({ ...submitHandlers(), abcd2345: withSetup({ requireEmail: true }) })
    fakeUploadDone()
    const { host, cleanup } = await openForm()
    try {
      typeInto(host.querySelector('#cp-name') as HTMLInputElement, 'Bo')
      typeInto(host.querySelector('#cp-email') as HTMLInputElement, 'Bo@Example.com')
      await clickSend(host)
      const finalize = inits.map((i) => i?.body).filter((b): b is string => typeof b === 'string').map((b) => JSON.parse(b) as Record<string, unknown>).find((b) => 'senderName' in b)!
      expect(finalize.senderName).toBe('Bo')
      expect(finalize.senderEmail).toBe('bo@example.com')
      expect(host.querySelector('h1')!.textContent).toBe('Your files are in.')
    } finally { cleanup() }
  })

  it('email optional + empty -> submitted (AC 2, client half)', async () => {
    stubFetch(submitHandlers())
    fakeUploadDone()
    const { host, cleanup } = await openForm()
    try {
      typeInto(host.querySelector('#cp-name') as HTMLInputElement, 'Bo')
      await clickSend(host)
      expect(host.querySelector('h1')!.textContent).toBe('Your files are in.')
    } finally { cleanup() }
  })

  it('a finalize 400 on senderEmail shows the server text under the email field', async () => {
    stubFetch({
      ...submitHandlers(),
      finalize: () => new Response(JSON.stringify({ code: 'VALIDATION', status: 400, errors: [{ field: 'senderEmail', message: 'Enter a valid email address.' }] }), { status: 400 }),
    })
    fakeUploadDone()
    const { host, cleanup } = await openForm()
    try {
      typeInto(host.querySelector('#cp-name') as HTMLInputElement, 'Bo')
      typeInto(host.querySelector('#cp-email') as HTMLInputElement, 'bo@example.com')
      await clickSend(host)
      expect(host.querySelector('#cp-email-error')!.textContent).toBe('Enter a valid email address.')
      expect(host.querySelector('h1')!.textContent).not.toBe('Your files are in.')
    } finally { cleanup() }
  })
})

// ---- US-026-03 (F-COL-002): submit again ----

const draftOf = (id: string): Handler => () =>
  new Response(JSON.stringify({ draftId: id, expiresInSec: 7200, files: [{ fileId: 'a'.repeat(32), uploadUrl: 'https://stub.blob.local/x' }] }), { status: 201 })

const clickSendAnother = async (host: HTMLElement): Promise<void> => {
  const another = Array.from(host.querySelectorAll('button')).find((b) => b.textContent === 'Send something else')!
  await act(async () => { another.click() })
}

describe('CollectPage repeat submissions (US-026-03)', () => {
  it('a second submission mints a new draft and finalizes it with its own idempotency key (AC)', async () => {
    const first = 'd'.repeat(32)
    const second = 'f'.repeat(32)
    const { urls, inits } = stubFetch({ ...submitHandlers(), draft: [draftOf(first), draftOf(second)] })
    fakeUploadDone()
    const { host, cleanup } = await openForm()
    try {
      typeInto(host.querySelector('#cp-name') as HTMLInputElement, 'Bo')
      await clickSend(host)
      expect(host.querySelector('h1')!.textContent).toBe('Your files are in.')

      await clickSendAnother(host)
      act(() => { useUploadEngine.getState().addFiles([{ name: 'b.txt', size: 3 }]) })
      await clickSend(host)
      expect(host.querySelector('h1')!.textContent).toBe('Your files are in.')

      expect(urls.filter((u) => u.endsWith('/submissions/draft'))).toHaveLength(2)
      const finalizeIdx = urls.map((u, i) => (u.endsWith('/finalize') ? i : -1)).filter((i) => i >= 0)
      expect(finalizeIdx).toHaveLength(2)
      expect(urls[finalizeIdx[0]!]).toContain(`/draft/${first}/finalize`)
      expect(urls[finalizeIdx[1]!]).toContain(`/draft/${second}/finalize`)
      const key = (i: number): string => (inits[i]!.headers as Record<string, string>)['Idempotency-Key']!
      expect(key(finalizeIdx[0]!)).toBe(`submission-${first}`)
      expect(key(finalizeIdx[1]!)).toBe(`submission-${second}`)
      const body = JSON.parse(inits[finalizeIdx[1]!]!.body as string) as { senderName: string; files: unknown[] }
      expect(body.senderName).toBe('Bo')
      expect(body.files).toHaveLength(1)
    } finally { cleanup() }
  })

  it('after Send something else the upload store is empty and inline errors are gone', async () => {
    stubFetch({ ...submitHandlers(), abcd2345: withSetup({ requireEmail: true }) })
    fakeUploadDone()
    const { host, cleanup } = await openForm()
    try {
      typeInto(host.querySelector('#cp-name') as HTMLInputElement, 'Bo')
      typeInto(host.querySelector('#cp-email') as HTMLInputElement, 'bo@example.com')
      await clickSend(host)
      await clickSendAnother(host)
      expect(useUploadEngine.getState().files).toHaveLength(0)
      expect(host.querySelector('#cp-email-error')).toBeNull()
      expect(host.querySelector('.cp-problem')).toBeNull()
      expect((host.querySelector('#cp-email') as HTMLInputElement).value).toBe('bo@example.com')
    } finally { cleanup() }
  })

  it('?resubmit pre-title shows on the first form only, not after Send something else (US-029-03)', async () => {
    stubFetch(submitHandlers())
    fakeUploadDone()
    const { host, cleanup } = render('abcd2345', true)
    try {
      await flush()
      expect(host.querySelector('.cp-pretitle')).not.toBeNull()
      act(() => { useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }]) })
      typeInto(host.querySelector('#cp-name') as HTMLInputElement, 'Bo')
      await clickSend(host)
      await clickSendAnother(host)
      expect(host.querySelector('#cp-name')).not.toBeNull()
      expect(host.querySelector('.cp-pretitle')).toBeNull()
    } finally { cleanup() }
  })

  it('confirmation buttons: Send something else secondary, Done ghost (not primary)', async () => {
    stubFetch(submitHandlers())
    fakeUploadDone()
    const { host, cleanup } = await openForm()
    try {
      typeInto(host.querySelector('#cp-name') as HTMLInputElement, 'Bo')
      await clickSend(host)
      const buttons = Array.from(host.querySelectorAll('button'))
      const done = buttons.find((b) => b.textContent === 'Done')!
      const another = buttons.find((b) => b.textContent === 'Send something else')!
      expect(done.classList.contains('btn-quiet')).toBe(true)
      expect(done.classList.contains('btn-primary')).toBe(false)
      expect(another.classList.contains('btn-secondary')).toBe(true)
      expect(another.classList.contains('btn-primary')).toBe(false)
    } finally { cleanup() }
  })
})

// ---- CHORE-folder-drop: Send waits for a running folder walk ----

describe('CollectPage folder walk gate (CHORE-folder-drop)', () => {
  it('Send is disabled while a folder walk runs and enabled again when it ends', async () => {
    stubFetch({ ...submitHandlers(), abcd2345: withSetup({ requireName: false, requireFiles: false }) })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      const send = host.querySelector('.cp-submit') as HTMLButtonElement
      expect(send.disabled).toBe(false)
      act(() => { useFolderDrop.setState({ reading: 1 }) })
      expect(send.disabled).toBe(true)
      act(() => { useFolderDrop.setState({ reading: 0 }) })
      expect(send.disabled).toBe(false)
    } finally { cleanup() }
  })

  it('a submit during a walk sends no draft request and shows no confirmation', async () => {
    const { urls } = stubFetch({ ...submitHandlers(), abcd2345: withSetup({ requireName: false, requireFiles: false }) })
    fakeUploadDone()
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      act(() => { useFolderDrop.setState({ reading: 1 }) })
      await act(async () => { host.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })) })
      await flush()
      expect(urls).toHaveLength(1) // only the GET of the collection
      expect(host.querySelector('h1')!.textContent).toBe('Client onboarding')
    } finally { cleanup() }
  })
})

// ---- CHORE-folder-drop review round 1: the real DropZone on the page drives the real Send ----

interface DropEntryLike {
  name: string
  isDirectory: boolean
  file?(ok: (file: File) => void, fail: (error: unknown) => void): void
  createReader?(): { readEntries(ok: (entries: DropEntryLike[]) => void, fail: (error: unknown) => void): void }
}

/** A held callback: the walk waits on `wait` until the test calls `release`. */
function gate(): { wait: Promise<void>; release: () => void } {
  let release = (): void => {}
  const wait = new Promise<void>((resolve) => { release = resolve })
  return { wait, release }
}

const later = (fn: () => void): void => queueMicrotask(fn)

function leaf(name: string, held?: { wait: Promise<void> }): DropEntryLike {
  return {
    name,
    isDirectory: false,
    file(ok) {
      const reply = (): void => later(() => ok(new File(['x'], name)))
      if (held) void held.wait.then(reply)
      else reply()
    },
  }
}

/** A folder; `held` delays its first readEntries reply. */
function folder(name: string, children: DropEntryLike[], held?: { wait: Promise<void> }): DropEntryLike {
  return {
    name,
    isDirectory: true,
    createReader() {
      let call = 0
      return {
        readEntries(ok) {
          const first = call++ === 0
          const reply = (): void => later(() => ok(first ? children : []))
          if (held && first) void held.wait.then(reply)
          else reply()
        },
      }
    },
  }
}

function dropFolder(entry: DropEntryLike): void {
  const event = new Event('drop', { bubbles: true, cancelable: true })
  const items = [{ kind: 'file', getAsFile: () => new File([], entry.name), webkitGetAsEntry: () => entry }]
  Object.defineProperty(event, 'dataTransfer', { value: { types: ['Files'], files: [new File([], entry.name)], dropEffect: 'none', items } })
  act(() => { document.body.dispatchEvent(event) })
}

async function settle(): Promise<void> {
  await act(async () => { await new Promise<void>((resolve) => setTimeout(resolve, 0)) })
}

describe('CollectPage: the real DropZone gates the real Send (CHORE-folder-drop)', () => {
  const optionalFiles = (): Record<string, Handler> => ({ ...submitHandlers(), abcd2345: withSetup({ requireName: false, requireFiles: false }) })
  const send = (host: HTMLElement): HTMLButtonElement => host.querySelector('.cp-submit') as HTMLButtonElement
  const rowCount = (): number => useUploadEngine.getState().files.length
  const submit = async (host: HTMLElement): Promise<void> => {
    await act(async () => { host.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })) })
    await flush()
  }

  it('a held walk disables Send and a submit sends no draft; its end shows the row and enables Send', async () => {
    const { urls } = stubFetch(optionalFiles())
    fakeUploadDone()
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      expect(send(host).disabled).toBe(false)
      const held = gate()
      dropFolder(folder('d', [leaf('inner.txt')], held))
      expect(send(host).disabled).toBe(true)
      await submit(host)
      expect(urls).toHaveLength(1) // only the GET of the collection
      held.release()
      await settle()
      expect(host.querySelectorAll('.sl-row')).toHaveLength(1)
      expect(host.querySelector('.sl-name')!.textContent).toBe('inner.txt')
      expect(send(host).disabled).toBe(false)
      expect(useFolderDrop.getState().reading).toBe(0)
    } finally { cleanup() }
  })

  it('two overlapping walks: Send stays disabled until the last one ends', async () => {
    stubFetch(optionalFiles())
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      const first = gate()
      const second = gate()
      dropFolder(folder('one', [leaf('1.txt')], first))
      dropFolder(folder('two', [leaf('2.txt')], second))
      first.release()
      await settle()
      expect(rowCount()).toBe(1)
      expect(send(host).disabled).toBe(true)
      second.release()
      await settle()
      expect(rowCount()).toBe(2)
      expect(send(host).disabled).toBe(false)
    } finally { cleanup() }
  })

  it('unmounting the page mid-walk frees Send after a remount; the old walk adds nothing and never goes below zero', async () => {
    stubFetch(optionalFiles())
    const first = render('abcd2345')
    await flush()
    const held = gate()
    dropFolder(folder('d', [leaf('inner.txt')], held))
    first.cleanup()
    const again = render('abcd2345')
    try {
      await flush()
      expect(send(again.host).disabled).toBe(false)
      held.release()
      await settle()
      expect(rowCount()).toBe(0)
      expect(send(again.host).disabled).toBe(false)
      expect(useFolderDrop.getState().reading).toBe(0)
    } finally { again.cleanup() }
  })

  it('a file read finishing after the unmount stages nothing and leaves reading at zero', async () => {
    stubFetch(optionalFiles())
    const first = render('abcd2345')
    await flush()
    const held = gate()
    dropFolder(folder('d', [leaf('inner.txt', held)])) // the folder is fully listed; only the last file() is pending
    await settle()
    expect(useFolderDrop.getState().reading).toBe(1)
    first.cleanup()
    held.release()
    await settle()
    expect(rowCount()).toBe(0)
    expect(useFolderDrop.getState().reading).toBe(0)
  })

  it('a submit while a walk runs is refused by the handler itself, with the button still enabled in the DOM', async () => {
    const { urls } = stubFetch(optionalFiles())
    fakeUploadDone()
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      act(() => {
        useFolderDrop.setState({ reading: 1 })
        expect(send(host).disabled).toBe(false)
        host.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }))
      })
      await flush()
      expect(urls).toHaveLength(1)
    } finally { cleanup() }
  })
})

// ---- CHORE-collection-resend: what a contributor can do on the page while a Send runs ----

describe('CollectPage while sending (CHORE-collection-resend)', () => {
  const add = (...names: string[]): void => { act(() => { useUploadEngine.getState().addFiles(names.map((name) => ({ name, size: 3 }))) }) }
  const send = async (host: HTMLElement): Promise<void> => {
    await act(async () => { (host.querySelector('.cp-submit') as HTMLButtonElement).click() })
    await flush()
  }

  /** Answers the page read and the drafts; the first draft waits for `hold`. */
  function serve(hold?: Promise<void>): { finalized: string[][] } {
    let drafts = 0
    const finalized: string[][] = []
    vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
      const url = String(input)
      const names = typeof init?.body === 'string' ? (JSON.parse(init.body) as { files: Array<{ name: string }> }).files.map((f) => f.name) : []
      if (url.endsWith('/finalize')) {
        finalized.push(names)
        return new Response(JSON.stringify({ collectorName: 'Ana' }), { status: 201 })
      }
      if (!url.endsWith('/draft')) return withSetup({ requireName: false, requireFiles: false })()
      const n = drafts += 1
      if (n === 1) await hold
      return new Response(JSON.stringify({ draftId: `d${n}`, expiresInSec: 7200, files: names.map((name) => ({ fileId: `d${n}-${name}`, uploadUrl: 'https://stub.blob.local/x' })) }), { status: 201 })
    })
    return { finalized }
  }

  function gate(): { wait: Promise<void>; open: () => void } {
    let open = (): void => {}
    const wait = new Promise<void>((r) => { open = r })
    return { wait, open }
  }

  it('leaving during the draft request and coming back: the file staged on the new page is not sent until its own Send', async () => {
    const held = gate()
    const { finalized } = serve(held.wait)
    fakeUploadDone()
    const first = render('abcd2345')
    await flush()
    add('old.txt')
    await send(first.host)
    first.cleanup()
    const again = render('abcd2345')
    try {
      await flush()
      add('new.txt')
      held.open()
      await flush()
      await flush()
      expect(finalized).toEqual([])
      expect(useUploadEngine.getState().files[0].status).toBe('queued')
      await send(again.host)
      expect(finalized).toEqual([['new.txt']])
      expect(again.host.textContent).toContain('Your files are in.')
    } finally { again.cleanup() }
  })

  it('a row removed with its ✕ during the upload is not sent', async () => {
    const { finalized } = serve()
    const held = gate()
    useUploadEngine.setState({
      start: async () => {
        await held.wait
        useUploadEngine.setState((s) => ({ files: s.files.map((f) => ({ ...f, status: 'done' as const })) }))
      },
    })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      add('a.txt', 'b.txt')
      await send(host)
      act(() => { (host.querySelector('[aria-label="Remove a.txt"]') as HTMLButtonElement).click() })
      held.open()
      await flush()
      await flush()
      expect(finalized).toEqual([['b.txt']])
    } finally { cleanup() }
  })

  it('every row removed with its ✕ during the upload: the form stays, nothing is submitted', async () => {
    const { finalized } = serve()
    const held = gate()
    useUploadEngine.setState({ start: () => held.wait })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      add('a.txt')
      await send(host)
      act(() => { (host.querySelector('[aria-label="Remove a.txt"]') as HTMLButtonElement).click() })
      held.open()
      await flush()
      await flush()
      expect(finalized).toEqual([])
      expect((host.querySelector('.cp-submit') as HTMLButtonElement).disabled).toBe(false)
    } finally { cleanup() }
  })

  it('two submits in one tick create one entry', async () => {
    const { finalized } = serve()
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      const form = host.querySelector('form')!
      act(() => { for (let i = 0; i < 2; i += 1) form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })) })
      await flush()
      await flush()
      expect(finalized).toEqual([[]])
      expect(host.textContent).toContain('Your submission is in.')
    } finally { cleanup() }
  })
})

describe('CollectPage upload rows (T-064-01-01)', () => {
  it('a staged file shows the type badge and a visible Remove; an uploading row has no Remove', async () => {
    stubFetch({ abcd2345: ok('Docs', null) })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      act(() => { useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }]) })
      expect(host.querySelector('.sl-icon')?.textContent).toBe('TXT')
      const remove = host.querySelector('.sl-remove') as HTMLButtonElement
      expect(remove.textContent).toBe('Remove')
      expect(remove.getAttribute('aria-label')).toBe('Remove a.txt')
      act(() => { useUploadEngine.setState((s) => ({ files: s.files.map((f) => ({ ...f, status: 'uploading' as const })) })) })
      expect(host.querySelector('.sl-remove')).toBeNull()
    } finally { cleanup() }
  })
})

// ---- US-068-04 (F-UXR-009): contributor page redesign ----

describe('CollectPage redesign (US-068-04)', () => {
  const DUE = '2031-01-31T22:59:59.999Z'
  const GRACE = '2031-02-03T22:59:59.999Z'
  const reply = (extra: Record<string, unknown>): Handler => () =>
    new Response(JSON.stringify({ title: 'Client onboarding', description: 'Send the signed form.', limits: LIMITS, ...extra }), { status: 200 })
  const follows = (a: Element, b: Element): boolean => Boolean(a.compareDocumentPosition(b) & Node.DOCUMENT_POSITION_FOLLOWING)
  const frame = (): Promise<void> => new Promise((resolve) => { requestAnimationFrame(() => resolve()) })

  it('AC-068-4.1: request, due date, late line, drop zone, name, email and Send come in that order', async () => {
    stubFetch({ abcd2345: reply({ collectorName: 'Ana', status: 'open', dueAt: DUE, graceEndsAt: GRACE }) })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      const parts = ['.cp-asks', 'h1', '.cp-description', '.cp-due', '.cp-late', '.dz', '#cp-name', '#cp-email', '.cp-submit']
        .map((selector) => host.querySelector(selector)!)
      parts.forEach((part, i) => {
        expect(part, String(i)).not.toBeNull()
        if (i > 0) expect(follows(parts[i - 1], part), `${i}`).toBe(true)
      })
      expect(parts[0].textContent).toBe('Ana asks for files')
      expect(parts[1].textContent).toBe('Client onboarding')
      expect(parts[4].textContent).toBe(`Late files are accepted until ${formatDate(GRACE, { month: 'long' })}.`)
    } finally { cleanup() }
  })

  it('AC-068-4.1: past due keeps its banner, shows the due date once and no second late line; the drop zone stays active', async () => {
    stubFetch({ abcd2345: reply({ collectorName: 'Ana', status: 'pastDue', dueAt: DUE, graceEndsAt: GRACE }) })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      expect(host.querySelector('.cp-due')).not.toBeNull()
      expect(host.querySelector('.due-banner')!.textContent).toContain(formatDate(GRACE))
      expect(host.querySelector('.cp-late')).toBeNull()
      expect((host.querySelector('input[type=file]') as HTMLInputElement).disabled).toBe(false)
    } finally { cleanup() }
  })

  it.each([false, true].flatMap((n) => [false, true].flatMap((e) => [false, true].map((f) => [n, e, f] as const))))(
    'required modes name=%s email=%s files=%s are shown on the zone, labels and inputs',
    async (requireName, requireEmail, requireFiles) => {
      stubFetch({ abcd2345: reply({ requireName, requireEmail, requireFiles }) })
      const { host, cleanup } = render('abcd2345')
      try {
        await flush()
        const word = (required: boolean): string => (required ? 'Required' : 'Optional')
        expect(host.querySelector('.dz-note')!.textContent).toBe(word(requireFiles))
        expect(host.querySelector('label[for="cp-name"]')!.textContent).toContain(word(requireName))
        expect(host.querySelector('label[for="cp-email"]')!.textContent).toContain(word(requireEmail))
        const name = host.querySelector('#cp-name') as HTMLInputElement
        const email = host.querySelector('#cp-email') as HTMLInputElement
        expect([name.required, name.getAttribute('aria-required')]).toEqual([requireName, String(requireName)])
        expect([email.required, email.getAttribute('aria-required')]).toEqual([requireEmail, String(requireEmail)])
        expect((host.querySelector('.cp-submit') as HTMLButtonElement).disabled).toBe(requireFiles)
      } finally { cleanup() }
    },
  )

  it('the Send label counts the staged files', async () => {
    stubFetch({ abcd2345: reply({ requireFiles: false }) })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      const label = (): string => host.querySelector('.cp-submit')!.textContent ?? ''
      expect(label()).toBe('Send')
      act(() => { useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }]) })
      expect(label()).toBe('Send 1 file')
      act(() => { useUploadEngine.getState().addFiles([{ name: 'b.txt', size: 3 }]) })
      expect(label()).toBe('Send 2 files')
    } finally { cleanup() }
  })

  it.each([
    ['with a file and a name', true, 'Ana', 'Your files are in.', 'Your files were delivered to Ana.'],
    ['with a file and no name', true, null, 'Your files are in.', 'Your files were delivered.'],
    ['without a file and with a name', false, 'Ana', 'Your submission is in.', 'Your submission was delivered to Ana.'],
    ['without a file and no name', false, null, 'Your submission is in.', 'Your submission was delivered.'],
  ])('AC-068-4.2: %s -> the confirmation says delivered, never notified', async (_label, withFile, collectorName, title, text) => {
    stubFetch({
      abcd2345: reply({ requireName: false, requireFiles: false }),
      draft: () => new Response(JSON.stringify({ draftId: 'd'.repeat(32), expiresInSec: 7200, files: withFile ? [{ fileId: 'a'.repeat(32), uploadUrl: 'https://stub.blob.local/x' }] : [] }), { status: 201 }),
      finalize: () => new Response(JSON.stringify({ entryId: 'e', status: 'received', fileCount: withFile ? 1 : 0, sizeBytes: 0, collectorName }), { status: 201 }),
    })
    fakeUploadDone()
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      if (withFile) act(() => { useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }]) })
      await clickSend(host)
      const h1 = host.querySelector('h1')!
      expect(h1.textContent).toBe(title)
      expect(host.querySelector('.cp-confirm-text')!.textContent).toBe(text)
      expect(document.activeElement).toBe(h1)
      expect(host.textContent).not.toContain('notified')
    } finally { cleanup() }
  })

  it('AC-068-4.3: a closed collection says so and takes no files, whatever else the reply carries', async () => {
    stubFetch({ abcd2345: reply({ collectorName: 'Ana', status: 'closed', dueAt: DUE, graceEndsAt: GRACE }) })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      expect(host.querySelector('.due-banner-closed')!.textContent).toBe('This collection is closed.')
      expect(host.querySelector('form')).toBeNull()
      expect(host.querySelector('input[type=file]')).toBeNull()
      for (const selector of ['.cp-asks', '.cp-due', '.cp-late']) expect(host.querySelector(selector), selector).toBeNull()
    } finally { cleanup() }
  })

  it('EC-068-4.1: the email error shows on blur, not while typing, and goes with the next keystroke', async () => {
    stubFetch({ abcd2345: reply({}) })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      const input = host.querySelector('#cp-email') as HTMLInputElement
      typeInto(input, 'bo@')
      expect(host.querySelector('#cp-email-error')).toBeNull()
      act(() => { input.dispatchEvent(new FocusEvent('focusout', { bubbles: true })) })
      expect(host.querySelector('#cp-email-error')!.textContent).toBe('Enter a full address, like name@example.com.')
      expect(input.getAttribute('aria-invalid')).toBe('true')
      expect(input.getAttribute('aria-describedby')).toBe('cp-email-error')
      typeInto(input, 'bo@e')
      expect(host.querySelector('#cp-email-error')).toBeNull()
      expect(input.getAttribute('aria-invalid')).toBeNull()
    } finally { cleanup() }
  })

  it('EC-068-4.1: a blank required email shows no error on blur; it waits for Send', async () => {
    stubFetch({ abcd2345: reply({ requireEmail: true }) })
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      const input = host.querySelector('#cp-email') as HTMLInputElement
      act(() => { input.dispatchEvent(new FocusEvent('focusout', { bubbles: true })) })
      expect(host.querySelector('#cp-email-error')).toBeNull()
    } finally { cleanup() }
  })

  it('EC-068-4.2: no name and no due date still gives a full page and a submission', async () => {
    stubFetch({ ...submitHandlers(), abcd2345: reply({ requireName: false }) })
    fakeUploadDone()
    const { host, cleanup } = render('abcd2345')
    try {
      await flush()
      expect(host.querySelector('.cp-asks')!.textContent).toBe('You have been asked to send files')
      for (const selector of ['.cp-due', '.cp-late', '.due-banner']) expect(host.querySelector(selector), selector).toBeNull()
      act(() => { useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }]) })
      await clickSend(host)
      expect(host.querySelector('h1')!.textContent).toBe('Your files are in.')
    } finally { cleanup() }
  })

  describe('focus', () => {
    /** The finalize reply waits for `open`, then fails with a 500. */
    function holdFinalize(): { open: () => void } {
      let open = (): void => {}
      const held = new Promise<void>((resolve) => { open = resolve })
      vi.stubGlobal('fetch', async (input: RequestInfo | URL): Promise<Response> => {
        const url = String(input)
        if (url.endsWith('/finalize')) { await held; return new Response(JSON.stringify({ code: 'INTERNAL', status: 500 }), { status: 500 }) }
        if (url.endsWith('/draft')) return new Response(JSON.stringify({ draftId: 'd'.repeat(32), expiresInSec: 7200, files: [{ fileId: 'a'.repeat(32), uploadUrl: 'https://stub.blob.local/x' }] }), { status: 201 })
        return reply({ requireName: false })()
      })
      return { open }
    }

    /** Replaces the engine's retry: the row goes to uploading (Retry and Remove leave), and optionally fails again. */
    function stubRetry(failAgain = false): void {
      const setStatus = (id: string, status: 'uploading' | 'failed'): void => {
        useUploadEngine.setState((s) => ({ files: s.files.map((f) => (f.id === id ? { ...f, status } : f)) }))
      }
      act(() => {
        useUploadEngine.setState({
          retry: async (id: string) => {
            setStatus(id, 'uploading')
            if (failAgain) { await new Promise<void>((r) => { setTimeout(r, 40) }); setStatus(id, 'failed') }
          },
        })
      })
    }
    const failRows = (...names: string[]): void => {
      act(() => { useUploadEngine.setState((s) => ({ files: s.files.map((f) => (names.includes(f.name) ? { ...f, status: 'failed' as const } : f)) })) })
    }
    const setDone = (name: string): void => {
      act(() => { useUploadEngine.setState((s) => ({ files: s.files.map((f) => (f.name === name ? { ...f, status: 'done' as const } : f)) })) })
    }
    const clickRetry = (host: HTMLElement): void => {
      const retry = host.querySelector('.sl-retry') as HTMLButtonElement
      act(() => { retry.focus() })
      act(() => { retry.click() })
    }

    it('Retry on the only row hands focus to Send', async () => {
      stubFetch({ abcd2345: reply({}) })
      const { host, cleanup } = render('abcd2345')
      try {
        await flush()
        act(() => { useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }]) })
        failRows('a.txt')
        stubRetry()
        clickRetry(host)
        await act(async () => { await frame() })
        expect(host.querySelector('.sl-retry')).toBeNull()
        expect(host.querySelector('.sl-remove')).toBeNull() // EC-064-1.3
        expect(document.activeElement).toBe(host.querySelector('.cp-submit'))
      } finally { cleanup() }
    })

    it("Retry on one of several rows hands focus to the next row's Remove", async () => {
      stubFetch({ abcd2345: reply({}) })
      const { host, cleanup } = render('abcd2345')
      try {
        await flush()
        act(() => { useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }, { name: 'b.txt', size: 3 }]) })
        setDone('b.txt')
        failRows('a.txt')
        stubRetry()
        clickRetry(host)
        await act(async () => { await frame() })
        expect(document.activeElement).toBe(host.querySelectorAll('li.sl-row')[1].querySelector('.sl-remove'))
      } finally { cleanup() }
    })

    it('Retry on the last of several rows hands focus to Send', async () => {
      stubFetch({ abcd2345: reply({}) })
      const { host, cleanup } = render('abcd2345')
      try {
        await flush()
        act(() => { useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }, { name: 'b.txt', size: 3 }]) })
        setDone('a.txt')
        failRows('b.txt')
        stubRetry()
        clickRetry(host)
        await act(async () => { await frame() })
        expect(document.activeElement).toBe(host.querySelector('.cp-submit'))
      } finally { cleanup() }
    })

    it('Retry leaves focus alone when the contributor moved it', async () => {
      stubFetch({ abcd2345: reply({}) })
      const { host, cleanup } = render('abcd2345')
      try {
        await flush()
        act(() => { useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }]) })
        failRows('a.txt')
        stubRetry()
        clickRetry(host)
        const name = host.querySelector('#cp-name') as HTMLInputElement
        act(() => { name.focus() })
        await act(async () => { await frame() })
        expect(document.activeElement).toBe(name)
      } finally { cleanup() }
    })

    it('a Retry that fails again keeps focus on the page', async () => {
      stubFetch({ abcd2345: reply({}) })
      const { host, cleanup } = render('abcd2345')
      try {
        await flush()
        act(() => { useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }]) })
        failRows('a.txt')
        stubRetry(true)
        clickRetry(host)
        await act(async () => { await frame() }) // the frame comes first: the row is still uploading, focus goes to Send
        expect(document.activeElement).toBe(host.querySelector('.cp-submit'))
        await act(async () => { await new Promise<void>((r) => { setTimeout(r, 80) }) }) // then the row fails again with a new Retry
        expect(host.querySelector('.sl-retry')).not.toBeNull()
        expect(document.activeElement).toBe(host.querySelector('.cp-submit'))
        expect(document.activeElement).not.toBe(document.body)
      } finally { cleanup() }
    })

    it('a Retry that fails again before the next frame hands focus to that row\'s Remove', async () => {
      stubFetch({ abcd2345: reply({}) })
      const { host, cleanup } = render('abcd2345')
      try {
        await flush()
        act(() => { useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }]) })
        failRows('a.txt')
        act(() => {
          useUploadEngine.setState({
            retry: async () => { /* the row stays failed: the Retry node is replaced, focus falls to body */ },
          })
        })
        const oldRetry = host.querySelector('.sl-retry') as HTMLButtonElement
        act(() => { oldRetry.focus() })
        act(() => { oldRetry.click() })
        // The row goes uploading (the old Retry node leaves, focus falls to body) and fails again before the frame (a new Retry node).
        act(() => { useUploadEngine.setState((s) => ({ files: s.files.map((f) => ({ ...f, status: 'uploading' as const })) })) })
        act(() => { useUploadEngine.setState((s) => ({ files: s.files.map((f) => ({ ...f, status: 'failed' as const })) })) })
        expect(oldRetry.isConnected).toBe(false)
        expect(document.activeElement).toBe(document.body)
        await act(async () => { await frame() })
        const row = host.querySelector('li.sl-row') as HTMLElement
        expect(row.querySelector('.sl-retry')).not.toBeNull()
        expect(document.activeElement).toBe(row.querySelector('.sl-remove'))
        expect(document.activeElement).not.toBe(document.body)
      } finally { cleanup() }
    })

    it('a Send that did not finish gives focus back to Send when it fell to the page', async () => {
      const { open } = holdFinalize()
      fakeUploadDone()
      const { host, cleanup } = render('abcd2345')
      try {
        await flush()
        act(() => { useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }]) })
        await clickSend(host)
        expect((host.querySelector('.cp-submit') as HTMLButtonElement).disabled).toBe(true)
        ;(document.activeElement as HTMLElement | null)?.blur() // a browser does this to a button that becomes disabled; jsdom does not
        open()
        await flush()
        expect(host.querySelector('.cp-problem')).not.toBeNull()
        expect(document.activeElement).toBe(host.querySelector('.cp-submit'))
      } finally { cleanup() }
    })

    it('a Send that did not finish leaves focus alone when the contributor moved on', async () => {
      const { open } = holdFinalize()
      fakeUploadDone()
      const { host, cleanup } = render('abcd2345')
      try {
        await flush()
        act(() => { useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }]) })
        await clickSend(host)
        const name = host.querySelector('#cp-name') as HTMLInputElement
        act(() => { name.focus() })
        open()
        await flush()
        expect(document.activeElement).toBe(name)
      } finally { cleanup() }
    })

    it('removing the only row while files are required focuses Choose files', async () => {
      stubFetch({ abcd2345: reply({}) })
      const { host, cleanup } = render('abcd2345')
      try {
        await flush()
        act(() => { useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }]) })
        act(() => { (host.querySelector('.sl-remove') as HTMLButtonElement).click() })
        await act(async () => { await frame() })
        expect(document.activeElement).toBe(host.querySelector('.dz-button'))
      } finally { cleanup() }
    })

    it('removing the last of two rows focuses Send', async () => {
      stubFetch({ abcd2345: reply({}) })
      const { host, cleanup } = render('abcd2345')
      try {
        await flush()
        act(() => { useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }, { name: 'b.txt', size: 3 }]) })
        const removes = host.querySelectorAll('.sl-remove')
        act(() => { (removes[removes.length - 1] as HTMLButtonElement).click() })
        await act(async () => { await frame() })
        expect(document.activeElement).toBe(host.querySelector('.cp-submit'))
      } finally { cleanup() }
    })
  })
})
