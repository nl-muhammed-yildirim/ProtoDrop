import { useRef, useState } from 'react'
import type { MouseEvent, ReactElement, ReactNode } from 'react'

import { useFocusTrap } from './useFocusTrap'

interface ConfirmDialogProps {
  /** id of the heading; names the dialog (aria-labelledby). */
  titleId: string
  title: string
  /** The copy: one or more pf-modal-copy paragraphs. */
  children: ReactNode
  /** Failure text of the last attempt, or null. */
  error: string | null
  cancelLabel: string
  confirmLabel: string
  /** Confirm label while the request runs; defaults to confirmLabel. */
  busyLabel?: string
  /** Class of the Confirm button: pf-modal-confirm for destructive actions, btn-primary otherwise. */
  confirmClassName: 'pf-modal-confirm' | 'btn-primary'
  /** Extra class on the dialog box. */
  className?: string
  /** False: Escape and the backdrop do nothing, only the Cancel button closes (content that cannot be shown again). */
  dismissible?: boolean
  onClose: () => void
  /** Runs the request and resolves when it is settled. It must handle its own failure (set `error`) and unmount the dialog on success. */
  onConfirm: () => Promise<void>
}

/**
 * CHORE-dialog-a11y (EC-016-2, US-016-01): the one confirm dialog. Render it only while open: focus goes to Cancel, stays inside and
 * returns to the trigger on unmount. While onConfirm runs, Confirm, Cancel, Escape and the backdrop do nothing. The buttons are
 * aria-disabled, not disabled, because a disabled button drops focus to body.
 */
export function ConfirmDialog({
  titleId, title, children, error, cancelLabel, confirmLabel, busyLabel = confirmLabel, confirmClassName, className, dismissible = true, onClose, onConfirm,
}: ConfirmDialogProps): ReactElement {
  const dialogRef = useRef<HTMLDivElement>(null)
  const [busy, setBusy] = useState(false)
  const confirmRef = useRef<HTMLButtonElement>(null)
  const inFlight = useRef(false) // set synchronously: a second click in the same tick still sees busy=false

  function close(): void {
    if (!inFlight.current) onClose()
  }

  async function confirm(e: MouseEvent<HTMLButtonElement>): Promise<void> {
    e.currentTarget.focus() // Safari does not focus a clicked button
    if (inFlight.current) return
    inFlight.current = true
    setBusy(true)
    try {
      await onConfirm()
    } finally {
      inFlight.current = false
      setBusy(false)
      // A click on the backdrop or dialog text while pending moved focus to body: bring it back (not if it is inside, e.g. on Cancel).
      const dialog = dialogRef.current
      if (dialog?.isConnected && !dialog.contains(document.activeElement)) confirmRef.current?.focus()
    }
  }

  function dismiss(): void {
    if (dismissible) close()
  }

  useFocusTrap(dialogRef, { onEscape: dismiss })

  return (
    <div className="pf-modal-backdrop" onClick={dismiss}>
      <div className={className ? `pf-modal ${className}` : 'pf-modal'} role="dialog" aria-modal="true" aria-labelledby={titleId} ref={dialogRef} onClick={(e) => e.stopPropagation()}>
        <h2 className="pf-modal-title" id={titleId}>{title}</h2>
        {children}
        {error !== null && <p role="alert" className="pf-modal-error">{error}</p>}
        <div className="pf-modal-actions">
          <button type="button" className="pf-modal-cancel" aria-disabled={busy} onClick={close}>{cancelLabel}</button>
          <button type="button" ref={confirmRef} className={confirmClassName} aria-disabled={busy} aria-busy={busy} onClick={(e) => { void confirm(e) }}>
            {busy ? busyLabel : confirmLabel}
          </button>
        </div>
      </div>
    </div>
  )
}
