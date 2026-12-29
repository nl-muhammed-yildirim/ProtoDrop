import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { setSleepFnForTests, stagedHandles, useUploadEngine } from '../../core/upload/UploadEngine'
import { getPlanLimits, resetPlanLimits } from '../../core/upload/planLimits'
import { useFolderDrop } from './folderDrop'
import { resetSendFlowForTests, sendFlow, useSendFlow } from './sendFlowStore'
import * as uploadRun from './uploadRun'
import { landingRows, useUploadRun } from './uploadRun'

// The Azure blob SDK's browser build reads `self` (pitfalls: no `self` global under vitest).
;(globalThis as Record<string, unknown>).self = globalThis

const requests: string[] = []
let finalizeResponder: () => Response | Promise<Response>
let sendResponder: () => Response | Promise<Response>
let planResponder: () => Response | Promise<Response>
let nextFile = 0
let meResponder: () => Response | Promise<Response>
const bodies: Array<{ path: string; text: string }> = []

const json = (status: number, body: unknown): Response => new Response(JSON.stringify(body), { status })
const FINALIZED = { id: 't1', linkId: 'l1', status: 'Draft', expiresAt: 'x', totalBytes: 16, files: [] }
const SENT = { id: 't1', linkId: 'l1', status: 'Active', expiresAt: '2027-02-01T00:00:00Z', totalBytes: 16, fileCount: 1, recipients: ['a@x.com'], scheduledSendAt: null }

function stubWorld(): void {
  vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
    const req = new Request(input as string, init ?? undefined)
    const path = new URL(req.url).pathname
    if (req.url.includes('blob.test')) return new Response(null, { status: 201 })
    requests.push(`${req.method} ${path}`)
    if (req.method === 'POST') bodies.push({ path, text: await req.clone().text() })
    if (path.endsWith('/transfers/draft')) {
      const body = (await req.json()) as { files: unknown[]; draftId?: string }
      return json(201, { draftId: body.draftId ?? 'd1', expiresInSec: 7200, files: body.files.map(() => { nextFile += 1; return { fileId: `f${nextFile}`, uploadUrl: `https://blob.test/c/u${nextFile}?sv=2024&sp=cwr` } }) })
    }
    if (path.endsWith('/finalize')) return finalizeResponder()
    if (path.endsWith('/send')) return sendResponder()
    if (path.endsWith('/billing/plan')) return planResponder()
    if (path.endsWith('/auth/me')) return meResponder()
    return json(404, {})
  })
}

const entry = (n: number): { name: string; size: number; file: File } => ({ name: `f${n}.bin`, size: 16, file: new File(['x'.repeat(16)], `f${n}.bin`) })
const count = (needle: string): number => requests.filter((r) => r.includes(needle)).length
const flow = () => useSendFlow.getState().flow

async function readyWithOneFile(): Promise<void> {
  sendFlow.addFiles([entry(1)])
  await vi.waitFor(() => expect(landingRows().map((r) => r.status)).toEqual(['done']))
}

beforeEach(() => {
  requests.length = 0
  nextFile = 0
  bodies.length = 0
  meResponder = () => json(404, {})
  finalizeResponder = () => json(201, FINALIZED)
  sendResponder = () => json(200, SENT)
  planResponder = () => json(200, { planCode: 'free', features: { scheduling: false } })
  setSleepFnForTests(async () => {})
  useUploadEngine.getState().reset()
  resetSendFlowForTests()
  resetPlanLimits()
  useFolderDrop.setState({ reading: 0 })
  stubWorld()
})
afterEach(() => { vi.unstubAllGlobals() })

describe('T-064-05-02 send flow store', () => {
  it('runs the effects in order: session check, finalize, send', async () => {
    sendFlow.setSession('u1')
    await readyWithOneFile()
    sendFlow.press('email')
    await vi.waitFor(() => expect(flow().s).toBe('Sent'))
    const tail = requests.filter((r) => /billing\/plan|finalize|send/.test(r))
    expect(tail).toHaveLength(3)
    expect(tail[0]).toMatch(/billing\/plan/)
    expect(tail[1]).toMatch(/finalize/)
    expect(tail[2]).toMatch(/\/send$/)
  })

  it('a double press makes one finalize and one send', async () => {
    await readyWithOneFile()
    sendFlow.press('email')
    sendFlow.press('email')
    sendFlow.press('linkOnly')
    await vi.waitFor(() => expect(flow().s).toBe('Sent'))
    expect(count('/finalize')).toBe(1)
    expect(count('/send')).toBe(1)
  })

  it('an early send waits for the upload and then finishes by itself, with no list mounted', async () => {
    let release!: () => void
    const gate = new Promise<void>((r) => { release = r })
    const real = globalThis.fetch
    vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit) => {
      if (String(input).includes('blob.test')) await gate
      return real(input, init)
    })
    sendFlow.addFiles([entry(1)])
    await vi.waitFor(() => expect(useUploadRun.getState().draftId).toBe('d1'))
    sendFlow.press('linkOnly')
    expect(flow().s).toBe('Waiting')
    expect(count('/finalize')).toBe(0)
    release()
    await vi.waitFor(() => expect(flow().s).toBe('Sent'))
    expect(count('/finalize')).toBe(1)
  })

  it('Waiting: the press retries the stopped row, the draft for the other row is refused again: the first uploads, the second ends in StartFailed', async () => {
    const baseFetch = globalThis.fetch
    let refuse = false
    let blobStatus = 400
    vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
      const url = String(input instanceof Request ? input.url : input)
      if (url.includes('blob.test')) return new Response(null, { status: blobStatus })
      if (refuse && url.endsWith('/transfers/draft')) return json(429, { code: 'RATE_LIMITED', status: 429 })
      return baseFetch(input, init)
    })
    sendFlow.addFiles([entry(1)])
    await vi.waitFor(() => expect(landingRows().map((r) => r.status)).toEqual(['failed']))
    refuse = true
    sendFlow.addFiles([entry(2)])
    await vi.waitFor(() => expect(useUploadRun.getState().cause).toBe('rate'))
    blobStatus = 201
    sendFlow.press('linkOnly') // S-05: the stopped row goes back in line first
    await vi.waitFor(() => expect(landingRows().map((r) => r.status)).toEqual(['done', 'queued']))
    expect(flow().s).toBe('Waiting')
    expect(uploadRun.currentFilesState()).toBe('StartFailed')
    expect(useUploadRun.getState().cause).toBe('rate')
  })

  it('link only never emails the typed recipients', async () => {
    let body = ''
    sendResponder = () => json(200, { ...SENT, recipients: [] })
    const real = globalThis.fetch
    vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit) => {
      if (String(input).endsWith('/send')) body = String(init?.body)
      return real(input, init)
    })
    sendFlow.addFiles([entry(1)])
    useSendFlow.getState().setDetails({ recipientsRaw: 'a@x.com, b@x.com', fromName: 'Ann', note: 'Hello' })
    await vi.waitFor(() => expect(landingRows().map((r) => r.status)).toEqual(['done']))
    sendFlow.press('linkOnly')
    await vi.waitFor(() => expect(flow().s).toBe('Sent'))
    const sent = JSON.parse(body) as Record<string, unknown>
    expect(sent.emails).toEqual([])
    expect(sent.senderName).toBe('Ann')
    expect(sent.note).toBe('Hello')
    expect(flow().copyOnSent).toBe(true)
  })

  it('details are locked while waiting and open again after Change details', async () => {
    sendFlow.addFiles([entry(1)])
    useSendFlow.getState().setDetails({ fromName: 'Ann' })
    sendFlow.press('linkOnly')
    if (flow().s === 'Waiting') {
      useSendFlow.getState().setDetails({ fromName: 'Bob' })
      expect(useSendFlow.getState().details.fromName).toBe('Ann')
      sendFlow.changeDetails()
      useSendFlow.getState().setDetails({ fromName: 'Bob' })
      expect(useSendFlow.getState().details.fromName).toBe('Bob')
    }
  })

  it('files staged on a contributor page cause no draft request, no upload and no landing row', async () => {
    useUploadEngine.getState().addFiles([entry(9)])
    await new Promise((r) => setTimeout(r, 20))
    expect(requests).toHaveLength(0)
    expect(useUploadRun.getState().landingIds).toHaveLength(0)
    expect(landingRows()).toHaveLength(0)
  })

  it('files cannot be added once a transfer exists', async () => {
    finalizeResponder = () => json(500, {})
    sendResponder = () => json(200, SENT)
    await readyWithOneFile()
    sendFlow.press('email')
    await vi.waitFor(() => expect(flow().transfer.kind).toBe('unknown'))
    expect(sendFlow.addFiles([entry(2)])).toBe(false)
    expect(landingRows()).toHaveLength(1)
    expect(stagedHandles.size).toBeGreaterThan(0)
  })

  it('finalize unknown: the repeat uses the same key and the same body', async () => {
    const seen: Array<{ key: string | null; body: string }> = []
    finalizeResponder = () => json(502, {})
    const real = globalThis.fetch
    vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit) => {
      if (String(input).endsWith('/finalize')) seen.push({ key: new Headers(init?.headers).get('Idempotency-Key'), body: String(init?.body) })
      return real(input, init)
    })
    await readyWithOneFile()
    sendFlow.press('email')
    await vi.waitFor(() => expect(flow().transfer.kind).toBe('unknown'))
    finalizeResponder = () => json(201, FINALIZED)
    sendFlow.press('email')
    await vi.waitFor(() => expect(flow().s).toBe('Sent'))
    expect(seen).toHaveLength(2)
    expect(seen[1]).toEqual(seen[0])
  })

  it('send unknown: Try again repeats the same key and body', async () => {
    const seen: Array<{ key: string | null; body: string }> = []
    sendResponder = () => json(500, { code: 'INTERNAL', status: 500 })
    const real = globalThis.fetch
    vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit) => {
      if (String(input).endsWith('/send')) seen.push({ key: new Headers(init?.headers).get('Idempotency-Key'), body: String(init?.body) })
      return real(input, init)
    })
    await readyWithOneFile()
    sendFlow.press('email')
    await vi.waitFor(() => expect(flow().s).toBe('Unconfirmed'))
    sendResponder = () => json(200, SENT)
    sendFlow.tryAgain()
    await vi.waitFor(() => expect(flow().s).toBe('Sent'))
    expect(seen).toHaveLength(2)
    expect(seen[1]).toEqual(seen[0])
  })

  it('Leave while sending lets the request finish, then resets', async () => {
    let release!: () => void
    const gate = new Promise<void>((r) => { release = r })
    sendResponder = async () => { await gate; return json(200, SENT) }
    await readyWithOneFile()
    sendFlow.press('email')
    await vi.waitFor(() => expect(flow().s).toBe('Sending'))
    sendFlow.leave()
    expect(flow().s).toBe('Sending')
    expect(landingRows()).toHaveLength(1)
    release()
    await vi.waitFor(() => expect(flow().s).toBe('Editing'))
    expect(landingRows()).toHaveLength(0)
    expect(useSendFlow.getState().details.recipientsRaw).toBe('')
  })

  it('a session change while waiting turns sending off; a lost session before finalize stops it', async () => {
    sendFlow.setSession('u1')
    sendFlow.addFiles([entry(1)])
    sendFlow.press('email')
    expect(flow().s).toBe('Waiting')
    sendFlow.setSession(null)
    expect(flow().s).toBe('Editing')
    expect(flow().notice?.kind).toBe('accountChanged')
    // signed in, ready, the plan read answers 401
    sendFlow.setSession('u2')
    planResponder = () => json(401, { code: 'UNAUTHENTICATED' })
    await vi.waitFor(() => expect(landingRows().map((r) => r.status)).toEqual(['done']))
    sendFlow.press('email')
    await vi.waitFor(() => expect(flow().notice?.kind).toBe('signedOut'))
    expect(count('/finalize')).toBe(0)
    expect(useSendFlow.getState().sessionLostTick).toBe(1)
  })

  describe('scheduling', () => {
    const plan = (scheduling: boolean) => () => json(200, { planCode: 'pro', features: { scheduling }, scheduleWindow: { minMinutes: 5, maxDays: 14 } })

    it('a new mount does not read again', async () => {
      planResponder = plan(true)
      await sendFlow.ensureScheduling()
      await sendFlow.ensureScheduling()
      expect(count('billing/plan')).toBe(1)
      expect(useSendFlow.getState().scheduling).toEqual({ allowed: true, window: { minMinutes: 5, maxDays: 14 }, failed: false })
    })

    it('a failed read keeps the mode and the time, and a press after it reads again', async () => {
      planResponder = () => json(503, {})
      useSendFlow.getState().setDetails({ sendMode: 'schedule', scheduleLocal: '2027-03-01T10:00', recipientsRaw: 'a@x.com' })
      await sendFlow.ensureScheduling()
      expect(useSendFlow.getState().scheduling.failed).toBe(true)
      expect(useSendFlow.getState().details).toMatchObject({ sendMode: 'schedule', scheduleLocal: '2027-03-01T10:00' })
      sendFlow.addFiles([entry(1)])
      await vi.waitFor(() => expect(landingRows().map((r) => r.status)).toEqual(['done']))
      planResponder = plan(true)
      sendFlow.press('email')
      expect(flow().notice?.kind).toBe('planNotChecked')
      await vi.waitFor(() => expect(useSendFlow.getState().scheduling.allowed).toBe(true))
      expect(count('billing/plan')).toBe(2)
    })

    it('spec 5.3: the form opening reads again after a failed read, and not after a success', async () => {
      planResponder = () => json(503, {})
      await sendFlow.ensureScheduling()
      expect(useSendFlow.getState().scheduling.failed).toBe(true)
      planResponder = plan(true)
      await sendFlow.ensureScheduling() // the form opens again
      expect(count('billing/plan')).toBe(2)
      expect(useSendFlow.getState().scheduling).toEqual({ allowed: true, window: { minMinutes: 5, maxDays: 14 }, failed: false })
      await sendFlow.ensureScheduling() // a success is kept
      expect(count('billing/plan')).toBe(2)
    })

    it('m1: the schedule error ends when the time or the mode changes, and not for other fields', async () => {
      planResponder = plan(true)
      await sendFlow.ensureScheduling()
      useSendFlow.getState().setDetails({ sendMode: 'schedule', scheduleLocal: '2020-01-01T10:00', recipientsRaw: 'a@x.com' })
      await readyWithOneFile()
      sendFlow.press('email')
      expect(flow().fieldError).toEqual({ field: 'schedule-at', schedule: 'tooSoon' })
      useSendFlow.getState().setDetails({ note: 'hello' })
      expect(flow().fieldError).not.toBeNull() // another field does not end it
      useSendFlow.getState().setDetails({ scheduleLocal: new Date(Date.now() + 86_400_000).toISOString().slice(0, 16) }) // tomorrow: inside the window
      expect(flow().fieldError).toBeNull()
    })

    it('m1: a change of the send mode ends the schedule error too', async () => {
      planResponder = plan(true)
      await sendFlow.ensureScheduling()
      useSendFlow.getState().setDetails({ sendMode: 'schedule', scheduleLocal: '2020-01-01T10:00', recipientsRaw: 'a@x.com' })
      await readyWithOneFile()
      sendFlow.press('email')
      expect(flow().fieldError).toEqual({ field: 'schedule-at', schedule: 'tooSoon' })
      useSendFlow.getState().setDetails({ sendMode: 'now' })
      expect(flow().fieldError).toBeNull()
    })

    it('a read "not allowed" stops the press; link only still works', async () => {
      planResponder = plan(false)
      await sendFlow.ensureScheduling()
      useSendFlow.getState().setDetails({ sendMode: 'schedule', scheduleLocal: '2027-03-01T10:00', recipientsRaw: 'a@x.com' })
      await readyWithOneFile()
      sendFlow.press('email')
      expect(flow()).toMatchObject({ s: 'Editing', notice: { kind: 'scheduleNotAllowed' } })
      expect(count('/finalize')).toBe(0)
      sendFlow.press('linkOnly')
      await vi.waitFor(() => expect(flow().s).toBe('Sent'))
    })
  })
})

describe('T-040-04-02 sending workspace', () => {
  const ORG_LIMITS = { maxTransferSize: 107374182400, maxSingleFile: 107374182400, retentionDays: 90, maxEmails: 200, storageQuota: 1099511627776, activeTransfersMax: null }
  const memberMe = (userId = 'u1') => () => json(200, { userId, workspace: { id: 'w1', name: 'General', planCode: 'business', limits: ORG_LIMITS } })
  const bodyOf = (suffix: string): Record<string, unknown> => JSON.parse(bodies.find((b) => b.path.endsWith(suffix))!.text) as Record<string, unknown>

  it('member: setSession loads the workspace and the pre-check uses the org limits', async () => {
    meResponder = memberMe()
    sendFlow.setSession('u1')
    await vi.waitFor(() => expect(useSendFlow.getState().workspace?.name).toBe('General'))
    expect(getPlanLimits().maxTransferSize).toBe(ORG_LIMITS.maxTransferSize)
    expect(useSendFlow.getState().limitsTick).toBeGreaterThan(0)
  })

  it('member: the send body has no personal key', async () => {
    meResponder = memberMe()
    sendFlow.setSession('u1')
    await vi.waitFor(() => expect(useSendFlow.getState().workspace).not.toBeNull())
    await readyWithOneFile()
    sendFlow.press('linkOnly')
    await vi.waitFor(() => expect(flow().s).toBe('Sent'))
    for (const suffix of ['/transfers/draft', '/finalize', '/send']) expect('personal' in bodyOf(suffix), suffix).toBe(false)
  })

  it('personal toggle: personal limits again; draft, finalize and send bodies carry personal true', async () => {
    meResponder = memberMe()
    sendFlow.setSession('u1')
    await vi.waitFor(() => expect(useSendFlow.getState().workspace).not.toBeNull())
    useSendFlow.getState().setDetails({ personal: true })
    expect(getPlanLimits().maxTransferSize).not.toBe(ORG_LIMITS.maxTransferSize)
    await readyWithOneFile()
    sendFlow.press('linkOnly')
    await vi.waitFor(() => expect(flow().s).toBe('Sent'))
    for (const suffix of ['/transfers/draft', '/finalize', '/send']) expect(bodyOf(suffix).personal, suffix).toBe(true)
    useSendFlow.getState().setDetails({ personal: false })
  })

  it('personal flag is cleared by a session change: no body carries personal', async () => {
    meResponder = memberMe()
    sendFlow.setSession('u1')
    await vi.waitFor(() => expect(useSendFlow.getState().workspace).not.toBeNull())
    useSendFlow.getState().setDetails({ personal: true })
    meResponder = () => json(200, { id: 'u2', email: 'u2@x.com' })
    sendFlow.setSession('u2')
    await readyWithOneFile()
    sendFlow.press('linkOnly')
    await vi.waitFor(() => expect(flow().s).toBe('Sent'))
    for (const suffix of ['/transfers/draft', '/finalize', '/send']) expect('personal' in bodyOf(suffix), suffix).toBe(false)
  })

  it('no workspace: workspace null, personal limits, no personal key in any body', async () => {
    sendFlow.setSession('u1')
    await readyWithOneFile()
    sendFlow.press('linkOnly')
    await vi.waitFor(() => expect(flow().s).toBe('Sent'))
    expect(useSendFlow.getState().workspace).toBeNull()
    expect(getPlanLimits().maxTransferSize).not.toBe(ORG_LIMITS.maxTransferSize)
    for (const suffix of ['/transfers/draft', '/finalize', '/send']) expect('personal' in bodyOf(suffix), suffix).toBe(false)
  })

  it('a session change drops the workspace; a late me answer of the old session is ignored', async () => {
    let release!: () => void
    const gate = new Promise<void>((r) => { release = r })
    meResponder = async () => { await gate; return memberMe('u1')() }
    sendFlow.setSession('u1')
    sendFlow.setSession(null)
    release()
    await new Promise((r) => setTimeout(r, 20))
    expect(useSendFlow.getState().workspace).toBeNull()
    expect(getPlanLimits().maxTransferSize).not.toBe(ORG_LIMITS.maxTransferSize)
  })
})
