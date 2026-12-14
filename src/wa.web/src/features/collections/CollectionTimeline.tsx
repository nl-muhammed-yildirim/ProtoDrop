import { useEffect, useState } from 'react'
import type { ReactElement } from 'react'

import { formatDate } from '../../core/i18n/format'
import i18n from '../../core/i18n/init'
import { countDays } from '../../core/ui/dayCount'
import type { CollectionHeaderDto } from './collectionEntries'

interface CollectionTimelineProps {
  status: CollectionHeaderDto['status']
  createdAt: string
  dueAt: string
  /** The server's grace end; never computed here. */
  graceEndsAt: string
  /** When it really closed; only used while closed. */
  closedAt: string | null
}

/**
 * US-068-02 (AC-068-2.2): a collection's life: opened, due, closes (or closed). Cells up to the due date, then dashed cells for the days
 * late files are still accepted. The cells are decoration; the dates are the message. Give it a key of status and due date, so a re-open starts fresh.
 */
export default function CollectionTimeline({ status, createdAt, dueAt, graceEndsAt, closedAt }: CollectionTimelineProps): ReactElement {
  const [now, setNow] = useState(() => new Date())
  const closed = status === 'closed'
  const due = new Date(dueAt)
  const asked = countDays(new Date(createdAt), due, now)
  const grace = countDays(due, new Date(graceEndsAt), now)

  const nextMs = closed ? null : ((asked.nextChange ?? grace.nextChange)?.getTime() ?? null)
  useEffect(() => {
    if (nextMs === null) return undefined
    const id = window.setTimeout(() => setNow(new Date()), Math.max(0, nextMs - Date.now()) + 1)
    return () => window.clearTimeout(id)
  }, [nextMs, now])

  const day = (iso: string): string => formatDate(iso, { month: 'long' })
  let end = i18n.t('collect.dashboard.closesOn', { date: day(graceEndsAt) })
  if (closed) end = closedAt ? i18n.t('collect.dashboard.closedOn', { date: day(closedAt) }) : i18n.t('collect.dashboard.closed')

  return (
    <div className="day-strip cd-timeline">
      <div className="day-strip-cells" aria-hidden="true">
        {asked.cells.map((cell, i) => <span key={`asked-${i}`} className={`day-strip-cell is-${closed ? 'past' : cell}`} />)}
        {grace.cells.map((cell, i) => <span key={`grace-${i}`} className={`day-strip-cell is-${closed || cell === 'past' ? 'past' : 'grace'}`} />)}
      </div>
      <ul className="cd-dates">
        <li>{i18n.t('collect.dashboard.openedOn', { date: day(createdAt) })}</li>
        <li><strong>{i18n.t('collect.guest.due', { date: day(dueAt) })}</strong></li>
        <li>{end}</li>
      </ul>
    </div>
  )
}
