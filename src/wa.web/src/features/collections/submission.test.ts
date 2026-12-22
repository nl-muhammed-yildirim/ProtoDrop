import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { API_BASE } from '../../core/config/apiBase'
import { setSleepFnForTests, useUploadEngine } from '../../core/upload/UploadEngine'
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

  it.each([{}, { collectorName: null }, { collectorName: '  ' }, { collectorName: 7 }])('a finalize body %j without a usable name -> submitted with a null name (US-068-03)', async (body) => {
    useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 3 }])
    fakeStart('done')
    stubFetch(json(201, draftBody(1)), json(201, body))

    expect(await submitToCollection(LINK, { name: 'Bo', email: '' })).toEqual({ kind: 'submitted', collectorName: null })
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

  it('409 COLLECTION_FULL on the draft -> full (D-37)', async () => {
    stubFetch(json(409, { code: 'COLLECTION_FULL', status: 409 }))
    expect(await submitToCollection(LINK, { name: '', email: '' })).toEqual({ kind: 'full' })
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

// ---- CHORE-collection-resend: the real engine and SDK upload through a stubbed fetch to a fake server that stores blobs, entries and replays ----

describe('CHORE-collection-resend: Send after an unfinished or disturbed send', () => {
  interface Row { fileId: string; name: string; sizeBytes: number }
  interface Entry { draft: string; email: string | null; files: string[] } // files = "name:bytes stored under its fileId"
  type Reply = Response | Error | undefined
  let drafts: string[][] = [] // file names of each draft POST
  let finalizes: string[] = [] // "draft:name,name" of each finalize POST
  let keys: string[] = []
  let uploads: string[] = [] // "draft/name" of each committed blob
  let blobs = new Map<string, string>()
  let staged = new Map<string, string>()
  let entries: Entry[] = []
  let replays = new Map<string, Response>()
  let broken = new Set<string>() // "draft/name" whose PUTs fail
  let onDraft: (n: number) => Reply | Promise<Reply> = () => undefined // answers instead of the server
  let onFinalize: (n: number) => Reply = () => undefined // answers instead of the server: nothing is stored
  let afterFinalize: (n: number) => Reply = () => undefined // the server handled the request, its answer is lost
  let onBlock: (blob: string) => Promise<void> | undefined = () => undefined

  const error = (status: number, code = 'INTERNAL'): Response => json(status, { code, status })
  const submitted = { kind: 'submitted', collectorName: 'Ana' }
  const incomplete = { kind: 'uploadIncomplete' }
  const engine = () => useUploadEngine.getState()
  const row = (name: string) => engine().files.find((f) => f.name === name)!
  const add = (...names: string[]): void => { engine().addFiles(names.map((name) => ({ name, size: 3, file: new File([name.repeat(3)], name) }))) }
  const remove = (name: string): void => engine().remove(row(name).id)
  const retry = (name: string): Promise<void> => engine().retry(row(name).id)
  const send = (email = '') => submitToCollection(LINK, { name: 'Bo', email })
  const leavePage = (): void => { engine().reset(); resetPendingSubmission() } // what CollectPage does on unmount and on mount

  function gate(): { wait: Promise<void>; open: () => void } {
    let open = (): void => {}
    const wait = new Promise<void>((r) => { open = r })
    return { wait, open }
  }

  function serveFinalize(draft: string, key: string, body: { senderEmail: string | null; files: Row[] }): Response {
    const replay = replays.get(key)
    if (replay) return replay.clone()
    if (!body.files.every((f) => blobs.has(`${draft}/${f.name}`) && f.fileId === `${draft}-${f.name}`)) return error(500) // the server copy throws
    entries.push({ draft, email: body.senderEmail, files: body.files.map((f) => `${f.name}:${blobs.get(`${draft}/${f.name}`)}`) })
    replays.set(key, json(201, { collectorName: 'Ana' }))
    return replays.get(key)!.clone()
  }

  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'], now: new Date('2026-12-01T00:00:00Z') })
    vi.stubGlobal('self', globalThis) // the Azure browser build reads self
    setSleepFnForTests(async () => {})
    useUploadEngine.setState({ start: realStart })
    drafts = []; finalizes = []; keys = []; uploads = []; entries = []
    blobs = new Map(); staged = new Map(); replays = new Map(); broken = new Set()
    onDraft = onFinalize = afterFinalize = () => undefined
    onBlock = () => undefined
    vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
      const url = String(input)
      const give = (reply: Reply, fallback: () => Response): Response => {
        if (reply instanceof Error) throw reply
        return reply ?? fallback()
      }
      if (url.endsWith('/finalize')) {
        const draft = /draft\/(\w+)\/finalize/.exec(url)![1]
        const body = JSON.parse(init!.body as string) as { senderEmail: string | null; files: Row[] }
        const key = (init!.headers as Record<string, string>)['Idempotency-Key']
        const n = finalizes.push(`${draft}:${body.files.map((f) => f.name).join()}`)
        keys.push(key)
        return give(onFinalize(n), () => {
          const answer = serveFinalize(draft, key, body)
          return give(afterFinalize(n), () => answer)
        })
      }
      if (url.endsWith('/draft')) {
        const names = (JSON.parse(init!.body as string) as { files: Row[] }).files.map((f) => f.name)
        const n = drafts.push(names)
        return give(await onDraft(n), () => json(201, {
          draftId: `d${n}`, expiresInSec: 7200,
          files: names.map((name) => ({ fileId: `d${n}-${name}`, uploadUrl: `https://acct.blob.core.windows.net/staging/d${n}/${name}?sv=2024&sig=x` })),
        }))
      }
      const blob = /staging\/(\w+\/\w+)\?/.exec(url)![1]
      const commit = url.includes('comp=blocklist')
      if (!commit) await onBlock(blob)
      if (broken.has(blob)) return new Response(null, { status: 403 })
      if (commit) {
        blobs.set(blob, staged.get(blob) ?? '')
        uploads.push(blob)
      } else staged.set(blob, await new Response(init!.body).text())
      return new Response(null, { status: 201 })
    })
  })

  afterEach(() => { vi.useRealTimers() })

  /** a uploaded and b failed under draft d1. */
  async function failB(): Promise<void> {
    add('a', 'b')
    broken.add('d1/b')
    expect(await send()).toEqual(incomplete)
    expect([row('a').status, row('b').status]).toEqual(['done', 'failed'])
    broken.clear()
  }

  it('guard: failed row -> Retry -> Send finalizes the same draft', async () => {
    await failB()
    await retry('b')
    expect(await send()).toEqual(submitted)
    expect(drafts).toHaveLength(1)
    expect(entries).toEqual([{ draft: 'd1', email: null, files: ['a:aaa', 'b:bbb'] }])
  })

  describe('finalize with an unknown outcome', () => {
    const lost: Array<[string, () => Reply]> = [
      ['the request rejects', () => new TypeError('Failed to fetch')],
      ['a gateway answers 502 without a problem body', () => new Response('<html>', { status: 502 })],
      ['a gateway answers 408 without a problem body', () => new Response('', { status: 408 })],
      ['the 2xx body is unreadable', () => new Response('{', { status: 201 })],
    ]

    it.each(lost)('%s, then a row is removed: the selection on screen arrives, not a replay of the old one', async (_, reply) => {
      afterFinalize = (n) => (n === 1 ? reply() : undefined)
      add('a', 'b')
      expect((await send()).kind).toBe('error')
      remove('b')
      expect(await send()).toEqual(submitted)
      expect(entries.at(-1)).toEqual({ draft: 'd2', email: null, files: ['a:aaa'] })
    })

    it.each(lost)('%s, nothing changed: the same draft replays, one entry, no second upload', async (_, reply) => {
      afterFinalize = (n) => (n === 1 ? reply() : undefined)
      add('a')
      expect((await send()).kind).toBe('error')
      expect(await send()).toEqual(submitted)
      expect(entries).toHaveLength(1)
      expect(keys).toEqual(['submission-d1', 'submission-d1'])
      expect(uploads).toEqual(['d1/a'])
    })

    it('then the email is corrected: the corrected address arrives', async () => {
      afterFinalize = (n) => (n === 1 ? new TypeError('Failed to fetch') : undefined)
      add('a')
      await send('bo@exmple.com')
      expect(await send('bo@example.com')).toEqual(submitted)
      expect(entries.at(-1)).toEqual({ draft: 'd2', email: 'bo@example.com', files: ['a:aaa'] })
    })

    it('guard: only blanks or letter case of the email changed: still the same submission', async () => {
      afterFinalize = (n) => (n === 1 ? new TypeError('Failed to fetch') : undefined)
      add('a')
      await send('bo@example.com')
      expect(await send(' BO@example.com ')).toEqual(submitted)
      expect(entries).toHaveLength(1)
    })

    it('guard: without files, unchanged fields replay: one entry', async () => {
      afterFinalize = (n) => (n === 1 ? new TypeError('Failed to fetch') : undefined)
      await send('bo@example.com')
      expect(await send('bo@example.com')).toEqual(submitted)
      expect(entries).toHaveLength(1)
    })

    it('without files, the corrected email arrives', async () => {
      afterFinalize = (n) => (n === 1 ? new TypeError('Failed to fetch') : undefined)
      await send('bo@exmple.com')
      expect(await send('bo@example.com')).toEqual(submitted)
      expect(entries.at(-1)!.email).toBe('bo@example.com')
    })

    it('stays unknown after a later problem answer', async () => {
      afterFinalize = (n) => (n === 1 ? new TypeError('Failed to fetch') : undefined)
      onFinalize = (n) => (n === 2 ? error(500) : undefined)
      add('a', 'b')
      await send()
      await send()
      remove('b')
      expect(await send()).toEqual(submitted)
      expect(entries.at(-1)!.files).toEqual(['a:aaa'])
    })
  })

  it('guard: a problem 500 stored nothing to replay: fewer rows and a corrected email go on the same draft', async () => {
    onFinalize = (n) => (n === 1 ? error(500) : undefined)
    add('a', 'b')
    await send('bo@exmple.com')
    remove('b')
    expect(await send('bo@example.com')).toEqual(submitted)
    expect(entries).toEqual([{ draft: 'd1', email: 'bo@example.com', files: ['a:aaa'] }])
  })

  it('guard: a 429 without a problem body is no unknown outcome either', async () => {
    onFinalize = (n) => (n === 1 ? new Response('', { status: 429 }) : undefined)
    add('a', 'b')
    await send()
    remove('b')
    expect(await send()).toEqual(submitted)
    expect(entries).toEqual([{ draft: 'd1', email: null, files: ['a:aaa'] }])
  })

  it('a firewall 403 without a problem body is final: the next Send uploads to a new draft', async () => {
    onFinalize = (n) => (n === 1 ? new Response('<html>', { status: 403 }) : undefined)
    add('a')
    expect(await send()).toEqual({ kind: 'closed' })
    expect(await send()).toEqual(submitted)
    expect(entries).toEqual([{ draft: 'd2', email: null, files: ['a:aaa'] }])
  })

  it('409 COLLECTION_FULL on finalize -> full, and the draft is not kept: the next Send mints a new one (D-37)', async () => {
    onFinalize = (n) => (n === 1 ? json(409, { code: 'COLLECTION_FULL', status: 409 }) : undefined)
    add('a')
    expect(await send()).toEqual({ kind: 'full' })
    expect(await send()).toEqual(submitted)
    expect(entries).toEqual([{ draft: 'd2', email: null, files: ['a:aaa'] }])
  })

  it('507 STORAGE_QUOTA_EXCEEDED on finalize -> storageFull, and the draft is kept: the next Send finalizes it again (D-37)', async () => {
    onFinalize = (n) => (n === 1 ? json(507, { code: 'STORAGE_QUOTA_EXCEEDED', status: 507, details: 'This collection cannot take more files right now.' }) : undefined)
    add('a')
    expect(await send()).toEqual({ kind: 'storageFull' })
    expect(await send()).toEqual(submitted)
    expect(entries).toEqual([{ draft: 'd1', email: null, files: ['a:aaa'] }])
  })

  it('guard: every Send after a finished one is a new entry (AC-026-2)', async () => {
    expect([await send(), await send()]).toEqual([submitted, submitted])
    expect(entries.map((e) => e.draft)).toEqual(['d1', 'd2'])
  })

  describe('SAS expiry', () => {
    const LIFETIME = 7_200_000

    it('a failed row past the SAS lifetime: Send uploads every row to a new draft', async () => {
      await failB()
      vi.setSystemTime(Date.now() + LIFETIME)
      expect(await send()).toEqual(submitted)
      expect(entries).toEqual([{ draft: 'd2', email: null, files: ['a:aaa', 'b:bbb'] }])
    })

    it('guard: one moment before, the draft is kept', async () => {
      await failB()
      vi.setSystemTime(Date.now() + LIFETIME - 1)
      expect(await send()).toEqual(incomplete)
      expect(drafts).toHaveLength(1)
    })

    it('the lifetime counts from before the draft request', async () => {
      onDraft = (n) => { if (n === 1) vi.setSystemTime(Date.now() + 60_000); return undefined }
      await failB()
      vi.setSystemTime(Date.now() + LIFETIME - 60_000)
      expect(await send()).toEqual(submitted)
      expect(drafts).toHaveLength(2)
    })

    it('guard: every row done past the SAS lifetime still finalizes the kept draft', async () => {
      onFinalize = (n) => (n === 1 ? error(429) : undefined)
      add('a')
      await send()
      vi.setSystemTime(Date.now() + LIFETIME)
      expect(await send()).toEqual(submitted)
      expect(uploads).toEqual(['d1/a'])
    })

    it('past the SAS lifetime a server error drops the draft (the staging blobs may be gone): the next Send uploads again', async () => {
      onFinalize = (n) => (n === 1 ? error(500) : undefined)
      add('a')
      await send()
      vi.setSystemTime(Date.now() + 24 * LIFETIME)
      blobs.clear() // the staging lifecycle ran
      expect((await send()).kind).toBe('error')
      expect(await send()).toEqual(submitted)
      expect(entries).toEqual([{ draft: 'd2', email: null, files: ['a:aaa'] }])
    })

    it('a 504 with a non-problem body past the SAS lifetime is an unknown outcome: the unchanged re-Send replays, one entry', async () => {
      afterFinalize = (n) => { if (n !== 1) return undefined; vi.setSystemTime(Date.now() + LIFETIME); return new Response('{"message":"x"}', { status: 504 }) }
      add('a')
      expect((await send()).kind).toBe('error')
      expect(await send()).toEqual(submitted)
      expect(entries).toHaveLength(1)
      expect(drafts).toHaveLength(1)
    })

    it('guard: unknown, nothing stored, staging purged past the SAS lifetime: our problem 500 drops the draft, the next unchanged Send delivers', async () => {
      onFinalize = (n) => (n === 1 ? new TypeError('Failed to fetch') : undefined)
      add('a')
      await send()
      vi.setSystemTime(Date.now() + LIFETIME)
      blobs.clear()
      expect((await send()).kind).toBe('error')
      expect(await send()).toEqual(submitted)
      expect(entries).toEqual([{ draft: 'd2', email: null, files: ['a:aaa'] }])
    })

    it('a lost reply, then a bodyless 502 past the SAS lifetime: the third unchanged Send still replays, one entry', async () => {
      afterFinalize = (n) => (n === 1 ? new TypeError('Failed to fetch') : undefined)
      onFinalize = (n) => (n === 2 ? new Response('', { status: 502 }) : undefined)
      add('a')
      await send()
      vi.setSystemTime(Date.now() + LIFETIME)
      expect((await send()).kind).toBe('error')
      expect(await send()).toEqual(submitted)
      expect(entries).toHaveLength(1)
      expect(drafts).toHaveLength(1)
    })

    it.each([409, 429])('guard: a %s past the SAS lifetime keeps the draft (nothing was copied)', async (status) => {
      onFinalize = (n) => (n < 3 ? error(status) : undefined)
      add('a')
      await send()
      vi.setSystemTime(Date.now() + LIFETIME)
      await send()
      expect(await send()).toEqual(submitted)
      expect(uploads).toEqual(['d1/a'])
    })
  })

  describe('done rows without a kept draft', () => {
    it.each([400, 422, 403])('after a permanent %s the next Send uploads every row to the new draft', async (status) => {
      onFinalize = (n) => (n === 1 ? error(status, 'VALIDATION') : undefined)
      add('a', 'b')
      await send()
      remove('b')
      expect(await send()).toEqual(submitted)
      expect(entries).toEqual([{ draft: 'd2', email: null, files: ['a:aaa'] }])
    })

    it.each<[string, () => Reply]>([
      ['refused', () => error(422, 'TRANSFER_SIZE_EXCEEDED')],
      ['lost', () => new TypeError('Failed to fetch')],
      ['unreadable', () => new Response('{', { status: 201 })],
      ['of the wrong length', () => json(201, { draftId: 'd2', expiresInSec: 7200, files: [] })],
    ])('a new draft that is %s leaves the kept one and its rows: remove the added file, Send finalizes d1', async (_, reply) => {
      await failB()
      await retry('b')
      add('c')
      onDraft = () => reply()
      expect((await send()).kind).not.toBe('submitted')
      expect(row('a').status).toBe('done')
      remove('c')
      expect(await send()).toEqual(submitted)
      expect(entries).toEqual([{ draft: 'd1', email: null, files: ['a:aaa', 'b:bbb'] }])
    })
  })

  describe('a row uploading through Retry', () => {
    it('at Send: no new draft while it runs, and never a finalize without the blob', async () => {
      add('b')
      broken.add('d1/b')
      await send()
      broken = new Set(['d2/b'])
      add('c')
      const old = gate()
      const c = gate()
      onBlock = (blob) => (blob === 'd1/b' ? old.wait : blob === 'd2/c' ? c.wait : undefined)
      const retried = retry('b')
      const sent = send()
      await new Promise((r) => setTimeout(r, 20))
      old.open()
      await retried
      c.open()
      expect(await sent).toEqual(incomplete)
      expect(finalizes).toEqual([])
      expect(drafts).toHaveLength(1)
      broken.clear()
      expect(await send()).toEqual(submitted)
      expect(entries).toEqual([{ draft: 'd2', email: null, files: ['b:bbb', 'c:ccc'] }])
    })

    it('started while minting: the new draft is not applied', async () => {
      add('b')
      broken.add('d1/b')
      await send()
      broken.clear()
      add('c')
      const draft = gate()
      const old = gate()
      onDraft = async () => { await draft.wait; return undefined }
      onBlock = (blob) => (blob === 'd1/b' ? old.wait : undefined)
      const sent = send()
      const retried = retry('b')
      draft.open()
      expect(await sent).toEqual(incomplete)
      old.open()
      await retried
      expect(uploads).toEqual(['d1/b'])
      expect(await send()).toEqual(submitted)
      expect(entries.at(-1)!.files).toEqual(['b:bbb', 'c:ccc'])
    })
  })

  /** Send with the first draft request held; `change` runs before `reply` answers it. */
  async function whileMinting(change: () => void, reply?: Response): Promise<unknown> {
    const held = gate()
    onDraft = async (n) => { if (n > 1) return undefined; await held.wait; return reply }
    const sent = send()
    change()
    held.open()
    return sent
  }

  /** Send with the first block of `blob` held; `change` runs before it goes on. */
  async function whileUploading(blob: string, change: () => void): Promise<unknown> {
    const held = gate()
    const reached = gate()
    onBlock = (b) => { if (b !== blob) return undefined; reached.open(); return held.wait }
    const sent = send()
    await reached.wait
    change()
    held.open()
    return sent
  }

  describe('rows changed while minting', () => {
    it('a removed row: every other row uploads to its own URL and only those are sent', async () => {
      add('a', 'b', 'c')
      expect(await whileMinting(() => remove('a'))).toEqual(submitted)
      expect(entries).toEqual([{ draft: 'd1', email: null, files: ['b:bbb', 'c:ccc'] }])
    })

    it('an added row gets a URL of its own and is sent', async () => {
      add('a')
      expect(await whileMinting(() => add('b'))).toEqual(submitted)
      expect(entries).toEqual([{ draft: 'd2', email: null, files: ['a:aaa', 'b:bbb'] }])
    })

    it('a file added to a submission without files is sent, not dropped', async () => {
      expect(await whileMinting(() => add('a'))).toEqual(submitted)
      expect(entries).toEqual([{ draft: 'd2', email: null, files: ['a:aaa'] }])
    })

    it('every row removed: no submission', async () => {
      add('a', 'b')
      expect(await whileMinting(() => { remove('a'); remove('b') })).toEqual(incomplete)
      expect(finalizes).toEqual([])
    })

    it('every row removed and another added: not sent without its own Send', async () => {
      add('a')
      expect(await whileMinting(() => { remove('a'); add('b') })).toEqual(incomplete)
      expect([uploads, finalizes]).toEqual([[], []])
      expect(row('b').status).toBe('queued')
    })
  })

  describe('rows changed during the upload', () => {
    it('a removed row is not in the entry', async () => {
      add('a', 'b')
      expect(await whileUploading('d1/b', () => remove('a'))).toEqual(submitted)
      expect(entries).toEqual([{ draft: 'd1', email: null, files: ['b:bbb'] }])
    })

    it('every row removed: nothing is submitted until an explicit Send of the empty form', async () => {
      add('a')
      expect(await whileUploading('d1/a', () => remove('a'))).toEqual(incomplete)
      expect(finalizes).toEqual([])
      expect(await send()).toEqual(submitted)
      expect(entries).toEqual([{ draft: 'd1', email: null, files: [] }])
    })

    it('guard: a row added stays unsent and blocks the finalize', async () => {
      add('a')
      expect(await whileUploading('d1/a', () => add('b'))).toEqual(incomplete)
      expect(finalizes).toEqual([])
    })
  })

  describe('leaving the page while sending', () => {
    it('during the draft request: the rows of the next page are neither uploaded nor sent', async () => {
      add('a')
      expect(await whileMinting(() => { leavePage(); add('z') })).toEqual(incomplete)
      expect([uploads, finalizes]).toEqual([[], []])
      expect(row('z').status).toBe('queued')
      expect(await send()).toEqual(submitted)
      expect(entries).toEqual([{ draft: 'd2', email: null, files: ['z:zzz'] }])
    })

    it('during the draft request of a submission without files: nothing is submitted, nor the next page', async () => {
      expect(await whileMinting(() => { leavePage(); add('z') })).toEqual(incomplete)
      expect([uploads, finalizes]).toEqual([[], []])
    })

    it('during the upload: nothing is submitted', async () => {
      add('a')
      expect(await whileUploading('d1/a', leavePage)).toEqual(incomplete)
      expect(finalizes).toEqual([])
    })

    it('during the upload of a file that joined an empty Send: nothing is submitted, not even empty', async () => {
      const draft = gate()
      const block = gate()
      const reached = gate()
      onDraft = async (n) => { if (n === 1) await draft.wait; return undefined }
      onBlock = () => { reached.open(); return block.wait }
      const sent = send()
      add('a')
      draft.open()
      await Promise.race([reached.wait, sent])
      leavePage()
      block.open()
      expect(await sent).toEqual(incomplete)
      expect(finalizes).toEqual([])
    })

    it('a refused or lost draft request of the left page shows nothing on the next one', async () => {
      add('a')
      expect(await whileMinting(leavePage, error(404, 'NOT_FOUND'))).toEqual(incomplete)
      drafts = []
      add('a')
      expect(await whileMinting(leavePage, json(201, null))).toEqual(incomplete)
    })

    it('a finalize answered after leaving does not touch the kept draft of the next page', async () => {
      const inFlight = gate()
      const answer = gate()
      const serve = globalThis.fetch
      vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
        const res = await serve(input, init)
        if (String(input).includes('/d1/finalize')) { inFlight.open(); await answer.wait }
        return res
      })
      add('a')
      const old = send()
      await inFlight.wait
      leavePage()
      add('z')
      onFinalize = (n) => (n === 2 ? error(500) : undefined)
      expect((await send()).kind).toBe('error') // keeps d2
      answer.open()
      expect(await old).toEqual(incomplete)
      expect(await send()).toEqual(submitted)
      expect(drafts).toHaveLength(2)
      expect(uploads).toEqual(['d1/a', 'd2/z'])
    })

    it('the next page can send at once, and a left Send that ends does not free its double-send guard', async () => {
      const one = gate()
      const two = gate()
      onDraft = async (n) => { await (n === 1 ? one.wait : n === 2 ? two.wait : undefined); return undefined }
      add('a')
      const old = send()
      leavePage()
      add('z')
      const current = send()
      one.open()
      expect(await old).toEqual(incomplete)
      const third = send()
      two.open()
      expect(await third).toEqual(incomplete)
      expect(await current).toEqual(submitted)
      expect(drafts).toHaveLength(2)
      expect(entries).toEqual([{ draft: 'd2', email: null, files: ['z:zzz'] }])
    })
  })

  it('two Sends of one page at once create one entry', async () => {
    add('a')
    expect(await Promise.all([send(), send()])).toEqual([submitted, incomplete])
    expect(drafts).toHaveLength(1)
    expect(entries).toHaveLength(1)
  })

  it('guard: a kept draft of another collection is not continued', async () => {
    onFinalize = (n) => (n === 1 ? error(500) : undefined)
    add('a')
    await send()
    expect(await submitToCollection('wxyz6789', { name: 'Bo', email: '' })).toEqual(submitted)
    expect(entries).toEqual([{ draft: 'd2', email: null, files: ['a:aaa'] }])
  })
})
