import { useEffect, useMemo, useRef, useState } from 'react'
import type { ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import { formatDate } from '../../core/i18n/format'
import { AZURITE_LOOPBACK_ORIGIN, toBrowserBlobUrl } from '../../core/blob/azuriteSas'
import { copyText } from '../../core/ui/copyText'
import { formatBytes } from '../../core/upload/formatBytes'
import ErrorScreen from '../errors/ErrorScreen'
import { SEARCH_DEBOUNCE_MS, SEARCH_MAX_LENGTH, normalizeQuery } from '../files/search'
import { collectionStatusChip, entryActions, entryStatusChip, fetchCollectionEntries, setEntryStatus } from './collectionEntries'
import type { CollectionEntryDto, CollectionHeaderDto, EntriesFilter, EntryAction, EntryStatusFilter, ReopenedState } from './collectionEntries'
import { collectUrl } from './createCollection'
import DoneConfirmDialog from './DoneConfirmDialog'
import { pastDueUntil } from './dueDate'
import { pollEntryZip } from './entryZip'
import ReopenCollection from './ReopenCollection'

const COPIED_MS = 2000

const STATUS_OPTIONS: { value: EntryStatusFilter; label: string }[] = [
  { value: '', label: 'collect.dashboard.statusAll' },
  { value: 'received', label: 'collect.dashboard.statusReceived' },
  { value: 'accepted', label: 'collect.dashboard.statusAccepted' },
  { value: 'declined', label: 'collect.dashboard.statusDeclined' },
  { value: 'done', label: 'collect.dashboard.statusDone' },
]

const ACTION_LABEL: Record<EntryAction, string> = {
  accepted: 'collect.dashboard.actionAccept',
  declined: 'collect.dashboard.actionDecline',
  done: 'collect.dashboard.actionDone',
}

const ACTION_LABEL_FOR: Record<EntryAction, string> = {
  accepted: 'collect.dashboard.actionAcceptFor',
  declined: 'collect.dashboard.actionDeclineFor',
  done: 'collect.dashboard.actionDoneFor',
}

type Phase =
  | { kind: 'loading' }
  | { kind: 'notFound' }
  | { kind: 'error'; correlationId?: string }
  | { kind: 'found' }

function navigate(path: string): void {
  window.history.pushState('', '', path)
  window.dispatchEvent(new PopStateEvent('popstate'))
}

/**
 * US-027-01 (F-COL-003, FR-027-1/5, AC-027-1): the owner's submissions dashboard at /collections/{id}.
 * One table of every entry, newest first (name or Anonymous, email, file count, size, status chip, submit time), a count line,
 * Prev/Next cursor paging (each page replaces the rows), an empty state with Copy link, and a Closed chip on a closed collection.
 * A 404 (not yours, unknown or gate off) shows the SPA not-found screen.
 * US-027-03 (FR-027-3): per-row ghost actions Accept / Decline / Mark done. Not optimistic: the row changes only on the server's 200;
 * any failure shows an alert and refetches the page. Mark done asks for confirmation first (it cannot be undone).
 * US-029-01: a Done row dims its meta (not the chip or actions).
 * US-028-02: a late row shows a muted "late" text chip after its time.
 * US-027-02 (FR-027-2): a Zip ghost button on every row with files. One zip runs at a time (every Zip button is disabled meanwhile);
 * the active one shows a spinner and "Preparing zip…" while f-zip builds it, then the browser navigates to the zip. Too large and
 * failure each show an alert. Unmounting aborts the poll.
 * US-027-04 (FR-027-4): a filter bar (search box debounced 300 ms + status select) above the table. A filter change refetches page 0
 * without the loading screen (the input keeps focus); the total stays the unfiltered count; no match shows a muted line, not an error.
 * A request counter drops the outcome of any fetch that a newer one has superseded.
 * US-028-01: a collection status chip + amber past-due banner with the grace end date (never for a collection without a due date).
 * US-028-03: a closed collection shows `Closed {date}` and a Re-open control (optional new due date, confirm dialog without one); a re-open
 * shows the server's state at once and refetches the rows.
 */
export default function CollectionDashboardPage({ collectionId }: { collectionId: string }): ReactElement {
  const [phase, setPhase] = useState<Phase>({ kind: 'loading' })
  const [attempt, setAttempt] = useState(0)
  const [query, setQuery] = useState('')
  const [committedQ, setCommittedQ] = useState('')
  const [statusFilter, setStatusFilter] = useState<EntryStatusFilter>('')
  const [collection, setCollection] = useState<CollectionHeaderDto | null>(null)
  const [total, setTotal] = useState(0)
  const [rows, setRows] = useState<CollectionEntryDto[]>([])
  const [pageIndex, setPageIndex] = useState(0)
  const [hasNext, setHasNext] = useState(false)
  const [loading, setLoading] = useState(false)
  const [pageError, setPageError] = useState(false)
  const [copied, setCopied] = useState(false)
  const [pendingId, setPendingId] = useState<string | null>(null)
  const [confirmId, setConfirmId] = useState<string | null>(null)
  const [confirmFailed, setConfirmFailed] = useState(false)
  const [statusError, setStatusError] = useState(false)
  const [announce, setAnnounce] = useState('')
  const [focusAfter, setFocusAfter] = useState<string | null>(null)
  const [zipId, setZipId] = useState<string | null>(null)
  const [zipError, setZipError] = useState<'tooLarge' | 'failed' | null>(null)
  const zipAbort = useRef<AbortController | null>(null)
  const headingRef = useRef<HTMLHeadingElement>(null)
  // cursorsRef[i] is the opaque cursor that loads page i; page 0 is always null.
  const cursorsRef = useRef<(string | null)[]>([null])
  const copiedTimer = useRef<number | undefined>(undefined)
  // Newest-request-wins: every fetch takes ++seqRef and drops its outcome when a newer one started.
  const seqRef = useRef(0)
  const foundRef = useRef(false)
  const filter = useMemo<EntriesFilter>(() => ({ q: committedQ, status: statusFilter }), [committedQ, statusFilter])

  useEffect(() => {
    const timer = window.setTimeout(() => setCommittedQ(normalizeQuery(query)), SEARCH_DEBOUNCE_MS)
    return () => window.clearTimeout(timer)
  }, [query])

  useEffect(() => {
    // The first load shows the loading screen; later filter changes keep the page (and the input focus).
    if (!foundRef.current) setPhase({ kind: 'loading' })
    else { setLoading(true); setPageError(false) }
    cursorsRef.current = [null]
    const seq = ++seqRef.current
    void fetchCollectionEntries(collectionId, null, filter).then((outcome) => {
      if (seq !== seqRef.current) return
      setLoading(false)
      if (outcome.kind === 'found') {
        foundRef.current = true
        cursorsRef.current[1] = outcome.nextCursor
        setCollection(outcome.collection)
        setTotal(outcome.total)
        setRows(outcome.items)
        setPageIndex(0)
        setHasNext(outcome.nextCursor !== null)
        setPageError(false)
        setPhase({ kind: 'found' })
      } else if (foundRef.current) {
        // Cursors were reset for the new filter: drop the old filter's rows and paging so nothing stale stays on screen.
        setRows([])
        setPageIndex(0)
        setHasNext(false)
        setPageError(true)
      } else {
        setPhase(outcome)
      }
    })
  }, [collectionId, attempt, filter])

  useEffect(() => () => { seqRef.current++ }, [])

  useEffect(() => () => window.clearTimeout(copiedTimer.current), [])
  useEffect(() => () => zipAbort.current?.abort(), [])

  // WCAG 2.4.3: the clicked button may be gone after a change; move focus to the row's first action, else the heading.
  useEffect(() => {
    if (focusAfter === null) return
    const rowAction = document.querySelector<HTMLElement>(`tr[data-entry-id="${focusAfter}"] .cd-action`)
    ;(rowAction ?? headingRef.current)?.focus()
    setFocusAfter(null)
  }, [focusAfter, rows])

  async function goToPage(index: number): Promise<void> {
    if (loading || index < 0 || index >= cursorsRef.current.length) return
    setLoading(true)
    setPageError(false)
    const seq = ++seqRef.current
    const outcome = await fetchCollectionEntries(collectionId, cursorsRef.current[index], filter)
    if (seq !== seqRef.current) return
    if (outcome.kind === 'found') {
      cursorsRef.current[index + 1] = outcome.nextCursor
      setRows(outcome.items)
      setTotal(outcome.total)
      setPageIndex(index)
      setHasNext(outcome.nextCursor !== null)
    } else {
      setPageError(true)
    }
    setLoading(false)
  }

  async function changeStatus(row: CollectionEntryDto, action: EntryAction): Promise<void> {
    setPendingId(row.id)
    setStatusError(false)
    setConfirmFailed(false)
    const outcome = await setEntryStatus(collectionId, row.id, action)
    setPendingId(null)
    if (outcome.kind === 'ok') {
      setRows((rs) => rs.map((x) => (x.id === row.id ? { ...x, status: outcome.status } : x)))
      setAnnounce(i18n.t('collect.dashboard.statusChanged', { status: entryStatusChip(outcome.status).text }))
      setFocusAfter(row.id)
      setConfirmId(null)
      return
    }
    if (confirmId !== null) setConfirmFailed(true)
    else setStatusError(true)
    void resyncPage()
  }

  /** US-027-02: builds (or fetches the cached) zip of one person's files, then navigates the tab to it like a per-file download. */
  async function startZip(row: CollectionEntryDto): Promise<void> {
    zipAbort.current?.abort()
    const controller = new AbortController()
    zipAbort.current = controller
    setZipError(null)
    setZipId(row.id)
    const outcome = await pollEntryZip(collectionId, row.id, {
      signal: controller.signal,
      onPreparing: () => setAnnounce(i18n.t('collect.dashboard.zipPreparing')),
    })
    if (outcome.kind === 'aborted' || controller.signal.aborted) return
    try {
      if (outcome.kind === 'ready') {
        const href = await toBrowserBlobUrl(outcome.url, AZURITE_LOOPBACK_ORIGIN)
        if (controller.signal.aborted) return
        window.location.href = href
      } else {
        setZipError(outcome.kind === 'tooLarge' ? 'tooLarge' : 'failed')
      }
    } catch {
      if (!controller.signal.aborted) setZipError('failed')
    } finally {
      if (!controller.signal.aborted) setZipId(null)
    }
  }

  /** Refetches the current page so the rows show the server's truth (two-tab case). */
  async function resyncPage(): Promise<void> {
    setLoading(true)
    setPageError(false)
    const seq = ++seqRef.current
    const outcome = await fetchCollectionEntries(collectionId, cursorsRef.current[pageIndex], filter)
    if (seq !== seqRef.current) return
    if (outcome.kind === 'found') {
      cursorsRef.current[pageIndex + 1] = outcome.nextCursor
      setRows(outcome.items)
      setTotal(outcome.total)
      setHasNext(outcome.nextCursor !== null)
    } else {
      setPageError(true)
    }
    setLoading(false)
  }

  /** US-028-03: shows the server's state at once, then refetches the rows (the late flags follow the due date). */
  function handleReopened(state: ReopenedState): void {
    setCollection((c) => (c === null ? c : { ...c, ...state, closedAt: null }))
    setAnnounce(i18n.t('collect.dashboard.reopened'))
    setFocusAfter(collectionId) // no row has this id, so focus lands on the heading: the Re-open button is gone
    void resyncPage()
  }

  function closeConfirm(): void {
    if (pendingId !== null) return
    setConfirmId(null)
    setConfirmFailed(false)
  }

  async function copyLink(): Promise<void> {
    if (!collection) return
    if (await copyText(collectUrl(collection.linkId))) {
      setCopied(true)
      window.clearTimeout(copiedTimer.current)
      copiedTimer.current = window.setTimeout(() => setCopied(false), COPIED_MS)
    }
  }

  if (phase.kind === 'loading') {
    return <p role="status">{i18n.t('collect.dashboard.loading')}</p>
  }
  if (phase.kind === 'notFound') {
    return <ErrorScreen titleKey="notFoundTitle" actionLabelKey="goHome" onAction={() => navigate('/')} />
  }
  if (phase.kind === 'error') {
    return <ErrorScreen titleKey="somethingWrongTitle" actionLabelKey="tryAgain" correlationId={phase.correlationId} onAction={() => setAttempt((n) => n + 1)} />
  }
  if (!collection) return <p role="status">{i18n.t('collect.dashboard.loading')}</p>

  const stateChip = collectionStatusChip(collection.status, collection.closedAt)
  const until = pastDueUntil(collection.status, collection.graceEndsAt)

  return (
    <section className="cd">
      <div className="cd-head">
        <h1 className="cd-heading" tabIndex={-1} ref={headingRef}>{collection.title}</h1>
        <span className={`cd-chip cd-chip-${stateChip.tone} cd-state`}>{stateChip.text}</span>
      </div>
      {collection.status === 'closed' && <ReopenCollection collectionId={collectionId} onReopened={handleReopened} />}
      {until && <p className="due-banner">{i18n.t('collect.dashboard.pastDueBanner', { date: formatDate(until) })}</p>}
      <p className="cd-count">{total === 1 ? i18n.t('collect.dashboard.countOne') : i18n.t('collect.dashboard.countMany', { count: total })}</p>

      {total === 0 ? (
        <div className="cd-empty">
          <svg className="cd-empty-icon" aria-hidden="true" width="32" height="32" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round">
            <path d="M22 12h-6l-2 3h-4l-2-3H2" />
            <path d="M5.45 5.11 2 12v6a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2v-6l-3.45-6.89A2 2 0 0 0 16.76 4H7.24a2 2 0 0 0-1.79 1.11z" />
          </svg>
          <p className="cd-empty-text">{i18n.t('collect.dashboard.empty')}</p>
          <button type="button" className="mf-new-btn cd-copy" onClick={() => { void copyLink() }}>
            {copied ? i18n.t('collect.dashboard.copied') : i18n.t('collect.dashboard.copyLink')}
          </button>
          <p className="cd-loading" role="status">{announce}</p>
        </div>
      ) : (
        <>
          <div className="cd-filter" role="search">
            <input
              type="search"
              className="cd-filter-input"
              maxLength={SEARCH_MAX_LENGTH}
              value={query}
              aria-label={i18n.t('collect.dashboard.searchLabel')}
              placeholder={i18n.t('collect.dashboard.searchPlaceholder')}
              onChange={(e) => setQuery(e.target.value)}
            />
            <select
              className="cd-filter-select"
              value={statusFilter}
              aria-label={i18n.t('collect.dashboard.statusFilterLabel')}
              onChange={(e) => setStatusFilter(e.target.value as EntryStatusFilter)}
            >
              {STATUS_OPTIONS.map((o) => <option key={o.value} value={o.value}>{i18n.t(o.label)}</option>)}
            </select>
          </div>
          {rows.length === 0 && !pageError && (committedQ !== '' || statusFilter !== '') ? (
            <p className="cd-no-match">
              {committedQ !== '' ? i18n.t('collect.dashboard.noMatch', { query: committedQ }) : i18n.t('collect.dashboard.noMatchStatus')}
            </p>
          ) : (
          <div className="cd-table-wrap">
            <table className="cd-table" aria-label={i18n.t('collect.dashboard.tableLabel')} aria-busy={loading}>
              <thead>
                <tr>
                  <th scope="col">{i18n.t('collect.dashboard.colPerson')}</th>
                  <th scope="col">{i18n.t('collect.dashboard.colEmail')}</th>
                  <th scope="col">{i18n.t('collect.dashboard.colFiles')}</th>
                  <th scope="col">{i18n.t('collect.dashboard.colSize')}</th>
                  <th scope="col">{i18n.t('collect.dashboard.colStatus')}</th>
                  <th scope="col">{i18n.t('collect.dashboard.colSubmitted')}</th>
                  <th scope="col">{i18n.t('collect.dashboard.colActions')}</th>
                </tr>
              </thead>
              <tbody>
                {rows.map((row) => {
                  const chip = entryStatusChip(row.status)
                  const name = row.senderName ?? i18n.t('collect.dashboard.anonymous')
                  return (
                    <tr key={row.id} data-entry-id={row.id} aria-busy={pendingId === row.id} className={row.status === 'done' ? 'cd-row-done' : undefined}>
                      <td>{name}</td>
                      <td>{row.senderEmail ?? ''}</td>
                      <td>{row.fileCount}</td>
                      <td>{formatBytes(row.sizeBytes)}</td>
                      <td className="cd-status"><span className={`cd-chip cd-chip-${chip.tone}`}>{chip.text}</span></td>
                      <td>
                        {formatDate(row.submittedAt, { month: 'short', day: 'numeric', year: 'numeric', hour: '2-digit', minute: '2-digit' })}
                        {row.late === true && <span className="cd-late">{i18n.t('collect.dashboard.late')}</span>}
                      </td>
                      <td className="cd-actions">
                        {entryActions(row.status).map((action) => (
                          <button
                            key={action}
                            type="button"
                            className="au-ghost-btn cd-action"
                            disabled={pendingId !== null}
                            aria-label={i18n.t(ACTION_LABEL_FOR[action], { name })}
                            onClick={() => { if (action === 'done') { setConfirmId(row.id); setConfirmFailed(false) } else { void changeStatus(row, action) } }}
                          >
                            {i18n.t(ACTION_LABEL[action])}
                          </button>
                        ))}
                        {row.fileCount > 0 && (
                          <button
                            type="button"
                            className="au-ghost-btn cd-zip"
                            disabled={zipId !== null}
                            aria-busy={zipId === row.id}
                            aria-label={i18n.t('collect.dashboard.actionZipFor', { name })}
                            onClick={() => { void startZip(row) }}
                          >
                            {zipId === row.id
                              ? <><span className="cd-spinner" aria-hidden="true" />{i18n.t('collect.dashboard.zipPreparing')}</>
                              : i18n.t('collect.dashboard.actionZip')}
                          </button>
                        )}
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>
          )}
          <p className="cd-loading" role="status">{loading ? i18n.t('collect.dashboard.loading') : announce}</p>
          {pageError && <p className="cd-error" role="alert">{i18n.t('collect.dashboard.loadFailed')}</p>}
          {statusError && <p className="cd-error" role="alert">{i18n.t('collect.dashboard.statusFailed')}</p>}
          {zipError === 'tooLarge' && <p className="cd-error" role="alert">{i18n.t('collect.dashboard.zipTooLarge')}</p>}
          {zipError === 'failed' && <p className="cd-error" role="alert">{i18n.t('collect.dashboard.zipFailed')}</p>}
          <div className="cd-pager">
            <button type="button" className="cd-prev" disabled={pageIndex === 0 || loading} onClick={() => { void goToPage(pageIndex - 1) }}>
              {i18n.t('collect.dashboard.prev')}
            </button>
            <button type="button" className="cd-next" disabled={!hasNext || loading} onClick={() => { void goToPage(pageIndex + 1) }}>
              {i18n.t('collect.dashboard.next')}
            </button>
          </div>
        </>
      )}
      {confirmId !== null && (
        <DoneConfirmDialog
          busy={pendingId !== null}
          failed={confirmFailed}
          onClose={closeConfirm}
          onConfirm={() => {
            const row = rows.find((x) => x.id === confirmId)
            if (row) void changeStatus(row, 'done')
          }}
        />
      )}
    </section>
  )
}
