import { useEffect, useRef, useState } from 'react'

import i18n from '../../core/i18n/init'
import { useAriaLive } from '../../core/ui/useAriaLive'
import { ProgressThrottle } from '../../core/ui/ariaLiveThrottle'
import { toastRole } from '../../core/ui/toastRole'
import { useUploadEngine } from '../../core/upload/UploadEngine'
import { formatBytes } from '../../core/upload/formatBytes'
import { checkLimits, getPlanLimits, limitMessage } from '../../core/upload/planLimits'
import ActiveTransfersLimit from '../sender/ActiveTransfersLimit'
import LinkScreen from '../sender/LinkScreen'
import { useFinalize } from './finalizeState'
import { sendTransfer } from './sendTransfer'
import StagingRows from './StagingRows'
import { useFolderDrop } from './folderDrop'

/**
 * Staging list (T-001-03): one row per staged file — type badge, name (truncated, `title`),
 * size via `formatBytes`, status text ("X of Y" while uploading, "Uploaded, X" when done); a
 * summary block above the rows shows the total line "N files · X" (recomputed from store state
 * on every add/remove) and, once the upload starts, the total % and bar. **Send.** is enabled
 * only while the list is non-empty and no limit violation stands (T-001-04): oversized rows are
 * marked, a message names the exact limit under the total, and Send.'s tooltip explains why it's off.
 * T-001-07 adds upload progress: the polite status region plus a per-row 8 px bar shown only while
 * a row is uploading, all read live from the store, no polling. Remove is hidden while uploading.
 * T-001-08 adds row-local failure (FR-001-6): a row whose file failed all per-block retries shows
 * the failure message and the only Retry button, re-entering the engine from the last completed
 * block (T-001-09). Send. runs sendTransfer (draft, upload, finalize) and shows its outcome.
 */

/** Props of {@link StagingList}. */
export interface StagingListProps {
  /** T-064-03-01: true for a signed-out sender — forwarded to the link-ready screen's account invitation. */
  guest?: boolean
}

export function StagingList({ guest }: StagingListProps = {}) {
  const files = useUploadEngine((s) => s.files)
  const overall = useUploadEngine((s) => s.overall)
  const reading = useFolderDrop((s) => s.reading > 0) // a dropped folder is still being read: Send waits so its files are not left out
  const [activeLimit, setActiveLimit] = useState<{ details?: string } | null>(null) // US-020-02: ACTIVE_TRANSFERS_EXCEEDED paywall (finalize 409)
  // T-001-10 handoff: shared store so App can hide the DropZone once LinkScreen is showing (see finalizeState.ts).
  const finalized = useFinalize((s) => s.finalized)
  const setFinalized = useFinalize((s) => s.setFinalized)
  const finalizeError = useFinalize((s) => s.finalizeError)
  const setFinalizeError = useFinalize((s) => s.setFinalizeError)
  const clearFinalize = useFinalize((s) => s.clear)

  // T-016-02 (FR-016-3): hidden polite live region for progress/failure announcements — hooks run before any early return.
  const { container: progressLive, announce } = useAriaLive({ priority: 'polite' })
  const throttleRef = useRef(new ProgressThrottle()) // EC-016-1 points only; one instance per page (no re-mount churn).
  const prevFailedIdsRef = useRef<Set<string>>(new Set())

  useEffect(() => {
    if (overall.totalBytes === 0) { throttleRef.current.reset(); return }
    const percent = Math.round((overall.sentBytes / overall.totalBytes) * 100)
    const announced = throttleRef.current.onProgress(percent) // null for non-milestone ticks — no announcement.
    if (announced !== null) announce(i18n.t('landing.staging.uploading', { done: formatBytes(overall.sentBytes), total: formatBytes(overall.totalBytes) }))
  }, [overall.sentBytes, overall.totalBytes]) // D-2

  useEffect(() => {
    const current = new Set(files.filter((f) => f.status === 'failed').map((f) => f.id))
    let newFailures = 0
    for (const id of current) if (!prevFailedIdsRef.current.has(id)) newFailures += 1
    if (newFailures === 1) { // D-3: exactly one new failure → name it; a batch collapses to ONE count line.
      const failed = files.find((f) => f.status === 'failed' && !prevFailedIdsRef.current.has(f.id))
      announce(i18n.t('landing.staging.failedAnnounce', { name: failed?.name ?? '' }))
    } else if (newFailures > 1) {
      announce(i18n.t('landing.staging.bulkFailed', { count: newFailures }))
    }
    prevFailedIdsRef.current = current
  }, [files])

  // Removing the last row unmounts this list: its finalize error must not greet the next file.
  useEffect(() => () => { if (useUploadEngine.getState().files.length === 0) setFinalizeError(false) }, [setFinalizeError])

  // "Send again" (LinkScreen sent-phase): reset finalize + staged files so staging reappears for the next transfer.
  const handleSendAgain = (): void => {
    clearFinalize()
    useUploadEngine.getState().reset() // clears staged files + FR-001-6 records so staging reappears.
  }

  // Pure arithmetic on staged sizes; re-read every render (TA-8.3).
  const limits = getPlanLimits()
  const check = checkLimits(files, limits)
  const message = limitMessage(files, check, limits)
  // T-001-09/T-001-10: the sequence and its double-click guard live in sendTransfer; here only the outcome is shown.
  const send = async () => {
    if (finalized !== null || useFolderDrop.getState().reading > 0) return
    setFinalizeError(false)
    setActiveLimit(null)
    const sent = new Set(files.map((f) => f.id))
    const outcome = await sendTransfer()
    if (outcome.kind === 'sent') setFinalized(outcome.result)
    else if (outcome.kind === 'activeLimit') setActiveLimit({ details: outcome.details }) // FR-020-6: exact number + Upgrade CTA, no pointless retry
    else if (outcome.kind === 'finalizeFailed' && useUploadEngine.getState().files.some((f) => sent.has(f.id))) setFinalizeError(true) // only while a row of this send is staged: else the error would greet the next file
  }

  const started = files.some((f) => f.status !== 'queued')
  const percent = overall.totalBytes === 0 ? 0 : Math.round((overall.sentBytes / overall.totalBytes) * 100)

  if (finalized !== null) {
    // T-001-10 handoff: the hero card — full public URL + Copy + recipients/sender fields; endpoint 3 activates on send.
    // "Send again" clears finalize + staged files → App re-renders the drop zone for the next transfer (same as ReSendScreen's Upload path).
    return <LinkScreen linkId={finalized.linkId} transferId={finalized.id} onSendAgain={() => handleSendAgain()} guest={guest} />
  }

  if (finalizeError) {
    // EC-002-1: finalize failed — Try again continues the kept draft; the rows stay removable, a refusal may be about one of them.
    return (
      <section className="sl" aria-label={i18n.t('landing.staging.finalizeFailed')}>
        {progressLive}
        {/* T-016-02: the error toast's role comes from the single-source mapping (FR-016-3). */}
        <p role={toastRole('error')} className="sl-limit-msg">{i18n.t('landing.staging.finalizeFailedMsg')}</p>
        <StagingRows files={files} overFileIds={check.overFileIds} />
        {message && <p className="sl-limit-msg" role="alert">{message}</p>}
        <div className="sl-footer">
          <span className="sl-send-wrap" title={message ?? undefined}>
            <button type="button" className="btn-primary sl-send" onClick={() => void send()} disabled={message !== null || reading}>{i18n.t('landing.staging.tryAgain')}</button>
          </span>
        </div>
      </section>
    )
  }

  return (
    <section className="sl" aria-label={i18n.t('landing.staging.sectionLabel')}>
      {/* T-016-02: hidden polite live region — progress milestones + failure announcements; visually clipped, no layout impact. */}
      {progressLive}
      {/* T-064-01-01 (AC-064-1.1): total line + percent + bar above the rows; no aria-live here — the footer status line and the throttled region announce (EC-064-1.2). */}
      <div className="sl-summary">
        <div className="sl-summary-line">
          <p className="sl-total">{files.length === 1 ? i18n.t('landing.staging.totalSingle', { total: formatBytes(overall.totalBytes) }) : i18n.t('landing.staging.totalMany', { count: files.length, total: formatBytes(overall.totalBytes) })}</p>
          {started && <p className="sl-summary-percent">{new Intl.NumberFormat(i18n.language, { style: 'percent', maximumFractionDigits: 0 }).format(percent / 100)}</p>}
        </div>
        {started && (
          <div className="sl-total-track" role="progressbar" aria-label={i18n.t('landing.staging.progressAria')} aria-valuemin={0} aria-valuemax={100} aria-valuenow={percent}>
            <div className="sl-bar" style={{ width: `${percent}%` }} />
          </div>
        )}
      </div>
      <StagingRows files={files} overFileIds={check.overFileIds} />
      {message && (
        <p className="sl-limit-msg" role="alert">
          {message}
        </p>
      )}
      {activeLimit && <ActiveTransfersLimit details={activeLimit.details} />}
      <div className="sl-footer">
        {/* T-017-01 (FR-017-5): inside the footer so the overall line sits directly above Send. (one element, two positions). */}
        {/* Overall line (FR-001-5): combined bytes uploaded / total, recomputed on every store transition. */}
        {/* role=status (polite): the text re-renders only on store transitions — block completions / status changes — never per byte (F-TRF-016-3). */}
        {files.length > 0 && (
          <p className="sl-overall" role="status">{i18n.t('landing.staging.uploading', { done: formatBytes(overall.sentBytes), total: formatBytes(overall.totalBytes) })}</p>
        )}
        {/* Disabled buttons don't fire their own mouse events — the span wrapper carries title. */}
        <span className="sl-send-wrap" title={message ?? undefined}>
          <button type="button" className="btn-primary sl-send" onClick={() => void send()} disabled={files.length === 0 || message !== null || reading}>{i18n.t('landing.staging.send')}</button>
        </span>
      </div>
    </section>
  )
}

export default StagingList
