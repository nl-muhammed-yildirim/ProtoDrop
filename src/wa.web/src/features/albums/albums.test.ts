// @vitest-environment jsdom
import { afterEach, describe, expect, it, vi } from 'vitest'

import { albumUrl, createAlbum, fetchAlbumsPlan, listMyAlbums } from './albums'

afterEach(() => { vi.unstubAllGlobals() })

const stub = (res: () => Response | Promise<Response>): { bodies: string[] } => {
  const bodies: string[] = []
  vi.stubGlobal('fetch', async (_url: string, init?: RequestInit) => { if (init?.body) bodies.push(String(init.body)); return res() })
  return { bodies }
}

describe('albums client (US-034-01)', () => {
  it('fetchAlbumsPlan reads features.albums and the storage quota', async () => {
    stub(() => new Response(JSON.stringify({ features: { albums: true }, storage: { allowedBytes: 100 } }), { status: 200 }))
    expect(await fetchAlbumsPlan()).toEqual({ entitled: true, allowedBytes: 100 })
  })

  it('fetchAlbumsPlan failure -> unknown', async () => {
    stub(() => new Response('', { status: 500 }))
    expect(await fetchAlbumsPlan()).toEqual({ entitled: null, allowedBytes: null })
  })

  it('createAlbum omits null password and size', async () => {
    const { bodies } = stub(() => new Response(JSON.stringify({ id: 'i', linkId: 'abcd2345', title: 'T' }), { status: 201 }))
    const out = await createAlbum('T', null, null)
    expect(JSON.parse(bodies[0])).toEqual({ title: 'T' })
    expect(out).toEqual({ kind: 'created', album: { id: 'i', linkId: 'abcd2345', title: 'T' } })
  })

  it('createAlbum sends password and size', async () => {
    const { bodies } = stub(() => new Response(JSON.stringify({ id: 'i', linkId: 'abcd2345', title: 'T' }), { status: 201 }))
    await createAlbum('T', 'pw', 5)
    expect(JSON.parse(bodies[0])).toEqual({ title: 'T', password: 'pw', maxSizeBytes: 5 })
  })

  it('createAlbum maps 403, 400 field, and other statuses', async () => {
    stub(() => new Response('{}', { status: 403 }))
    expect(await createAlbum('T', null, null)).toEqual({ kind: 'proRequired' })
    stub(() => new Response(JSON.stringify({ errors: [{ field: 'maxSizeBytes' }] }), { status: 400 }))
    expect(await createAlbum('T', null, 1)).toEqual({ kind: 'invalid', field: 'maxSizeBytes' })
    stub(() => new Response('not json', { status: 400 }))
    expect(await createAlbum('T', null, 1)).toEqual({ kind: 'invalid', field: null })
    stub(() => new Response('{}', { status: 500 }))
    expect(await createAlbum('T', null, null)).toEqual({ kind: 'error' })
  })

  it('listMyAlbums returns items or error', async () => {
    stub(() => new Response(JSON.stringify({ items: [{ id: 'i', linkId: 'l', title: 'T', itemCount: 0, sizeBytes: 0, maxSizeBytes: null, status: 'active', createdAt: 'x' }], nextCursor: null }), { status: 200 }))
    expect(await listMyAlbums()).toMatchObject({ kind: 'ok', items: [{ title: 'T' }] })
    stub(() => new Response('', { status: 500 }))
    expect(await listMyAlbums()).toEqual({ kind: 'error' })
  })

  it('listMyAlbums follows nextCursor until exhausted', async () => {
    const row = (t: string) => ({ id: t, linkId: t, title: t, itemCount: 0, sizeBytes: 0, maxSizeBytes: null, status: 'active', createdAt: 'x' })
    const urls: string[] = []
    vi.stubGlobal('fetch', async (url: string) => {
      urls.push(url)
      return url.includes('cursor=c1')
        ? new Response(JSON.stringify({ items: [row('B')], nextCursor: null }), { status: 200 })
        : new Response(JSON.stringify({ items: [row('A')], nextCursor: 'c1' }), { status: 200 })
    })
    expect(await listMyAlbums()).toMatchObject({ kind: 'ok', items: [{ title: 'A' }, { title: 'B' }] })
    expect(urls).toHaveLength(2)
  })

  it('albumUrl is origin + /album/ + linkId', () => {
    expect(albumUrl('abcd2345')).toBe(`${window.location.origin}/album/abcd2345`)
  })
})
