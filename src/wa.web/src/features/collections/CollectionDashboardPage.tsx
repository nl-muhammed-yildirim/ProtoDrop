import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import type { ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import { formatDate } from '../../core/i18n/format'
import { AZURITE_LOOPBACK_ORIGIN, toBrowserBlobUrl } from '../../core/blob/azuriteSas'
import { copyText } from '../../core/ui/copyText'
import { isPlainLeftClick } from '../../core/ui/linkClick'
import { formatBytes } from '../../core/upload/formatBytes'
import ErrorScreen from '../errors/ErrorScreen'
import { FILES_PATH } from '../files/filesRoute'
import { SEARCH_DEBOUNCE_MS, SEARCH_MAX_LENGTH, normalizeQuery } from '../files/search'
import { collectionStatusChip, entryActions, entryStatusChip, fetchCollectionEntries, setEntryStatus } from './collectionEntries'
import type { CollectionEntryDto, CollectionHeaderDto, EntriesFilter, EntryAction, EntryStatus, EntryStatusFilter, FoundEntries, ReopenedState } from './collectionEntries'
import CollectionTimeline from './CollectionTimeline'
import { collectUrl } from './createCollection'
import DoneConfirmDialog from './DoneConfirmDialog'
import { pastDueUntil } from './dueDate'
import { entryLabels, entryName, submittedText } from './entryLabels'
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

const NO_FILTER: EntriesFilter = { q: '', status: '' }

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
 * US-027-03 (FR-027-3): per-row actions Accept / Decline / Mark done. Not optimistic: the row changes only on the server's 200;
 * any failure shows an alert and refetches the page. Mark done asks for confirmation first (it cannot be undone).
 * US-029-01: a Done row dims its meta (not the chip or actions).
 * US-028-02: a late row shows a muted "late" text chip after its time.
 * US-027-02 (FR-027-2): a Zip button on every row with files. One zip runs at a time (every Zip button is disabled meanwhile);
 * the active one shows a spinner and "Preparing zip…" while f-zip builds it, then the browser navigates to the zip. Too large and
 * failure each show an alert. Unmounting aborts the poll.
 * US-027-04 (FR-027-4): a filter bar (search box debounced 300 ms + status select) above the table. A filter change refetches page 0
 * without the loading screen (the input keeps focus); the total stays the unfiltered count; no match shows a muted line, not an error.
 * A request counter drops the outcome of any fetch that a newer one has superseded.
 * US-028-01: a collection status chip + amber past-due banner with the grace end date (never for a collection without a due date).
 * US-028-03: a closed collection shows `Closed {date}` and a Re-open control (optional new due date, confirm dialog without one); a re-open
 * shows the server's state at once and refetches the rows.
 * US-068-02 (F-UXR-009): the buttons follow the status (Accept primary on a received row, the next answer secondary, a correction quiet),
 * an opened / due / closes strip, a table above 900 px and cards below it, an error in the row it belongs to, and the Done dialog keeps
 * its own copy of the row so Confirm still works when the table resyncs.
 * A resync follows the page and filter on screen (a failed page or filter fetch shows the error with no rows of another filter), counts an
 * answer by hand only when no fetch ran since its click, and never takes focus from a dialog or a field the user is in.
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
  const [waiting, setWaiting] = useState<number | null>(null) // Received over the whole collection; null = an older API
  const [confirmRow, setConfirmRow] = useState<CollectionEntryDto | null>(null)
  const confirmRef = useRef<CollectionEntryDto | null>(null) // the same row, readable from a request that started in an earlier render
  const [confirmFailed, setConfirmFailed] = useState(false)
  const [rowError, setRowError] = useState<{ id: string; key: string } | null>(null)
  const [announce, setAnnounce] = useState('')
  const [focusAfter, setFocusAfter] = useState<string | null>(null)
  const [zipId, setZipId] = useState<string | null>(null)
  const zipAbort = useRef<AbortController | null>(null)
  const headingRef = useRef<HTMLHeadingElement>(null)
  // cursorsRef[i] is the opaque cursor that loads page i; page 0 is always null.
  const cursorsRef = useRef<(string | null)[]>([null])
  const copiedTimer = useRef<number | undefined>(undefined)
  // Newest-request-wins: every fetch takes ++seqRef and drops its outcome when a newer one started.
  const seqRef = useRef(0)
  const foundRef = useRef(false)
  const mountedRef = useRef(false)
  // The page and filter on screen right now, readable from a request that started in an earlier render (a resync must not use stale ones).
  const viewRef = useRef<{ index: number; filter: EntriesFilter }>({ index: 0, filter: NO_FILTER })
  // The page and filter whose rows are on screen; viewRef runs ahead of it while a request is under way, and failPage moves it back.
  const shownRef = useRef<{ index: number; filter: EntriesFilter }>({ index: 0, filter: NO_FILTER })
  const settledSeqRef = useRef(0) // the newest fetch that finished and was not superseded: an answer is "fresh" only if no fetch started after its click
  const filter = useMemo<EntriesFilter>(() => ({ q: committedQ, status: statusFilter }), [committedQ, statusFilter])

  /** Shows one fetched page; every successful fetch ends here. */
  const showPage = useCallback((found: FoundEntries, index: number): void => {
    cursorsRef.current[index + 1] = found.nextCursor
    setRows(found.items)
    setTotal(found.total)
    setWaiting(found.receivedCount)
    viewRef.current.index = index
    shownRef.current = { ...viewRef.current }
    setPageIndex(index)
    setHasNext(found.nextCursor !== null)
    setPageError(false)
  }, [])

  /** A fetch of the view in `viewRef` failed: show the error, and never leave another filter's rows, or a page that is not on screen, as the view. */
  const failPage = useCallback((): void => {
    if (shownRef.current.filter !== viewRef.current.filter) {
      shownRef.current = { index: 0, filter: viewRef.current.filter }
      setRows([])
      setPageIndex(0)
      setHasNext(false)
    }
    viewRef.current.index = shownRef.current.index
    setPageError(true)
  }, [])

  useEffect(() => {
    const timer = window.setTimeout(() => setCommittedQ(normalizeQuery(query)), SEARCH_DEBOUNCE_MS)
    return () => window.clearTimeout(timer)
  }, [query])

  useEffect(() => {
    // The first load shows the loading screen; later filter changes keep the page (and the input focus).
    if (!foundRef.current) setPhase({ kind: 'loading' })
    else { setLoading(true); setPageError(false); setRowError(null) }
    cursorsRef.current = [null]
    viewRef.current = { index: 0, filter }
    const seq = ++seqRef.current
    void fetchCollectionEntries(collectionId, null, filter).then((outcome) => {
      if (seq !== seqRef.current) return
      settledSeqRef.current = seq
      setLoading(false)
      if (outcome.kind === 'found') {
        foundRef.current = true
        setCollection(outcome.collection)
        showPage(outcome, 0)
        setPhase({ kind: 'found' })
      } else if (foundRef.current) {
        failPage() // the cursors were reset for the new filter
      } else {
        setPhase(outcome)
      }
    })
  }, [collectionId, attempt, filter, showPage, failPage])

  useEffect(() => {
    mountedRef.current = true
    return () => { mountedRef.current = false; seqRef.current++ }
  }, [])

  useEffect(() => () => window.clearTimeout(copiedTimer.current), [])
  useEffect(() => () => zipAbort.current?.abort(), [])

  // WCAG 2.4.3: the clicked button may be gone after a change; when focus fell to the page body, move it to the row's first action, else the heading.
  useEffect(() => {
    if (focusAfter === null) return
    const active = document.activeElement
    if (confirmRef.current !== null || (active !== null && active !== document.body)) { setFocusAfter(null); return } // the user has put focus somewhere (a dialog, a field): keep it
    const rowAction = document.querySelector<HTMLElement>(`tr[data-entry-id="${focusAfter}"] .cd-action`)
    ;(rowAction ?? headingRef.current)?.focus()
    setFocusAfter(null)
  }, [focusAfter, rows])

  async function goToPage(index: number): Promise<void> {
    if (loading || index < 0 || index >= cursorsRef.current.length) return
    setLoading(true)
    setPageError(false)
    setRowError(null)
    viewRef.current.index = index // a resync that supersedes this fetch must load this page
    const seq = ++seqRef.current
    const outcome = await fetchCollectionEntries(collectionId, cursorsRef.current[index], filter)
    if (seq !== seqRef.current) return
    settledSeqRef.current = seq
    if (outcome.kind === 'found') showPage(outcome, index)
    else failPage()
    setLoading(false)
  }

  /** Opens the Done dialog for a row, or closes it. The dialog keeps its own copy: the row may leave the page while it is open. */
  function showConfirm(row: CollectionEntryDto | null): void {
    confirmRef.current = row
    setConfirmRow(row)
    setConfirmFailed(false)
  }

  /** A status change is settled: say so, close the dialog and put focus back in the row (or on the heading). */
  function finishChange(id: string, status: EntryStatus): void {
    setAnnounce(i18n.t('collect.dashboard.statusChanged', { status: entryStatusChip(status).text }))
    setFocusAfter(id)
    if (confirmRef.current?.id === id) showConfirm(null) // another row's dialog stays open
  }

  async function changeStatus(row: CollectionEntryDto, action: EntryAction): Promise<void> {
    setPendingId(row.id)
    setRowError(null)
    setConfirmFailed(false)
    setAnnounce('') // the same sentence twice in a row must be announced twice
    const seq = settledSeqRef.current
    const outcome = await setEntryStatus(collectionId, row.id, action)
    if (!mountedRef.current) return
    setPendingId(null)
    if (outcome.kind === 'ok') {
      setRows((rs) => rs.map((x) => (x.id === row.id ? { ...x, status: outcome.status } : x)))
      // A fetch that started meanwhile may already count this answer: then the server's numbers are refetched instead of adjusted.
      const fresh = seq === seqRef.current
      if (fresh && row.status === 'received' && outcome.status !== 'received') setWaiting((n) => (n === null ? null : Math.max(0, n - 1)))
      finishChange(row.id, outcome.status)
      if (!fresh) void resyncPage().then(() => { if (mountedRef.current) setFocusAfter(row.id) }) // the resync may remove the row that holds focus
      return
    }
    if (action === 'done') setConfirmFailed(true)
    else setRowError({ id: row.id, key: 'collect.dashboard.statusFailed' })
    // Not awaited: the dialog must be usable again at once.
    void resyncPage().then((items) => {
      if (!mountedRef.current) return
      // The server may have saved the answer although the reply got lost: then there is nothing left to retry or confirm.
      const saved = items?.some((x) => x.id === row.id && x.status === action) === true
      if (saved && action === 'done' && confirmRef.current?.id === row.id) {
        finishChange(row.id, 'done')
        return
      }
      if (saved && action !== 'done') {
        setRowError((e) => (e?.id === row.id ? null : e))
        finishChange(row.id, action)
        return
      }
      // The button that was clicked may be gone (disabled meanwhile, or the row now shows Done): keep focus from falling to the body.
      if (action !== 'done' || confirmRef.current === null) {
        setFocusAfter(row.id)
      }
    })
  }

  /** US-027-02: builds (or fetches the cached) zip of one person's files, then navigates the tab to it like a per-file download. */
  async function startZip(row: CollectionEntryDto): Promise<void> {
    zipAbort.current?.abort()
    const controller = new AbortController()
    zipAbort.current = controller
    setRowError(null)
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
        setRowError({ id: row.id, key: outcome.kind === 'tooLarge' ? 'collect.dashboard.zipTooLarge' : 'collect.dashboard.zipFailed' })
      }
    } catch {
      if (!controller.signal.aborted) setRowError({ id: row.id, key: 'collect.dashboard.zipFailed' })
    } finally {
      if (!controller.signal.aborted) setZipId(null)
    }
  }

  /** Refetches the current page so the rows show the server's truth (two-tab case); null when it failed or a newer fetch took over. */
  async function resyncPage(): Promise<CollectionEntryDto[] | null> {
    setLoading(true)
    setPageError(false)
    const seq = ++seqRef.current
    const { index, filter: current } = viewRef.current
    const outcome = await fetchCollectionEntries(collectionId, cursorsRef.current[index], current)
    if (seq !== seqRef.current) return null
    settledSeqRef.current = seq
    setLoading(false)
    if (outcome.kind !== 'found') {
      failPage()
      return null
    }
    showPage(outcome, index)
    return outcome.items
  }

  /** US-028-03: shows the server's state at once, then refetches the rows (the late flags follow the due date). */
  function handleReopened(state: ReopenedState): void {
    setCollection((c) => (c === null ? c : { ...c, ...state, closedAt: null }))
    setAnnounce(i18n.t('collect.dashboard.reopened'))
    setFocusAfter(collectionId) // no row has this id, so focus lands on the heading: the Re-open button is gone
    void resyncPage()
  }

  async function copyLink(): Promise<void> {
    if (!collection) return
    setAnnounce('')
    if (await copyText(collectUrl(collection.linkId))) {
      setCopied(true)
      setAnnounce(i18n.t('collect.dashboard.copied'))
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
  const closed = collection.status === 'closed'
  const labels = entryLabels(rows)
  const copyLabel = i18n.t(copied ? 'collect.dashboard.copied' : 'collect.dashboard.copyLink')
  let waitingText: string | null = null
  if (waiting !== null && total > 0) waitingText = waiting === 0 ? i18n.t('collect.dashboard.noneWaiting') : i18n.t('collect.dashboard.waiting', { count: waiting })
  const errorRowShown = rowError !== null && rows.some((r) => r.id === rowError.id)

  return (
    <section className="cd">
      <div className="cd-top">
        <div className="cd-top-main">
          <a className="cd-back" href={FILES_PATH} onClick={(e) => { if (isPlainLeftClick(e)) { e.preventDefault(); navigate(FILES_PATH) } }}>{i18n.t('collect.created.backToFiles')}</a>
          <div className="cd-head">
            <h1 className="cd-heading" tabIndex={-1} ref={headingRef}>{collection.title}</h1>
            <span className={`cd-chip cd-chip-${stateChip.tone} cd-state`}>{stateChip.text}</span>
          </div>
          <p className="cd-count">{total === 1 ? i18n.t('collect.dashboard.countOne') : i18n.t('collect.dashboard.countMany', { count: total })}{waitingText !== null && ` · ${waitingText}`}</p>
        </div>
        <div className="cd-top-actions">
          {total > 0 && (
            <button type="button" className={closed ? 'btn-secondary cd-share' : 'btn-primary cd-share'} onClick={() => { void copyLink() }}>{copyLabel}</button>
          )}
          <a className="btn-secondary cd-view" href={collectUrl(collection.linkId)} target="_blank" rel="noopener noreferrer">{i18n.t('collect.dashboard.viewAsContributor')}</a>
        </div>
      </div>
      {collection.createdAt && collection.dueAt && collection.graceEndsAt && (
        <CollectionTimeline
          key={`${collection.status} ${collection.dueAt}`}
          status={collection.status}
          createdAt={collection.createdAt}
          dueAt={collection.dueAt}
          graceEndsAt={collection.graceEndsAt}
          closedAt={collection.closedAt ?? null}
        />
      )}
      {closed && <ReopenCollection collectionId={collectionId} onReopened={handleReopened} />}
      {until && <p className="due-banner">{i18n.t('collect.dashboard.pastDueBanner', { date: formatDate(until) })}</p>}

      {total === 0 ? (
        <div className="mf-empty cd-empty">
          <svg className="cd-empty-icon" aria-hidden="true" width="32" height="32" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round">
            <path d="M22 12h-6l-2 3h-4l-2-3H2" />
            <path d="M5.45 5.11 2 12v6a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2v-6l-3.45-6.89A2 2 0 0 0 16.76 4H7.24a2 2 0 0 0-1.79 1.11z" />
          </svg>
          <div className="mf-empty-copy">
            <h2 className="mf-empty-heading">{i18n.t('collect.dashboard.empty')}</h2>
            <p className="mf-empty-text">{i18n.t(closed ? 'collect.dashboard.emptyClosed' : 'collect.dashboard.emptyHint')}</p>
            <p className="cd-loading" role="status">{announce}</p>
          </div>
          <button type="button" className={closed ? 'btn-secondary cd-copy' : 'btn-primary cd-copy'} onClick={() => { void copyLink() }}>{copyLabel}</button>
        </div>
      ) : (
        <>
          <div className="cd-filter" role="search">
            <input
              type="search"
              className="input cd-filter-input"
              maxLength={SEARCH_MAX_LENGTH}
              value={query}
              aria-label={i18n.t('collect.dashboard.searchLabel')}
              placeholder={i18n.t('collect.dashboard.searchPlaceholder')}
              onChange={(e) => setQuery(e.target.value)}
            />
            <select
              className="input cd-filter-select"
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
              {/* Explicit roles: on narrow screens the rows are display: grid, which drops the native table semantics in some browsers. */}
              <table className="cd-table" role="table" aria-label={i18n.t('collect.dashboard.tableLabel')} aria-busy={loading}>
                <thead role="rowgroup">
                  <tr role="row">
                    <th scope="col" role="columnheader">{i18n.t('collect.dashboard.colPerson')}</th>
                    <th scope="col" role="columnheader">{i18n.t('collect.dashboard.colFiles')}</th>
                    <th scope="col" role="columnheader">{i18n.t('collect.dashboard.colSubmitted')}</th>
                    <th scope="col" role="columnheader">{i18n.t('collect.dashboard.colStatus')}</th>
                    <th scope="col" role="columnheader">{i18n.t('collect.dashboard.colActions')}</th>
                  </tr>
                </thead>
                <tbody role="rowgroup">
                  {rows.map((row, i) => {
                    const chip = entryStatusChip(row.status)
                    return (
                      <tr key={row.id} role="row" data-entry-id={row.id} aria-busy={pendingId === row.id} className={row.status === 'done' ? 'cd-row-done' : undefined}>
                        <td role="cell" className="cd-person">
                          <strong>{entryName(row)}</strong>
                          {row.senderEmail && <>{' '}<span className="cd-email">{row.senderEmail}</span></>}
                        </td>
                        <td role="cell" className="cd-files">
                          {row.fileCount === 1 ? i18n.t('files.row.oneFile') : i18n.t('files.row.filesMany', { count: row.fileCount })}{' '}
                          <span className="cd-size">{formatBytes(row.sizeBytes)}</span>
                        </td>
                        <td role="cell" className="cd-submitted">
                          {submittedText(row)}
                          {row.late === true && <>{' '}<span className="cd-late">{i18n.t('collect.dashboard.late')}</span></>}
                        </td>
                        <td role="cell" className="cd-status"><span className={`cd-chip cd-chip-${chip.tone}`}>{chip.text}</span></td>
                        <td role="cell" className="cd-actions">
                          <div className="cd-actions-row">
                            {entryActions(row.status).map((action, n) => (
                              <button
                                key={action}
                                type="button"
                                className={`${actionStyle(row.status, n)} cd-action`}
                                disabled={pendingId !== null}
                                aria-label={i18n.t(ACTION_LABEL_FOR[action], { name: labels[i] })}
                                onClick={(e) => { if (action === 'done') { e.currentTarget.focus(); showConfirm(row) } else { void changeStatus(row, action) } }}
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
                                aria-label={i18n.t('collect.dashboard.actionZipFor', { name: labels[i] })}
                                onClick={() => { void startZip(row) }}
                              >
                                {zipId === row.id
                                  ? <><span className="cd-spinner" aria-hidden="true" />{i18n.t('collect.dashboard.zipPreparing')}</>
                                  : i18n.t('collect.dashboard.actionZip')}
                              </button>
                            )}
                          </div>
                          {rowError?.id === row.id && <p className="cd-error" role="alert">{i18n.t(rowError.key)}</p>}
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
          {rowError !== null && !errorRowShown && <p className="cd-error" role="alert">{i18n.t(rowError.key)}</p>}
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
      {confirmRow !== null && (
        <DoneConfirmDialog
          hasEmail={Boolean(confirmRow.senderEmail)}
          failed={confirmFailed}
          onClose={() => { setFocusAfter(confirmRow.id); showConfirm(null) }}
          onConfirm={() => changeStatus(confirmRow, 'done')}
        />
      )}
    </section>
  )
}

/** AC-068-2.1: on an unanswered row Accept is the main button; on the others the next answer is secondary and a correction quiet. */
function actionStyle(status: string, index: number): string {
  if (status === 'received') return index === 0 ? 'btn-primary' : 'btn-secondary'
  return index === 0 ? 'btn-secondary' : 'btn-quiet'
}
