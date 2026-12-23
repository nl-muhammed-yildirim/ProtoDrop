// @vitest-environment jsdom
import { act, createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { afterEach, describe, expect, it, vi } from 'vitest'

import AlbumShareSection from './AlbumShareSection'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const json = (status: number, body: unknown): Response => new Response(JSON.stringify(body), { status })

async function render(maxEmails: number | null = 3, onNotFound = vi.fn()): Promise<{ host: HTMLElement; cleanup: () => void; onNotFound: () => void }> {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  await act(async () => { root.render(createElement(AlbumShareSection, { albumId: 'al1', linkId: 'abcd2345', maxEmails, onNotFound })) })
  return { host, onNotFound, cleanup: () => { act(() => root.unmount()); host.remove() } }
}

async function submit(host: HTMLElement, value: string): Promise<void> {
  const input = host.querySelector('#al-share-emails') as HTMLInputElement
  const set = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!
  act(() => { set.call(input, value); input.dispatchEvent(new Event('input', { bubbles: true })) })
  await act(async () => { (host.querySelector('button[type="submit"]') as HTMLButtonElement).click() })
}

afterEach(() => { vi.unstubAllGlobals() })

describe('AlbumShareSection (US-035-01)', () => {
  it('shows the public link in the copy field', async () => {
    const { host, cleanup } = await render()
    expect(host.querySelector('#al-share-title')!.textContent).toBe('Share')
    expect(host.querySelector('.ls-url')!.textContent).toBe(`${window.location.origin}/album/abcd2345`)
    cleanup()
  })

  it('states under the copy field that the link does not expire (AC-035-3)', async () => {
    const { host, cleanup } = await render()
    const note = host.querySelector('#al-share-persistent')!
    expect(note.textContent).toBe("This link doesn't expire.")
    expect(note.tagName).toBe('P')
    expect(note.classList.contains('al-persistent')).toBe(true)
    expect(host.querySelector('.ls-url')!.compareDocumentPosition(note) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
    expect(note.compareDocumentPosition(host.querySelector('form')!) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
    cleanup()
  })

  it('two addresses with a duplicate send one request and say how many (AC-035-1)', async () => {
    const fetchMock = vi.fn(async () => json(202, { id: 'al1', invited: 2 }))
    vi.stubGlobal('fetch', fetchMock)
    const { host, cleanup } = await render()
    await submit(host, 'A@x.com, b@x.com; a@x.com')
    expect(fetchMock).toHaveBeenCalledTimes(1)
    const init = (fetchMock.mock.calls[0] as unknown as [string, RequestInit])[1]
    expect(JSON.parse(String(init.body))).toEqual({ emails: ['a@x.com', 'b@x.com'] })
    expect(host.querySelector('.al-added')!.textContent).toBe('Invites sent to 2 people.')
    expect((host.querySelector('#al-share-emails') as HTMLInputElement).value).toBe('')
    cleanup()
  })

  it('more than MAX_EMAILS is refused before any request (EC-035-4)', async () => {
    const fetchMock = vi.fn()
    vi.stubGlobal('fetch', fetchMock)
    const { host, cleanup } = await render(2)
    await submit(host, 'a@x.com, b@x.com, c@x.com')
    expect(fetchMock).not.toHaveBeenCalled()
    expect(host.querySelector('#al-share-error')!.textContent).toBe('You can invite up to 2 people at once.')
    cleanup()
  })

  it('an invalid token is refused before any request', async () => {
    const fetchMock = vi.fn()
    vi.stubGlobal('fetch', fetchMock)
    const { host, cleanup } = await render()
    await submit(host, 'a@x.com, nope')
    expect(fetchMock).not.toHaveBeenCalled()
    expect(host.querySelector('#al-share-error')!.textContent).toContain('Enter full addresses')
    cleanup()
  })

  it('a too-many 400 from the server shows the too-many copy', async () => {
    vi.stubGlobal('fetch', async () => json(400, { code: 'VALIDATION', errors: [{ field: 'emails', message: 'You can invite at most 5 people at once.' }] }))
    const { host, cleanup } = await render(null)
    await submit(host, 'a@x.com')
    expect(host.querySelector('#al-share-error')!.textContent).toBe('You can invite up to 5 people at once.')
    cleanup()
  })

  it('a 500 says the invites could not be sent', async () => {
    vi.stubGlobal('fetch', async () => json(500, {}))
    const { host, cleanup } = await render()
    await submit(host, 'a@x.com')
    expect(host.querySelector('.cp-problem')!.textContent).toBe('The invites could not be sent. Try again.')
    cleanup()
  })

  it('a 404 calls onNotFound', async () => {
    vi.stubGlobal('fetch', async () => json(404, {}))
    const { host, cleanup, onNotFound } = await render()
    await submit(host, 'a@x.com')
    expect(onNotFound).toHaveBeenCalledTimes(1)
    cleanup()
  })
})
