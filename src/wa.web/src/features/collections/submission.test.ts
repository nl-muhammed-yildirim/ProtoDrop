import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { API_BASE } from '../../core/config/apiBase'
import { useUploadEngine } from '../../core/upload/UploadEngine'
import type { Draft } from '../../core/upload/UploadEngine'
import { buildSubmissionPayload, resetPendingSubmission, submissionKey, submitToCollection } from './submission'

const realStart = useUploadEngine.getState().start // captured before any test replaces it

const LINK = 'abcd2345'
const DRAFT = 'd'.repeat(32)
const FILE_A = 'a'.repeat(32)

function json(status: number, body: unknown): Response {
  return new Response(JSON.stringify(body), { status })
}

const draftBody = (n: number, draftId = DRAFT): Draft => ({
  draftId,
  expiresInSec: 7200,
  files: Array.from({ length: n }, (_, i) => ({ fileId: i === 0 ? FILE_A : `${i}`.repeat(32), uploadUrl: `https://stub.blob.local/staging/${i}` })),
})

/** Stubs fetch: first call answers the draft, second the finalize. */
function stubFetch(draft: Response, finalize?: Response): ReturnType<typeof vi.fn> {
  const fn = vi.fn()
  fn.mockResolvedValueOnce(draft)
  if (finalize) fn.mockResolvedValueOnce(finalize)
  vi.stubGlobal('fetch', fn)
  return fn
}

/** Replaces the engine's start() with a fake that finishes every row (or fails them). */
function fakeStart(outcome: 'done' | 'failed'): ReturnType<typeof vi.fn> {
  const start = vi.fn(async () => {
    useUploadEngine.setState((s) => ({ files: s.files.map((f) => ({ ...f, status: outcome })) }))
  })
  useUploadEngine.setState({ start })
  return start
}

beforeEach(() => {
  useUploadEngine.getState().reset()
  resetPendingSubmission()
})

afterEach(() => {
  vi.unstubAllGlobals()
  useUploadEngine.getState().reset()
})

describe('buildSubmissionPayload / submissionKey (US-026-01)', () => {
  it('key derives from the draft id', () => {
    expect(submissionKey('abc')).toBe('submission-abc')
  })

  it('trims the fields and sends blanks as null, files through the shared rows', () => {
    const payload = buildSubmissionPayload([{ stagedId: 's1', name: 'a.txt', sizeBytes: 3, fileId: FILE_A }], { name: '  Bo ', email: '   ' })
    expect(payload.senderName).toBe('Bo')
    expect(payload.senderEmail).toBeNull()
    expect(buildSubmissionPayload([], { name: 'Bo', email: ' Bo@X.com ' }).senderEmail).toBe('bo@x.com')
    expect(payload.files).toEqual([{ fileId: FILE_A, name: 'a.txt', sizeBytes: 3, contentType: null, retries: 0 }])
  })
})

describe('submitToCollection (US-026-01)', () => {
  it('draft -> upload -> finalize: wire shape, idempotency key, no credentials', async () => {
    useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }])
    const start = fakeStart('done')
    const fetchFn = stubFetch(json(201, draftBody(1)), json(201, { entryId: 'e', status: 'received', fileCount: 1, sizeBytes: 3, collectorName: 'Ana' }))

    const outcome = await submitToCollection(LINK, { name: 'Bo', email: 'bo@example.com' })

    expect(outcome).toEqual({ kind: 'submitted', collectorName: 'Ana' })
    expect(start).toHaveBeenCalledOnce()
    const [draftUrl, draftInit] = fetchFn.mock.calls[0] as [string, RequestInit]
    expect(draftUrl).toBe(`${API_BASE}/public/collections/${LINK}/submissions/draft`)
    expect(draftInit.credentials).toBeUndefined()
    expect(JSON.parse(draftInit.body as string)).toEqual({ files: [{ name: 'a.txt', sizeBytes: 3, contentType: null }] })
    const [finUrl, finInit] = fetchFn.mock.calls[1] as [string, RequestInit]
    expect(finUrl).toBe(`${API_BASE}/public/collections/${LINK}/submissions/draft/${DRAFT}/finalize`)
    expect(finInit.credentials).toBeUndefined()
    expect((finInit.headers as Record<string, string>)['Idempotency-Key']).toBe(`submission-${DRAFT}`)
    expect(JSON.parse(finInit.body as string)).toEqual({
      senderName: 'Bo',
      senderEmail: 'bo@example.com',
      files: [{ fileId: FILE_A, name: 'a.txt', sizeBytes: 3, contentType: null, retries: 0 }],
    })
  })

  it('a 0-byte file is stored by an empty PUT before the finalize call (EC-001-3)', async () => {
    useUploadEngine.setState({ start: realStart })
    useUploadEngine.getState().addFiles([{ name: 'empty.txt', size: 0, file: new File([], 'empty.txt') }])
    const fetchFn = stubFetch(json(201, draftBody(1)), new Response(null, { status: 201 }))
    fetchFn.mockResolvedValueOnce(json(201, { collectorName: 'Ana' }))

    expect(await submitToCollection(LINK, { name: 'Bo', email: '' })).toEqual({ kind: 'submitted', collectorName: 'Ana' })

    const urls = fetchFn.mock.calls.map((call) => String(call[0]))
    expect(urls).toEqual([
      `${API_BASE}/public/collections/${LINK}/submissions/draft`,
      draftBody(1).files[0].uploadUrl,
      `${API_BASE}/public/collections/${LINK}/submissions/draft/${DRAFT}/finalize`,
    ])
    expect((fetchFn.mock.calls[1][1] as RequestInit).method).toBe('PUT')
  })

  it('after uploadIncomplete, a re-send finalizes the SAME draft once the retried rows are done (no second draft)', async () => {
    useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }])
    const start = fakeStart('failed')
    const fetchFn = stubFetch(json(201, draftBody(1)), json(201, { collectorName: 'Ana' }))

    expect(await submitToCollection(LINK, { name: 'Bo', email: '' })).toEqual({ kind: 'uploadIncomplete' })
    // still failed: a re-send must not mint another draft or restart the upload
    expect(await submitToCollection(LINK, { name: 'Bo', email: '' })).toEqual({ kind: 'uploadIncomplete' })
    expect(fetchFn).toHaveBeenCalledTimes(1)

    // the contributor's Retry finishes the row (against draft 1's URL)
    useUploadEngine.setState((s) => ({ files: s.files.map((f) => ({ ...f, status: 'done' as const })) }))
    expect(await submitToCollection(LINK, { name: 'Bo', email: '' })).toEqual({ kind: 'submitted', collectorName: 'Ana' })

    expect(start).toHaveBeenCalledOnce()
    expect(fetchFn).toHaveBeenCalledTimes(2)
    const [finUrl, finInit] = fetchFn.mock.calls[1] as [string, RequestInit]
    expect(finUrl).toBe(`${API_BASE}/public/collections/${LINK}/submissions/draft/${DRAFT}/finalize`)
    expect(JSON.parse(finInit.body as string).files[0].fileId).toBe(FILE_A)
  })

  it('a changed file selection after uploadIncomplete starts a fresh draft', async () => {
    useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }])
    fakeStart('failed')
    const fetchFn = stubFetch(json(201, draftBody(1)))
    await submitToCollection(LINK, { name: '', email: '' })

    useUploadEngine.getState().addFiles([{ name: 'b.txt', size: 4 }])
    fetchFn.mockResolvedValueOnce(json(201, draftBody(2)))
    await submitToCollection(LINK, { name: '', email: '' })

    expect(fetchFn).toHaveBeenCalledTimes(2) // a second draft POST
  })

  /** start() fake that records the row statuses it saw, then finishes every row. */
  function recordingStart(): string[][] {
    const seen: string[][] = []
    useUploadEngine.setState({
      start: vi.fn(async () => {
        seen.push(useUploadEngine.getState().files.map((f) => f.status))
        useUploadEngine.setState((s) => ({ files: s.files.map((f) => ({ ...f, status: 'done' as const })) }))
      }),
    })
    return seen
  }

  it('removing a file after a failed finalize reuses draft 1 and finalizes only the remaining row', async () => {
    useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }, { name: 'b.txt', size: 4 }])
    recordingStart()
    const fetchFn = stubFetch(json(201, draftBody(2)), json(500, { code: 'INTERNAL', status: 500 }))
    fetchFn.mockResolvedValueOnce(json(201, { collectorName: 'Ana' }))
    expect((await submitToCollection(LINK, { name: 'Bo', email: '' })).kind).toBe('error')

    useUploadEngine.getState().remove(useUploadEngine.getState().files[1].id)
    expect(await submitToCollection(LINK, { name: 'Bo', email: '' })).toEqual({ kind: 'submitted', collectorName: 'Ana' })

    expect(fetchFn).toHaveBeenCalledTimes(3) // draft, failed finalize, retried finalize: no second draft
    const [finUrl, finInit] = fetchFn.mock.calls[2] as [string, RequestInit]
    expect(finUrl).toBe(`${API_BASE}/public/collections/${LINK}/submissions/draft/${DRAFT}/finalize`)
    expect(JSON.parse(finInit.body as string).files.map((f: { fileId: string }) => f.fileId)).toEqual([FILE_A])
  })

  it('adding a file after a failed finalize mints a new draft and re-uploads every row', async () => {
    useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }])
    const seen = recordingStart()
    const draft2 = 'e'.repeat(32)
    const fetchFn = stubFetch(json(201, draftBody(1)), json(500, { code: 'INTERNAL', status: 500 }))
    fetchFn.mockResolvedValueOnce(json(201, draftBody(2, draft2)))
    fetchFn.mockResolvedValueOnce(json(201, { collectorName: 'Ana' }))
    expect((await submitToCollection(LINK, { name: 'Bo', email: '' })).kind).toBe('error')

    useUploadEngine.getState().addFiles([{ name: 'b.txt', size: 4 }])
    expect(await submitToCollection(LINK, { name: 'Bo', email: '' })).toEqual({ kind: 'submitted', collectorName: 'Ana' })

    expect(seen).toEqual([['queued'], ['queued', 'queued']]) // the done row was re-queued for the new draft
    const [finUrl, finInit] = fetchFn.mock.calls[3] as [string, RequestInit]
    expect(finUrl).toBe(`${API_BASE}/public/collections/${LINK}/submissions/draft/${draft2}/finalize`)
    expect(JSON.parse(finInit.body as string).files).toHaveLength(2)
  })

  it('a permanent 400 on finalize clears the kept draft', async () => {
    useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }])
    fakeStart('done')
    const fetchFn = stubFetch(json(201, draftBody(1)), json(400, { code: 'VALIDATION', status: 400 }))
    expect((await submitToCollection(LINK, { name: 'Bo', email: '' })).kind).toBe('error')

    fetchFn.mockResolvedValueOnce(json(201, draftBody(1, 'f'.repeat(32))))
    fetchFn.mockResolvedValueOnce(json(201, { collectorName: 'Ana' }))
    expect((await submitToCollection(LINK, { name: 'Bo', email: '' })).kind).toBe('submitted')
    expect(fetchFn).toHaveBeenCalledTimes(4) // a fresh draft was minted after the 400
  })

  it('a 400 on a sender field is invalidField and keeps the draft: the corrected re-send finalizes the same draft (US-026-02)', async () => {
    useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }])
    fakeStart('done')
    const fetchFn = stubFetch(json(201, draftBody(1)), json(400, { code: 'VALIDATION', status: 400, errors: [{ field: 'senderEmail', message: 'Enter a valid email address.' }] }))
    expect(await submitToCollection(LINK, { name: 'Bo', email: 'bo@x' })).toEqual({ kind: 'invalidField', field: 'email', details: 'Enter a valid email address.' })

    fetchFn.mockResolvedValueOnce(json(201, { collectorName: 'Ana' }))
    expect(await submitToCollection(LINK, { name: 'Bo', email: 'bo@x.com' })).toEqual({ kind: 'submitted', collectorName: 'Ana' })
    expect(fetchFn).toHaveBeenCalledTimes(3) // one draft POST, two finalizes
    expect((fetchFn.mock.calls[2] as [string])[0]).toBe(`${API_BASE}/public/collections/${LINK}/submissions/draft/${DRAFT}/finalize`)
  })

  it('zero files skips start() and still finalizes', async () => {
    const start = fakeStart('done')
    const fetchFn = stubFetch(json(201, draftBody(0)), json(201, { collectorName: 'Ana' }))

    const outcome = await submitToCollection(LINK, { name: 'Bo', email: '' })

    expect(outcome).toEqual({ kind: 'submitted', collectorName: 'Ana' })
    expect(start).not.toHaveBeenCalled()
    expect(fetchFn).toHaveBeenCalledTimes(2)
  })

  it('a failed upload row stops before finalize -> uploadIncomplete', async () => {
    useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }])
    fakeStart('failed')
    const fetchFn = stubFetch(json(201, draftBody(1)))

    const outcome = await submitToCollection(LINK, { name: 'Bo', email: '' })

    expect(outcome).toEqual({ kind: 'uploadIncomplete' })
    expect(fetchFn).toHaveBeenCalledTimes(1)
  })

  it('422 on the draft -> tooLarge with the server details', async () => {
    stubFetch(json(422, { code: 'TRANSFER_SIZE_EXCEEDED', status: 422, details: 'Transfer size 11.0 GB exceeds the 10.0 GB limit.' }))
    expect(await submitToCollection(LINK, { name: '', email: '' })).toEqual({ kind: 'tooLarge', details: 'Transfer size 11.0 GB exceeds the 10.0 GB limit.' })
  })

  it('403 -> closed, 404 -> notFound', async () => {
    stubFetch(json(403, { code: 'FORBIDDEN', status: 403 }))
    expect(await submitToCollection(LINK, { name: '', email: '' })).toEqual({ kind: 'closed' })
    stubFetch(json(404, { code: 'NOT_FOUND', status: 404 }))
    expect(await submitToCollection(LINK, { name: '', email: '' })).toEqual({ kind: 'notFound' })
  })

  it('500 on finalize -> error with the correlation id', async () => {
    stubFetch(json(201, draftBody(0)), json(500, { code: 'INTERNAL', status: 500, correlationId: 'abcd1234' }))
    expect(await submitToCollection(LINK, { name: '', email: '' })).toEqual({ kind: 'error', correlationId: 'abcd1234' })
  })

  it('a thrown fetch -> error', async () => {
    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new Error('offline')))
    expect(await submitToCollection(LINK, { name: '', email: '' })).toEqual({ kind: 'error' })
  })
})
