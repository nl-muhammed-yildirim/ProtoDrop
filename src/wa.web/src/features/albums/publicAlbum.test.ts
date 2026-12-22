// @vitest-environment jsdom
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { albumTokenKey, fetchPublicAlbum, unlockAlbum } from './publicAlbum'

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
