import { useState } from 'react'

import type { StoredProfile } from '../../core/auth/session'
import { ME_BASE } from './ProfilePage'
import { getTraceParent } from '../../core/traceparent'
import i18n from '../../core/i18n/init'
import { ConfirmDialog } from '../../core/ui/ConfirmDialog'

interface DangerZoneProps {
  profile: StoredProfile           // display name feeds the modal copy interpolation only
  onDeleteAccount: () => void      // App: clearSession + setSession(null) + toast + goHome (D-2/D-5)
}

/**
 * T-008-09 (FR-008-8, UI-Reference §5.5 danger zone): red-tinted Delete account button + GDPR
 * confirm modal in the profile's reserved slot. No request is sent until Confirm — Cancel just
 * closes (exit check d). On 2xx fires onDeleteAccount exactly once; on failure keeps the modal
 * open with an inline alert so the user can retry or cancel. US-047-02 (FR-047-7): the modal also
 * states that telemetry data is anonymized within 24 hours of deletion.
 */
export function DangerZone({ profile, onDeleteAccount }: DangerZoneProps) {
  const [open, setOpen] = useState(false)
  const [error, setError] = useState<string | null>(null)

  function close(): void {
    setOpen(false)
    setError(null)   // a fresh open must not show the previous failure
  }

  async function confirm(): Promise<void> {
    setError(null)
    try {
      const res = await fetch(ME_BASE, { method: 'DELETE', credentials: 'include', headers: { traceparent: getTraceParent() } })
      if (!res.ok) throw new Error(i18n.t('profile.error.deleteAccountFailed'))
      onDeleteAccount()   // App clears session + navigates to / — this component unmounts here; no state after.
    } catch {
      setError(i18n.t('profile.error.deleteAccountFailed'))
    }
  }

  return (
    <>
      <button type="button" className="pf-delete-btn" onClick={(e) => { e.currentTarget.focus(); setOpen(true) }}>
        {i18n.t('profile.delete.button')}
      </button>
      {open && (
        <ConfirmDialog
          titleId="pf-delete-title"
          title={i18n.t('profile.delete.title')}
          error={error}
          cancelLabel={i18n.t('profile.delete.cancel')}
          confirmLabel={i18n.t('profile.delete.confirm')}
          busyLabel={i18n.t('profile.delete.deleting')}
          confirmClassName="pf-modal-confirm"
          onClose={close}
          onConfirm={confirm}
        >
          {/* Pinned GDPR copy (task spec instructions §2) — {display name} interpolates profile.displayName. */}
          <p className="pf-modal-copy">
            {i18n.t('profile.delete.gdprCopy', { name: profile.displayName })}
          </p>
          {/* US-047-02 (FR-047-7): the only user-visible GDPR line this feature adds. */}
          <p className="pf-modal-copy">{i18n.t('profile.delete.telemetryNote')}</p>
        </ConfirmDialog>
      )}
    </>
  )
}

export default DangerZone
