import { useEffect, useRef } from 'react'
import type { ReactElement } from 'react'

import i18n from '../../core/i18n/init'

/**
 * US-026-01 (F-COL-002, FR-026-5), US-068-04: the card a contributor sees after a submission. It says the files (or, when none were sent, the
 * submission) were delivered, with the collector's name when there is one (D-34). It never says the collector was notified: the collector email
 * (FR-029-7) is sent later by f-email and may be muted or suppressed, so only delivery is certain (owner decision 2026-12-14). Focus moves to the heading so a keyboard or screen-reader user lands on the result.
 */
export default function SubmissionConfirmation({ collectorName, withFiles, onSendAnother, onDone }: {
  collectorName: string | null
  withFiles: boolean
  onSendAnother: () => void
  onDone: () => void
}): ReactElement {
  const headingRef = useRef<HTMLHeadingElement>(null)
  useEffect(() => { headingRef.current?.focus() }, [])

  const title = i18n.t(withFiles ? 'collect.confirm.title' : 'collect.confirm.submissionTitle')
  const text = collectorName === null
    ? i18n.t(withFiles ? 'collect.confirm.deliveredNoName' : 'collect.confirm.submissionDeliveredNoName')
    : i18n.t(withFiles ? 'collect.confirm.delivered' : 'collect.confirm.submissionDelivered', { collectorName })

  return (
    <div className="cp-card cp-confirm">
      <h1 className="cp-heading" ref={headingRef} tabIndex={-1}>{title}</h1>
      <p className="cp-confirm-text" role="status">{text}</p>
      <div className="cp-confirm-actions">
        <button type="button" className="btn-secondary" onClick={onSendAnother}>{i18n.t('collect.confirm.sendAnother')}</button>
        <button type="button" className="btn-quiet" onClick={onDone}>{i18n.t('collect.confirm.done')}</button>
      </div>
    </div>
  )
}
