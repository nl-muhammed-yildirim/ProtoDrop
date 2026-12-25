import type { ReactElement } from 'react'
import { useState } from 'react'

import i18n from '../../core/i18n/init'
import { ConfirmDialog } from '../../core/ui/ConfirmDialog'
import './voidStrings'

interface Props {
  onClose: () => void
  /** Sends the void; resolves to an i18n key to show inline, or null when the parent took over the screen. */
  onConfirm: () => Promise<string | null>
}

/** US-030-04 (FR-030-7): confirm voiding a document in flight. Render it only while open. */
export default function VoidDialog({ onClose, onConfirm }: Props): ReactElement {
  const [error, setError] = useState<string | null>(null)

  return (
    <ConfirmDialog
      titleId="sg-void-title"
      title={i18n.t('documents.void.title')}
      error={error}
      cancelLabel={i18n.t('documents.void.cancel')}
      confirmLabel={i18n.t('documents.void.confirm')}
      busyLabel={i18n.t('documents.void.busy')}
      confirmClassName="pf-modal-confirm"
      onClose={onClose}
      onConfirm={async () => {
        const key = await onConfirm()
        setError(key === null ? null : i18n.t(key))
      }}
    >
      <p className="pf-modal-copy">{i18n.t('documents.void.body')}</p>
    </ConfirmDialog>
  )
}
