// @vitest-environment jsdom
import { afterEach, describe, expect, it, vi } from 'vitest'

import { useUploadEngine } from '../../core/upload/UploadEngine'
import * as thumbnails from './albumThumbnail'
import { inviteContributor, inviteToAlbum, loadContributeState, loadMyAlbum, resetPendingContribution, sendContribution, setAlbumStatus } from './contribution'

// The real function by default (jsdom makes no thumbnail); the thumbnail facts replace it once.
vi.mock('./albumThumbnail', async (orig) => {
  const actual = await orig<typeof import('./albumThumbnail')>()
  return { ...actual, uploadThumbnails: vi.fn(actual.uploadThumbnails) }
})

const TOKEN = 't'.repeat(64)
const realStart = useUploadEngine.getState().start

interface Call { url: string; init: RequestInit }

function stub(handler: (url: string) => Response): Call[] {
  const calls: Call[] = []
  vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit) => {
    calls.push({ url: String(input), init: init ?? {} })
    return handler(String(input))
  })
  return calls
}

const json = (status: number, body: unknown): Response => new Response(JSON.stringify(body), { status })

/** Stages one file and lets the upload succeed without a network. */
function stageOne(): void {
  useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 1, file: new File(['a'], 'a.txt') }])
  useUploadEngine.setState({ start: async () => { useUploadEngine.setState((s) => ({ files: s.files.map((f) => ({ ...f, status: 'done' as const })) })) } })
}

const draft = (): Response => json(201, { draftId: 'd1', expiresInSec: 7200, files: [{ fileId: 'f1', uploadUrl: 'https://blob.example/f1' }] })

afterEach(() => {
  vi.unstubAllGlobals()
  useUploadEngine.setState({ start: realStart })
  useUploadEngine.getState().reset()
  resetPendingContribution()
})

describe('contribution reads (US-036-01)', () => {
  it('the contributor state sends no credentials and maps 404 and 410', async () => {
    let status = 200
    const calls = stub(() => json(status, { albumId: 'al1', title: 'Summer', status: 'active', contributorName: 'Ann', limits: { maxTransferSize: 10, maxSingleFile: 5 } }))
    const found = await loadContributeState('abcd2345', TOKEN)
    expect(found).toMatchObject({ kind: 'found', albumId: 'al1', contributorName: 'Ann', limits: { maxTransferSize: 10, maxSingleFile: 5 } })
    expect(calls[0].url).toContain(`/public/albums/abcd2345/contribute?t=${TOKEN}`)
    expect(calls[0].init.credentials).toBe('omit')
    status = 410
    expect((await loadContributeState('abcd2345', TOKEN)).kind).toBe('linkUpdated')
    status = 404
    expect((await loadContributeState('abcd2345', TOKEN)).kind).toBe('notFound')
    status = 500
    expect((await loadContributeState('abcd2345', TOKEN)).kind).toBe('error')
  })

  it('the owner read sends the session', async () => {
    const calls = stub(() => json(200, { id: 'al1', linkId: 'abcd2345', title: 'S', status: 'active', itemCount: 0, sizeBytes: 0, maxSizeBytes: null, limits: {} }))
    expect((await loadMyAlbum('al1')).kind).toBe('found')
    expect(calls[0].init.credentials).toBe('include')
  })

  it.each([[201, 'invited'], [400, 'invalidEmail'], [403, 'closed'], [404, 'notFound'], [500, 'error']] as const)('invite %i -> %s', async (status, kind) => {
    stub(() => json(status, {}))
    expect((await inviteContributor('al1', 'a@example.com')).kind).toBe(kind)
  })
})

describe('inviteToAlbum (US-035-01)', () => {
  it.each([[202, 'invited'], [400, 'invalid'], [404, 'notFound'], [500, 'error']] as const)('invite %i -> %s', async (status, kind) => {
    stub(() => json(status, { invited: 2 }))
    expect((await inviteToAlbum('al1', ['a@x.com', 'b@x.com'])).kind).toBe(kind)
  })

  it('a 400 on the emails field about too many addresses is tooMany with the server limit', async () => {
    stub(() => json(400, { code: 'VALIDATION', errors: [{ field: 'emails', message: 'You can invite at most 20 people at once.' }] }))
    expect(await inviteToAlbum('al1', ['a@x.com'])).toEqual({ kind: 'tooMany', max: 20 })
  })

  it('a 400 on the emails field about a bad address stays invalid', async () => {
    stub(() => json(400, { code: 'VALIDATION', errors: [{ field: 'emails', message: 'Enter full email addresses, separated by commas.' }] }))
    expect((await inviteToAlbum('al1', ['a@x.com'])).kind).toBe('invalid')
  })

  it('posts the list with the session and reads the accepted count', async () => {
    const calls = stub(() => json(202, { id: 'al1', invited: 2 }))
    expect(await inviteToAlbum('al1', ['a@x.com', 'b@x.com'])).toEqual({ kind: 'invited', count: 2 })
    expect(calls[0].url.endsWith('/albums/al1/invite')).toBe(true)
    expect(calls[0].init.method).toBe('POST')
    expect(calls[0].init.credentials).toBe('include')
    expect(calls[0].init.body).toBe('{"emails":["a@x.com","b@x.com"]}')
  })

  it('a thrown fetch is an error', async () => {
    vi.stubGlobal('fetch', async () => { throw new Error('offline') })
    expect((await inviteToAlbum('al1', ['a@x.com'])).kind).toBe('error')
  })

  it('loadMyAlbum reads limits.maxEmails, null when absent', async () => {
    const dto = { id: 'al1', linkId: 'abcd2345', title: 'S', status: 'active', itemCount: 0, sizeBytes: 0, maxSizeBytes: null }
    stub(() => json(200, { ...dto, limits: { maxEmails: 20 } }))
    expect(await loadMyAlbum('al1')).toMatchObject({ kind: 'found', album: { maxEmails: 20 } })
    stub(() => json(200, { ...dto, limits: {} }))
    expect(await loadMyAlbum('al1')).toMatchObject({ kind: 'found', album: { maxEmails: null } })
  })
})

describe('setAlbumStatus (US-036-04)', () => {
  it('the status change sends PATCH with the session and maps 200, 404 and errors (US-036-04)', async () => {
    const calls = stub(() => json(200, { id: 'al1', status: 'closed' }))
    expect(await setAlbumStatus('al1', 'closed')).toEqual({ kind: 'ok', status: 'closed' })
    expect(calls[0].url.endsWith('/albums/al1')).toBe(true)
    expect(calls[0].init.method).toBe('PATCH')
    expect(calls[0].init.credentials).toBe('include')
    expect(calls[0].init.body).toBe('{"status":"closed"}')

    stub(() => json(404, {}))
    expect(await setAlbumStatus('al1', 'closed')).toEqual({ kind: 'notFound' })
    stub(() => json(500, {}))
    expect(await setAlbumStatus('al1', 'active')).toEqual({ kind: 'error' })
    vi.stubGlobal('fetch', async () => { throw new Error('offline') })
    expect(await setAlbumStatus('al1', 'active')).toEqual({ kind: 'error' })
  })
})

describe('sendContribution (US-036-01)', () => {
  it('a contributor sends the token and name, no credentials, keyed by the draft', async () => {
    stageOne()
    const calls = stub((url) => (url.endsWith('/draft') ? draft() : json(201, { items: [{ id: 'i1' }] })))
    expect(await sendContribution({ albumId: 'al1', token: TOKEN }, { name: 'Ann' })).toEqual({ kind: 'added', count: 1 })
    expect(calls.map((c) => c.init.credentials)).toEqual(['omit', 'omit'])
    expect(JSON.parse(String(calls[0].init.body))).toMatchObject({ contributorToken: TOKEN })
    expect(calls[1].url).toContain('/albums/al1/contributions/draft/d1/finalize')
    expect(JSON.parse(String(calls[1].init.body))).toMatchObject({ contributorToken: TOKEN, contributorName: 'Ann' })
    expect((calls[1].init.headers as Record<string, string>)['Idempotency-Key']).toBe('contribution-d1')
  })

  it('the owner sends the session and neither token nor name', async () => {
    stageOne()
    const calls = stub((url) => (url.endsWith('/draft') ? draft() : json(201, { items: [{ id: 'i1' }] })))
    await sendContribution({ albumId: 'al1', token: null }, { name: '' })
    expect(calls.map((c) => c.init.credentials)).toEqual(['include', 'include'])
    expect(Object.keys(JSON.parse(String(calls[1].init.body)))).toEqual(['files'])
  })

  it.each([
    [403, {}, 'closed'],
    [410, {}, 'linkUpdated'],
    [404, {}, 'notFound'],
    [422, { code: 'TRANSFER_SIZE_EXCEEDED', details: 'This album can hold at most 10 MB.' }, 'tooLarge'],
    [507, { code: 'STORAGE_QUOTA_EXCEEDED' }, 'storageFull'],
    [400, { code: 'VALIDATION', errors: [{ field: 'contributorName' }] }, 'invalidName'],
    [429, {}, 'error'],
  ] as const)('a finalize answering %i -> %s', async (status, body, kind) => {
    stageOne()
    stub((url) => (url.endsWith('/draft') ? draft() : json(status, body)))
    expect((await sendContribution({ albumId: 'al1', token: TOKEN }, { name: '' })).kind).toBe(kind)
  })

  it('a refused name keeps the draft: the next Send only finalizes', async () => {
    stageOne()
    let refuse = true
    const calls = stub((url) => (url.endsWith('/draft') ? draft() : refuse ? json(400, { code: 'VALIDATION', errors: [{ field: 'contributorName' }] }) : json(201, { items: [{ id: 'i1' }] })))
    await sendContribution({ albumId: 'al1', token: TOKEN }, { name: 'x' })
    refuse = false
    expect((await sendContribution({ albumId: 'al1', token: TOKEN }, { name: 'Ann' })).kind).toBe('added')
    expect(calls.filter((c) => c.url.endsWith('/draft'))).toHaveLength(1)
  })

  it('names the thumbnail of a row in the finalize body, and replays a byte-identical body (US-036-02, EC-002-1)', async () => {
    stageOne()
    const upload = vi.mocked(thumbnails.uploadThumbnails)
    upload.mockClear()
    upload.mockImplementationOnce(async () => ({ f1: 'th1' }))
    let uncertain = true
    const calls = stub((url) => (url.endsWith('/draft') ? draft() : uncertain ? new Response('', { status: 502 }) : json(201, { items: [{ id: 'i1' }] })))
    expect((await sendContribution({ albumId: 'al1', token: TOKEN }, { name: 'Ann' })).kind).toBe('error')
    uncertain = false
    expect((await sendContribution({ albumId: 'al1', token: TOKEN }, { name: 'Ann' })).kind).toBe('added')
    const finalizes = calls.filter((c) => c.url.endsWith('/finalize'))
    expect(finalizes).toHaveLength(2)
    expect(JSON.parse(String(finalizes[0].init.body)).files[0].thumbFileId).toBe('th1')
    expect(finalizes[1].init.body).toBe(finalizes[0].init.body)
    expect(upload).toHaveBeenCalledTimes(1) // the thumbnails of a draft are made once
  })

  it('a row without a thumbnail has no thumbFileId (D-39)', async () => {
    stageOne()
    const calls = stub((url) => (url.endsWith('/draft') ? draft() : json(201, { items: [{ id: 'i1' }] })))
    await sendContribution({ albumId: 'al1', token: null }, { name: '' })
    expect(JSON.parse(String(calls[1].init.body)).files[0]).not.toHaveProperty('thumbFileId')
  })
})
