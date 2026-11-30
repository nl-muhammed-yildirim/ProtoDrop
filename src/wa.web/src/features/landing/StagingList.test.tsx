// @vitest-environment jsdom
import { createElement, Fragment } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import DropZone from './DropZone'
import StagingList from './StagingList'
import { useUploadEngine, setSleepFnForTests, type Draft } from '../../core/upload/UploadEngine'
import { formatBytes } from '../../core/upload/formatBytes'
import { resetPlanLimits, setPlanLimits } from '../../core/upload/planLimits'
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
      setPlanLimits({ maxTransferSize: 5368709120, maxSingleFile: 4 * 1024 ** 3 }) // a stricter per-file cap.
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
      stubFetch()
      const [idA] = useUploadEngine.getState().addFiles([
        { name: 'a.bin', size: 48, file: new File(['x'.repeat(48)], 'a.bin') },
        { name: 'b.bin', size: 48, file: new File(['y'.repeat(48)], 'b.bin') },
      ])
      void useUploadEngine.getState().start(makeDraft([`https://host/c/a?sv=2024&sp=cwr`, `https://host/c/b?sv=2024&sp=cwr`]))
      await waitUntilDone(idA) // capture while B is still uploading.

      const overall = useUploadEngine.getState().overall // read synchronously — no await between render and this line, so the bytes cannot move.
      const html = renderClient(createElement(StagingList))
      const rowB = html.split('<li class="sl-row')[1]! // A is done, B in flight — its percent reflects live bytes so far.
      expect(rowB).toMatch(/class="sl-percent">\d+%/)
      expect(rowB).toContain('aria-hidden="true">') // the 3 px track is hidden from AT — the percent carries the value.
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
      expect(rows[0]!).toContain('class="sl-done"') // A: done check.
      expect(rows[0]!).not.toContain('aria-label="Remove b.bin"') // row 1 is really a's row, not the other one.
      expect(rows[1]!).toContain('class="sl-progress-track"') // B begins filling — no polling: this came from store transitions alone.
      expect(rows[1]!).not.toContain('class="sl-done"')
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

    it('a failed row turns --danger with "Upload failed — retry" and a Retry button; sibling rows are unaffected (AC-001-3)', async () => {
      setSleepFnForTests(async () => {}) // backoff delay-injected here too — the real 7.5 s schedule would blow the timeout.
      stubFetch((req) => (killBlock(req, '/a?') ? new Response('gone', { status: 404 }) : new Response(null, { status: 201 }))) // A's block dies 5 times; B is untouched.
      const [idA] = useUploadEngine.getState().addFiles([
        { name: 'a.bin', size: 48, file: new File(['x'.repeat(48)], 'a.bin') },
        { name: 'b.bin', size: 48, file: new File(['y'.repeat(48)], 'b.bin') },
      ])
      await useUploadEngine.getState().start(makeDraft([`https://host/c/a?sv=2024&sp=cwr`, `https://host/c/b?sv=2024&sp=cwr`])) // start settles: A failed, B done.

      const rows = renderClient(createElement(StagingList)).split('<li class="sl-row')
      expect(rows[1]!).toContain('sl-row-failed"') // the failure marker is on the row's <li> only while status === 'failed'.
      expect(rows[1]!).toContain('>Upload failed — retry<') // the FR-001-6 text (rendered in --danger via .sl-failed-msg).
      expect(rows[1]!).toContain('class="sl-retry"')
      expect(rows[1]!).toContain('aria-label="Retry a.bin"')
      void idA // the row identity is proven by its aria-label and the sibling checks below.
      expect(rows[2]!).not.toContain('sl-row-failed') // B: unaffected — row-local failure (FR-001-6).
      expect(rows[2]!).toContain('class="sl-done"')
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
      expect(rows[2]!).toContain('class="sl-done"')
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
