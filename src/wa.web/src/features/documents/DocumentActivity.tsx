import { useState } from 'react'
import type { ReactElement } from 'react'

import { formatDate, formatTime } from '../../core/i18n/format'
import i18n from '../../core/i18n/init'
import type { TrackedActivity } from './documents'

const GLYPH: Record<string, string> = { viewed: '○', signed: '✓', declined: '✕', voided: '⊘' }

function label(a: TrackedActivity): string {
  switch (a.type) {
    case 'viewed': return a.actor === null ? i18n.t('documents.activity.anonymous') : i18n.t('documents.activity.viewed')
    case 'signed': return i18n.t('documents.track.signerSigned')
    case 'declined': return i18n.t('documents.track.signerDeclined')
    case 'voided': return i18n.t('documents.track.statusVoided')
    default: return a.type
  }
}

/** US-032-01: the per-document activity timeline (type, actor, time; never an IP or hash). Collapsible, open by default. */
export default function DocumentActivity({ entries }: { entries: TrackedActivity[] }): ReactElement | null {
  const [open, setOpen] = useState(true)
  if (entries.length === 0) return null
  return (
    <div>
      <button type="button" className="btn-quiet doc-activity-toggle" aria-expanded={open} aria-controls="doc-activity" onClick={() => setOpen(!open)}>
        {i18n.t('documents.activity.toggle')}
      </button>
      {open && (
        <ol id="doc-activity" className="doc-activity">
          {entries.map((a, i) => (
            <li key={`${a.at}-${i}`} className="doc-activity-row">
              <span className={`doc-activity-icon is-${a.type}`} aria-hidden="true">{GLYPH[a.type] ?? '•'}</span>
              <span className="doc-activity-label">{label(a)}</span>
              {a.actor !== null && <span className="doc-activity-actor">{a.actor}</span>}
              <time className="doc-activity-time" dateTime={a.at}>{formatDate(a.at, { month: 'short' })} {formatTime(a.at)}</time>
            </li>
          ))}
        </ol>
      )}
    </div>
  )
}
