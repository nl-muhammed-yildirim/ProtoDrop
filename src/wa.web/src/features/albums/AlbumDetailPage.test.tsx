// @vitest-environment jsdom
import { act, createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { afterEach, describe, expect, it, vi } from 'vitest'

import { useUploadEngine } from '../../core/upload/UploadEngine'
import AlbumDetailPage from './AlbumDetailPage'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const json = (status: number, body: unknown): Response => new Response(JSON.stringify(body), { status })
const album = (over: Record<string, unknown> = {}): Response =>
  json(200, { id: 'al1', linkId: 'abcd2345', title: 'Summer', status: 'active', itemCount: 2, sizeBytes: 2048, maxSizeBytes: null, limits: { maxTransferSize: 100, maxSingleFile: 100, maxEmails: 20 }, ...over })

const gridPage = (): Response => json(200, {
  items: [
    { id: 'a', name: 'a.png', contentType: 'image/png', sizeBytes: 1, isCover: true, thumbUrl: 'https://blob.example/a' },
    { id: 'b', name: 'b.png', contentType: 'image/png', sizeBytes: 1, isCover: false, thumbUrl: 'https://blob.example/b' },
  ],
  nextCursor: null,
})

/** Routes the owner's items request to a fixed page; every other request goes to the test's own stub (T-036-02-02). */
function routeGrid(): void {
  const inner = globalThis.fetch
  vi.stubGlobal('fetch', (url: unknown, init?: RequestInit) => (String(url).includes('/albums/al1/items') ? Promise.resolve(gridPage()) : inner(url as RequestInfo, init)))
}

async function render(): Promise<{ host: HTMLElement; cleanup: () => void }> {
  routeGrid()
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

  it('an album with items shows the grid without a password, the cover first with its chip (T-036-02-02, AC1)', async () => {
    vi.stubGlobal('fetch', async () => album())
    const { host, cleanup } = await render()
    await vi.waitFor(() => expect(host.querySelectorAll('.al-grid li')).toHaveLength(2))
    expect(host.querySelector('.al-grid li:first-child .al-cover-chip')).not.toBeNull()
    expect(host.querySelector('input[type="password"]')).toBeNull()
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

  it('the Share section shows for an active album and also for a closed one (US-035-01, EC-035-2)', async () => {
    for (const status of ['active', 'closed']) {
      vi.stubGlobal('fetch', async () => album({ status }))
      const { host, cleanup } = await render()
      expect(host.querySelector('#al-share-title')!.textContent).toBe('Share')
      expect(host.querySelector('#al-share-emails')).not.toBeNull()
      cleanup()
    }
  })

  it('an unknown album is the not-found screen', async () => {
    vi.stubGlobal('fetch', async () => json(404, {}))
    const { host, cleanup } = await render()
    expect(host.textContent).toContain('Oops — this page moved.')
    cleanup()
  })
})

describe('AlbumDetailPage close / re-open (US-036-04)', () => {
  /** A fetch stub: GET reads the album; PATCH is answered by `patch` and recorded. */
  function stubAlbum(over: Record<string, unknown>, patch: (body: string) => Response): string[] {
    const bodies: string[] = []
    vi.stubGlobal('fetch', async (_: unknown, init?: RequestInit) => {
      if (init?.method === 'PATCH') {
        bodies.push(String(init.body))
        return patch(String(init.body))
      }
      return album(over)
    })
    return bodies
  }
  const toggle = (host: HTMLElement): HTMLButtonElement => host.querySelector('.al-status-toggle') as HTMLButtonElement
  const dialog = (): HTMLElement | null => document.querySelector('[role="dialog"]')
  const click = async (el: Element | null): Promise<void> => { await act(async () => { (el as HTMLButtonElement).click() }) }

  it('active album: Close album opens the confirm; Cancel sends nothing', async () => {
    const bodies = stubAlbum({}, () => json(200, { id: 'al1', status: 'closed' }))
    const { host, cleanup } = await render()
    expect(toggle(host).textContent).toBe('Close album')
    await click(toggle(host))
    expect(dialog()!.textContent).toContain('Close this album?')
    expect(dialog()!.textContent).toContain("Contributors won't be able to upload.")
    await click(dialog()!.querySelector('.pf-modal-cancel'))
    expect(dialog()).toBeNull()
    expect(bodies).toEqual([])
    cleanup()
  })

  it('confirming closes: PATCH closed, gray Closed chip, Re-open in its place, invite form gone, uploader stays (AC-036-4)', async () => {
    const bodies = stubAlbum({}, () => json(200, { id: 'al1', status: 'closed' }))
    const { host, cleanup } = await render()
    await click(toggle(host))
    await click(dialog()!.querySelector('.btn-primary'))
    expect(bodies).toEqual(['{"status":"closed"}'])
    expect(dialog()).toBeNull()
    expect(host.querySelector('.mf-chip-gray')!.textContent).toBe('Closed')
    expect(toggle(host).textContent).toBe('Re-open')
    expect(host.querySelector('#al-email')).toBeNull()
    expect(host.querySelector('button.cp-submit')).not.toBeNull()
    expect(host.querySelector('.cp-card [role="status"]')!.textContent).toBe('Album closed.')
    expect(host.textContent).toContain("Contributors can't upload while the album is closed. You still can.")
    expect(document.activeElement).toBe(toggle(host))
    cleanup()
  })

  it('closed album: Re-open sends PATCH active with no dialog, the chip turns green, the invite form is back (AC2)', async () => {
    const bodies = stubAlbum({ status: 'closed' }, () => json(200, { id: 'al1', status: 'active' }))
    const { host, cleanup } = await render()
    expect(toggle(host).textContent).toBe('Re-open')
    await click(toggle(host))
    expect(dialog()).toBeNull()
    expect(bodies).toEqual(['{"status":"active"}'])
    expect(host.querySelector('.mf-chip-green')!.textContent).toBe('Active')
    expect(toggle(host).textContent).toBe('Close album')
    expect(host.querySelector('#al-email')).not.toBeNull()
    expect(host.querySelector('.cp-card [role="status"]')!.textContent).toBe('Album re-opened.')
    cleanup()
  })

  it('a failed close keeps the dialog open with the error text', async () => {
    stubAlbum({}, () => json(500, {}))
    const { host, cleanup } = await render()
    await click(toggle(host))
    await click(dialog()!.querySelector('.btn-primary'))
    expect(dialog()!.textContent).toContain('The album status could not be changed. Try again.')
    expect(host.querySelector('.mf-chip-green')).not.toBeNull()
    cleanup()
  })

  it('a failed re-open shows the alert line', async () => {
    stubAlbum({ status: 'closed' }, () => json(500, {}))
    const { host, cleanup } = await render()
    await click(toggle(host))
    expect(host.querySelector('.cp-problem[role="alert"]')!.textContent).toBe('The album status could not be changed. Try again.')
    expect(host.querySelector('.mf-chip-gray')).not.toBeNull()
    cleanup()
  })

  it('a 404 on PATCH is the not-found screen', async () => {
    stubAlbum({ status: 'closed' }, () => json(404, {}))
    const { host, cleanup } = await render()
    await click(toggle(host))
    expect(host.textContent).toContain('Oops — this page moved.')
    cleanup()
  })
})
