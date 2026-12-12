import { useMemo, useRef, useState } from 'react'
import type { FormEvent, ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import { useFocusTrap } from '../../core/ui/useFocusTrap'
import { reopenCollection } from './collectionEntries'
import type { ReopenedState } from './collectionEntries'
import { dueDateToIso, todayInputValue } from './dueDate'

/**
 * US-028-03: confirms a re-open without a due date. Same shape as DoneConfirmDialog: the trap must live in the component that renders the container.
 * The buttons use aria-disabled (not disabled) while busy so the focused button keeps focus and Escape still reaches the trap after a failure.
 */
function ReopenConfirmDialog({ busy, failed, onClose, onConfirm }: {
  busy: boolean
  failed: boolean
  onClose: () => void
  onConfirm: () => void
}): ReactElement {
  // The element sits in state (callback ref) so the trap activates exactly once, right after mount: useFocusTrap's effect depends on
  // containerRef.current, which is null during the first render, and a ref object would re-run it on the next (busy) render and freeze that render's onEscape.
  const [dialog, setDialog] = useState<HTMLDivElement | null>(null)
  const trapRef = useMemo(() => ({ current: dialog }), [dialog])
  useFocusTrap(trapRef, { onEscape: onClose })
  return (
    <div className="pf-modal-backdrop" onClick={onClose}>
      <div className="pf-modal" role="dialog" aria-modal="true" aria-labelledby="cd-reopen-title" ref={setDialog} onClick={(e) => e.stopPropagation()}>
        <h2 className="pf-modal-title" id="cd-reopen-title">{i18n.t('collect.dashboard.reopenTitle')}</h2>
        <p className="pf-modal-copy">{i18n.t('collect.dashboard.reopenCopy')}</p>
        {failed && <p role="alert" className="pf-modal-error">{i18n.t('collect.dashboard.reopenFailed')}</p>}
        <div className="pf-modal-actions">
          <button type="button" className="pf-modal-cancel" aria-disabled={busy} onClick={onClose}>{i18n.t('collect.dashboard.doneCancel')}</button>
          <button type="button" className="btn-primary" aria-disabled={busy} aria-busy={busy} onClick={onConfirm}>{i18n.t('collect.dashboard.reopen')}</button>
        </div>
      </div>
    </div>
  )
}

/**
 * US-028-03 (FR-028-4, AC-028-4): the Re-open control of a closed collection. A new future due date re-opens at once; without one a
 * dialog asks first, because the collection then stays open. The page removes it through onReopened, which carries the server's state.
 */
export default function ReopenCollection({ collectionId, onReopened }: {
  collectionId: string
  onReopened: (state: ReopenedState) => void
}): ReactElement {
  const [due, setDue] = useState('')
  const [dueInvalid, setDueInvalid] = useState(false)
  const [dueRefused, setDueRefused] = useState(false) // the server refused a date the client accepted (e.g. too far ahead): neutral text, not "pick a later date"
  const dueRef = useRef<HTMLInputElement>(null)
  const [busy, setBusy] = useState(false)
  const busyRef = useRef(false) // set synchronously: a captured closure or a double click can never see a stale value
  const [failed, setFailed] = useState(false)
  const [confirming, setConfirming] = useState(false)

  async function reopen(dueAt: string | null): Promise<void> {
    if (busyRef.current) return
    busyRef.current = true
    setBusy(true)
    setFailed(false)
    const outcome = await reopenCollection(collectionId, dueAt)
    busyRef.current = false
    setBusy(false)
    if (outcome.kind === 'ok') onReopened(outcome.state)
    else if (outcome.kind === 'invalidDue' && dueAt !== null) setDueRefused(true)
    else setFailed(true)
  }

  function onSubmit(e: FormEvent): void {
    e.preventDefault()
    if (busyRef.current) return
    setFailed(false)
    setDueRefused(false)
    if (due === '') {
      if (dueRef.current?.validity.badInput === true) { setDueInvalid(true); return } // half-typed date: not "no date"
      setConfirming(true)
      return
    }
    const iso = dueDateToIso(due)
    if (iso === null) { setDueRefused(true); return } // not a real date or out of the 4-digit-year range
    if (Date.parse(iso) <= Date.now()) { setDueInvalid(true); return }
    void reopen(iso)
  }

  function closeConfirm(): void {
    if (busyRef.current) return
    setConfirming(false)
    setFailed(false)
  }

  return (
    <>
      <form className="cd-reopen" noValidate onSubmit={onSubmit}>
        <div className="cd-reopen-field">
          <label className="pf-label" htmlFor="cd-reopen-due">{i18n.t('collect.dashboard.reopenDueLabel')}</label>
          <input id="cd-reopen-due" ref={dueRef} className="cc-input" type="date" min={todayInputValue()} max="9999-12-31" value={due}
            aria-invalid={dueInvalid || dueRefused} aria-describedby={dueInvalid || dueRefused ? 'cd-reopen-due-error' : undefined}
            onChange={(e) => { setDue(e.target.value); setDueInvalid(false); setDueRefused(false) }} />
        </div>
        <button type="submit" className="au-ghost-btn" aria-disabled={busy} aria-busy={busy}>{i18n.t('collect.dashboard.reopen')}</button>
        {dueInvalid && <p id="cd-reopen-due-error" className="pf-error" role="alert">{i18n.t('collect.dashboard.reopenDueInvalid')}</p>}
        {dueRefused && <p id="cd-reopen-due-error" className="pf-error" role="alert">{i18n.t('collect.dashboard.reopenFailed')}</p>}
        {failed && !confirming && <p className="pf-error" role="alert">{i18n.t('collect.dashboard.reopenFailed')}</p>}
      </form>
      {confirming && <ReopenConfirmDialog busy={busy} failed={failed} onClose={closeConfirm} onConfirm={() => { void reopen(null) }} />}
    </>
  )
}
