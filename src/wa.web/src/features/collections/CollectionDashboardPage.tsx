import { useEffect, useRef, useState } from 'react'
import type { ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import { formatDate } from '../../core/i18n/format'
import { copyText } from '../../core/ui/copyText'
import { formatBytes } from '../../core/upload/formatBytes'
import ErrorScreen from '../errors/ErrorScreen'
import { entryStatusChip, fetchCollectionEntries } from './collectionEntries'
import type { CollectionEntryDto, CollectionHeaderDto } from './collectionEntries'
import { collectUrl } from './createCollection'

const COPIED_MS = 2000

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
 */
export default function CollectionDashboardPage({ collectionId }: { collectionId: string }): ReactElement {
  const [phase, setPhase] = useState<Phase>({ kind: 'loading' })
  const [attempt, setAttempt] = useState(0)
  const [collection, setCollection] = useState<CollectionHeaderDto | null>(null)
  const [total, setTotal] = useState(0)
  const [rows, setRows] = useState<CollectionEntryDto[]>([])
  const [pageIndex, setPageIndex] = useState(0)
  const [hasNext, setHasNext] = useState(false)
  const [loading, setLoading] = useState(false)
  const [pageError, setPageError] = useState(false)
  const [copied, setCopied] = useState(false)
  // cursorsRef[i] is the opaque cursor that loads page i; page 0 is always null.
  const cursorsRef = useRef<(string | null)[]>([null])
  const copiedTimer = useRef<number | undefined>(undefined)

  useEffect(() => {
    let cancelled = false
    setPhase({ kind: 'loading' })
    cursorsRef.current = [null]
    void fetchCollectionEntries(collectionId, null).then((outcome) => {
      if (cancelled) return
      if (outcome.kind === 'found') {
        cursorsRef.current[1] = outcome.nextCursor
        setCollection(outcome.collection)
        setTotal(outcome.total)
        setRows(outcome.items)
        setPageIndex(0)
        setHasNext(outcome.nextCursor !== null)
        setPageError(false)
        setPhase({ kind: 'found' })
      } else {
        setPhase(outcome)
      }
    })
    return () => { cancelled = true }
  }, [collectionId, attempt])

  useEffect(() => () => window.clearTimeout(copiedTimer.current), [])

  async function goToPage(index: number): Promise<void> {
    if (loading || index < 0 || index >= cursorsRef.current.length) return
    setLoading(true)
    setPageError(false)
    const outcome = await fetchCollectionEntries(collectionId, cursorsRef.current[index])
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

  return (
    <section className="cd">
      <div className="cd-head">
        <h1 className="cd-heading">{collection.title}</h1>
        {collection.status === 'closed' && <span className="cd-chip cd-chip-gray cd-closed">{i18n.t('collect.dashboard.closed')}</span>}
      </div>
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
        </div>
      ) : (
        <>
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
                </tr>
              </thead>
              <tbody>
                {rows.map((row) => {
                  const chip = entryStatusChip(row.status)
                  return (
                    <tr key={row.id}>
                      <td>{row.senderName ?? i18n.t('collect.dashboard.anonymous')}</td>
                      <td>{row.senderEmail ?? ''}</td>
                      <td>{row.fileCount}</td>
                      <td>{formatBytes(row.sizeBytes)}</td>
                      <td><span className={`cd-chip cd-chip-${chip.tone}`}>{chip.text}</span></td>
                      <td>{formatDate(row.submittedAt, { month: 'short', day: 'numeric', year: 'numeric', hour: '2-digit', minute: '2-digit' })}</td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>
          <p className="cd-loading" role="status">{loading ? i18n.t('collect.dashboard.loading') : ''}</p>
          {pageError && <p className="cd-error" role="alert">{i18n.t('collect.dashboard.loadFailed')}</p>}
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
    </section>
  )
}
