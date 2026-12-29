import { useEffect, useRef, useState } from 'react'
import type { ButtonHTMLAttributes, MouseEvent, ReactElement } from 'react'

import { API_BASE } from '../../core/config/apiBase'
import { formatBytes } from '../../core/upload/formatBytes'
import type { ListTransfersResponse, MyTransferRowDto, WorkspaceTagDto } from './formatting'
import { getTraceParent } from '../../core/traceparent'
import i18n from '../../core/i18n/init'
import { DayStrip } from '../../core/ui/DayStrip'
import { ConfirmDialog } from '../../core/ui/ConfirmDialog'
import { NEW_DOCUMENT_PATH } from '../documents/documentsRoute'
import { loadFeatureGates, useFeatureGate } from '../../core/features/featureGates'
import { NEW_COLLECTION_PATH } from '../collections/collectionsRoute'
import { PLAN_PATH } from '../billing/planRoute'
import { loadStorageUsage } from '../billing/storageUsage'
import type { StorageUsage } from '../billing/storageUsage'
import { SEARCH_DEBOUNCE_MS, SEARCH_MAX_LENGTH, buildListUrl, normalizeQuery } from './search'
import { DownloadsPanel, downloadsPanelId } from './DownloadsPanel'
import MyAlbumsSection from '../albums/MyAlbumsSection'
import {
  downloadsLabel,
  formatRemaining,
  isUnderOneDay,
  recipientLabel,
  rowActions,
  statusChip,
} from './formatting'

interface FilesPageProps {
  onNewTransfer: () => void   // App owns navigation to "/" (goHome precedent — T-008-07)
}

// T-009-05: fixed local port, no proxy, base from VITE_WA_API_BASE (CHORE-deploy-hardening) (AuthPage API_BASE line-14 precedent).

/**
 * T-009-05 (UI-Reference §5.4): My Files screen at /files (signed-in only — App guards the branch).
 * Cursor-paged transfer history from endpoint 14 (GET /api/v1/transfers?status=&cursor=, TA-4.2#14),
 * fixed server sort CreatedAtUtc DESC (TA-4.1.4). Filter pills All/Active/Expired forward the pill's
 * wire value to ?status= — the client NEVER re-filters rows (US-009-02 canonical mapping is server-side).
 * One 1s setInterval tick (AuthPage cooldown-interval precedent) drives every row's sub-day countdown — there
 * is exactly ONE interval for the whole list; each row's DayStrip arms its own day-boundary timeout (T-065-01-01), no polling.
 * T-009-06 (FR-009-3, AC-009-2 client half): per-row ghost actions (Copy link / View / Send again / Delete)
 * + delete confirm modal (the shared ConfirmDialog — pf-modal-* classes). Success = 204
 * NoContent OR 404 with problem body code === 'NOT_FOUND' (EC-009-2); the row is removed locally and a
 * role=status toast "Transfer deleted." auto-dismisses in 5 s. Nothing is sent until Confirm — Cancel/
 * Escape close only. US-045-01: when feature.search is on, a debounced search box above the pills sends q
 * to endpoint 14 (file name / recipient substring match); Clear resets to the full list.
 * T-065-02-01 (US-065-02): toolbar = pills + labelled search; empty states first-use / filter-empty / no-match.
 * T-065-03-01 (US-065-03): Downloads panel inside the row; delete dialog sheet with specific failure reasons.
 * T-065-04-01 (US-065-04): storage line from GET /billing/plan in the toolbar; Collections section below the transfers.
 */
export function FilesPage({ onNewTransfer }: FilesPageProps) {
  const [statusFilter, setStatusFilter] = useState<'all' | 'active' | 'expired'>('all')
  const [rows, setRows] = useState<ListTransfersResponse['items']>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [nowMs, setNowMs] = useState(() => Date.now())
  // T-065-01-01 (D2): the day strip starts at page open — the wire carries no send instant (RecipientPage precedent).
  const [openedAt] = useState(() => new Date())

  // T-009-06: delete confirm modal — files-page-owned (the row list is what it guards).
  const [deleteTargetId, setDeleteTargetId] = useState<string | null>(null)
  const deleteTargetIdRef = useRef<string | null>(null)   // review r1: the dialog's current target, read by a late answer (a captured id may be stale).
  // US-023-01 (D-7): one open Downloads panel at a time.
  const analyticsOn = useFeatureGate('feature.analytics')
  // US-025-01 (F-COL-001): the Collections section exists only when feature.collect is on (absent, never disabled).
  const collectOn = useFeatureGate('feature.collect')
  const albumsOn = useFeatureGate('feature.albums')
  const signOn = useFeatureGate('feature.sign')
  const [storage, setStorage] = useState<StorageUsage | null>(null)
  const [openAnalyticsId, setOpenAnalyticsId] = useState<string | null>(null)
  const [deleteError, setDeleteError] = useState<string | null>(null)

  // US-045-01 (FR-045-5): the search box exists only when feature.search is on; query debounces into committedQ.
  const searchOn = useFeatureGate('feature.search')
  const [query, setQuery] = useState('')
  const [committedQ, setCommittedQ] = useState('')
  const activeQ = searchOn ? committedQ : ''

  // US-043-04 (FR-043-6): an org admin's workspace filter. null = the server's default view; the choice comes back in workspaceFilter.
  const [wsFilter, setWsFilter] = useState<string | null>(null)
  const [wsData, setWsData] = useState<NonNullable<ListTransfersResponse['workspaceFilter']> | null>(null)
  const [wsStrings, setWsStrings] = useState(false)   // the workspace copy ships in the lazy workspaceStrings chunk (TA-8.4), loaded on first use

  // US-045-01 (UI notes): debounce — the fetch effect below keys on activeQ; typing alone never hits the server.
  useEffect(() => {
    const next = normalizeQuery(query)
    if (next === committedQ) return
    const id = window.setTimeout(() => setCommittedQ(next), SEARCH_DEBOUNCE_MS)
    return () => window.clearTimeout(id)
  }, [query, committedQ])

  // T-016-03 (D-7): route-change focus — 'New transfer' is this page's primary action; focus it on mount.
  const newTransferRef = useRef<HTMLButtonElement>(null)
  const allPillRef = useRef<HTMLButtonElement>(null)   // review r1: Show all transfers returns focus here.
  const searchInputRef = useRef<HTMLInputElement>(null)   // T-065-02-01 (D3): Clear search returns focus here.
  useEffect(() => { newTransferRef.current?.focus() }, [])
  const focusAfterDeleteRef = useRef(false)   // T-065-03-01 (EC-065-3.1): set on a successful delete, consumed once the dialog closes.

  // T-009-06 (D-6): files-page-owned success toast (NOT App's deleteToast — that is DropZone-scoped).
  // The 5 s timer auto-dismisses; the timeout id is cleared on unmount.
  const [toast, setToast] = useState<string | null>(null)
  const toastTimerRef = useRef<number | null>(null)

  useEffect(() => {
    return () => {
      if (toastTimerRef.current !== null) window.clearTimeout(toastTimerRef.current)
    }
  }, [])

  // T-065-03-01 (EC-065-3.1): the deleted row's trigger is gone — land on the page's primary action instead of body.
  useEffect(() => {
    if (deleteTargetId !== null || !focusAfterDeleteRef.current) return
    focusAfterDeleteRef.current = false
    newTransferRef.current?.focus()
  }, [deleteTargetId])

  // Refs are the source of truth for paging (read inside fetch closures without re-running them).
  // cursorsRef[i] is the opaque cursor used to load page i+1; page 0 is always null.
  const cursorsRef = useRef<(string | null)[]>([null])
  const filterRef = useRef<'all' | 'active' | 'expired'>('all')
  const qRef = useRef('')   // US-045-01: paging reads the committed term without re-running the fetch effect.
  const wsFilterRef = useRef<string | null>(null)   // US-043-04: paging carries the chosen workspace.

  // pageIndex/hasNext are mirrored to state purely to render the Prev/Next disabled states.
  const [pageIndex, setPageIndex] = useState(0)
  const [hasNext, setHasNext] = useState(false)

  // AC-009-3 client half: single 1s tick drives every countdown; no per-second server calls.
  useEffect(() => {
    const id = window.setInterval(() => setNowMs(Date.now()), 1000)
    return () => window.clearInterval(id)
  }, [])

  // Fetch page 0 on mount and whenever the pill or committed query changes (resets cursors + index — US-009-02 happy path 3).
  useEffect(() => {
    filterRef.current = statusFilter
    qRef.current = activeQ   // US-045-01: paging reads the committed term without re-running this effect.
    wsFilterRef.current = wsFilter
    cursorsRef.current = [null]
    setLoading(true)
    setError(null)

    let cancelled = false   // US-045-01 (UI notes): stale responses from a superseded fetch must not touch state.

    // limit 25 is the endpoint's default (TA-4.1.4) — do NOT send it; keep the query minimal like the rest of the client.
    fetch(buildListUrl(API_BASE, statusFilter, activeQ, null, wsFilter), { credentials: 'include', headers: { traceparent: getTraceParent() } })
      .then(async (res) => {
        if (!res.ok) throw new Error(i18n.t('files.error.loadFailed'))
        return (await res.json()) as ListTransfersResponse
      })
      .then((data) => {
        if (cancelled) return
        // Record page 1's nextCursor so Next can walk to it.
        cursorsRef.current[1] = data.nextCursor
        applyPage(data, 0)
      })
      .catch(() => { if (!cancelled) setError(i18n.t('files.error.loadFailed')) })
      .finally(() => { if (!cancelled) setLoading(false) })

    return () => { cancelled = true }
  }, [statusFilter, activeQ, wsFilter])

  // T-065-04-01 (AC-065-4.2/4.3): storage line from GET /billing/plan — best effort, hidden on any failure.
  useEffect(() => {
    let cancelled = false
    void loadStorageUsage().then((s) => { if (!cancelled) setStorage(s) })
    return () => { cancelled = true }
  }, [])

  // US-023-01 (FR-023-5, FR-044-7): the Downloads action exists only when feature.analytics is on (absent, never disabled).
  useEffect(() => { void loadFeatureGates() }, [])

  function applyPage(data: ListTransfersResponse, index: number): void {
    setRows(data.items ?? [])
    setPageIndex(index)
    setHasNext(data.nextCursor !== null)   // Next enabled only when the current page still has a next.
    setWsData(data.workspaceFilter ?? null)
    if (data.workspaceFilter != null || (data.items ?? []).some((r) => r.workspace != null)) {
      void import('../org/workspaceStrings').then(() => setWsStrings(true))   // US-043-04: lazy copy, only for workspace users
    }
  }

  async function goToPage(index: number) {
    if (index < 0 || index >= cursorsRef.current.length) return
    const cursor = cursorsRef.current[index]   // null for page 0, opaque for later pages
    setLoading(true)
    setError(null)

    const url = buildListUrl(API_BASE, filterRef.current, qRef.current, cursor, wsFilterRef.current)   // US-045-01: paging carries the committed term.

    try {
      const res = await fetch(url, { credentials: 'include', headers: { traceparent: getTraceParent() } })
      if (!res.ok) throw new Error(i18n.t('files.error.loadFailed'))
      const data = (await res.json()) as ListTransfersResponse
      // TA-4.1.4: the returned nextCursor becomes the cursor for the NEXT page past this one.
      cursorsRef.current[index + 1] = data.nextCursor
      applyPage(data, index)   // each response REPLACES rows — one full screen of 25 (UI-Reference §5.4).
    } catch {
      setError(i18n.t('files.error.loadFailed'))
    } finally {
      setLoading(false)
    }
  }

  const pills = ['all', 'active', 'expired'] as const

  // US-043-04: the row's workspace name; an archived one carries a tooltip, an admin's name narrows the list to that workspace.
  function workspaceTag(ws: WorkspaceTagDto): ReactElement {
    const title = ws.archived ? i18n.t('org.files.archived') : undefined
    return wsData !== null
      ? <button type="button" className="mf-ws-tag" title={title} onClick={() => setWsFilter(ws.id)}>{ws.name}</button>
      : <span title={title}>{ws.name}</span>
  }
  const prevDisabled = pageIndex === 0

  function openDelete(row: MyTransferRowDto): void {
    setDeleteError(null)   // a fresh open must not show the previous failure
    focusAfterDeleteRef.current = false   // review r1: a stale success flag must not steal focus from a later cancel.
    deleteTargetIdRef.current = row.id
    setDeleteTargetId(row.id)
  }

  function closeDelete(): void {
    deleteTargetIdRef.current = null
    setDeleteTargetId(null)
    setDeleteError(null)
  }

  // US-045-01 (FR-045-5): clear the box AND reset committedQ so a fresh page-0 fetch runs without q.
  function clearSearch(): void {
    setQuery('')
    setCommittedQ('')
    searchInputRef.current?.focus()
  }

  /**
   * T-009-06 (AC-009-2 client half): DELETE /api/v1/transfers/{id}. Success = 204 NoContent OR 404 with a
   * problem body of code === 'NOT_FOUND' (EC-009-2: a second tab deleting the same transfer — no error,
   * the row quietly vanishes). The body is parsed defensively (.catch(() => null)): a bare 404 WITHOUT a
   * code is NOT success. Success → remove row locally + role=status toast; failure (anything else) →
   * inline role=alert error in the modal, modal stays open.
   */
  async function confirmDelete(): Promise<void> {
    const id = deleteTargetId
    if (id === null) return
    setDeleteError(null)
    let reason = i18n.t('files.error.deleteFailed')
    try {
      const res = await fetch(`${API_BASE}/transfers/${id}`, { method: 'DELETE', credentials: 'include', headers: { traceparent: getTraceParent() } })
      const parsedBody = (await res.json().catch(() => null)) as { code?: string } | null
      const ok = res.status === 204 || (res.status === 404 && parsedBody?.code === 'NOT_FOUND')
      if (ok) {
        // EC-009-2: remove the row locally (it's gone server-side — a NOT_FOUND on re-fetch is expected).
        setRows((prev) => prev.filter((r) => r.id !== id))
        if (deleteTargetIdRef.current === id) {   // a late answer must not close or steal focus from another row's dialog
          focusAfterDeleteRef.current = true   // EC-065-3.1: the trigger row is gone; focus lands on New transfer.
          deleteTargetIdRef.current = null
          setDeleteTargetId(null)
        }
        setToast(i18n.t('files.toast.deleted'))   // role=status below — D-6 files-page-owned region.
        if (toastTimerRef.current !== null) window.clearTimeout(toastTimerRef.current)
        toastTimerRef.current = window.setTimeout(() => setToast(null), 5000)   // 5 s auto-dismiss (App deleteToast precedent)
        return
      }
      if (res.status === 401) reason = i18n.t('files.error.deleteSignedOut')   // EC-065-3.2: session gone.
    } catch {
      reason = i18n.t('files.error.deleteOffline')   // EC-065-3.2: the request never reached the server.
    }
    if (deleteTargetIdRef.current === id) setDeleteError(reason)   // role=alert; modal stays open.
  }

  /**
   * T-009-06 (FR-009-3): copy `{origin}/t/{linkId}` — the recipient URL form pinned by LinkId.cs.
   * navigator.clipboard.writeText with the execCommand fallback pattern from LinkScreen.tsx:68.
   */
  async function copyLink(row: MyTransferRowDto): Promise<void> {
    const url = `${window.location.origin}/t/${row.linkId}`
    let ok = false
    try {
      await navigator.clipboard.writeText(url)
      ok = true
    } catch {
      // Fallback: temporary textarea + execCommand (non-secure contexts).
      const ta = document.createElement('textarea')
      ta.value = url
      ta.style.position = 'fixed'
      ta.style.opacity = '0'
      document.body.appendChild(ta)
      ta.select()
      try {
        ok = document.execCommand('copy')
      } finally {
        document.body.removeChild(ta)
      }
    }
    if (ok) {
      setToast(`Link copied: ${url}`)   // role=status — same 5 s auto-dismiss region.
      if (toastTimerRef.current !== null) window.clearTimeout(toastTimerRef.current)
      toastTimerRef.current = window.setTimeout(() => setToast(null), 5000)
    }
  }

  // T-009-06 (D4): View opens the recipient page in a new context — RecipientPage is a guest route (App.tsx branch).
  function viewLink(row: MyTransferRowDto): void {
    const url = `${window.location.origin}/t/${row.linkId}`
    window.open(url, '_blank', 'noopener')   // noopener: the recipient page must not reach back to this window.
  }

  // T-010-03 (FR-010-4): Re-send navigates to /resend/{originalTransferId} — App's route branch mounts ReSendScreen,
  // which POSTs endpoint 16 to mint the new draft. Same pushState + popstate pattern as App.goHome.
  // Endpoint 14 returns ids in 'n' form (no dashes); the route (resendRoute.ts) expects standard dashed GUIDs.
  function resend(row: MyTransferRowDto): void {
    const id = row.id.length === 32
      ? `${row.id.slice(0, 8)}-${row.id.slice(8, 12)}-${row.id.slice(12, 16)}-${row.id.slice(16, 20)}-${row.id.slice(20)}`
      : row.id
    window.history.pushState('', '', `/resend/${id}`)
    window.dispatchEvent(new PopStateEvent('popstate'))
  }

  function newCollection(): void {
    window.history.pushState('', '', NEW_COLLECTION_PATH)
    window.dispatchEvent(new PopStateEvent('popstate'))
  }

  function newDocument(): void {
    window.history.pushState('', '', NEW_DOCUMENT_PATH)
    window.dispatchEvent(new PopStateEvent('popstate'))
  }

  const deleteTarget = rows.find((r) => r.id === deleteTargetId)

  return (
    <div className="mf">
      <div className="mf-header">
        <h1 className="mf-h1">{i18n.t('files.page.heading')}</h1>
        <button type="button" className="mf-new-btn" ref={newTransferRef} onClick={onNewTransfer}>{i18n.t('files.page.newTransfer')}</button>
      </div>

      {/* T-065-02-01 (US-065-02): toolbar — filter pills, then (feature.search on) the labelled search field. */}
      <div className="mf-toolbar">
        <div className="mf-pills">
          {pills.map((p) => (
            <button
              key={p}
              ref={p === 'all' ? allPillRef : undefined}
              type="button"
              className={`mf-pill${statusFilter === p ? ' mf-pill-active' : ''}`}
              aria-pressed={statusFilter === p}
              onClick={() => setStatusFilter(p)}
            >
              {p === 'all' ? i18n.t('files.pill.all') : p === 'active' ? i18n.t('files.status.active') : i18n.t('files.status.expired')}
            </button>
          ))}
        </div>
        {/* US-043-04 (AC-043-3): an org admin switches between workspaces; "All workspaces" is the default. */}
        {wsData !== null && wsStrings && (
          <div className="mf-pills mf-ws-pills" role="group" aria-label={i18n.t('org.files.filterLabel')}>
            <button
              type="button"
              className={`mf-pill${wsData.selected === 'all' ? ' mf-pill-active' : ''}`}
              aria-pressed={wsData.selected === 'all'}
              onClick={() => setWsFilter('all')}
            >
              {i18n.t('org.files.allWorkspaces')}
            </button>
            {wsData.options.map((o) => (
              <button
                key={o.id}
                type="button"
                className={`mf-pill${wsData.selected === o.id ? ' mf-pill-active' : ''}`}
                aria-pressed={wsData.selected === o.id}
                onClick={() => setWsFilter(o.id)}
              >
                {o.name}
              </button>
            ))}
          </div>
        )}
        {/* T-065-04-01 (AC-065-4.2/4.3): used of allowed + View plan; absent while loading and when usage cannot load. */}
        {storage !== null && (
          <p className="mf-storage">
            {i18n.t('files.storage.used', { used: formatBytes(storage.usedBytes), allowed: formatBytes(storage.allowedBytes) })}
            {' '}
            <a className="mf-storage-link" href={PLAN_PATH}>{i18n.t('files.storage.viewPlan')}</a>
          </p>
        )}
        {/* US-045-01 (FR-045-5): search — rendered only when feature.search is on. */}
        {searchOn && (
          <div className="mf-search field" role="search">
            <label htmlFor="mf-search-input" className="field-label">{i18n.t('files.search.label')}</label>
            <div className="mf-search-box">
              <input id="mf-search-input" ref={searchInputRef} type="search" className="mf-search-input" value={query} maxLength={SEARCH_MAX_LENGTH}
                placeholder={i18n.t('files.search.placeholder')} onChange={(e) => setQuery(e.target.value)} />
              {query !== '' && (
                <button type="button" className="mf-search-clear" aria-label={i18n.t('files.search.clear')} onClick={clearSearch}>×</button>
              )}
            </div>
          </div>
        )}
      </div>

      {loading && <p className="mf-loading">{i18n.t('files.loading.label')}</p>}

      {!loading && error && (
        <p role="alert" className="mf-error">
          {error}
          {' '}
          <button type="button" className="mf-retry" onClick={() => void goToPage(pageIndex)}>{i18n.t('files.pagination.retry')}</button>
        </p>
      )}

      {!loading && !error && rows.length > 0 && (
        <>
          <ul className="mf-list">
            {rows.map((row) => {
              const chip = statusChip(row.status)
              const remaining = formatRemaining(row.expiresAtUtc, nowMs)
              const actions = rowActions(row.status)
              const title = row.fileCount > 1 ? i18n.t('files.row.nameMore', { name: row.name, count: row.fileCount - 1 }) : row.name
              // T-065-01-01 (AC-065-1.2): the first action is the primary one (btn-secondary); every other is btn-quiet.
              const buttons: ReactElement[] = []
              let index = 0
              const rowButton = (key: string, label: string, onClick: (e: MouseEvent<HTMLButtonElement>) => void, extra?: ButtonHTMLAttributes<HTMLButtonElement>, ariaLabel: string | null = label): void => {
                buttons.push(
                  <button key={key} type="button" className={index === 0 ? 'btn-secondary mf-action' : 'btn-quiet mf-action'} aria-label={ariaLabel ?? undefined} onClick={onClick} {...extra}>{label}</button>,
                )
                index += 1
              }
              for (const a of actions) {
                if (a === 'copy') rowButton('copy', i18n.t('files.action.copyLink'), () => void copyLink(row))
                else if (a === 'view') rowButton('view', i18n.t('files.action.view'), () => viewLink(row))
                else rowButton('resend', i18n.t('files.action.resend'), () => resend(row))
              }
              if (analyticsOn) {
                rowButton('downloads', i18n.t('files.analytics.toggle'), () => setOpenAnalyticsId((cur) => (cur === row.id ? null : row.id)), {
                  'aria-expanded': openAnalyticsId === row.id,
                  'aria-controls': openAnalyticsId === row.id ? downloadsPanelId(row.id) : undefined,
                }, null)
              }
              rowButton('delete', i18n.t('files.action.deleteRow'), (e) => { e.currentTarget.focus(); openDelete(row) })
              return (
                <li key={row.id} className="mf-row">
                  <div className="mf-main">
                    <p className="mf-name" title={row.name}>{title}</p>
                    <p className="mf-meta">
                      {row.fileCount === 1 ? i18n.t('files.row.oneFile') : i18n.t('files.row.filesMany', { count: row.fileCount })} · {formatBytes(row.totalBytes)} · {recipientLabel(row.recipientCount)} · {downloadsLabel(row.downloadsCount, row.maxDownloads)}
                      {row.workspace != null && wsStrings && <>{' · '}{workspaceTag(row.workspace)}</>}
                    </p>
                  </div>
                  <div className="mf-life">
                    <DayStrip start={openedAt} end={new Date(row.expiresAtUtc)} size="compact" />
                    {isUnderOneDay(row.expiresAtUtc, nowMs) && <span className="mf-countdown">{remaining.text}</span>}
                  </div>
                  <div className="mf-status"><span className={`mf-chip mf-chip-${chip.tone}`}>{chip.text}</span></div>
                  {/* T-009-06 / T-065-01-01 (UI-Reference §5.4): row actions in state order; a draft has no link yet, a deleted transfer no Send again. */}
                  <div className="mf-actions">{buttons}</div>
                  {analyticsOn && openAnalyticsId === row.id && (
                    <div className="mf-dl-row"><DownloadsPanel transferId={row.id} status={row.status} /></div>
                  )}
                </li>
              )
            })}
          </ul>

          <div className="mf-paging">
            <button type="button" className="btn-secondary mf-prev" disabled={prevDisabled} onClick={() => void goToPage(pageIndex - 1)}>
              {i18n.t('files.pagination.prev')}
            </button>
            <button type="button" className="btn-secondary mf-next" disabled={!hasNext} onClick={() => void goToPage(pageIndex + 1)}>
              {i18n.t('files.pagination.next')}
            </button>
          </div>
        </>
      )}

      {/* FR-009-5 / US-065-02: one empty sheet — no-match (query), filter-empty, first-use. */}
      {!loading && !error && rows.length === 0 && (
        <div className="mf-empty">
          {activeQ !== '' ? (
            <>
              <div className="mf-empty-copy"><p className="mf-empty-text">{i18n.t('files.search.noMatch', { query: activeQ })}</p></div>
              <button type="button" className="btn-secondary mf-empty-action" onClick={clearSearch}>{i18n.t('files.search.clear')}</button>
            </>
          ) : statusFilter !== 'all' ? (
            <>
              <div className="mf-empty-copy"><p className="mf-empty-text">{statusFilter === 'active' ? i18n.t('files.empty.noActive') : i18n.t('files.empty.noExpired')}</p></div>
              <button type="button" className="btn-secondary mf-empty-action" onClick={() => { setStatusFilter('all'); allPillRef.current?.focus() }}>{i18n.t('files.empty.showAll')}</button>
            </>
          ) : (
            <>
              <div className="mf-empty-copy">
                <h2 className="mf-empty-heading">{i18n.t('files.empty.heading')}</h2>
                <p className="mf-empty-text">{i18n.t('files.empty.text')}</p>
              </div>
              <button type="button" className="btn-primary mf-empty-cta" onClick={onNewTransfer}>{i18n.t('files.empty.cta')}</button>
            </>
          )}
        </div>
      )}

      {/* US-025-01 / T-065-04-01 (AC-065-4.1, EC-065-4.1): Collections below the transfers; no list endpoint yet (F-COL-001). */}
      {collectOn && (
        <section className="mf-collections" aria-labelledby="mf-collections-heading">
          <div className="mf-collections-head">
            <h2 id="mf-collections-heading" className="mf-collections-heading">{i18n.t('files.collections.heading')}</h2>
            <button type="button" className="btn-secondary mf-collections-new" onClick={newCollection}>{i18n.t('files.collections.newCollection')}</button>
          </div>
          <p className="mf-collections-tagline">{i18n.t('files.collections.tagline')}</p>
        </section>
      )}

      {/* US-034-01 (F-ALB-001): My albums below Collections; exists only with feature.albums on. */}
      {albumsOn && <MyAlbumsSection />}

      {/* US-030-01 (F-SGN-001): send a document for signature; exists only with feature.sign on. */}
      {signOn && (
        <section className="mf-collections" aria-labelledby="mf-documents-heading">
          <div className="mf-collections-header">
            <h2 id="mf-documents-heading" className="mf-collections-heading">{i18n.t('files.documents.heading')}</h2>
            <button type="button" className="btn-secondary mf-collections-new" onClick={newDocument}>{i18n.t('files.documents.newDocument')}</button>
          </div>
        </section>
      )}

      {/* T-009-06 (AC-009-2 client half): delete confirm modal; CHORE-dialog-a11y: the shared ConfirmDialog owns focus, Escape and the pending state. */}
      {deleteTarget !== undefined && (
        <ConfirmDialog
          titleId="mf-delete-title"
          title={i18n.t('files.delete.title')}
          error={deleteError}
          cancelLabel={i18n.t('files.delete.cancel')}
          confirmLabel={i18n.t('files.action.deleteRow')}
          busyLabel={i18n.t('files.delete.deleting')}
          confirmClassName="pf-modal-confirm"
          className="mf-delete"
          onClose={closeDelete}
          onConfirm={confirmDelete}
        >
          {/* AC-009-2: the copy names exactly what's going away — count + size from the ROW data (formatBytes). */}
          <p className="pf-modal-copy">
            <strong className="mf-delete-what">{deleteTarget.fileCount === 1 ? i18n.t('files.delete.oneFile') : i18n.t('files.delete.filesMany', { count: deleteTarget.fileCount })}, {formatBytes(deleteTarget.totalBytes)}</strong>. {i18n.t('files.delete.cannotUndo')}
          </p>
        </ConfirmDialog>
      )}

      {/* T-009-06 (D-6): files-page-owned status region — success toasts auto-dismiss in 5 s (reuses .dz-toast). */}
      {toast !== null && <p role="status" className="dz-toast">{toast}</p>}
    </div>
  )
}

export default FilesPage
