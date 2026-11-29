import { afterEach, describe, expect, it, vi } from 'vitest'

import { entriesUrl, entryStatusChip, fetchCollectionEntries } from './collectionEntries'

const ID = '0123456789abcdef0123456789abcdef'

afterEach(() => { vi.unstubAllGlobals() })

describe('entriesUrl (US-027-01)', () => {
  it('has no query on the first page and never sends limit', () => {
    expect(entriesUrl(ID, null)).toMatch(new RegExp(`/collections/${ID}/entries$`))
  })

  it('url-encodes the cursor', () => {
    expect(entriesUrl(ID, 'a+b/c=')).toMatch(/\/entries\?cursor=a%2Bb%2Fc%3D$/)
  })
})

describe('fetchCollectionEntries (US-027-01)', () => {
  it('parses a found page and sends credentials', async () => {
    const fetchMock = vi.fn(async () => new Response(JSON.stringify({
      collection: { id: ID, title: 'T', linkId: 'abcd2345', status: 'open', dueAt: null },
      total: 1,
      items: [{ id: 'e1', senderName: null, senderEmail: null, fileCount: 1, sizeBytes: 5, status: 'received', submittedAt: '2026-11-01T10:00:00Z' }],
      nextCursor: 'c1',
    }), { status: 200 }))
    vi.stubGlobal('fetch', fetchMock)

    const r = await fetchCollectionEntries(ID, null)

    expect(r.kind).toBe('found')
    if (r.kind === 'found') {
      expect(r.total).toBe(1)
      expect(r.items).toHaveLength(1)
      expect(r.nextCursor).toBe('c1')
      expect(r.collection.title).toBe('T')
    }
    const init = (fetchMock.mock.calls[0] as unknown as [string, RequestInit])[1]
    expect(init.credentials).toBe('include')
    expect((init.headers as Record<string, string>).traceparent).toBeTruthy()
  })

  it('404 -> notFound', async () => {
    vi.stubGlobal('fetch', async () => new Response('{}', { status: 404 }))
    expect(await fetchCollectionEntries(ID, null)).toEqual({ kind: 'notFound' })
  })

  it('500 -> error with the correlation id', async () => {
    vi.stubGlobal('fetch', async () => new Response(JSON.stringify({ code: 'INTERNAL', title: 'x', status: 500, correlationId: 'abcd1234' }), { status: 500 }))
    const r = await fetchCollectionEntries(ID, null)
    expect(r.kind).toBe('error')
    if (r.kind === 'error') expect(r.correlationId).toBe('abcd1234')
  })

  it('network failure -> error', async () => {
    vi.stubGlobal('fetch', async () => { throw new Error('offline') })
    expect(await fetchCollectionEntries(ID, null)).toEqual({ kind: 'error' })
  })
})

describe('entryStatusChip (US-027-01, F-TRF-016)', () => {
  it('maps the four statuses to text + tone', () => {
    expect(entryStatusChip('received')).toEqual({ text: 'Received', tone: 'gray' })
    expect(entryStatusChip('accepted')).toEqual({ text: 'Accepted', tone: 'blue' })
    expect(entryStatusChip('declined')).toEqual({ text: 'Declined', tone: 'amber' })
    expect(entryStatusChip('done')).toEqual({ text: 'Done', tone: 'green' })
  })

  it('shows an unknown status as raw gray text', () => {
    expect(entryStatusChip('weird')).toEqual({ text: 'weird', tone: 'gray' })
  })
})
