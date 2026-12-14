import type { ReactElement } from 'react'

import { formatDate } from '../../core/i18n/format'
import i18n from '../../core/i18n/init'

interface CollectionRequestProps {
  /** The public name from the server; null = no name to show (D-34). */
  collectorName: string | null
  title: string
  description: string | null
  /** Due instant (ISO), or null. */
  dueAt: string | null
  /** Last day for late files (ISO, the server's grace end); contributor page only. */
  lateUntil?: string | null
  titleAs: 'h1' | 'h3'
  /** Shown muted while the title is empty (create page only). */
  titlePlaceholder?: string
}

/** US-068-01: what a contributor is asked: who, title, description, due date. Presentational only; made for the create preview and the contributor page (T-068-04-01). */
export default function CollectionRequest({ collectorName, title, description, dueAt, lateUntil, titleAs: Title, titlePlaceholder }: CollectionRequestProps): ReactElement {
  const heading = title === '' ? titlePlaceholder : title
  return (
    <div className="cp-request">
      <p className="cp-asks">{collectorName === null ? i18n.t('collect.guest.asksNoName') : i18n.t('collect.guest.asks', { collectorName })}</p>
      {heading && <Title className={title === '' ? 'cp-heading is-empty' : 'cp-heading'}>{heading}</Title>}
      {description && <p className="cp-description">{description}</p>}
      {dueAt && <p className="cp-due">{i18n.t('collect.guest.due', { date: formatDate(dueAt, { weekday: 'long', month: 'long' }) })}</p>}
      {lateUntil && <p className="cp-late">{i18n.t('collect.guest.late', { date: formatDate(lateUntil, { month: 'long' }) })}</p>}
    </div>
  )
}
