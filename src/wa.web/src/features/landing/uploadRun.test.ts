import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { setSleepFnForTests, useUploadEngine } from '../../core/upload/UploadEngine'
import { resetPlanLimits, setPlanLimits } from '../../core/upload/planLimits'
import { useFolderDrop } from './folderDrop'
import {
  addLandingFiles, currentFilesState, filesState, landingRows, removeRow, resetRun, resetRunForTests, retryAllStopped, retryRow, tryAgain, uploadAgain, useUploadRun,
} from './uploadRun'

// The Azure blob SDK's browser build reads `self` (pitfalls: no `self` global under vitest).
;(globalThis as Record<string, unknown>).self = globalThis

interface DraftCall { files: Array<{ name: string; sizeBytes: number }>; draftId?: string }

let draftCalls: DraftCall[]
let blobCalls: string[]
let nextUrl = 0
let draftResponder: (call: DraftCall) => Response | Promise<Response>
let blobResponder: (req: Request) => Response | Promise<Response>

const okDraft = (call: DraftCall): Response => new Response(JSON.stringify({
  draftId: call.draftId ?? 'd1',
  expiresInSec: 7200,
  files: call.files.map(() => { nextUrl += 1; return { fileId: `f${nextUrl}`, uploadUrl: `https://blob.test/c/u${nextUrl}?sv=2024&sp=cwr` } }),
}), { status: 201 })

function stubWorld(): void {
  vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
    const req = new Request(input as string, init ?? undefined)
    if (req.url.endsWith('/transfers/draft')) {
      const call = (await req.json()) as DraftCall
      draftCalls.push(call)
      return draftResponder(call)
    }
    blobCalls.push(req.url)
    return blobResponder(req)
  })
}

const file = (n: number): { name: string; size: number; file: File } => ({ name: `f${n}.bin`, size: 16, file: new File(['x'.repeat(16)], `f${n}.bin`) })
const statuses = (): string[] => landingRows().map((r) => r.status)
const blobsOf = (u: number): number => blobCalls.filter((c) => c.includes(`/u${u}?`)).length

beforeEach(() => {
  draftCalls = []
  blobCalls = []
  nextUrl = 0
  draftResponder = okDraft
  blobResponder = () => new Response(null, { status: 201 })
  setSleepFnForTests(async () => {})
  useUploadEngine.getState().reset()
  resetRunForTests()
  resetPlanLimits()
  useFolderDrop.setState({ reading: 0 })
  stubWorld()
})
afterEach(() => { vi.unstubAllGlobals(); vi.useRealTimers() })

describe('T-064-05-02', () => {
  it('U-01 files chosen start the upload', async () => {
    addLandingFiles([file(1)])
    expect(currentFilesState()).toBe('Starting')
    await vi.waitFor(() => expect(statuses()).toEqual(['done']))
    expect(draftCalls).toHaveLength(1)
    expect(draftCalls[0].draftId).toBeUndefined()
    expect(currentFilesState()).toBe('Ready')
    // files the contributor page stages into the same engine start nothing here
    useUploadEngine.getState().addFiles([file(2)])
    await Promise.resolve()
    expect(draftCalls).toHaveLength(1)
    expect(useUploadRun.getState().landingIds).toHaveLength(1)
  })

  it('U-02 over the limit starts nothing', async () => {
    setPlanLimits({ maxTransferSize: 100, maxSingleFile: 100, retentionDays: 7 })
    addLandingFiles([{ name: 'big.bin', size: 200, file: new File(['x'], 'big.bin') }])
    expect(currentFilesState()).toBe('OverLimit')
    await Promise.resolve()
    expect(draftCalls).toHaveLength(0)
    expect(blobCalls).toHaveLength(0)
  })

  it('U-03 back under the limit goes on', async () => {
    setPlanLimits({ maxTransferSize: 100, maxSingleFile: 100, retentionDays: 7 })
    const [small, big] = addLandingFiles([file(1), { name: 'big.bin', size: 200, file: new File(['x'], 'big.bin') }])
    expect(currentFilesState()).toBe('OverLimit')
    expect(draftCalls).toHaveLength(0)
    removeRow(big)
    await vi.waitFor(() => expect(statuses()).toEqual(['done']))
    expect(draftCalls).toHaveLength(1)
    expect(draftCalls[0].files).toHaveLength(1)
    expect(landingRows()[0].id).toBe(small)
  })

  it('U-02 files added over the limit while the runner works: the file in flight finishes, no queued row starts; U-03 resumes', async () => {
    setPlanLimits({ maxTransferSize: 100, maxSingleFile: 100, retentionDays: 7 })
    let release!: () => void
    const gate = new Promise<void>((r) => { release = r })
    blobResponder = async (req) => {
      if (req.url.includes('/u1?')) await gate
      return new Response(null, { status: 201 })
    }
    addLandingFiles([file(1), file(2), file(3)])
    await vi.waitFor(() => expect(statuses()).toEqual(['uploading', 'queued', 'queued']))
    expect(draftCalls).toHaveLength(1) // all three have their URLs
    const [big] = addLandingFiles([{ name: 'big.bin', size: 200, file: new File(['x'], 'big.bin') }])
    expect(currentFilesState()).toBe('OverLimit')
    release()
    await vi.waitFor(() => expect(statuses()[0]).toBe('done')) // the one in flight goes on
    await new Promise((r) => setTimeout(r, 30))
    expect(statuses()).toEqual(['done', 'queued', 'queued', 'queued'])
    expect(blobsOf(2) + blobsOf(3)).toBe(0) // nothing new started
    removeRow(big) // U-03
    await vi.waitFor(() => expect(statuses()).toEqual(['done', 'done', 'done']))
    expect(blobsOf(2)).toBeGreaterThan(0)
  })

  it('U-04 urls follow their rows', async () => {
    let release!: () => void
    const gate = new Promise<void>((r) => { release = r })
    draftResponder = async (call) => { await gate; return okDraft(call) }
    const [first, second] = addLandingFiles([file(1), file(2)])
    await vi.waitFor(() => expect(draftCalls).toHaveLength(1))
    removeRow(first) // removed while the draft request runs
    release()
    await vi.waitFor(() => expect(statuses()).toEqual(['done']))
    expect(landingRows()[0].id).toBe(second)
    expect(useUploadRun.getState().fileIds[second]).toBe('f2') // the second URL went to the second row
    expect(blobsOf(1)).toBe(0) // the removed row is never uploaded
    expect(blobsOf(2)).toBeGreaterThan(0)
  })

  it('U-05 added files join, done files stay', async () => {
    addLandingFiles([file(1)])
    await vi.waitFor(() => expect(statuses()).toEqual(['done']))
    const aBlobs = blobsOf(1)
    addLandingFiles([file(2)])
    await vi.waitFor(() => expect(statuses()).toEqual(['done', 'done']))
    expect(draftCalls).toHaveLength(2)
    expect(draftCalls[1]).toMatchObject({ draftId: 'd1' })
    expect(draftCalls[1].files).toHaveLength(1) // the new row only
    expect(blobsOf(1)).toBe(aBlobs) // the done file is not sent again
  })

  it('U-05 never more than one draft request at a time: rows added meanwhile go into the next one', async () => {
    let release!: () => void
    const gate = new Promise<void>((r) => { release = r })
    draftResponder = async (call) => { if (draftCalls.length === 1) await gate; return okDraft(call) }
    addLandingFiles([file(1)])
    await vi.waitFor(() => expect(draftCalls).toHaveLength(1))
    addLandingFiles([file(2)])
    addLandingFiles([file(3)])
    expect(draftCalls).toHaveLength(1)
    release()
    await vi.waitFor(() => expect(statuses()).toEqual(['done', 'done', 'done']))
    expect(draftCalls).toHaveLength(2)
    expect(draftCalls[1].files).toHaveLength(2)
  })

  it('U-06 refused draft keeps the rows', async () => {
    draftResponder = () => new Response(JSON.stringify({ code: 'RATE_LIMITED', status: 429 }), { status: 429 })
    addLandingFiles([file(1)])
    await vi.waitFor(() => expect(useUploadRun.getState().cause).toBe('rate'))
    expect(statuses()).toEqual(['queued'])
    expect(currentFilesState()).toBe('StartFailed')
    draftResponder = () => new Response(JSON.stringify({ code: 'TRANSFER_SIZE_EXCEEDED', status: 422 }), { status: 422 })
    tryAgain()
    await vi.waitFor(() => expect(useUploadRun.getState().cause).toBe('tooLarge'))
    draftResponder = () => { throw new TypeError('down') }
    tryAgain()
    await vi.waitFor(() => expect(useUploadRun.getState().cause).toBe('network'))
    expect(landingRows()).toHaveLength(1)
    expect(blobCalls).toHaveLength(0)
  })

  it('U-07 try again starts the upload', async () => {
    draftResponder = () => new Response('{}', { status: 503 })
    addLandingFiles([file(1)])
    await vi.waitFor(() => expect(useUploadRun.getState().cause).toBe('network'))
    draftResponder = okDraft
    tryAgain()
    await vi.waitFor(() => expect(statuses()).toEqual(['done']))
    expect(useUploadRun.getState().cause).toBeNull()
  })

  it('U-08 next file starts', async () => {
    addLandingFiles([file(1), file(2)])
    await vi.waitFor(() => expect(statuses()).toEqual(['done', 'done']))
    const lastOfFirst = blobCalls.map((c, i) => (c.includes('/u1?') ? i : -1)).reduce((a, b) => Math.max(a, b), -1)
    const firstOfSecond = blobCalls.findIndex((c) => c.includes('/u2?'))
    expect(firstOfSecond).toBeGreaterThan(lastOfFirst) // one file at a time, the next starts when the first is done
  })

  it('U-09 all done is ready', async () => {
    addLandingFiles([file(1), file(2)])
    await vi.waitFor(() => expect(currentFilesState()).toBe('Ready'))
    expect(statuses()).toEqual(['done', 'done'])
  })

  it('U-10 one failure does not stop the others', async () => {
    blobResponder = (req) => (req.url.includes('/u1?') ? new Response('gone', { status: 404 }) : new Response(null, { status: 201 }))
    addLandingFiles([file(1), file(2)])
    await vi.waitFor(() => expect(statuses()).toEqual(['failed', 'done']))
  })

  it('U-11 failed rows wait for the sender', async () => {
    blobResponder = (req) => (req.url.includes('/u1?') ? new Response('gone', { status: 404 }) : new Response(null, { status: 201 }))
    addLandingFiles([file(1), file(2)])
    await vi.waitFor(() => expect(currentFilesState()).toBe('NeedsYou'))
    const seen = blobCalls.length
    await new Promise((r) => setTimeout(r, 30))
    expect(blobCalls.length).toBe(seen) // no automatic retry
    expect(draftCalls).toHaveLength(1)
  })

  it('U-12 retry resumes in turn', async () => {
    let fail = true
    blobResponder = (req) => (fail && req.url.includes('/u1?') ? new Response('gone', { status: 404 }) : new Response(null, { status: 201 }))
    const [first] = addLandingFiles([file(1)])
    await vi.waitFor(() => expect(statuses()).toEqual(['failed']))
    fail = false
    retryRow(first)
    expect(statuses()[0]).not.toBe('failed') // back in line (queued, then uploading in its turn)
    await vi.waitFor(() => expect(statuses()).toEqual(['done']))
    expect(draftCalls).toHaveLength(1) // the URL was still valid
    retryRow(first) // ignored: not failed
    expect(statuses()).toEqual(['done'])
  })

  it('U-13 expired urls are renewed in one call', async () => {
    vi.useFakeTimers({ toFake: ['Date'] })
    blobResponder = () => new Response('gone', { status: 404 })
    const ids = addLandingFiles(Array.from({ length: 20 }, (_, i) => file(i)))
    await vi.waitFor(() => expect(statuses().every((s) => s === 'failed')).toBe(true))
    expect(draftCalls).toHaveLength(1)
    vi.setSystemTime(Date.now() + 3 * 3_600_000) // past the 2 h lifetime
    blobResponder = () => new Response(null, { status: 201 })
    retryRow(ids[0])
    await vi.waitFor(() => expect(statuses()[0]).toBe('done'))
    expect(draftCalls).toHaveLength(2) // exactly one call for all of them
    expect(draftCalls[1].files).toHaveLength(20)
    expect(draftCalls[1].draftId).toBe('d1') // the same draft
    expect(statuses().slice(1).every((s) => s === 'failed')).toBe(true) // the others still wait for Retry
    retryRow(ids[1])
    await vi.waitFor(() => expect(statuses()[1]).toBe('done')) // new URL: no second draft call
    expect(draftCalls).toHaveLength(2)
  })

  it('U-14 remove stops that file only', async () => {
    const aborted: string[] = []
    blobResponder = (req) => {
      if (!req.url.includes('/u1?')) return new Response(null, { status: 201 })
      return new Promise<Response>((_ok, fail) => {
        req.signal.addEventListener('abort', () => { aborted.push(req.url); fail(new DOMException('aborted', 'AbortError')) })
      })
    }
    const [first] = addLandingFiles([file(1), file(2)])
    await vi.waitFor(() => expect(blobsOf(1)).toBeGreaterThan(0))
    removeRow(first)
    await vi.waitFor(() => expect(statuses()).toEqual(['done']))
    expect(aborted.length).toBeGreaterThan(0)
    expect(landingRows()).toHaveLength(1)
  })

  it('U-14 removing the refused row clears its cause: A uploaded, B refused, B removed is Ready with no alert', async () => {
    addLandingFiles([file(1)])
    await vi.waitFor(() => expect(statuses()).toEqual(['done']))
    draftResponder = () => new Response(JSON.stringify({ code: 'RATE_LIMITED', status: 429 }), { status: 429 })
    const [b] = addLandingFiles([file(2)])
    await vi.waitFor(() => expect(useUploadRun.getState().cause).toBe('rate'))
    expect(currentFilesState()).toBe('StartFailed')
    removeRow(b)
    expect(useUploadRun.getState().cause).toBeNull()
    expect(currentFilesState()).toBe('Ready')
  })

  it('U-15 removing the last file keeps the details', async () => {
    const [only] = addLandingFiles([file(1)])
    await vi.waitFor(() => expect(statuses()).toEqual(['done']))
    removeRow(only)
    expect(currentFilesState()).toBe('Empty')
    expect(useUploadRun.getState()).toMatchObject({ draftId: null, landingIds: [], cause: null })
    // the typed details live in the send-flow store, which this does not touch; a later file starts a clean draft
    addLandingFiles([file(2)])
    await vi.waitFor(() => expect(statuses()).toEqual(['done']))
    expect(draftCalls[1].draftId).toBeUndefined()
  })

  it('U-16 upload again starts clean', async () => {
    addLandingFiles([file(1)])
    await vi.waitFor(() => expect(statuses()).toEqual(['done']))
    const before = blobsOf(1)
    uploadAgain()
    await vi.waitFor(() => expect(draftCalls).toHaveLength(2))
    expect(draftCalls[1].draftId).toBeUndefined() // a new draft
    await vi.waitFor(() => expect(statuses()).toEqual(['done']))
    expect(blobsOf(2)).toBe(before) // every byte again, under the new URL
  })

  it('U-17 reset stops the upload', async () => {
    let aborted = 0
    blobResponder = (req) => new Promise<Response>((_ok, fail) => { req.signal.addEventListener('abort', () => { aborted += 1; fail(new DOMException('aborted', 'AbortError')) }) })
    addLandingFiles([file(1)])
    await vi.waitFor(() => expect(blobCalls.length).toBeGreaterThan(0))
    resetRun()
    await vi.waitFor(() => expect(aborted).toBeGreaterThan(0))
    expect(currentFilesState()).toBe('Empty')
    expect(useUploadRun.getState().draftId).toBeNull()
    // the contributor page empties the shared store: the landing forgets its draft
    addLandingFiles([file(2)])
    await vi.waitFor(() => expect(useUploadRun.getState().draftId).toBe('d1'))
    useUploadEngine.getState().reset()
    expect(useUploadRun.getState()).toMatchObject({ draftId: null, landingIds: [] })
  })

  it('U-18 refused added file stays visible', async () => {
    let release!: () => void
    const gate = new Promise<void>((r) => { release = r })
    blobResponder = async () => { await gate; return new Response(null, { status: 201 }) }
    addLandingFiles([file(1)])
    await vi.waitFor(() => expect(blobCalls.length).toBeGreaterThan(0)) // A uploads
    draftResponder = () => new Response('{}', { status: 429 })
    addLandingFiles([file(2)]) // B is refused
    await vi.waitFor(() => expect(useUploadRun.getState().cause).toBe('rate'))
    release() // A finishes
    await vi.waitFor(() => expect(statuses()).toEqual(['done', 'queued']))
    expect(currentFilesState()).toBe('StartFailed')
    expect(landingRows()).toHaveLength(2) // B is still shown
    expect(draftCalls).toHaveLength(2) // no automatic retry
  })

  const refuse = (): Response => new Response(JSON.stringify({ code: 'RATE_LIMITED', status: 429 }), { status: 429 })

  it('U-03 back under the limit with the draft for the new row refused: rows that hold a URL still upload', async () => {
    setPlanLimits({ maxTransferSize: 100, maxSingleFile: 100, retentionDays: 7 })
    let release!: () => void
    const gate = new Promise<void>((r) => { release = r })
    blobResponder = async (req) => {
      if (req.url.includes('/u1?')) await gate
      return new Response(null, { status: 201 })
    }
    addLandingFiles([file(1), file(2), file(3)])
    await vi.waitFor(() => expect(statuses()).toEqual(['uploading', 'queued', 'queued']))
    const [big] = addLandingFiles([{ name: 'big.bin', size: 200, file: new File(['x'], 'big.bin') }, file(4)])
    release()
    await vi.waitFor(() => expect(statuses()[0]).toBe('done'))
    await new Promise((r) => setTimeout(r, 30))
    draftResponder = refuse
    removeRow(big)
    await vi.waitFor(() => expect(statuses()).toEqual(['done', 'done', 'done', 'queued']))
    expect(useUploadRun.getState().cause).toBe('rate')
    expect(currentFilesState()).toBe('StartFailed')
    await new Promise((r) => setTimeout(r, 50))
    expect(draftCalls).toHaveLength(2) // the refusal started no new request by itself
  })

  it('S-05 Send retries the stopped rows; the draft is refused again: the failed row with a URL uploads, the other waits for Try again', async () => {
    blobResponder = () => new Response(null, { status: 400 })
    addLandingFiles([file(1)])
    await vi.waitFor(() => expect(statuses()).toEqual(['failed']))
    draftResponder = refuse
    addLandingFiles([file(2)])
    await vi.waitFor(() => expect(useUploadRun.getState().cause).toBe('rate'))
    blobResponder = () => new Response(null, { status: 201 })
    retryAllStopped()
    await vi.waitFor(() => expect(statuses()).toEqual(['done', 'queued']))
    expect(useUploadRun.getState().cause).toBe('rate')
    expect(currentFilesState()).toBe('StartFailed')
    await new Promise((r) => setTimeout(r, 50))
    expect(draftCalls).toHaveLength(3) // first draft, refused draft, refused draft after Send: no loop
  })

  it('U-19 folder read holds ready back', async () => {
    useFolderDrop.setState({ reading: 1 })
    addLandingFiles([file(1)])
    await vi.waitFor(() => expect(statuses()).toEqual(['done']))
    expect(currentFilesState()).toBe('Reading')
    useFolderDrop.setState({ reading: 0 })
    expect(currentFilesState()).toBe('Ready')
  })

  it('filesState takes the first state that fits', () => {
    const row = (status: 'queued' | 'uploading' | 'done' | 'failed') => ({ id: status, name: 'a', size: 1, status, progress: 0 })
    const base = { rows: [row('done')], overLimit: false, drafting: false, reading: false, hasValidUrl: () => true }
    expect(filesState({ ...base, rows: [] })).toBe('Empty')
    expect(filesState({ ...base, overLimit: true, rows: [row('uploading')] })).toBe('OverLimit')
    expect(filesState({ ...base, rows: [row('failed'), row('uploading')] })).toBe('Uploading')
    expect(filesState({ ...base, rows: [row('failed')], drafting: true })).toBe('Starting')
    expect(filesState({ ...base, rows: [row('failed'), row('queued')], hasValidUrl: () => false })).toBe('NeedsYou')
    expect(filesState({ ...base, rows: [row('queued')], hasValidUrl: () => false })).toBe('StartFailed')
    expect(filesState({ ...base, reading: true })).toBe('Reading')
    expect(filesState(base)).toBe('Ready')
  })
})
