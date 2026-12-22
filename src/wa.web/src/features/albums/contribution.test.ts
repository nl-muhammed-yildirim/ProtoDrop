// @vitest-environment jsdom
import { afterEach, describe, expect, it, vi } from 'vitest'

import { useUploadEngine } from '../../core/upload/UploadEngine'
import { inviteContributor, loadContributeState, loadMyAlbum, resetPendingContribution, sendContribution } from './contribution'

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
})
