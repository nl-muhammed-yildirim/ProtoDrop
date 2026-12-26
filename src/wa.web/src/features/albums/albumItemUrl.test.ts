// @vitest-environment jsdom
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { fetchAlbumItemUrl } from './albumItemUrl'
import { albumTokenKey } from './publicAlbum'

const LINK = 'abcd2345'

function reply(status: number, body: unknown): Response {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
}

const fetchMock = vi.fn<typeof fetch>()

beforeEach(() => {
  window.sessionStorage.clear()
  fetchMock.mockReset()
  vi.stubGlobal('fetch', fetchMock)
})

afterEach(() => vi.unstubAllGlobals())

describe('fetchAlbumItemUrl (US-036-03)', () => {
  const expiresAt = '2026-12-22T10:30:00+00:00'

  it('maps the url and expiry, calling the item download-url route', async () => {
    fetchMock.mockResolvedValue(reply(200, { url: 'https://blob.example/full/i1?sig=x', expiresAt }))
    expect(await fetchAlbumItemUrl(LINK, 'i1')).toEqual({ kind: 'url', url: 'https://blob.example/full/i1?sig=x', expiresAt: Date.parse(expiresAt) })
    const called = String(fetchMock.mock.calls[0][0])
    expect(called).toContain(`/public/albums/${LINK}/items/i1/download-url`)
    expect(called).not.toContain('?t=')
    expect(called).not.toContain('platform=')
  })

  it('a Download tap sends the platform after the token', async () => {
    window.sessionStorage.setItem(albumTokenKey(LINK), 'tok')
    fetchMock.mockResolvedValue(reply(200, { url: 'https://blob.example/x', expiresAt }))
    await fetchAlbumItemUrl(LINK, 'i1', undefined, 'ios')
    expect(String(fetchMock.mock.calls[0][0])).toContain('/download-url?t=tok&platform=ios')
  })

  it('sends the stored token as ?t=', async () => {
    window.sessionStorage.setItem(albumTokenKey(LINK), 'tok')
    fetchMock.mockResolvedValue(reply(200, { url: 'https://blob.example/x', expiresAt }))
    await fetchAlbumItemUrl(LINK, 'i1')
    expect(String(fetchMock.mock.calls[0][0])).toContain('/items/i1/download-url?t=tok')
  })

  it.each([[401, 'gated'], [404, 'notFound'], [500, 'error']] as const)('maps %i to %s', async (status, kind) => {
    fetchMock.mockResolvedValue(reply(status, {}))
    expect((await fetchAlbumItemUrl(LINK, 'i1')).kind).toBe(kind)
  })

  it('a body without a url or a usable expiry, or a network failure, is an error', async () => {
    fetchMock.mockResolvedValueOnce(reply(200, { expiresAt }))
    expect((await fetchAlbumItemUrl(LINK, 'i1')).kind).toBe('error')
    fetchMock.mockResolvedValueOnce(reply(200, { url: 'https://blob.example/x', expiresAt: 'soon' }))
    expect((await fetchAlbumItemUrl(LINK, 'i1')).kind).toBe('error')
    fetchMock.mockRejectedValueOnce(new Error('offline'))
    expect((await fetchAlbumItemUrl(LINK, 'i1')).kind).toBe('error')
  })
})
