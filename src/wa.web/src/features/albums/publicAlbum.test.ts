// @vitest-environment jsdom
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { albumTokenKey, fetchAlbumItems, fetchPublicAlbum, unlockAlbum } from './publicAlbum'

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

describe('fetchPublicAlbum (US-034-02)', () => {
  it('maps a gated reply with a null title', async () => {
    fetchMock.mockResolvedValue(reply(200, { title: null, status: 'active', passwordRequired: true }))
    expect(await fetchPublicAlbum(LINK)).toEqual({ kind: 'found', title: '', status: 'active', passwordRequired: true })
    expect(String(fetchMock.mock.calls[0][0])).not.toContain('?t=')
  })

  it('sends the stored token as ?t=', async () => {
    window.sessionStorage.setItem(albumTokenKey(LINK), 'tok.en')
    fetchMock.mockResolvedValue(reply(200, { title: 'Holiday', status: 'active', passwordRequired: false }))
    expect(await fetchPublicAlbum(LINK)).toMatchObject({ title: 'Holiday', passwordRequired: false })
    expect(String(fetchMock.mock.calls[0][0])).toContain(`/public/albums/${LINK}?t=tok.en`)
    expect(window.sessionStorage.getItem(albumTokenKey(LINK))).toBe('tok.en')
  })

  it('a phone viewport adds m=1 (US-037-01 telemetry)', async () => {
    vi.stubGlobal('matchMedia', vi.fn(() => ({ matches: true })))
    fetchMock.mockResolvedValue(reply(200, { title: 'Holiday', status: 'active', passwordRequired: false }))
    await fetchPublicAlbum(LINK, 'tok.en')
    expect(String(fetchMock.mock.calls[0][0])).toContain(`/public/albums/${LINK}?t=tok.en&m=1`)
    await fetchPublicAlbum(LINK, null)
    expect(String(fetchMock.mock.calls[1][0])).toContain(`/public/albums/${LINK}?m=1`)
  })

  it('a desktop viewport, or no matchMedia, sends no m', async () => {
    fetchMock.mockResolvedValue(reply(200, { title: 'Holiday', status: 'active', passwordRequired: false }))
    await fetchPublicAlbum(LINK, null)
    vi.stubGlobal('matchMedia', vi.fn(() => ({ matches: false })))
    await fetchPublicAlbum(LINK, 'tok.en')
    expect(String(fetchMock.mock.calls[0][0])).not.toContain('m=')
    expect(String(fetchMock.mock.calls[1][0])).not.toContain('m=1')
  })

  it('drops a stale token when the reply is still gated', async () => {
    window.sessionStorage.setItem(albumTokenKey(LINK), 'old')
    fetchMock.mockResolvedValue(reply(200, { title: null, status: 'active', passwordRequired: true }))
    await fetchPublicAlbum(LINK)
    expect(window.sessionStorage.getItem(albumTokenKey(LINK))).toBeNull()
  })

  it('maps 404 to notFound and 500 to error with the correlation id', async () => {
    fetchMock.mockResolvedValueOnce(reply(404, { code: 'NOT_FOUND' }))
    expect(await fetchPublicAlbum(LINK)).toEqual({ kind: 'notFound' })
    fetchMock.mockResolvedValueOnce(reply(500, { type: 'about:blank', title: 'x', status: 500, code: 'INTERNAL', correlationId: 'c-1' }))
    expect(await fetchPublicAlbum(LINK)).toEqual({ kind: 'error', correlationId: 'c-1' })
  })
})

describe('unlockAlbum (US-034-02)', () => {
  it('stores the token under the album key, not the transfer key', async () => {
    fetchMock.mockResolvedValue(reply(200, { token: 't1' }))
    expect(await unlockAlbum(LINK, 'pw')).toEqual({ kind: 'unlocked', token: 't1' })
    expect(window.sessionStorage.getItem(albumTokenKey(LINK))).toBe('t1')
    expect(window.sessionStorage.getItem(`pd.unlock.${LINK}`)).toBeNull()
  })

  it.each([[401, 'wrongPassword'], [404, 'notFound']] as const)('maps %i to %s', async (status, kind) => {
    fetchMock.mockResolvedValue(reply(status, {}))
    expect(await unlockAlbum(LINK, 'pw')).toEqual({ kind })
  })
})

describe('fetchAlbumItems (US-036-02)', () => {
  const dto = { items: [{ id: 'i1', name: 'a.png', contentType: 'image/png', sizeBytes: 5, isCover: true, thumbUrl: 'https://blob.example/t1' }, { id: 'i2', name: 'b.pdf', contentType: 'application/pdf', sizeBytes: 9, isCover: false, thumbUrl: null }], nextCursor: 'c2' }

  it('maps a page and sends the stored token and the cursor', async () => {
    window.sessionStorage.setItem(albumTokenKey(LINK), 'tok')
    fetchMock.mockResolvedValue(reply(200, dto))
    const out = await fetchAlbumItems(LINK, 'c1')
    expect(out).toEqual({ kind: 'page', nextCursor: 'c2', items: [expect.objectContaining({ id: 'i1', isCover: true, thumbUrl: 'https://blob.example/t1' }), expect.objectContaining({ id: 'i2', thumbUrl: null })] })
    expect(String(fetchMock.mock.calls[0][0])).toContain(`/public/albums/${LINK}/items?t=tok&cursor=c1`)
  })

  it('has no query without a token or cursor, and a last page has no cursor', async () => {
    fetchMock.mockResolvedValue(reply(200, { items: [], nextCursor: null }))
    expect(await fetchAlbumItems(LINK)).toEqual({ kind: 'page', items: [], nextCursor: null })
    expect(String(fetchMock.mock.calls[0][0])).toMatch(/\/items$/)
  })

  it.each([[401, 'gated'], [404, 'notFound'], [500, 'error']] as const)('maps %i to %s', async (status, kind) => {
    fetchMock.mockResolvedValue(reply(status, {}))
    expect((await fetchAlbumItems(LINK)).kind).toBe(kind)
  })

  it('a body without items, or a network failure, is an error', async () => {
    fetchMock.mockResolvedValueOnce(reply(200, { title: 'x' }))
    expect((await fetchAlbumItems(LINK)).kind).toBe('error')
    fetchMock.mockRejectedValueOnce(new Error('offline'))
    expect((await fetchAlbumItems(LINK)).kind).toBe('error')
  })
})
