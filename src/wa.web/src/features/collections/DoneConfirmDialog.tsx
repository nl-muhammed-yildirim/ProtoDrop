import { useRef } from 'react'
import type { ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import { useFocusTrap } from '../../core/ui/useFocusTrap'

/**
 * US-027-03 (FR-029-1): confirms marking a submission Done — it cannot be undone and the contributor is told.
 * Mirrors FilesPage's DeleteConfirmDialog (pf-modal-* classes). The focus trap lives here, in the component that renders
 * the container, because useFocusTrap's effect keys on containerRef.current. Cancel, Escape and a backdrop click close it.
 */
export default function DoneConfirmDialog({ busy, failed, onClose, onConfirm }: {
  busy: boolean
  failed: boolean
  onClose: () => void
  onConfirm: () => void
}): ReactElement {
  const dialogRef = useRef<HTMLDivElement>(null)
  useFocusTrap(dialogRef, { onEscape: onClose })

  return (
    <div className="pf-modal-backdrop" onClick={onClose} aria-hidden="true">
      <div className="pf-modal" role="dialog" aria-modal="true" aria-labelledby="cd-done-title" ref={dialogRef} onClick={(e) => e.stopPropagation()}>
        <h2 className="pf-modal-title" id="cd-done-title">{i18n.t('collect.dashboard.doneTitle')}</h2>
        <p className="pf-modal-copy">{i18n.t('collect.dashboard.doneCopy')}</p>
        {failed && <p role="alert" className="pf-modal-error">{i18n.t('collect.dashboard.statusFailed')}</p>}
        <div className="pf-modal-actions">
          <button type="button" className="pf-modal-cancel" disabled={busy} onClick={onClose}>{i18n.t('collect.dashboard.doneCancel')}</button>
          <button type="button" className="btn-primary" disabled={busy} onClick={onConfirm} aria-busy={busy}>{i18n.t('collect.dashboard.doneConfirm')}</button>
        </div>
      </div>
    </div>
  )
}
