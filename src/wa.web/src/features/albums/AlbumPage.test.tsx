// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import AlbumPage from './AlbumPage'
import * as publicAlbum from './publicAlbum'

vi.mock('./publicAlbum', async (orig) => ({ ...(await orig<typeof import('./publicAlbum')>()), fetchAlbumItems: vi.fn() }))

const LINK = 'abcd2345'

function reply(status: number, body: unknown): Response {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
}

const fetchMock = vi.fn<typeof fetch>()

/** A password album: gated without the token, wrong unless the password is "right". */
function passwordAlbum(input: RequestInfo | URL, init?: RequestInit): Promise<Response> {
  if (init?.method === 'POST') {
    const { password } = JSON.parse(String(init.body)) as { password: string }
    return Promise.resolve(password === 'right' ? reply(200, { token: 'tok' }) : reply(401, { code: 'WRONG_PASSWORD' }))
  }
  const open = String(input).includes('?t=tok')
  return Promise.resolve(reply(200, { title: open ? 'Holiday' : null, status: 'active', passwordRequired: !open }))
}

const posts = () => fetchMock.mock.calls.filter(([, init]) => init?.method === 'POST').length

beforeEach(() => {
  vi.mocked(publicAlbum.fetchAlbumItems).mockResolvedValue({ kind: 'page', items: [], nextCursor: null })
  window.sessionStorage.clear()
  fetchMock.mockReset()
  fetchMock.mockImplementation(passwordAlbum)
  vi.stubGlobal('fetch', fetchMock)
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

async function typeAndOpen(password: string): Promise<void> {
  fireEvent.change(await screen.findByLabelText('Password'), { target: { value: password } })
  fireEvent.click(screen.getByRole('button', { name: 'Open' }))
}

describe('AlbumPage (US-034-02)', () => {
  it('a closed public album still shows, with a closed note (EC-035-2)', async () => {
    fetchMock.mockImplementation(() => Promise.resolve(reply(200, { title: 'Holiday', status: 'closed', passwordRequired: false })))
    render(<AlbumPage linkId={LINK} />)
    expect(await screen.findByText('This album is closed.')).toBeTruthy()
    expect(screen.getByRole('heading', { name: 'Holiday' })).toBeTruthy()
    await waitFor(() => expect(publicAlbum.fetchAlbumItems).toHaveBeenCalled())
  })

  it('shows only the gate for a password album (AC-034-2)', async () => {
    render(<AlbumPage linkId={LINK} />)
    expect(await screen.findByRole('heading', { name: 'This album is password-protected.' })).toBeTruthy()
    const field = screen.getByLabelText('Password') as HTMLInputElement
    expect(field.type).toBe('password')
    expect(field.getAttribute('autocomplete')).toBe('current-password')
    expect(screen.getByText('No account needed.')).toBeTruthy()
    expect((screen.getByRole('button', { name: 'Open' }) as HTMLButtonElement).disabled).toBe(true)
    expect(screen.queryByText('Holiday')).toBeNull()
  })

  it('shows and hides the password', async () => {
    render(<AlbumPage linkId={LINK} />)
    const field = (await screen.findByLabelText('Password')) as HTMLInputElement
    fireEvent.click(screen.getByRole('button', { name: 'Show password' }))
    expect(field.type).toBe('text')
    fireEvent.click(screen.getByRole('button', { name: 'Hide password' }))
    expect(field.type).toBe('password')
  })

  it('wrong password: "Try again." with a shake, no attempt count, still gated', async () => {
    const { container } = render(<AlbumPage linkId={LINK} />)
    await typeAndOpen('nope')
    expect((await screen.findByRole('alert')).textContent).toBe('Try again.')
    expect(container.querySelector('.rp-shake')).not.toBeNull()
    expect(screen.queryByText('Holiday')).toBeNull()
  })

  it('right password opens the album and a remount shows no gate', async () => {
    render(<AlbumPage linkId={LINK} />)
    await typeAndOpen('right')
    const heading = await screen.findByRole('heading', { name: 'Holiday' })
    await waitFor(() => expect(document.activeElement).toBe(heading.closest('section')))
    cleanup()
    render(<AlbumPage linkId={LINK} />)
    expect(await screen.findByRole('heading', { name: 'Holiday' })).toBeTruthy()
    expect(screen.queryByLabelText('Password')).toBeNull()
  })

  it('shows an open album without a gate', async () => {
    fetchMock.mockImplementation(() => Promise.resolve(reply(200, { title: 'Open album', status: 'active', passwordRequired: false })))
    render(<AlbumPage linkId={LINK} />)
    expect(await screen.findByRole('heading', { name: 'Open album' })).toBeTruthy()
    expect(screen.queryByLabelText('Password')).toBeNull()
  })

  it('shows the not-found screen on 404', async () => {
    fetchMock.mockImplementation(() => Promise.resolve(reply(404, { code: 'NOT_FOUND' })))
    render(<AlbumPage linkId={LINK} />)
    await waitFor(() => expect(screen.queryByRole('status')).toBeNull())
    expect(screen.getByRole('heading').textContent).not.toBe('')
    expect(screen.queryByLabelText('Password')).toBeNull()
  })

  it('a double submit sends once', async () => {
    render(<AlbumPage linkId={LINK} />)
    fireEvent.change(await screen.findByLabelText('Password'), { target: { value: 'right' } })
    const form = screen.getByRole('button', { name: 'Open' }).closest('form')!
    fireEvent.submit(form)
    fireEvent.submit(form)
    expect(await screen.findByRole('heading', { name: 'Holiday' })).toBeTruthy()
    expect(posts()).toBe(1)
  })

  it('shows the grid under the title once the album is open (US-036-02)', async () => {
    fetchMock.mockImplementation((input) => Promise.resolve(reply(200, { title: 'Holiday', status: 'active', passwordRequired: false, input: String(input) })))
    vi.mocked(publicAlbum.fetchAlbumItems).mockResolvedValue({
      kind: 'page', nextCursor: null, items: [{ id: 'i1', name: 'a.png', contentType: 'image/png', sizeBytes: 1, isCover: true, thumbUrl: 'https://blob.example/i1' }],
    })
    render(<AlbumPage linkId={LINK} />)
    expect(await screen.findByRole('heading', { name: 'Holiday' })).toBeTruthy()
    expect(await screen.findByRole('img')).toBeTruthy()
    expect(screen.getByText('Cover')).toBeTruthy()
  })

  it('the open album has the title bar with the heading and the closed note (FR-037-4)', async () => {
    fetchMock.mockImplementation(() => Promise.resolve(reply(200, { title: 'Holiday', status: 'closed', passwordRequired: false })))
    const { container } = render(<AlbumPage linkId={LINK} />)
    await screen.findByText('This album is closed.')
    expect(container.querySelector('header.al-bar h1')?.textContent).toBe('Holiday')
    expect(container.querySelector('header.al-bar .rp-sub')).not.toBeNull()
  })

  it('pull-to-refresh is off while the album page is mounted (FR-037-4)', () => {
    const { unmount } = render(<AlbumPage linkId={LINK} />)
    expect(document.documentElement.classList.contains('al-no-pull')).toBe(true)
    unmount()
    expect(document.documentElement.classList.contains('al-no-pull')).toBe(false)
  })
})
