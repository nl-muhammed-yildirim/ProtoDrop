import { afterEach, describe, expect, it, vi } from 'vitest'

import { formatDate } from '../../core/i18n/format'
import { NO_FILTER, collectionStatusChip, entriesUrl, entryActions, entryStatusChip, entryStatusUrl, fetchCollectionEntries, reopenCollection, setEntryStatus } from './collectionEntries'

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

describe('entriesUrl (US-027-04)', () => {
  it('encodes q', () => {
    const url = new URL(entriesUrl(ID, null, { q: 'maria k', status: '' }), 'http://localhost')
    expect(url.searchParams.get('q')).toBe('maria k')
    expect(url.searchParams.has('status')).toBe(false)
  })

  it('sends status only', () => {
    expect(entriesUrl(ID, null, { q: '', status: 'accepted' })).toMatch(/\/entries\?status=accepted$/)
  })

  it('sends q, status and cursor together', () => {
    const url = new URL(entriesUrl(ID, 'c1', { q: 'maria', status: 'done' }), 'http://localhost')
    expect(url.searchParams.get('q')).toBe('maria')
    expect(url.searchParams.get('status')).toBe('done')
    expect(url.searchParams.get('cursor')).toBe('c1')
  })

  it('NO_FILTER equals the unfiltered URL', () => {
    expect(entriesUrl(ID, null, NO_FILTER)).toBe(entriesUrl(ID, null))
    expect(entriesUrl(ID, 'x', NO_FILTER)).toBe(entriesUrl(ID, 'x'))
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

  it('US-068-02: receivedCount comes through; an older API without it gives null', async () => {
    const body = (extra: object) => JSON.stringify({ collection: { id: ID, title: 'T', linkId: 'abcd2345', status: 'open', dueAt: null }, total: 3, items: [], nextCursor: null, ...extra })
    vi.stubGlobal('fetch', async () => new Response(body({ receivedCount: 3 }), { status: 200 }))
    const withCount = await fetchCollectionEntries(ID, null)
    vi.stubGlobal('fetch', async () => new Response(body({}), { status: 200 }))
    const without = await fetchCollectionEntries(ID, null)
    expect(withCount.kind === 'found' && withCount.receivedCount).toBe(3)
    expect(without.kind === 'found' && without.receivedCount).toBeNull()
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

describe('collectionStatusChip (US-028-01, F-TRF-016)', () => {
  it('maps the three collection statuses to text + tone', () => {
    expect(collectionStatusChip('open')).toEqual({ text: 'Open', tone: 'green' })
    expect(collectionStatusChip('pastDue')).toEqual({ text: 'Past due', tone: 'amber' })
    expect(collectionStatusChip('closed')).toEqual({ text: 'Closed', tone: 'gray' })
  })

  it('a closed collection with a date shows it (US-028-03)', () => {
    const iso = '2026-12-10T08:00:00.000Z'
    expect(collectionStatusChip('closed', iso)).toEqual({ text: `Closed ${formatDate(iso)}`, tone: 'gray' })
    expect(collectionStatusChip('closed', null)).toEqual({ text: 'Closed', tone: 'gray' })
  })

  it('shows an unknown status as raw gray text', () => {
    expect(collectionStatusChip('weird')).toEqual({ text: 'weird', tone: 'gray' })
  })
})

describe('entryActions (US-027-03, US-068-02 AC-068-2.1)', () => {
  it('offers the actions each status allows; done and unknown offer none', () => {
    expect(entryActions('received')).toEqual(['accepted', 'declined'])
    expect(entryActions('accepted')).toEqual(['done', 'declined'])
    expect(entryActions('declined')).toEqual(['accepted']) // EC-027-3
    expect(entryActions('done')).toEqual([])
    expect(entryActions('weird')).toEqual([])
  })
})

describe('setEntryStatus (US-027-03)', () => {
  it('sends PATCH with credentials, JSON body and content type; 200 maps to ok', async () => {
    const fetchMock = vi.fn(async () => new Response(JSON.stringify({ id: 'e1', status: 'declined' }), { status: 200 }))
    vi.stubGlobal('fetch', fetchMock)

    const r = await setEntryStatus(ID, 'e1', 'declined')

    expect(r).toEqual({ kind: 'ok', status: 'declined' })
    const [url, init] = fetchMock.mock.calls[0] as unknown as [string, RequestInit]
    expect(url).toBe(entryStatusUrl(ID, 'e1'))
    expect(url).toMatch(new RegExp(`/collections/${ID}/entries/e1$`))
    expect(init.method).toBe('PATCH')
    expect(init.credentials).toBe('include')
    expect((init.headers as Record<string, string>)['Content-Type']).toBe('application/json')
    expect(init.body).toBe('{"status":"declined"}')
  })

  it('maps 400 to error', async () => {
    vi.stubGlobal('fetch', async () => new Response('{}', { status: 400 }))
    expect(await setEntryStatus(ID, 'e1', 'accepted')).toEqual({ kind: 'error' })
  })

  it('maps a network failure to error', async () => {
    vi.stubGlobal('fetch', async () => { throw new TypeError('offline') })
    expect(await setEntryStatus(ID, 'e1', 'done')).toEqual({ kind: 'error' })
  })
})

describe('reopenCollection (US-028-03, TA-4.2 #32)', () => {
  const state = { id: ID, status: 'open', dueAt: null, graceEndsAt: null }

  it('POSTs {} with credentials and JSON content type when there is no date', async () => {
    const fetchMock = vi.fn(async () => new Response(JSON.stringify(state), { status: 200 }))
    vi.stubGlobal('fetch', fetchMock)

    const r = await reopenCollection(ID, null)

    expect(r).toEqual({ kind: 'ok', state: { status: 'open', dueAt: null, graceEndsAt: null } })
    const [url, init] = fetchMock.mock.calls[0] as unknown as [string, RequestInit]
    expect(url).toMatch(new RegExp(`/collections/${ID}/reopen$`))
    expect(init.method).toBe('POST')
    expect(init.credentials).toBe('include')
    expect((init.headers as Record<string, string>)['Content-Type']).toBe('application/json')
    expect(init.body).toBe('{}')
  })

  it('sends the due date when one is given and maps the state', async () => {
    const fetchMock = vi.fn(async () => new Response(JSON.stringify({ ...state, dueAt: '2099-01-31T23:59:59.999Z', graceEndsAt: '2099-02-07T23:59:59.999Z' }), { status: 200 }))
    vi.stubGlobal('fetch', fetchMock)

    const r = await reopenCollection(ID, '2099-01-31T23:59:59.999Z')

    expect(r).toEqual({ kind: 'ok', state: { status: 'open', dueAt: '2099-01-31T23:59:59.999Z', graceEndsAt: '2099-02-07T23:59:59.999Z' } })
    const [, init] = fetchMock.mock.calls[0] as unknown as [string, RequestInit]
    expect(init.body).toBe('{"dueAt":"2099-01-31T23:59:59.999Z"}')
  })

  it('maps 400 to invalidDue, 404 to error and a network failure to error', async () => {
    vi.stubGlobal('fetch', async () => new Response('{}', { status: 400 }))
    expect(await reopenCollection(ID, null)).toEqual({ kind: 'invalidDue' })
    vi.stubGlobal('fetch', async () => new Response('{}', { status: 404 }))
    expect(await reopenCollection(ID, null)).toEqual({ kind: 'error' })
    vi.stubGlobal('fetch', async () => { throw new TypeError('offline') })
    expect(await reopenCollection(ID, null)).toEqual({ kind: 'error' })
  })
})
