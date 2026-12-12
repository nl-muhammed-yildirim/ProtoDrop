import type { ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import { ConfirmDialog } from '../../core/ui/ConfirmDialog'

/** US-027-03 (FR-029-1): confirms marking a submission Done — it cannot be undone and the contributor is told. */
export default function DoneConfirmDialog({ failed, onClose, onConfirm }: {
  failed: boolean
  onClose: () => void
  onConfirm: () => Promise<void>
}): ReactElement {
  return (
    <ConfirmDialog
      titleId="cd-done-title"
      title={i18n.t('collect.dashboard.doneTitle')}
      error={failed ? i18n.t('collect.dashboard.statusFailed') : null}
      cancelLabel={i18n.t('collect.dashboard.doneCancel')}
      confirmLabel={i18n.t('collect.dashboard.doneConfirm')}
      confirmClassName="btn-primary"
      onClose={onClose}
      onConfirm={onConfirm}
    >
      <p className="pf-modal-copy">{i18n.t('collect.dashboard.doneCopy')}</p>
    </ConfirmDialog>
  )
}
