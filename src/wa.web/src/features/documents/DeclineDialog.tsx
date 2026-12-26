import { useState } from 'react'
import type { ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import { ConfirmDialog } from '../../core/ui/ConfirmDialog'
import './declineStrings'
import { MAX_DECLINE_REASON_LENGTH } from './documents'

interface Props {
  onClose: () => void
  /** Sends the decline; resolves to an i18n key to show inline, or null when the parent took over the screen. */
  onConfirm: (reason: string) => Promise<string | null>
}

/** US-031-03 (FR-031-6): confirm a decline with an optional reason (max 200 characters). Render it only while open. */
export default function DeclineDialog({ onClose, onConfirm }: Props): ReactElement {
  const [reason, setReason] = useState('')
  const [error, setError] = useState<string | null>(null)

  return (
    <ConfirmDialog
      titleId="sg-decline-title"
      title={i18n.t('documents.decline.title')}
      error={error}
      cancelLabel={i18n.t('documents.decline.cancel')}
      confirmLabel={i18n.t('documents.decline.confirm')}
      busyLabel={i18n.t('documents.decline.busy')}
      confirmClassName="pf-modal-confirm"
      onClose={onClose}
      onConfirm={async () => {
        const key = await onConfirm(reason)
        setError(key === null ? null : i18n.t(key, { max: MAX_DECLINE_REASON_LENGTH }))
      }}
    >
      <p className="pf-modal-copy">{i18n.t('documents.decline.body')}</p>
      <label htmlFor="sg-decline-reason">{i18n.t('documents.decline.reasonLabel')}</label>
      <textarea
        id="sg-decline-reason"
        className="input"
        rows={3}
        maxLength={MAX_DECLINE_REASON_LENGTH}
        value={reason}
        aria-describedby="sg-decline-count"
        onChange={(e) => setReason(e.target.value)}
      />
      <p id="sg-decline-count" className="cc-helper">{i18n.t('link.ready.noteCounter', { used: reason.length, max: MAX_DECLINE_REASON_LENGTH })}</p>
    </ConfirmDialog>
  )
}
