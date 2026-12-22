// @vitest-environment jsdom
import { act, createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { afterEach, describe, expect, it, vi } from 'vitest'

import { useUploadEngine } from '../../core/upload/UploadEngine'
import AlbumDetailPage from './AlbumDetailPage'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const json = (status: number, body: unknown): Response => new Response(JSON.stringify(body), { status })
const album = (over: Record<string, unknown> = {}): Response =>
  json(200, { id: 'al1', linkId: 'abcd2345', title: 'Summer', status: 'active', itemCount: 2, sizeBytes: 2048, maxSizeBytes: null, limits: { maxTransferSize: 100, maxSingleFile: 100 }, ...over })

async function render(): Promise<{ host: HTMLElement; cleanup: () => void }> {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  await act(async () => { root.render(createElement(AlbumDetailPage, { id: 'al1' })) })
  return { host, cleanup: () => { act(() => root.unmount()); host.remove() } }
}

async function invite(host: HTMLElement, address: string): Promise<void> {
  const input = host.querySelector('#al-email') as HTMLInputElement
  const set = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!
  act(() => { set.call(input, address); input.dispatchEvent(new Event('input', { bubbles: true })) })
  await act(async () => { (host.querySelector('.al-invite button[type="submit"]') as HTMLButtonElement).click() })
}

afterEach(() => { vi.unstubAllGlobals() })

describe('AlbumDetailPage (US-036-01)', () => {
  it('shows title, status, counts, the invite form and the owner uploader (AC-036-2)', async () => {
    vi.stubGlobal('fetch', async () => album())
    const { host, cleanup } = await render()
    expect(host.querySelector('h1')!.textContent).toBe('Summer')
    expect(host.querySelector('.al-summary')!.textContent).toContain('2 items · 2.00 KB')
    expect(host.querySelector('.al-summary')!.textContent).toContain('Active')
    expect(host.textContent).toContain('Sending a new link turns off the earlier one.')
    expect(host.querySelector('button.cp-submit')).not.toBeNull()
    cleanup()
  })

  it('an album without items says No photos yet above the uploader (US-036-02, AC2)', async () => {
    vi.stubGlobal('fetch', async () => album({ itemCount: 0, sizeBytes: 0 }))
    const { host, cleanup } = await render()
    expect(host.querySelector('.al-empty')!.textContent).toBe('No photos yet.')
    expect(host.querySelector('button.cp-submit')).not.toBeNull()
    cleanup()
  })

  it('an album with items has no empty text', async () => {
    vi.stubGlobal('fetch', async () => album())
    const { host, cleanup } = await render()
    expect(host.querySelector('.al-empty')).toBeNull()
    cleanup()
  })

  it('an invite names the address (AC-036-5)', async () => {
    vi.stubGlobal('fetch', async (_: unknown, init?: RequestInit) => (init?.method === 'POST' ? json(201, { id: 't1', expiresAt: '2027-01-01T00:00:00Z' }) : album()))
    const { host, cleanup } = await render()
    await invite(host, ' bo@example.com ')
    expect(host.querySelector('.al-invite .al-added')!.textContent).toBe('We sent a link to bo@example.com.')
    expect((host.querySelector('#al-email') as HTMLInputElement).value).toBe('')
    cleanup()
  })

  it('an invalid address shows the inline error', async () => {
    vi.stubGlobal('fetch', async (_: unknown, init?: RequestInit) => (init?.method === 'POST' ? json(400, { code: 'VALIDATION' }) : album()))
    const { host, cleanup } = await render()
    await invite(host, 'nope')
    expect(host.querySelector('#al-email-error')!.textContent).toBe('Enter a full address, e.g. name@example.com.')
    cleanup()
  })

  it('closed: no invite form, the owner can still upload', async () => {
    vi.stubGlobal('fetch', async () => album({ status: 'closed' }))
    const { host, cleanup } = await render()
    expect(host.querySelector('#al-email')).toBeNull()
    expect(host.querySelector('button.cp-submit')).not.toBeNull()
    cleanup()
  })

  it('the owner pre-check refuses a selection over the album cap before any request (AC-034-4)', async () => {
    vi.stubGlobal('fetch', async () => album({ maxSizeBytes: 2049 }))
    const { host, cleanup } = await render()
    act(() => { useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 2, file: new File(['a'], 'a.txt') }]) })
    expect(host.querySelector('.sl-limit-msg')!.textContent).toContain('can hold at most')
    expect((host.querySelector('button.cp-submit') as HTMLButtonElement).disabled).toBe(true)
    useUploadEngine.getState().reset()
    cleanup()
  })

  it('an unknown album is the not-found screen', async () => {
    vi.stubGlobal('fetch', async () => json(404, {}))
    const { host, cleanup } = await render()
    expect(host.textContent).toContain('Oops — this page moved.')
    cleanup()
  })
})
