// @vitest-environment jsdom
import { createElement, Fragment } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import DropZone from './DropZone'
import StagingList from './StagingList'
import { useUploadEngine, setSleepFnForTests, type Draft } from '../../core/upload/UploadEngine'
import { formatBytes } from '../../core/upload/formatBytes'
import { getPlanLimits, resetPlanLimits, setPlanLimits } from '../../core/upload/planLimits'
import { useFinalize } from './finalizeState'
import { useFolderDrop } from './folderDrop'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

// Client mount (not renderToStaticMarkup): the store snapshot is read on first
// commit; SSR would capture the pre-staging state.
function renderClient(el: React.ReactElement): string {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => {
    void root.render(el)
  })
  const html = host.innerHTML
  host.remove()
  return html
}

function stage(name: string, size = 0): string[] {
  return useUploadEngine.getState().addFiles([{ name, size }])
}
// ── T-001-07 harness (local copy of the stub-fetch pattern — no cross-file coupling). ───────────────────────────
 function stubFetch(responder?: (req: Request) => Response | Promise<Response>): void {
   vi.stubGlobal(
     'fetch',
     async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
       // Re-wrap without the SDK's AbortSignal — jsdom realm mismatch: their signal fails `instanceof` against this realm's AbortSignal.
       const req = new Request(typeof input === 'string' ? input : String(input), { method: init?.method ?? 'GET' })
       return responder ? await responder(req) : new Response(null, { status: 201 })
     },
   )
 }

function makeDraft(urls: string[]): Draft {
  return { draftId: 'd1', expiresInSec: 7200, files: urls.map((uploadUrl) => ({ fileId: crypto.randomUUID(), uploadUrl })) }
}

beforeEach(() => {
  useUploadEngine.getState().reset()
  resetPlanLimits() // back to the Free guest defaults between tests.
})

afterEach(() => {
  useFolderDrop.setState({ reading: 0 })
  useFinalize.getState().clear()
})

describe('StagingList', () => {
  it('overall line sits inside the footer directly above Send.; one overall line; visible remove per row (AC-017-1, FR-017-4/5)', () => {
    stage('a.jpg', 3)
    stage('b.jpg', 5)
    const html = renderClient(createElement(StagingList))
    expect(html).toMatch(/<div class="sl-footer"><p class="sl-overall" role="status">[^<]*<\/p><span class="sl-send-wrap"/)
    expect(html.match(/class="sl-overall"/g)).toHaveLength(1)
    expect(html.match(/class="sl-remove"/g)).toHaveLength(2)
    expect(html).toContain('aria-label="Remove a.jpg"')
    expect(html).toContain('aria-label="Remove b.jpg"')
  })

  it('renders one row per staged file; duplicate names both render (EC-001-2)', () => {
    stage('report.pdf', 3)
    stage('report.pdf', 7)
    const html = renderClient(createElement(StagingList))
    expect(html.match(/class="sl-row"/g)).toHaveLength(2)
    // Both rows carry the same name with a title attr for truncation.
    expect(html.match(/title="report\.pdf">report\.pdf/g)).toHaveLength(2)
  })

  it('removing one of two files updates the list and total immediately; Send. stays enabled (AC-001-3)', () => {
    const [idA] = stage('a.bin', 3)
    const [idB] = stage('b.txt', 7)

    expect(renderClient(createElement(StagingList))).toContain('>2 files · 10 B<')

    useUploadEngine.getState().remove(idA) // the ✕ button's onClick is exactly this call.

    const after = renderClient(createElement(StagingList))
    expect(after.match(/class="sl-row"/g)).toHaveLength(1)
    expect(after).toContain('>b.txt</span>')
    expect(after).toContain('>7 B<')
    expect(after).toContain('>1 file · 7 B<')
    // Send. is enabled: no disabled attr on the send button.
    const send = after.match(/class="btn-primary sl-send"[^>]*>/)![0]
    expect(send).not.toContain('disabled')

    useUploadEngine.getState().remove(idB)
  })

  it('a 0-byte row shows "0 B" (EC-001-3)', () => {
    stage('empty.dat', 0)
    const html = renderClient(createElement(StagingList))
    expect(html).toContain('>empty.dat</span>')
    expect(html).toContain('>0 B<') // row size
    expect(html).toContain('>1 file · 0 B<')
  })

  it('Send. is disabled while the list is empty', () => {
    const html = renderClient(createElement(StagingList))
    expect(html).toContain('>0 files · 0 B<')
    const send = html.match(/class="btn-primary sl-send"[^>]*>/)![0]
    expect(send).toContain('disabled=""')
  })

  describe('T-001-04 limit pre-check', () => {
    it('total over MAX_TRANSFER_SIZE: message names the exact limit, Send. disabled (AC-001 shape)', () => {
      const threeGB = 3 * 1024 ** 3 // real staged sizes; the check is pure arithmetic.
      stage('a.bin', threeGB)
      stage('b.bin', threeGB) // total 6.00 GB vs a 5.00 GB limit.

      const html = renderClient(createElement(StagingList))
      expect(html).toContain('>Transfer size 6.00 GB exceeds the 5.00 GB limit. Remove files to continue.<')
      // formatBytes renders "X.00 GB" — assert on its output, not a hand-typed value.
      expect(html).toContain(`exceeds the ${formatBytes(5368709120)} limit`)
      const send = html.match(/class="btn-primary sl-send"[^>]*>/)![0]
      expect(send).toContain('disabled=""') // disabled button: opacity 0.55 + tooltip via wrapper span.
      // No per-file marking: both rows are individually under the per-file limit.
      expect(html.match(/sl-row-over/g)).toBeNull()
    })

    it('a single oversized row is marked and the per-file limit is named (exit check 2)', () => {
      setPlanLimits({ ...getPlanLimits(), maxTransferSize: 5368709120, maxSingleFile: 4 * 1024 ** 3 }) // a stricter per-file cap.
      stage('big.bin', 5 * 1024 ** 3) // over the per-file limit only (total still in range).

      const html = renderClient(createElement(StagingList))
      expect(html).toContain('>This file exceeds the 4.00 GB per-file limit. Remove it to continue.<')
      // The row is exactly the one staged <li>, marked.
      const rows = html.match(/<li class="sl-row[^"]*"/g)!
      expect(rows).toHaveLength(1)
      expect(rows[0]).toContain('sl-row-over')
    })

    it('removing files until the list fits clears the message and re-enables Send. (exit check 3)', () => {
      const threeGB = 3 * 1024 ** 3
      stage('a.bin', threeGB)
      const [idB] = stage('b.bin', threeGB) // over the limit with both staged.

      expect(renderClient(createElement(StagingList))).toContain('>Transfer size')

      useUploadEngine.getState().remove(idB) // the ✕ button's onClick is exactly this call.

      const after = renderClient(createElement(StagingList))
      expect(after).not.toContain('sl-limit-msg') // message cleared.
      const send = after.match(/class="btn-primary sl-send"[^>]*>/)![0]
      expect(send).not.toContain('disabled=""') // Send. re-enabled; list non-empty and in range.
    })
  })
  describe('T-001-07 progress (FR-001-5)', () => {
    const tick = (ms = 0) => new Promise<void>((r) => setTimeout(r, ms))
    // Poll until A's status is 'done' — B is guaranteed in flight by then (A completes only after B's stage fetch issued).
    async function waitUntilDone(id: string): Promise<void> {
      for (let i = 0; i < 500 && useUploadEngine.getState().files.find((f) => f.id === id)?.status !== 'done'; i++) await tick(10)
    }

    it('rows show a live byte-based percentage and the overall line shows combined progress (AC-001-1)', async () => {
      stubFetch((req) => (req.url.includes('/b?') ? new Promise<Response>(() => {}) : new Response(null, { status: 201 }))) // B's fetch never settles: it stays in flight.
      const [idA] = useUploadEngine.getState().addFiles([
        { name: 'a.bin', size: 48, file: new File(['x'.repeat(48)], 'a.bin') },
        { name: 'b.bin', size: 48, file: new File(['y'.repeat(48)], 'b.bin') },
      ])
      void useUploadEngine.getState().start(makeDraft([`https://host/c/a?sv=2024&sp=cwr`, `https://host/c/b?sv=2024&sp=cwr`]))
      await waitUntilDone(idA) // capture while B is still uploading.

      const overall = useUploadEngine.getState().overall // read synchronously — no await between render and this line, so the bytes cannot move.
      const html = renderClient(createElement(StagingList))
      const rowB = html.split('<li class="sl-row')[2]! // A (1) is done, B (2) in flight — its percent reflects live bytes so far.
      expect(rowB).toMatch(/class="sl-size">[^<]+ of 48 B</) // live "X of Y" status text.
      expect(rowB).toContain('class="sl-progress-track" aria-hidden="true"') // the 8 px track is hidden from AT — the status text carries the value.
      expect(html).toContain(`Uploading… ${formatBytes(overall.sentBytes)} of ${formatBytes(overall.totalBytes)}`)
    })

    it('a completed row shows the done check while the next row begins filling (exit check 2)', async () => {
      stubFetch((req) => (req.url.includes('/b?') ? new Promise<Response>(() => {}) : new Response(null, { status: 201 }))) // B's fetch never settles.
      const [idA] = useUploadEngine.getState().addFiles([
        { name: 'a.bin', size: 48, file: new File(['x'.repeat(48)], 'a.bin') },
        { name: 'b.bin', size: 48, file: new File(['y'.repeat(48)], 'b.bin') },
      ])
      void useUploadEngine.getState().start(makeDraft([`https://host/c/a?sv=2024&sp=cwr`, `https://host/c/b?sv=2024&sp=cwr`]))
      await waitUntilDone(idA) // A done, B in flight — the engine loop is mid-run.

      const html = renderClient(createElement(StagingList))
      const rows = html.split('<li class="sl-row').slice(1)
      expect(rows[0]!).toContain('sl-size-done') // A: "Uploaded" status.
      expect(rows[0]!).not.toContain('aria-label="Remove b.bin"') // row 1 is really a's row, not the other one.
      expect(rows[1]!).toContain('class="sl-progress-track"') // B begins filling — no polling: this came from store transitions alone.
      expect(rows[1]!).not.toContain('sl-size-done')
    })

    it('the polite status region changes only at block boundaries — no per-byte spam (F-TRF-016-3)', async () => {
      const seen = new Set<string>() // distinct overall byte pairs across the whole run.
      const unsub = useUploadEngine.subscribe((s) => seen.add(`${s.overall.sentBytes}:${s.overall.totalBytes}`))
      const n = 4
      stubFetch()
      const entries: { name: string; size: number; file: File }[] = []
      for (let i = 0; i < n; i++) entries.push({ name: `f${i}.bin`, size: 48, file: new File(['x'.repeat(48)], `f${i}.bin`) })
      useUploadEngine.getState().addFiles(entries)
      const urls = Array.from({ length: n }, (_, i) => `https://host/c/f${i}?sv=2024&sp=cwr`)
      await useUploadEngine.getState().start(makeDraft(urls))
      unsub()

      expect(seen.size).toBeLessThanOrEqual(n + 1) // one new byte value per file completion — never per byte.
    })
  })
  describe('T-001-08 row-local failure + Retry (FR-001-6)', () => {
    const killBlock = (req: Request, mark: string) => req.url.includes('comp=block') && !req.url.includes('comp=blocklist') && req.url.includes(mark) // the local stub keeps no capture — filter by URL shape.

    it('a failed row turns --danger with "Upload stopped…" and a Retry button; sibling rows are unaffected (AC-001-3)', async () => {
      setSleepFnForTests(async () => {}) // backoff delay-injected here too — the real 7.5 s schedule would blow the timeout.
      stubFetch((req) => (killBlock(req, '/a?') ? new Response('gone', { status: 404 }) : new Response(null, { status: 201 }))) // A's block dies 5 times; B is untouched.
      const [idA] = useUploadEngine.getState().addFiles([
        { name: 'a.bin', size: 48, file: new File(['x'.repeat(48)], 'a.bin') },
        { name: 'b.bin', size: 48, file: new File(['y'.repeat(48)], 'b.bin') },
      ])
      await useUploadEngine.getState().start(makeDraft([`https://host/c/a?sv=2024&sp=cwr`, `https://host/c/b?sv=2024&sp=cwr`])) // start settles: A failed, B done.

      const rows = renderClient(createElement(StagingList)).split('<li class="sl-row')
      expect(rows[1]!).toContain('sl-row-failed"') // the failure marker is on the row's <li> only while status === 'failed'.
      expect(rows[1]!).toContain('>Upload stopped. The other files are not affected.<') // the FR-001-6 text (rendered in --danger via .sl-failed-msg).
      expect(rows[1]!).toContain('class="sl-retry"')
      expect(rows[1]!).toContain('aria-label="Retry a.bin"')
      void idA // the row identity is proven by its aria-label and the sibling checks below.
      expect(rows[2]!).not.toContain('sl-row-failed') // B: unaffected — row-local failure (FR-001-6).
      expect(rows[2]!).toContain('sl-size-done')
    })

    it('pressing Retry re-enters the engine — the danger text and button leave once the file is done', async () => {
      setSleepFnForTests(async () => {})
      let kill = true
      stubFetch((req) => (kill && killBlock(req, '/a?') ? new Response('gone', { status: 404 }) : new Response(null, { status: 201 })))
      const [idA] = useUploadEngine.getState().addFiles([{ name: 'a.bin', size: 48, file: new File(['x'.repeat(48)], 'a.bin') }])
      await useUploadEngine.getState().start(makeDraft([`https://host/c/a?sv=2024&sp=cwr`]))
      expect(renderClient(createElement(StagingList))).toContain('class="sl-failed-msg"') // failed row before the retry.

      kill = false // network back — the Retry button's onClick is exactly this call (FR-001-5 resume).
      await useUploadEngine.getState().retry(idA)

      const after = renderClient(createElement(StagingList))
      expect(after).not.toContain('sl-failed-msg') // danger text gone — the row left the failed state.
      expect(after).not.toContain('class="sl-retry"')
      expect(after).toContain('>100%<') // progress restored to full via resume, not reset.
    })

    it('a blob-503 failure after the retry ladder shows "Storage temporarily unavailable — retry." + Retry; siblings unaffected (AC-013-2 block 1)', async () => {
      setSleepFnForTests(async () => {})
      // A's blocks die with 503 five times; B is untouched. The engine's 503 detection reads statusCode/status.
      stubFetch((req) => (killBlock(req, '/a?') ? new Response('Service Unavailable', { status: 503 }) : new Response(null, { status: 201 })))
      const [idA] = useUploadEngine.getState().addFiles([
        { name: 'a.bin', size: 48, file: new File(['x'.repeat(48)], 'a.bin') },
        { name: 'b.bin', size: 48, file: new File(['y'.repeat(48)], 'b.bin') },
      ])
      await useUploadEngine.getState().start(makeDraft([`https://host/c/a?sv=2024&sp=cwr`, `https://host/c/b?sv=2024&sp=cwr`]))

      const rows = renderClient(createElement(StagingList)).split('<li class="sl-row')
      expect(rows[1]!).toContain('>Storage temporarily unavailable — retry.<') // the FR-013-3 degraded copy (TA-8.5 keys).
      expect(rows[1]!).toContain('aria-live="polite"') // polite announcement on the row state text (F-TRF-016-3).
      expect(rows[1]!).toContain('class="sl-retry"') // per-file Retry button.
      expect(rows[1]!).toContain('aria-label="Retry a.bin"')
      void idA // row identity proven by the aria-label + sibling checks below.
      expect(rows[2]!).not.toContain('sl-row-failed') // B: unaffected — row-local state (FR-013-3).
      expect(rows[2]!).toContain('sl-size-done')
    })

    it('a successful retry clears the degraded state — no error message, no flag (EC-013-2)', async () => {
      setSleepFnForTests(async () => {})
      let kill = true
      stubFetch((req) => (kill && killBlock(req, '/a?') ? new Response('Service Unavailable', { status: 503 }) : new Response(null, { status: 201 })))
      const [idA] = useUploadEngine.getState().addFiles([{ name: 'a.bin', size: 48, file: new File(['x'.repeat(48)], 'a.bin') }])
      await useUploadEngine.getState().start(makeDraft([`https://host/c/a?sv=2024&sp=cwr`]))
      expect(useUploadEngine.getState().files.find((f) => f.id === idA)?.isBlobUnavailable).toBe(true) // the flag is set on the row.

      kill = false // network back — the Retry button's onClick is exactly this call.
      await useUploadEngine.getState().retry(idA)

      const file = useUploadEngine.getState().files.find((f) => f.id === idA)
      expect(file?.status).toBe('done')
      expect(file?.isBlobUnavailable).toBe(false) // EC-013-2: the state self-clears on success.
      const after = renderClient(createElement(StagingList))
      expect(after).not.toContain('Storage temporarily unavailable — retry.') // degraded copy gone.
      expect(after).toContain('>100%<')
    })
  })

  describe('send flow sends the session cookie (plan limits follow the signed-in user)', () => {
    it('draft and finalize POSTs carry credentials: "include"; the blob upload does not go through fetch with credentials', async () => {
      stage('a.bin', 3)
      const seen: Array<{ url: string; method: string; credentials?: RequestCredentials }> = []
      vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
        const url = String(input)
        seen.push({ url, method: init?.method ?? 'GET', credentials: init?.credentials })
        const body = url.endsWith('/finalize')
          ? { id: 't1', linkId: 'Ab3dEf5g', status: 'Draft', expiresAt: '2026-01-01T00:00:00Z', totalBytes: 3, files: [] }
          : makeDraft(['http://127.0.0.1:10000/devstoreaccount1/staging/x?st=2026-01-01T00:00:00Z&se=2026-01-02T00:00:00Z'])
        return new Response(JSON.stringify(body), { status: url.endsWith('/finalize') ? 200 : 201, headers: { 'Content-Type': 'application/json' } })
      })
      // Skip the real blob PUT: mark every staged file done so send() proceeds to finalize.
      const realStart = useUploadEngine.getState().start
      useUploadEngine.setState({
        start: async () => {
          useUploadEngine.setState((s) => ({ files: s.files.map((f) => ({ ...f, status: 'done' as const })) }))
        },
      })
      try {
        const host = document.createElement('div')
        document.body.appendChild(host)
        const root = createRoot(host)
        act(() => { void root.render(createElement(StagingList)) })
        const send = host.querySelector('.sl-send') as HTMLButtonElement
        await act(async () => { send.click() })
        await act(async () => {
          await vi.waitFor(() => {
            if (!seen.some((c) => c.url.endsWith('/finalize'))) throw new Error('finalize not called yet')
          })
        })

        const draft = seen.find((c) => c.url.endsWith('/api/v1/transfers/draft'))
        const fin = seen.find((c) => c.url.endsWith('/finalize'))
        expect(draft?.method).toBe('POST')
        expect(draft?.credentials).toBe('include')
        expect(fin?.method).toBe('POST')
        expect(fin?.credentials).toBe('include')
        host.remove()
      } finally {
        useUploadEngine.setState({ start: realStart })
      }
    })

    it('a production (non-Azurite) uploadUrl reaches the engine start() verbatim (CHORE-staging-blockers)', async () => {
      useFinalize.getState().clear() // the previous send-flow test left a finalized transfer (LinkScreen) in the shared store
      stage('a.bin', 3)
      const PROD = 'https://acct.blob.core.windows.net/staging/x?sv=2024&sp=cwr&sig=abc'
      vi.stubGlobal('fetch', async (input: RequestInfo | URL): Promise<Response> => {
        const url = String(input)
        const body = url.endsWith('/finalize')
          ? { id: 't1', linkId: 'Ab3dEf5g', status: 'Draft', expiresAt: '2026-01-01T00:00:00Z', totalBytes: 3, files: [] }
          : makeDraft([PROD])
        return new Response(JSON.stringify(body), { status: url.endsWith('/finalize') ? 200 : 201, headers: { 'Content-Type': 'application/json' } })
      })
      const realStart = useUploadEngine.getState().start
      let started: Draft | null = null
      useUploadEngine.setState({
        start: async (d: Draft) => {
          started = d
          useUploadEngine.setState((s) => ({ files: s.files.map((f) => ({ ...f, status: 'done' as const })) }))
        },
      })
      try {
        const host = document.createElement('div')
        document.body.appendChild(host)
        const root = createRoot(host)
        act(() => { void root.render(createElement(StagingList)) })
        const send = host.querySelector('.sl-send') as HTMLButtonElement
        await act(async () => { send.click() })
        await act(async () => {
          await vi.waitFor(() => {
            if (started === null) throw new Error('start not called yet')
          })
        })
        expect((started as unknown as Draft).files[0]?.uploadUrl).toBe(PROD)
        host.remove()
      } finally {
        useUploadEngine.setState({ start: realStart })
      }
    })
  })

  describe('T-064-03-01: guest wiring to the link screen', () => {
    const mountFinalized = async (guest: boolean | undefined): Promise<HTMLDivElement> => {
      vi.stubGlobal('fetch', async () => new Response(JSON.stringify({
        id: '1', linkId: 'Ab3dEf5g', status: 'Active', expiresAt: '2026-12-31T00:00:00Z', totalBytes: 0, fileCount: 0, recipients: [], scheduledSendAt: null,
      }), { status: 201 }))
      useFinalize.getState().setFinalized({ id: '1', linkId: 'Ab3dEf5g', status: 'Draft', expiresAt: '2026-12-31T00:00:00Z', totalBytes: 0, files: [] })
      const host = document.createElement('div')
      document.body.appendChild(host)
      const root = createRoot(host)
      act(() => { void root.render(guest === true ? createElement(StagingList as React.FC<{ guest?: boolean }>, { guest: true }) : createElement(StagingList)) })
      await act(async () => { await Promise.resolve() })
      await act(async () => { (Array.from(host.querySelectorAll('button')).find((b) => b.textContent === 'Send transfer') as HTMLButtonElement).click() })
      await act(async () => { await Promise.resolve() })
      return host
    }

    it('guest forwards to LinkScreen: the sent screen shows the sign-up invite', async () => {
      const host = await mountFinalized(true)
      expect(host.querySelector('.ls-invite')).not.toBeNull()
      host.remove()
      vi.unstubAllGlobals()
    })

    it('no guest prop: no invite on the sent screen', async () => {
      const host = await mountFinalized(undefined)
      expect(host.querySelector('.ls-heading')?.textContent).toBe('Your link is ready to share.')
      expect(host.querySelector('.ls-invite')).toBeNull()
      host.remove()
      vi.unstubAllGlobals()
    })
  })

  describe('CHORE-folder-drop: Send waits for a running folder walk', () => {
    function mountLive(): { host: HTMLElement; unmount: () => void } {
      const host = document.createElement('div')
      document.body.appendChild(host)
      const root = createRoot(host)
      act(() => { root.render(createElement(StagingList)) })
      return { host, unmount: () => { act(() => root.unmount()); host.remove() } }
    }

    it('Send. is disabled while a walk runs and enabled again at zero', () => {
      stage('a.bin', 3)
      const { host, unmount } = mountLive()
      try {
        const send = host.querySelector('.sl-send') as HTMLButtonElement
        expect(send.disabled).toBe(false)
        act(() => { useFolderDrop.setState({ reading: 1 }) })
        expect(send.disabled).toBe(true)
        act(() => { useFolderDrop.setState({ reading: 0 }) })
        expect(send.disabled).toBe(false)
      } finally { unmount() }
    })

    it('Try again is disabled in the finalize-error state while a walk runs', () => {
      stage('a.bin', 3)
      act(() => { useFinalize.getState().setFinalizeError(true) })
      const { host, unmount } = mountLive()
      try {
        const retry = host.querySelector('.sl-send') as HTMLButtonElement
        expect(retry.textContent).toBe('Try again')
        expect(retry.disabled).toBe(false)
        act(() => { useFolderDrop.setState({ reading: 2 }) })
        expect(retry.disabled).toBe(true)
        act(() => { useFolderDrop.setState({ reading: 0 }) })
        expect(retry.disabled).toBe(false)
      } finally { unmount() }
    })
  })
})

// ---- CHORE-folder-drop review round 1: the real DropZone drives the real Send gate ----

interface DropEntryLike {
  name: string
  isDirectory: boolean
  file?(ok: (file: File) => void, fail: (error: unknown) => void): void
  createReader?(): { readEntries(ok: (entries: DropEntryLike[]) => void, fail: (error: unknown) => void): void }
}

/** A held callback: the walk waits on `wait` until the test calls `release`. */
function gate(): { wait: Promise<void>; release: () => void } {
  let release = (): void => {}
  const wait = new Promise<void>((resolve) => { release = resolve })
  return { wait, release }
}

const later = (fn: () => void): void => queueMicrotask(fn)

function leaf(name: string, held?: { wait: Promise<void> }): DropEntryLike {
  return {
    name,
    isDirectory: false,
    file(ok) {
      const reply = (): void => later(() => ok(new File(['x'], name)))
      if (held) void held.wait.then(reply)
      else reply()
    },
  }
}

/** A folder; `held` delays its first readEntries reply. */
function folder(name: string, children: DropEntryLike[], held?: { wait: Promise<void> }): DropEntryLike {
  return {
    name,
    isDirectory: true,
    createReader() {
      let call = 0
      return {
        readEntries(ok) {
          const first = call++ === 0
          const reply = (): void => later(() => ok(first ? children : []))
          if (held && first) void held.wait.then(reply)
          else reply()
        },
      }
    },
  }
}

function dropFolder(entry: DropEntryLike): void {
  const event = new Event('drop', { bubbles: true, cancelable: true })
  const items = [{ kind: 'file', getAsFile: () => new File([], entry.name), webkitGetAsEntry: () => entry }]
  Object.defineProperty(event, 'dataTransfer', { value: { types: ['Files'], files: [new File([], entry.name)], dropEffect: 'none', items } })
  act(() => { document.body.dispatchEvent(event) })
}

async function settle(): Promise<void> {
  await act(async () => { await new Promise<void>((resolve) => setTimeout(resolve, 0)) })
}

describe('CHORE-folder-drop: the real DropZone gates the real Send', () => {
  const mounted: Array<() => void> = []

  function mountBoth(): { host: HTMLElement; unmount: () => void } {
    const host = document.createElement('div')
    document.body.appendChild(host)
    const root = createRoot(host)
    act(() => { root.render(createElement(Fragment, null, createElement(DropZone), createElement(StagingList))) })
    let done = false
    const unmount = (): void => {
      if (done) return
      done = true
      act(() => root.unmount())
      host.remove()
    }
    mounted.push(unmount)
    return { host, unmount }
  }

  afterEach(() => {
    for (const u of mounted.splice(0)) u()
    vi.unstubAllGlobals()
    useFolderDrop.setState({ reading: 0 })
  })

  const send = (host: HTMLElement): HTMLButtonElement => host.querySelector('.sl-send') as HTMLButtonElement
  const rowCount = (): number => useUploadEngine.getState().files.length

  it('a held walk disables Send; its end stages the rows and enables Send', async () => {
    stage('a.bin', 3)
    const { host } = mountBoth()
    expect(send(host).disabled).toBe(false)
    const held = gate()
    dropFolder(folder('d', [leaf('inner.txt')], held))
    expect(send(host).disabled).toBe(true)
    held.release()
    await settle()
    expect(rowCount()).toBe(2)
    expect(send(host).disabled).toBe(false)
    expect(useFolderDrop.getState().reading).toBe(0)
  })

  it('two overlapping walks: Send stays disabled until the last one ends', async () => {
    stage('a.bin', 3)
    const { host } = mountBoth()
    const first = gate()
    const second = gate()
    dropFolder(folder('one', [leaf('1.txt')], first))
    dropFolder(folder('two', [leaf('2.txt')], second))
    first.release()
    await settle()
    expect(rowCount()).toBe(2)
    expect(send(host).disabled).toBe(true)
    second.release()
    await settle()
    expect(rowCount()).toBe(3)
    expect(send(host).disabled).toBe(false)
  })

  it('unmounting mid-walk frees Send after a remount; the old walk adds nothing and never goes below zero', async () => {
    stage('a.bin', 3)
    const first = mountBoth()
    const held = gate()
    dropFolder(folder('d', [leaf('inner.txt')], held))
    first.unmount()
    const again = mountBoth()
    expect(send(again.host).disabled).toBe(false)
    held.release()
    await settle()
    expect(rowCount()).toBe(1)
    expect(send(again.host).disabled).toBe(false)
    expect(useFolderDrop.getState().reading).toBe(0)
  })

  it('a file read finishing after the unmount stages nothing and leaves reading at zero', async () => {
    stage('a.bin', 3)
    const first = mountBoth()
    const held = gate()
    dropFolder(folder('d', [leaf('inner.txt', held)])) // the folder is fully listed; only the last file() is pending
    await settle()
    expect(useFolderDrop.getState().reading).toBe(1)
    first.unmount()
    held.release()
    await settle()
    expect(rowCount()).toBe(1)
    expect(useFolderDrop.getState().reading).toBe(0)
  })

  it('send() itself refuses while a walk runs, even when the DOM button is still enabled', () => {
    stage('a.bin', 3)
    const fetchSpy = vi.fn(async () => new Response(null, { status: 500 }))
    vi.stubGlobal('fetch', fetchSpy)
    const { host } = mountBoth()
    act(() => { // the walk starts and the click lands in the same tick, before React re-renders the button
      useFolderDrop.setState({ reading: 1 })
      expect(send(host).disabled).toBe(false)
      send(host).click()
    })
    expect(fetchSpy).not.toHaveBeenCalled()
  })

  it('Try again refuses the same way in the finalize-error state', () => {
    stage('a.bin', 3)
    act(() => { useFinalize.getState().setFinalizeError(true) })
    const fetchSpy = vi.fn(async () => new Response(null, { status: 500 }))
    vi.stubGlobal('fetch', fetchSpy)
    const { host } = mountBoth()
    act(() => {
      useFolderDrop.setState({ reading: 1 })
      expect(send(host).disabled).toBe(false)
      send(host).click()
    })
    expect(fetchSpy).not.toHaveBeenCalled()
  })

  it('a throw while staging still ends the walk: reading returns to zero and Send is enabled', async () => {
    stage('a.bin', 3)
    const { host } = mountBoth()
    const realAdd = useUploadEngine.getState().addFiles
    let thrown = false
    useUploadEngine.setState({
      addFiles: (entries) => {
        if (!thrown) { thrown = true; throw new Error('staging failed') }
        return realAdd(entries)
      },
    })
    const seen: unknown[] = []
    const saved = process.listeners('unhandledRejection')
    process.removeAllListeners('unhandledRejection') // the rejection is deliberate; production leaves it to the global handler
    process.on('unhandledRejection', (reason) => { seen.push(reason) })
    try {
      dropFolder(folder('d', [leaf('inner.txt')]))
      await settle()
      await settle()
    } finally {
      process.removeAllListeners('unhandledRejection')
      for (const l of saved) process.on('unhandledRejection', l)
      useUploadEngine.setState({ addFiles: realAdd })
    }
    expect(seen).toHaveLength(1)
    expect(useFolderDrop.getState().reading).toBe(0)
    expect(send(host).disabled).toBe(false)
  })
})

// ---- CHORE-landing-resend: a second Send continues the kept draft; the real engine uploads through a stubbed fetch ----

describe('CHORE-landing-resend: Send after an unfinished send', () => {
  interface Call { kind: 'draft' | 'block' | 'commit' | 'finalize'; draft: string; file: string; body: { files: Array<{ fileId: string; name: string }> } | null; key: string | null }
  type Reply = Response | Error | Promise<Response>
  let calls: Call[] = []
  let drafts = 0
  let broken = new Set<string>() // file names whose block PUTs fail
  let onDraft: (n: number) => Reply | undefined = () => undefined
  let onFinalize: (n: number) => Reply | undefined = () => undefined
  let onBlock: (file: string) => Promise<void> | undefined = () => undefined
  let mounts: Array<() => void> = []

  const reply = (status: number, body: unknown): Response => new Response(JSON.stringify(body), { status })
  const problem = (status: number, code: string): Response => reply(status, { code, status })
  const linked = (): Response => reply(201, { id: 't1', linkId: 'Ab3dEf5g', status: 'Draft', expiresAt: '2027-01-01T00:00:00Z', totalBytes: 3, files: [] })
  const of = (kind: Call['kind'], draft?: string): Call[] => calls.filter((c) => c.kind === kind && (draft === undefined || c.draft === draft))
  const commits = (draft: string): string[] => of('commit', draft).map((c) => c.file)
  const finalized = (i: number): string[] => of('finalize')[i].body!.files.map((f) => f.fileId)
  const counts = (): string => `${of('draft').length} drafts, ${of('commit').length} uploads, ${of('finalize').length} finalizes`
  const done = (): boolean => useFinalize.getState().finalized !== null
  const row = (name: string) => useUploadEngine.getState().files.find((f) => f.name === name)!

  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'], now: new Date('2026-12-01T00:00:00Z') })
    vi.stubGlobal('self', globalThis) // the Azure browser build reads self
    setSleepFnForTests(async () => {})
    calls = []
    drafts = 0
    broken = new Set()
    onDraft = onFinalize = () => undefined
    onBlock = () => undefined
    vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
      const url = String(input)
      const parsed = typeof init?.body === 'string' && url.includes('/api/v1/') ? JSON.parse(init.body) as Call['body'] : null
      const settle = async (answer: Reply | undefined, fallback: () => Response): Promise<Response> => {
        if (answer instanceof Error) throw answer
        return answer === undefined ? fallback() : await answer
      }
      if (url.endsWith('/finalize')) {
        const key = (init?.headers as Record<string, string>)['Idempotency-Key']
        calls.push({ kind: 'finalize', draft: /draft\/(\w+)\/finalize/.exec(url)![1], file: '', body: parsed, key })
        return settle(onFinalize(of('finalize').length), linked)
      }
      if (url.endsWith('/transfers/draft')) {
        const draft = `d${drafts += 1}`
        calls.push({ kind: 'draft', draft, file: '', body: parsed, key: null })
        const names = parsed!.files.map((f) => f.name)
        return settle(onDraft(drafts), () => reply(201, {
          draftId: draft, expiresInSec: 7200,
          files: names.map((n) => ({ fileId: `${draft}-${n}`, uploadUrl: `https://acct.blob.core.windows.net/staging/${draft}/${n}?sv=2024&sig=x` })),
        }))
      }
      const [, draft, file] = /staging\/(\w+)\/([\w.]+)\?/.exec(url)!
      const kind = url.includes('comp=blocklist') ? 'commit' : 'block'
      if (kind === 'block') await onBlock(file)
      if (broken.has(file)) return new Response(null, { status: 403 })
      calls.push({ kind, draft, file, body: null, key: null })
      return new Response(null, { status: 201 })
    })
  })

  afterEach(() => {
    for (const u of mounts.splice(0)) u()
    vi.useRealTimers()
    vi.unstubAllGlobals()
  })

  function add(...names: string[]): void {
    act(() => { useUploadEngine.getState().addFiles(names.map((name) => ({ name, size: 3, file: new File(['abc'], name) }))) })
  }

  function mount(): { host: HTMLElement; unmount: () => void } {
    const host = document.createElement('div')
    document.body.appendChild(host)
    const root = createRoot(host)
    act(() => { root.render(createElement(StagingList)) })
    const unmount = (): void => { act(() => root.unmount()); host.remove() }
    mounts.push(unmount)
    return { host, unmount }
  }

  /** Lets the fetch/SDK promise chains run until nothing changes any more. */
  async function quiet(): Promise<void> {
    await act(async () => {
      for (let same = 0, last = ''; same < 5;) {
        await new Promise<void>((r) => setTimeout(r, 2))
        const now = `${calls.length} ${JSON.stringify(useUploadEngine.getState().files)} ${done()}`
        same = now === last ? same + 1 : 0
        last = now
      }
    })
  }

  async function click(host: HTMLElement, selector = '.sl-send'): Promise<void> {
    act(() => { (host.querySelector(selector) as HTMLButtonElement).click() })
    await quiet()
  }

  const retry = (host: HTMLElement, name: string): Promise<void> => click(host, `[aria-label="Retry ${name}"]`)
  const removeRow = (host: HTMLElement, name: string): Promise<void> => click(host, `[aria-label="Remove ${name}"]`)

  /** a.bin uploaded and b.bin failed under draft d1. */
  async function failB(): Promise<HTMLElement> {
    add('a.bin', 'b.bin')
    broken.add('b.bin')
    const { host } = mount()
    await click(host)
    broken.clear()
    expect(counts()).toBe('1 drafts, 1 uploads, 0 finalizes')
    expect(row('b.bin').status).toBe('failed')
    return host
  }

  it('path 1: finalize 500 -> Try again re-finalizes the same draft with the same key, no PUT', async () => {
    onFinalize = (n) => (n === 1 ? problem(500, 'INTERNAL') : undefined)
    add('a.bin', 'b.bin')
    const { host } = mount()
    await click(host)
    expect(host.textContent).toContain('Try again')
    await click(host)
    expect(counts()).toBe('1 drafts, 2 uploads, 2 finalizes')
    expect(of('finalize').map((c) => c.key)).toEqual(['finalize-d1', 'finalize-d1'])
    expect(of('finalize')[1].body).toEqual(of('finalize')[0].body)
    expect(done()).toBe(true)
  })

  it('path 2: failed row -> Retry -> Send', async () => {
    const host = await failB()
    await retry(host, 'b.bin')
    await click(host)
    expect(counts()).toBe('1 drafts, 2 uploads, 1 finalizes')
    expect(finalized(0)).toEqual(['d1-a.bin', 'd1-b.bin'])
    expect(done()).toBe(true)
  })

  it('path 3: failed row -> Send again (still failing) mints nothing -> Retry -> Send', async () => {
    const host = await failB()
    broken.add('b.bin')
    await click(host)
    expect(counts()).toBe('1 drafts, 1 uploads, 0 finalizes')
    broken.clear()
    await retry(host, 'b.bin')
    await click(host)
    expect(counts()).toBe('1 drafts, 2 uploads, 1 finalizes')
    expect(done()).toBe(true)
  })

  it('Send alone retries the failed row on the kept draft, then finalizes', async () => {
    const host = await failB()
    await click(host)
    expect(counts()).toBe('1 drafts, 2 uploads, 1 finalizes')
    expect(commits('d1')).toEqual(['a.bin', 'b.bin'])
    expect(done()).toBe(true)
  })

  it('path 4: failed row -> remove it -> Send finalizes the rest', async () => {
    const host = await failB()
    await removeRow(host, 'b.bin')
    await click(host)
    expect(counts()).toBe('1 drafts, 1 uploads, 1 finalizes')
    expect(finalized(0)).toEqual(['d1-a.bin'])
    expect(done()).toBe(true)
  })

  it('path 5: failed row -> remove the done one -> Retry -> Send', async () => {
    const host = await failB()
    await removeRow(host, 'a.bin')
    await retry(host, 'b.bin')
    await click(host)
    expect(counts()).toBe('1 drafts, 2 uploads, 1 finalizes')
    expect(finalized(0)).toEqual(['d1-b.bin'])
    expect(done()).toBe(true)
  })

  it('path 6: failed row -> Retry -> add a file -> Send uploads every row to the new draft', async () => {
    const host = await failB()
    await retry(host, 'b.bin')
    add('c.bin')
    await click(host)
    expect(counts()).toBe('2 drafts, 5 uploads, 1 finalizes')
    expect(commits('d2')).toEqual(['a.bin', 'b.bin', 'c.bin'])
    expect(of('block', 'd2')).toHaveLength(3)
    expect(finalized(0)).toEqual(['d2-a.bin', 'd2-b.bin', 'd2-c.bin'])
    expect(of('finalize')[0].draft).toBe('d2')
    expect(done()).toBe(true)
  })

  it('a refused or failed new draft leaves the kept one: remove the added file -> Send re-finalizes d1', async () => {
    const host = await failB()
    await retry(host, 'b.bin')
    add('c.bin')
    onDraft = () => problem(422, 'TRANSFER_SIZE_EXCEEDED')
    await click(host)
    onDraft = () => new TypeError('Failed to fetch')
    await click(host)
    expect(row('a.bin').status).toBe('done')
    await removeRow(host, 'c.bin')
    await click(host)
    expect(counts()).toBe('3 drafts, 2 uploads, 1 finalizes')
    expect(of('finalize')[0].draft).toBe('d1')
    expect(done()).toBe(true)
  })

  it('network down on the first draft POST: no unhandled rejection, the row stays queued, Send works again', async () => {
    const seen: unknown[] = []
    const onReject = (e: unknown): void => { seen.push(e) }
    const saved = process.listeners('unhandledRejection')
    process.removeAllListeners('unhandledRejection')
    process.on('unhandledRejection', onReject)
    try {
      onDraft = (n) => (n === 1 ? new TypeError('Failed to fetch') : undefined)
      add('a.bin')
      const { host } = mount()
      await click(host)
      expect(row('a.bin').status).toBe('queued')
      await click(host)
      expect(counts()).toBe('2 drafts, 1 uploads, 1 finalizes')
    } finally {
      process.removeAllListeners('unhandledRejection')
      for (const l of saved) process.on('unhandledRejection', l)
    }
    expect(seen).toEqual([])
  })

  it('network down on finalize shows Try again, which re-finalizes the same draft', async () => {
    onFinalize = (n) => (n === 1 ? new TypeError('Failed to fetch') : undefined)
    add('a.bin')
    const { host } = mount()
    await click(host)
    expect(host.textContent).toContain('Try again')
    await click(host)
    expect(counts()).toBe('1 drafts, 1 uploads, 2 finalizes')
    expect(done()).toBe(true)
  })

  it.each([
    ['409 ACTIVE_TRANSFERS_EXCEEDED', 409, 'ACTIVE_TRANSFERS_EXCEEDED'],
    ['507 STORAGE_QUOTA_EXCEEDED', 507, 'STORAGE_QUOTA_EXCEEDED'],
    ['429 RATE_LIMITED', 429, 'RATE_LIMITED'],
  ])('%s keeps the draft, also for a smaller selection', async (_name, status, code) => {
    onFinalize = (n) => (n === 1 ? problem(status, code) : undefined)
    add('a.bin', 'b.bin')
    const { host } = mount()
    await click(host)
    await removeRow(host, 'b.bin')
    await click(host)
    expect(counts()).toBe('1 drafts, 2 uploads, 2 finalizes')
    expect(finalized(1)).toEqual(['d1-a.bin'])
    expect(done()).toBe(true)
  })

  it.each([400, 401, 403, 404, 422])('a permanent %i drops the draft: Try again uploads everything to a new one', async (status) => {
    onFinalize = (n) => (n === 1 ? problem(status, 'VALIDATION') : undefined)
    add('a.bin')
    const { host } = mount()
    await click(host)
    await click(host)
    expect(counts()).toBe('2 drafts, 2 uploads, 2 finalizes')
    expect(commits('d2')).toEqual(['a.bin'])
    expect(done()).toBe(true)
  })

  it('the finalize-error state keeps the rows removable; removing the last one clears the error', async () => {
    onFinalize = () => problem(400, 'VALIDATION')
    add('a.bin')
    const { host, unmount } = mount()
    await click(host)
    expect(host.textContent).toContain('Try again')
    await removeRow(host, 'a.bin')
    unmount() // App unmounts the list when no row is left
    mounts = []
    add('b.bin')
    expect(mount().host.textContent).not.toContain('Try again')
  })

  it('an unknown finalize outcome is never replayed for a different selection', async () => {
    onFinalize = (n) => (n === 1 ? problem(500, 'INTERNAL') : undefined)
    add('a.bin', 'b.bin')
    const { host } = mount()
    await click(host)
    await removeRow(host, 'b.bin')
    await click(host)
    expect(counts()).toBe('2 drafts, 3 uploads, 2 finalizes')
    expect(of('finalize')[1].draft).toBe('d2')
    expect(finalized(1)).toEqual(['d2-a.bin'])
  })

  it('a 2xx without a usable link shows Try again, which starts a new draft', async () => {
    onFinalize = (n) => (n === 1 ? reply(201, { TransferId: 't1', LinkId: 'Ab3dEf5g' }) : undefined)
    add('a.bin')
    const { host } = mount()
    await click(host)
    expect(host.textContent).toContain('Try again')
    await click(host)
    expect(counts()).toBe('2 drafts, 2 uploads, 2 finalizes')
    expect(done()).toBe(true)
  })

  it('expired SAS with a failed row: Send mints a new draft and uploads every row', async () => {
    const host = await failB()
    vi.setSystemTime(Date.now() + 7200 * 1000)
    await click(host)
    expect(counts()).toBe('2 drafts, 3 uploads, 1 finalizes')
    expect(commits('d2')).toEqual(['a.bin', 'b.bin'])
    expect(done()).toBe(true)
  })

  it('one millisecond before expiry the kept draft is still used', async () => {
    const host = await failB()
    vi.setSystemTime(Date.now() + 7200 * 1000 - 1)
    await click(host)
    expect(counts()).toBe('1 drafts, 2 uploads, 1 finalizes')
  })

  it('expired draft, all rows done: one re-finalize is tried, a 5xx then drops it and the next Send re-uploads', async () => {
    onFinalize = (n) => (n <= 2 ? problem(500, 'INTERNAL') : undefined)
    add('a.bin')
    const { host } = mount()
    await click(host)
    vi.setSystemTime(Date.now() + 7200 * 1000)
    await click(host)
    expect(counts()).toBe('1 drafts, 1 uploads, 2 finalizes')
    await click(host)
    expect(counts()).toBe('2 drafts, 2 uploads, 3 finalizes')
    expect(done()).toBe(true)
  })

  it('expired draft, all rows done: the re-finalize may simply succeed without an upload', async () => {
    onFinalize = (n) => (n === 1 ? problem(503, 'INTERNAL') : undefined)
    add('a.bin')
    const { host } = mount()
    await click(host)
    vi.setSystemTime(Date.now() + 3 * 7200 * 1000)
    await click(host)
    expect(counts()).toBe('1 drafts, 1 uploads, 2 finalizes')
    expect(done()).toBe(true)
  })

  it('the kept draft survives a remount (route change)', async () => {
    await failB()
    for (const u of mounts.splice(0)) u()
    const { host } = mount()
    await retry(host, 'b.bin')
    await click(host)
    expect(counts()).toBe('1 drafts, 2 uploads, 1 finalizes')
    expect(done()).toBe(true)
  })

  it('an engine reset (Send again, collection page) makes the kept draft unusable: new rows get a new draft', async () => {
    const host = await failB()
    act(() => { useUploadEngine.getState().reset() })
    add('a.bin')
    await click(host)
    expect(counts()).toBe('2 drafts, 2 uploads, 1 finalizes')
    expect(finalized(0)).toEqual(['d2-a.bin'])
  })

  it('done rows the landing has no draft for are uploaded, never finalized as they are', async () => {
    add('a.bin', 'b.bin')
    act(() => { useUploadEngine.setState((s) => ({ files: s.files.map((f, i) => (i === 0 ? { ...f, status: 'done' as const, progress: 1 } : f)) })) })
    const { host } = mount()
    await click(host)
    expect(counts()).toBe('1 drafts, 2 uploads, 1 finalizes')
    expect(commits('d1')).toEqual(['a.bin', 'b.bin'])
  })

  it('two rapid clicks in one tick: one draft, one upload, one finalize', async () => {
    add('a.bin')
    const { host } = mount()
    const button = host.querySelector('.sl-send') as HTMLButtonElement
    act(() => { button.click(); button.click() })
    await quiet()
    expect(counts()).toBe('1 drafts, 1 uploads, 1 finalizes')
  })

  it('two rapid clicks on Try again: one finalize', async () => {
    onFinalize = (n) => (n === 1 ? problem(500, 'INTERNAL') : undefined)
    add('a.bin')
    const { host } = mount()
    await click(host)
    const button = host.querySelector('.sl-send') as HTMLButtonElement
    act(() => { button.click(); button.click() })
    await quiet()
    expect(counts()).toBe('1 drafts, 1 uploads, 2 finalizes')
  })

  it('Send while a remounted list still has the first send running does nothing', async () => {
    const held = gate()
    onBlock = () => held.wait
    add('a.bin')
    const first = mount()
    await click(first.host)
    first.unmount()
    mounts = []
    const again = mount()
    await click(again.host)
    held.release()
    await quiet()
    expect(counts()).toBe('1 drafts, 1 uploads, 1 finalizes')
    expect(done()).toBe(true)
  })

  it('a row in flight through Retry blocks a new draft; Send works once it settles', async () => {
    const host = await failB()
    const held = gate()
    onBlock = (file) => (file === 'b.bin' ? held.wait : undefined)
    await retry(host, 'b.bin')
    add('c.bin')
    await click(host)
    expect(counts()).toBe('1 drafts, 1 uploads, 0 finalizes')
    held.release()
    await quiet()
    onBlock = () => undefined
    await click(host)
    expect(counts()).toBe('2 drafts, 5 uploads, 1 finalizes')
    expect(done()).toBe(true)
  })

  it('a Retry started while the new draft is being minted is not requeued underneath', async () => {
    const host = await failB()
    add('c.bin')
    const draftHeld = gate()
    const blockHeld = gate()
    onDraft = (n) => (n === 2 ? draftHeld.wait.then(() => reply(201, { draftId: 'd2', expiresInSec: 7200, files: ['a', 'b', 'c'].map((n2) => ({ fileId: n2, uploadUrl: `https://acct.blob.core.windows.net/staging/d2/${n2}.bin?sig=x` })) })) : undefined)
    onBlock = () => blockHeld.wait
    await click(host)
    await retry(host, 'b.bin')
    draftHeld.release()
    await quiet()
    expect(row('b.bin').status).toBe('uploading')
    expect(of('block', 'd2')).toHaveLength(0)
    blockHeld.release()
    await quiet()
    expect(row('b.bin').status).toBe('done')
    expect(of('finalize')).toHaveLength(0)
  })

  it('a row removed while the draft is minted: each remaining row uploads to its own URL', async () => {
    const held = gate()
    onDraft = () => held.wait.then(() => reply(201, { draftId: 'd1', expiresInSec: 7200, files: ['a.bin', 'b.bin'].map((n) => ({ fileId: `d1-${n}`, uploadUrl: `https://acct.blob.core.windows.net/staging/d1/${n}?sig=x` })) }))
    add('a.bin', 'b.bin')
    const { host } = mount()
    await click(host)
    await removeRow(host, 'a.bin')
    held.release()
    await quiet()
    expect(commits('d1')).toEqual(['b.bin'])
    expect(finalized(0)).toEqual(['d1-b.bin'])
  })

  it('a row added while the draft is minted gets a draft of its own covering every row', async () => {
    const held = gate()
    onDraft = (n) => (n === 1 ? held.wait.then(() => reply(201, { draftId: 'd1', expiresInSec: 7200, files: [{ fileId: 'x', uploadUrl: 'https://acct.blob.core.windows.net/staging/d1/a.bin?sig=x' }] })) : undefined)
    add('a.bin')
    const { host } = mount()
    await click(host)
    add('b.bin')
    held.release()
    await quiet()
    expect(counts()).toBe('2 drafts, 2 uploads, 1 finalizes')
    expect(commits('d2')).toEqual(['a.bin', 'b.bin'])
    expect(done()).toBe(true)
  })

  it('rows staged after a reset while the draft was being minted are not sent without a click', async () => {
    const held = gate()
    onDraft = (n) => (n === 1 ? held.wait.then(() => reply(201, { draftId: 'd1', expiresInSec: 7200, files: [{ fileId: 'x', uploadUrl: 'https://acct.blob.core.windows.net/staging/d1/a.bin?sig=x' }] })) : undefined)
    add('a.bin')
    const { host } = mount()
    await click(host)
    act(() => { useUploadEngine.getState().reset() })
    add('b.bin')
    held.release()
    await quiet()
    expect(counts()).toBe('1 drafts, 0 uploads, 0 finalizes')
    expect(row('b.bin').status).toBe('queued')
    await click(host)
    expect(finalized(0)).toEqual(['d2-b.bin'])
  })

  it('a row removed during the upload is left out of the finalize; an engine reset during it finalizes nothing', async () => {
    const held = gate()
    onBlock = () => held.wait
    add('a.bin', 'b.bin')
    const { host } = mount()
    await click(host)
    await removeRow(host, 'b.bin')
    held.release()
    await quiet()
    expect(finalized(0)).toEqual(['d1-a.bin'])

    act(() => { useFinalize.getState().clear(); useUploadEngine.getState().reset() })
    const second = gate()
    onBlock = () => second.wait
    add('c.bin')
    await click(host)
    act(() => { useUploadEngine.getState().reset() })
    second.release()
    await quiet()
    expect(of('finalize')).toHaveLength(1)
    expect(done()).toBe(false)
  })

  const twoFiles = (draft: string) => reply(201, { draftId: draft, expiresInSec: 7200, files: ['a.bin', 'b.bin'].map((n) => ({ fileId: `${draft}-${n}`, uploadUrl: `https://acct.blob.core.windows.net/staging/${draft}/${n}?sig=x` })) })

  it('review: a send whose rows were all removed while it re-minted uploads and finalizes nothing; a Send for the new row then finalizes once', async () => {
    const first = gate()
    const second = gate()
    onDraft = (n) => (n === 1 ? first.wait.then(() => reply(201, { draftId: 'd1', expiresInSec: 7200, files: [{ fileId: 'x', uploadUrl: 'https://acct.blob.core.windows.net/staging/d1/a.bin?sig=x' }] })) : n === 2 ? second.wait.then(() => twoFiles('d2')) : undefined)
    add('a.bin')
    const { host } = mount()
    await click(host)
    add('b.bin')
    first.release() // the first draft covers only a: the loop mints again for both rows
    await quiet()
    await removeRow(host, 'a.bin')
    second.release()
    await quiet()
    expect(counts()).toBe('2 drafts, 0 uploads, 0 finalizes')
    await click(host)
    expect(counts()).toBe('3 drafts, 1 uploads, 1 finalizes')
    expect(commits('d3')).toEqual(['b.bin'])
    expect(done()).toBe(true)
  })

  it('review: a 2xx finalize whose body cannot be read keeps the draft; Try again replays the same key without an upload', async () => {
    onFinalize = (n) => (n === 1 ? new Response('<html>', { status: 201, headers: { 'Content-Type': 'text/html' } }) : undefined)
    add('a.bin')
    const { host } = mount()
    await click(host)
    expect(host.textContent).toContain('Try again')
    await click(host)
    expect(counts()).toBe('1 drafts, 1 uploads, 2 finalizes')
    expect(of('finalize').map((c) => c.key)).toEqual(['finalize-d1', 'finalize-d1'])
    expect(done()).toBe(true)
  })

  it('review: the last row removed while a finalize fails does not leave the error for the next file', async () => {
    const held = gate()
    onFinalize = (n) => (n === 1 ? held.wait.then(() => problem(500, 'INTERNAL')) : undefined)
    add('a.bin')
    const { host } = mount()
    await click(host)
    await removeRow(host, 'a.bin')
    held.release()
    await quiet()
    add('b.bin')
    expect(host.textContent).not.toContain('Try again')
  })

  it('review: the finalize-error view shows the limit message and disables Try again while one stands', async () => {
    onFinalize = () => problem(400, 'VALIDATION')
    add('a.bin')
    const { host } = mount()
    await click(host)
    expect(host.querySelectorAll('.sl-limit-msg')).toHaveLength(1)
    setPlanLimits({ ...getPlanLimits(), maxTransferSize: 5368709120, maxSingleFile: 2 })
    add('b.bin')
    expect(host.querySelectorAll('.sl-limit-msg')).toHaveLength(2)
    expect((host.querySelector('.sl-send') as HTMLButtonElement).disabled).toBe(true)
    expect(host.querySelector('.sl-send-wrap')?.getAttribute('title')).toBeTruthy()
  })

  it('review: a done row the draft does not cover blocks the finalize', async () => {
    const held = gate()
    onBlock = () => held.wait
    add('a.bin')
    const { host } = mount()
    await click(host)
    // another feature's upload finished a row of its own while this one was still sending
    add('c.bin')
    act(() => { useUploadEngine.setState((s) => ({ files: s.files.map((f) => (f.name === 'c.bin' ? { ...f, status: 'done' as const, progress: 1 } : f)) })) })
    held.release()
    await quiet()
    expect(of('finalize')).toHaveLength(0)
  })

  it('review: a send that ends after a reset does not unlock the newer send that is still running', async () => {
    const block = gate()
    const mint = gate()
    onBlock = () => block.wait
    onDraft = (n) => (n === 2 ? mint.wait.then(() => reply(201, { draftId: 'd2', expiresInSec: 7200, files: [{ fileId: 'd2-b', uploadUrl: 'https://acct.blob.core.windows.net/staging/d2/b.bin?sig=x' }] })) : undefined)
    add('a.bin')
    const { host } = mount()
    await click(host) // run 1 waits in its upload
    act(() => { useUploadEngine.getState().reset() })
    add('b.bin')
    await click(host) // run 2 waits for its draft
    block.release()
    await quiet() // run 1 ends while run 2 still runs
    await click(host)
    expect(of('draft')).toHaveLength(2)
    mint.release()
    await quiet()
    expect(of('finalize')).toHaveLength(1)
  })

  it('review 2: an unreadable 2xx is never replayed for a different selection', async () => {
    onFinalize = (n) => (n === 1 ? new Response('<html>', { status: 201 }) : undefined)
    add('a.bin', 'b.bin')
    const { host } = mount()
    await click(host)
    await removeRow(host, 'b.bin')
    await click(host)
    expect(counts()).toBe('2 drafts, 3 uploads, 2 finalizes')
    expect(finalized(1)).toEqual(['d2-a.bin'])
    expect(done()).toBe(true)
  })

  it('review 2: a Send for a new row while the old send is still minting is not disturbed by the old one ending', async () => {
    const first = gate()
    const second = gate()
    onDraft = (n) => (n === 1 ? first.wait.then(() => reply(201, { draftId: 'd1', expiresInSec: 7200, files: [{ fileId: 'x', uploadUrl: 'https://acct.blob.core.windows.net/staging/d1/a.bin?sig=x' }] })) : n === 2 ? second.wait.then(() => twoFiles('d2')) : undefined)
    add('a.bin')
    const { host } = mount()
    await click(host)
    add('b.bin')
    first.release()
    await quiet() // the old send re-mints for a and b
    await removeRow(host, 'a.bin')
    await click(host) // a Send for b alone, before the second draft answers
    second.release()
    await quiet()
    expect(counts()).toBe('3 drafts, 1 uploads, 1 finalizes')
    expect(commits('d3')).toEqual(['b.bin'])
  })

  it('review 2: a finalize failure of a send whose rows are gone does not mark the rows staged since', async () => {
    const held = gate()
    onFinalize = (n) => (n === 1 ? held.wait.then(() => problem(500, 'INTERNAL')) : undefined)
    add('a.bin')
    const { host } = mount()
    await click(host)
    await removeRow(host, 'a.bin')
    add('b.bin')
    held.release()
    await quiet()
    expect(host.textContent).not.toContain('Try again')
    expect(host.textContent).toContain('b.bin')
  })

  it('review 2: the finalize-error view has exactly one polite live region', async () => {
    onFinalize = () => problem(400, 'VALIDATION')
    add('a.bin')
    const { host } = mount()
    await click(host)
    expect(host.textContent).toContain('Try again')
    expect(host.querySelectorAll('[role="status"][aria-live="polite"]')).toHaveLength(1)
  })
})

describe('T-064-01-01 upload list redesign (US-064-01)', () => {
  const tick = (ms = 0) => new Promise<void>((r) => setTimeout(r, ms))
  const two = () => useUploadEngine.getState().addFiles([
    { name: 'a.bin', size: 48, file: new File(['x'.repeat(48)], 'a.bin') },
    { name: 'b.bin', size: 48, file: new File(['y'.repeat(48)], 'b.bin') },
  ])
  const urls = ['https://host/c/a?sv=2024&sp=cwr', 'https://host/c/b?sv=2024&sp=cwr']
  /** A done, B in flight (its fetch never settles). */
  async function aDoneBInFlight(): Promise<string[]> {
    stubFetch((req) => (req.url.includes('/b?') ? new Promise<Response>(() => {}) : new Response(null, { status: 201 })))
    const ids = two()
    void useUploadEngine.getState().start(makeDraft(urls))
    for (let i = 0; i < 500 && useUploadEngine.getState().files.find((f) => f.id === ids[0])?.status !== 'done'; i++) await tick(10)
    return ids
  }
  const rowsOf = (html: string): string[] => html.split('<li class="sl-row').slice(1)

  it('AC-064-1.1: total percent + progressbar, per-row "X of Y" + bar while uploading, "Uploaded" without bar when done', async () => {
    await aDoneBInFlight()
    const { overall } = useUploadEngine.getState()
    const html = renderClient(createElement(StagingList))
    const percent = Math.round((overall.sentBytes / overall.totalBytes) * 100)
    expect(html).toContain('role="progressbar"')
    expect(html).toContain('aria-label="Upload progress"')
    expect(html).toContain(`aria-valuenow="${percent}"`)
    expect(html).toContain('class="sl-summary-percent"')
    const [a, b] = rowsOf(html)
    expect(a).toContain('Uploaded, 48 B')
    expect(a).toContain('sl-size-done')
    expect(a).not.toContain('sl-progress-track')
    expect(b).toContain('sl-progress-track')
    expect(b).toMatch(/>[^<]+ of 48 B</)
    expect(html).toContain('class="sl-overall" role="status"') // the footer bytes line stays
  })

  it('AC-064-1.1: no progressbar before the upload starts', () => {
    stage('a.jpg', 3)
    const html = renderClient(createElement(StagingList))
    expect(html).not.toContain('role="progressbar"')
    expect(html).not.toContain('sl-summary-percent')
  })

  it('AC-064-1.2: only the failed row shows the problem text and Retry', async () => {
    setSleepFnForTests(async () => {})
    stubFetch((req) => (req.url.includes('comp=block') && !req.url.includes('comp=blocklist') && req.url.includes('/a?') ? new Response('gone', { status: 404 }) : new Response(null, { status: 201 })))
    two()
    await useUploadEngine.getState().start(makeDraft(urls))
    const [a, b] = rowsOf(renderClient(createElement(StagingList)))
    expect(a).toContain('sl-failed-msg')
    expect(a).toContain('Upload stopped. The other files are not affected.')
    expect(a).toContain('class="sl-retry"')
    expect(b).not.toContain('sl-failed-msg')
    expect(b).not.toContain('sl-retry')
  })

  it('AC-064-1.3: files added later join the same list, in order', () => {
    stage('a.jpg', 3)
    const host = document.createElement('div')
    document.body.appendChild(host)
    const root = createRoot(host)
    act(() => { root.render(createElement(StagingList)) })
    act(() => { stage('b.jpg', 4) })
    expect(host.querySelectorAll('ul.sl-list')).toHaveLength(1)
    const names = Array.from(host.querySelectorAll('li.sl-row .sl-name')).map((n) => n.textContent)
    expect(names).toEqual(['a.jpg', 'b.jpg'])
    expect(host.querySelector('.sl-total')?.textContent).toBe('2 files · 7 B')
    act(() => root.unmount())
    host.remove()
  })

  it('EC-064-1.1: the limit message names the formatted limit and the fix; every locale keeps {{limit}}', () => {
    setPlanLimits({ ...getPlanLimits(), maxSingleFile: 4 * 1024 ** 3 })
    stage('big.bin', 5 * 1024 ** 3)
    const html = renderClient(createElement(StagingList))
    expect(html).toContain(formatBytes(4 * 1024 ** 3))
    expect(html).toContain('Remove it to continue')
    const locales = import.meta.glob('../../core/i18n/locales/*.json', { eager: true, import: 'default' }) as Record<string, Record<string, string>>
    expect(Object.keys(locales)).toHaveLength(8)
    for (const [file, dict] of Object.entries(locales)) {
      for (const key of ['landing.staging.perFileLimitSingle', 'landing.staging.perFileLimitMany', 'landing.staging.totalLimit']) {
        expect(dict[key], `${file} ${key}`).toContain('{{limit}}')
      }
    }
  })

  it('EC-064-1.2: one status region while uploading; no new aria-live in the summary or rows', async () => {
    await aDoneBInFlight()
    const html = renderClient(createElement(StagingList))
    expect(html.match(/class="sl-overall" role="status"/g)).toHaveLength(1) // the footer line is the one status region of the redesign
    const body = html.slice(html.indexOf('class="sl-summary"'), html.indexOf('<div class="sl-footer"'))
    expect(body).not.toContain('aria-live')
    expect(body).not.toContain('role="status"') // summary + rows add no live region (the hidden throttled one sits outside)
  })

  it('EC-064-1.3: Remove is hidden on the uploading row only; a failed row keeps Retry and Remove', async () => {
    await aDoneBInFlight()
    const [a, b] = rowsOf(renderClient(createElement(StagingList)))
    expect(a).toContain('class="sl-remove"')
    expect(b).not.toContain('sl-remove')
  })

  it('EC-064-1.3: queued row keeps Remove, failed row has Retry and Remove', async () => {
    stage('c.bin', 3)
    expect(renderClient(createElement(StagingList))).toContain('class="sl-remove"')
    useUploadEngine.getState().reset()
    setSleepFnForTests(async () => {})
    stubFetch((req) => (req.url.includes('comp=block') && !req.url.includes('comp=blocklist') ? new Response('gone', { status: 404 }) : new Response(null, { status: 201 })))
    useUploadEngine.getState().addFiles([{ name: 'a.bin', size: 48, file: new File(['x'.repeat(48)], 'a.bin') }])
    await useUploadEngine.getState().start(makeDraft([urls[0]!]))
    const [a] = rowsOf(renderClient(createElement(StagingList)))
    expect(a).toContain('sl-retry')
    expect(a).toContain('sl-remove')
  })

  it('type badge: extension uppercased; no extension or dotfile falls back to the svg icon', () => {
    stage('photo.jpg', 1)
    stage('README', 1)
    stage('.env', 1)
    const [jpg, readme, env] = rowsOf(renderClient(createElement(StagingList)))
    expect(jpg).toContain('aria-hidden="true">JPG</span>')
    expect(readme).toContain('<svg')
    expect(env).toContain('<svg')
  })
})
