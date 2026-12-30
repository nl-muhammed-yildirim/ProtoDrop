import { useCallback, useEffect, useState } from 'react'
import type { MouseEvent, ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import { formatDate } from '../../core/i18n/format'
import { NEW_DOCUMENT_PATH } from './documentsRoute'
import { documentTrackingPath, listMyDocuments } from './myDocuments'
import type { MyDocumentRow } from './myDocuments'
import './myDocumentsStrings'

type MoreState = 'idle' | 'loading' | 'error'
type State =
  | { kind: 'loading' }
  | { kind: 'ok'; items: MyDocumentRow[]; nextCursor: string | null; moreState: MoreState }
  | { kind: 'error' }

const DOCUMENT_STATUSES = ['draft', 'sending', 'signed', 'completed', 'voided']
const cap = (s: string): string => s.charAt(0).toUpperCase() + s.slice(1)

function chipTone(status: string): string {
  if (status === 'completed') return 'mf-chip-green'
  if (status === 'sending' || status === 'signed') return 'mf-chip-amber'
  return 'mf-chip-gray'
}

function go(path: string): void {
  window.history.pushState('', '', path)
  window.dispatchEvent(new PopStateEvent('popstate'))
}

function openDocument(e: MouseEvent<HTMLAnchorElement>, path: string): void {
  if (e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return // new tab / window: the browser's job
  e.preventDefault()
  go(path)
}

/**
 * T-030-01-02 (F-SGN-001): the "My documents" section of My Files, rendered only while feature.sign is on and loaded lazily (TA-8.4).
 * Header row = h2 + New document; rows open the sender's tracking page; the first page loads with the section and "Show more" appends the next.
 */
export default function MyDocumentsSection(): ReactElement {
  const [state, setState] = useState<State>({ kind: 'loading' })

  const load = useCallback(async (): Promise<void> => {
    setState({ kind: 'loading' })
    const out = await listMyDocuments(null)
    setState(out.kind === 'ok' ? { kind: 'ok', items: out.items, nextCursor: out.nextCursor, moreState: 'idle' } : { kind: 'error' })
  }, [])

  useEffect(() => { void load() }, [load])

  const loadMore = async (): Promise<void> => {
    if (state.kind !== 'ok' || state.nextCursor === null) return
    const { nextCursor } = state
    setState({ ...state, moreState: 'loading' })
    const out = await listMyDocuments(nextCursor)
    setState((cur) => {
      if (cur.kind !== 'ok') return cur
      return out.kind === 'ok'
        ? { kind: 'ok', items: [...cur.items, ...out.items], nextCursor: out.nextCursor, moreState: 'idle' }
        : { ...cur, moreState: 'error' }
    })
  }

  return (
    <section className="mf-collections md-section" aria-labelledby="md-heading">
      <div className="mf-collections-head">
        <h2 id="md-heading" className="mf-collections-heading">{i18n.t('files.documents.heading')}</h2>
        <button type="button" className="btn-secondary mf-collections-new" onClick={() => go(NEW_DOCUMENT_PATH)}>{i18n.t('files.documents.newDocument')}</button>
      </div>
      {state.kind === 'loading' && <p className="mf-collections-tagline">{i18n.t('documents.mine.loading')}</p>}
      {state.kind === 'ok' && state.items.length === 0 && <p className="mf-collections-tagline">{i18n.t('documents.mine.empty')}</p>}
      {state.kind === 'error' && (
        <div className="ma-error" role="alert">
          <p className="mf-collections-tagline">{i18n.t('documents.mine.loadFailed')}</p>
          <button type="button" className="btn-secondary" onClick={() => { void load() }}>{i18n.t('documents.mine.retry')}</button>
        </div>
      )}
      {state.kind === 'ok' && state.items.length > 0 && (
        <ul className="ma-list">
          {state.items.map((d) => (
            <li key={d.id} className="ma-row md-row">
              <div className="ma-body">
                <span className="ma-title"><a className="al-link" href={documentTrackingPath(d.linkId)} onClick={(e) => openDocument(e, documentTrackingPath(d.linkId))}>{d.title}</a></span>
                <span className="ma-meta">
                  {i18n.t('documents.mine.progress', { signed: d.signedCount, total: d.signerCount })} · {i18n.t('documents.mine.created', { date: formatDate(d.createdAt) })}
                </span>
              </div>
              <span className={`mf-chip ${chipTone(d.status)}`}>{DOCUMENT_STATUSES.includes(d.status) ? i18n.t(`documents.track.status${cap(d.status)}`) : d.status}</span>
            </li>
          ))}
        </ul>
      )}
      {state.kind === 'ok' && state.moreState === 'error' && (
        <div className="ma-error" role="alert">
          <p className="mf-collections-tagline">{i18n.t('documents.mine.loadFailed')}</p>
          <button type="button" className="btn-secondary" onClick={() => { void loadMore() }}>{i18n.t('documents.mine.retry')}</button>
        </div>
      )}
      {state.kind === 'ok' && state.nextCursor !== null && state.moreState !== 'error' && (
        <button type="button" className="btn-secondary md-more" disabled={state.moreState === 'loading'} onClick={() => { void loadMore() }}>{i18n.t('documents.mine.showMore')}</button>
      )}
    </section>
  )
}
