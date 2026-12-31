import { afterEach, describe, expect, it, vi } from 'vitest'

import { fetchOwnerAlbumItems, fetchOwnerAlbumItemUrl, setAlbumCover } from './ownerAlbum'

const reply = (status: number, body: unknown = {}): Response =>
  ({ status, ok: status >= 200 && status < 300, json: () => Promise.resolve(body), headers: new Headers() }) as unknown as Response

afterEach(() => vi.unstubAllGlobals())

describe('ownerAlbum (T-036-02-02)', () => {
  it('fetchOwnerAlbumItems calls the owner route with the session cookie and maps a page', async () => {
    const fetchMock = vi.fn().mockResolvedValue(reply(200, { items: [{ id: 'a', name: 'a.png', contentType: 'image/png', sizeBytes: 1, isCover: true, thumbUrl: null }], nextCursor: 'c2' }))
    vi.stubGlobal('fetch', fetchMock)

    const outcome = await fetchOwnerAlbumItems('al1', 'c1')

    expect(String(fetchMock.mock.calls[0][0])).toMatch(/\/albums\/al1\/items\?cursor=c1$/)
    expect(fetchMock.mock.calls[0][1]).toMatchObject({ credentials: 'include' })
    expect(outcome).toMatchObject({ kind: 'page', nextCursor: 'c2' })
  })

  it('a 401 is an error, never gated', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(reply(401)))

    expect(await fetchOwnerAlbumItems('al1')).toEqual({ kind: 'error' })
    expect(await fetchOwnerAlbumItemUrl('al1', 'i1')).toEqual({ kind: 'error' })
  })

  it('fetchOwnerAlbumItemUrl calls the owner route and passes the platform', async () => {
    const fetchMock = vi.fn().mockResolvedValue(reply(200, { url: 'https://blob.test/x?sig=1', expiresAt: '2030-01-01T00:00:00Z' }))
    vi.stubGlobal('fetch', fetchMock)

    const outcome = await fetchOwnerAlbumItemUrl('al1', 'i1', 'ios')

    expect(String(fetchMock.mock.calls[0][0])).toMatch(/\/albums\/al1\/items\/i1\/download-url\?platform=ios$/)
    expect(fetchMock.mock.calls[0][1]).toMatchObject({ credentials: 'include' })
    expect(outcome.kind).toBe('url')
  })

  it('setAlbumCover PATCHes only coverItemId', async () => {
    const fetchMock = vi.fn().mockResolvedValue(reply(200, { id: 'al1', status: 'active' }))
    vi.stubGlobal('fetch', fetchMock)

    expect(await setAlbumCover('al1', 'i1')).toEqual({ kind: 'ok' })

    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit]
    expect(url).toMatch(/\/albums\/al1$/)
    expect(init.method).toBe('PATCH')
    expect(init.credentials).toBe('include')
    expect(init.body).toBe('{"coverItemId":"i1"}')
    expect(String(init.body)).not.toContain('status')
  })

  it('setAlbumCover maps 404 and other failures', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(reply(404)))
    expect(await setAlbumCover('al1', 'i1')).toEqual({ kind: 'notFound' })
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(reply(400)))
    expect(await setAlbumCover('al1', 'i1')).toEqual({ kind: 'error' })
    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new Error('net')))
    expect(await setAlbumCover('al1', 'i1')).toEqual({ kind: 'error' })
  })
})
