import { useEffect, useRef } from 'react'

import i18n from '../../core/i18n/init'
import { useFeatureGate } from '../../core/features/featureGates'
import { useAriaLive } from '../../core/ui/useAriaLive'
import { ProgressThrottle } from '../../core/ui/ariaLiveThrottle'
import { useUploadEngine } from '../../core/upload/UploadEngine'
import { formatBytes, formatBytesShort } from '../../core/upload/formatBytes'
import { checkLimits, getPlanLimits, limitMessage } from '../../core/upload/planLimits'
import type { PlanLimits } from '../../core/upload/planLimits'
import ActiveTransfersLimit from '../sender/ActiveTransfersLimit'
import DetailsForm from '../sender/DetailsForm'
import SentScreen from '../sender/SentScreen'
import DropZone from './DropZone'
import type { DropZoneVariant } from './DropZone'
import StagingRows from './StagingRows'
import WaitingPanel, { draftCauseText } from './WaitingPanel'
import { filesChangeable } from './sendFlow'
import type { FocusTarget, Notice } from './sendFlow'
import { sendFlow, useLandingRows, useSendFlow } from './sendFlowStore'
import { useUploadRun } from './uploadRun'
import type { FilesState } from './uploadRun'

/**
 * The landing's whole flow (T-064-05-02, spec 5.4): left column = the files (they upload as soon as they are chosen), right column = the
 * details form, or in its place the waiting panel after an early Send. The DropZone lives here at a fixed position so it stays mounted in
 * every state: it owns the window drop and paste. All state is in `sendFlowStore` / `uploadRun`; this component only shows it and
 * hands focus around (spec 5.4 focus table).
 */

/** Props of {@link StagingList}. */
export interface StagingListProps {
  /** T-064-03-01: true for a signed-out sender — forwarded to the sent screen's account invitation. */
  guest?: boolean
  /** T-008-09: app-level post-delete toast, shown by the drop zone. */
  toast?: string | null
  limits?: PlanLimits
}

const UPLOAD_AGAIN_NOTICES: ReadonlySet<Notice> = new Set<Notice>(['filesNotAccepted', 'linkNotMade', 'notAvailable', 'tooLarge'])

function noticeText(kind: Notice, detail: string | undefined): string {
  const withCause = (text: string): string => (detail !== undefined ? `${text} ${detail}` : text) // the Problem text, when the answer had one
  switch (kind) {
    case 'filesAdded': return i18n.t('landing.flow.noticeFilesAdded')
    case 'accountChanged': return i18n.t('landing.flow.noticeAccountChanged')
    case 'folderNotAdded': return i18n.t('landing.flow.noticeFolderNotAdded')
    case 'signedOut': return i18n.t('landing.flow.noticeSignedOut')
    case 'storageLimit': return i18n.t('landing.flow.noticeStorage')
    case 'rateLimit': return i18n.t('landing.flow.noticeRate')
    case 'filesNotAccepted': return withCause(i18n.t('landing.flow.noticeFilesNotAccepted'))
    case 'linkNotMade': return withCause(i18n.t('landing.flow.noticeLinkNotMade'))
    case 'scheduleNotAllowed': return i18n.t('landing.flow.noticeScheduleNotAllowed')
    case 'planNotChecked': return i18n.t('landing.flow.noticePlanNotChecked')
    case 'detailsRefused': return i18n.t('landing.flow.noticeDetailsRefused')
    case 'notAvailable': return i18n.t('landing.flow.noticeNotAvailable')
    case 'tooLarge': return i18n.t('landing.flow.noticeTooLarge', { limit: formatBytesShort(getPlanLimits().maxTransferSize) })
    case 'activeLimit': case 'scheduleWindow': return '' // shown by their own components
  }
}

/**
 * U-06, U-07 (focus table): Try again stays where it is; when the press makes it disappear (the request starts, so the cause goes), focus
 * moves to `fallback` instead of falling to the body. Looked up after the render.
 */
function handOverWhenGone(button: HTMLElement, fallback: string): void {
  requestAnimationFrame(() => { if (!button.isConnected) document.querySelector<HTMLElement>(fallback)?.focus() })
}

function mainButtonLabel(u: FilesState, unknown: boolean): string {
  if (unknown) return i18n.t('landing.staging.tryAgain')
  if (u === 'Ready') return i18n.t('link.ready.sendTransferButton')
  if (u === 'NeedsYou') return i18n.t('landing.flow.retryAndSend')
  if (u === 'StartFailed') return i18n.t('landing.flow.tryAgainAndSend')
  return i18n.t('landing.flow.sendWhenDone')
}

/** Moves focus to what the transition table names; `soft` only when the element that had focus is gone or sits in the right column. */
function applyFocus(target: FocusTarget, soft: boolean): void {
  if (soft) {
    const active = document.activeElement
    const lost = active === null || active === document.body || active.closest('.lf-panel, .lf-sheet') !== null
    if (!lost) return
  }
  const q = (selector: string): HTMLElement | null => document.querySelector<HTMLElement>(selector)
  let el: HTMLElement | null
  switch (target) {
    case 'panelHeading': el = q('.lf-panel-heading'); break
    case 'mainButton': el = q('.lf-sheet .ls-send-btn') ?? q('.lf-panel-main') ?? q('.lf-panel-heading'); break
    case 'detailsHeading': el = q('#ls-details-heading'); break
    case 'chooseFiles': el = q('.dz-button') ?? q('.lf-add-button'); break
    case 'limitMessage': el = q('#lf-limit-msg'); break
    case 'tryAgain': el = q('.lf-try-again') ?? q('.lf-panel-heading'); break
    case 'filesHeading': el = q('#lf-files-heading'); break
    case 'copy': el = q('.ls-copy-btn'); break
    case 'schedule-mode': el = q('.ls-schedule input[type="radio"]'); break
    default: el = document.getElementById(target)
  }
  el?.focus()
}

export function StagingList({ guest, toast, limits }: StagingListProps) {
  const rows = useLandingRows()
  const overall = useUploadEngine((s) => s.overall)
  const flow = useSendFlow((s) => s.flow)
  const details = useSendFlow((s) => s.details)
  const scheduling = useSendFlow((s) => s.scheduling)
  const workspace = useSendFlow((s) => s.workspace)
  const signedInUserId = useSendFlow((s) => s.signedInUserId)
  const u = useSendFlow((s) => s.lastFiles)
  const focusRequest = useSendFlow((s) => s.focusRequest)
  const cause = useUploadRun((s) => s.cause)
  const gateOn = useFeatureGate('feature.scheduling')
  const hasRows = rows.length > 0
  const s = flow.s
  const locked = s === 'Waiting' || s === 'Finalizing' || s === 'Sending' || s === 'Unconfirmed'
  const transferFixed = flow.transfer.kind !== 'none'
  const planLimits = limits ?? getPlanLimits()

  // The progress/failure announcements of EC-016-1 / EC-064-1.2 stay as they are: a polite region with throttled milestones.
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
    const current = new Set(rows.filter((f) => f.status === 'failed').map((f) => f.id))
    let newFailures = 0
    for (const id of current) if (!prevFailedIdsRef.current.has(id)) newFailures += 1
    if (newFailures === 1) { // D-3: exactly one new failure → name it; a batch collapses to ONE count line.
      const failed = rows.find((f) => f.status === 'failed' && !prevFailedIdsRef.current.has(f.id))
      announce(i18n.t('landing.staging.failedAnnounce', { name: failed?.name ?? '' }))
    } else if (newFailures > 1) {
      announce(i18n.t('landing.staging.bulkFailed', { count: newFailures }))
    }
    prevFailedIdsRef.current = current
  }, [rows]) // announce is stable

  // U-09: the files are done — said once, politely.
  const prevU = useRef<FilesState>(u)
  useEffect(() => {
    if (prevU.current !== 'Ready' && u === 'Ready') announce(i18n.t('landing.flow.readyHeading'))
    prevU.current = u
  }, [u]) // announce is stable

  // S-12 / S-17: "Finishing your transfer", said once and politely when the transfer starts to be made (not again for Sending or a repeat).
  const prevS = useRef(s)
  useEffect(() => {
    const making = s === 'Finalizing' || s === 'Sending'
    if (making && (prevS.current === 'Editing' || prevS.current === 'Waiting')) announce(i18n.t('landing.flow.finishingHeading'))
    prevS.current = s
  }, [s]) // announce is stable

  // Scheduling permission and window: read once per session when the form opens, again after a failed read (spec 5.3); never blocks the upload.
  useEffect(() => {
    if (gateOn && hasRows && !locked) void sendFlow.ensureScheduling()
  }, [gateOn, hasRows, locked, signedInUserId])

  // Focus (spec 5.4): U-01 the new heading; back on `/` the heading of the current state; the rest as the flow asks.
  const hadRows = useRef(false)
  useEffect(() => {
    if (hasRows && !hadRows.current && s !== 'Sent') document.getElementById('lf-files-heading')?.focus()
    hadRows.current = hasRows
  }, [hasRows]) // only the first row moves focus
  const seenSeq = useRef(focusRequest?.seq ?? 0) // a request made while this list was not mounted is not replayed
  useEffect(() => {
    if (focusRequest === null || focusRequest.seq === seenSeq.current) return
    seenSeq.current = focusRequest.seq
    applyFocus(focusRequest.target, focusRequest.soft)
  }, [focusRequest])
  useEffect(() => { // Waiting starts: the panel is scrolled into view with its focus (the press already asked for the focus)
    if (s === 'Waiting') document.querySelector<HTMLElement>('.lf-panel')?.scrollIntoView?.({ block: 'nearest' })
  }, [s])

  // Pure arithmetic on staged sizes; re-read every render (TA-8.3).
  const check = checkLimits(rows, planLimits)
  const message = limitMessage(rows, check, planLimits)
  const failedCount = rows.filter((f) => f.status === 'failed').length
  const doneCount = rows.filter((f) => f.status === 'done').length
  const percent = overall.totalBytes === 0 ? 0 : Math.round((overall.sentBytes / overall.totalBytes) * 100)
  const started = rows.some((f) => f.status !== 'queued')
  const total = rows.reduce((sum, f) => sum + f.size, 0)

  let variant: DropZoneVariant = 'full'
  if (hasRows) variant = s === 'Editing' && filesChangeable(flow) ? 'compact' : s === 'Waiting' ? 'hidden' : 'closed'
  if (s === 'Sent') variant = 'closed'

  const startFailedHeading = doneCount > 0 ? i18n.t('landing.flow.needsYouHeading') : i18n.t('landing.flow.startFailedHeading')
  const headings: Record<Exclude<FilesState, 'Empty'>, string> = {
    Starting: i18n.t('landing.flow.uploading', { count: rows.length }),
    Uploading: i18n.t('landing.flow.uploading', { count: rows.length }),
    Ready: i18n.t('landing.flow.readyHeading'),
    NeedsYou: i18n.t('landing.flow.needsYouHeading'),
    OverLimit: i18n.t('landing.flow.overLimitHeading'),
    StartFailed: startFailedHeading,
    Reading: i18n.t('landing.flow.readingHeading'),
  }
  const heading = u === 'Empty' ? '' : headings[u]

  const totalLine = rows.length === 1
    ? i18n.t('landing.staging.totalSingle', { total: formatBytes(total) })
    : i18n.t('landing.staging.totalMany', { count: rows.length, total: formatBytes(total) })
  const showProgress = u === 'Starting' || u === 'Uploading' || u === 'NeedsYou'
  const editing = s === 'Editing'

  const sheetNotice = flow.notice !== null && editing ? flow.notice : null
  const scheduleError = flow.fieldError?.field === 'schedule-at' ? (flow.fieldError.schedule ?? null) : null
  const notReady = u !== 'Ready'
  const showCauseUnderList = cause !== null && u !== 'StartFailed' && !locked

  return (
    <div className={`lf${hasRows ? '' : ' lf-empty'}${s === 'Sent' ? ' lf-sent' : ''}`}>
      {/* T-016-02: hidden polite live region — progress milestones + failure announcements; visually clipped, no layout impact. */}
      {progressLive}
      {s === 'Sent' && flow.sent !== null && flow.transfer.kind === 'made' && (
        <SentScreen linkId={flow.transfer.linkId} sent={flow.sent} guest={guest} copyOnMount={flow.copyOnSent} onSendAgain={() => sendFlow.sendAgain()} />
      )}
      <section className={hasRows ? 'sl lf-files' : 'lf-files'} hidden={s === 'Sent'} aria-label={hasRows ? i18n.t('landing.staging.sectionLabel') : undefined}>
        {hasRows && (
          <div className="sl-summary lf-files-head">
            <h1 id="lf-files-heading" className="lf-heading" tabIndex={-1}>{heading}</h1>
            {u === 'OverLimit' ? null : (
              <div className="sl-summary-line">
                <p className="sl-total">{showProgress ? i18n.t('landing.flow.progress', { done: formatBytes(overall.sentBytes), total: formatBytes(overall.totalBytes) }) : totalLine}</p>
                {started && showProgress && <p className="sl-summary-percent">{new Intl.NumberFormat(i18n.language, { style: 'percent', maximumFractionDigits: 0 }).format(percent / 100)}</p>}
              </div>
            )}
            {showProgress && started && (
              <div className="sl-total-track" role="progressbar" aria-label={i18n.t('landing.staging.progressAria')} aria-valuemin={0} aria-valuemax={100} aria-valuenow={percent}>
                <div className="sl-bar" style={{ width: `${percent}%` }} />
              </div>
            )}
            {(u === 'Starting' || u === 'Uploading') && (
              <p className="lf-hint">{editing ? `${i18n.t('landing.flow.fillHint')} ` : ''}{i18n.t('landing.flow.keepOpen')}</p>
            )}
            {u === 'Ready' && editing && <p className="lf-hint">{i18n.t('landing.flow.nothingSent')}</p>}
            {u === 'NeedsYou' && <p className="lf-hint">{i18n.t('landing.flow.needsYouText')}</p>}
            {u === 'Reading' && <p className="lf-hint">{i18n.t('landing.flow.readingText')}</p>}
            {u === 'StartFailed' && (
              <div className="lf-cause">
                <p role="alert" className="lf-cause-text">{draftCauseText(cause)}</p>
                {filesChangeable(flow) && <button type="button" className="btn-secondary lf-cause-retry" onClick={(e) => { handOverWhenGone(e.currentTarget, '#lf-files-heading'); sendFlow.tryAgainFiles() }}>{i18n.t('landing.staging.tryAgain')}</button>}
              </div>
            )}
          </div>
        )}
        {hasRows && (
          <StagingRows
            files={rows}
            overFileIds={check.overFileIds}
            onRemove={(id) => sendFlow.removeRow(id)}
            onRetry={(id) => sendFlow.retryRow(id)}
            removeWhileUploading
            // After an early Send the rest needs "Change details or files" first: Remove stays on failed rows only (spec 5.3).
            canRemove={(row) => filesChangeable(flow) && (s !== 'Waiting' || row.status === 'failed')}
          />
        )}
        {hasRows && message && (
          <p id="lf-limit-msg" className="sl-limit-msg" role="alert" tabIndex={-1}>{message}</p>
        )}
        {showCauseUnderList && (
          <div className="lf-cause">
            <p role="alert" className="lf-cause-text">{draftCauseText(cause)}</p>
            {filesChangeable(flow) && <button type="button" className="btn-secondary lf-cause-retry" onClick={(e) => { handOverWhenGone(e.currentTarget, '#lf-files-heading'); sendFlow.tryAgainFiles() }}>{i18n.t('landing.staging.tryAgain')}</button>}
          </div>
        )}
        {hasRows && transferFixed && s !== 'Sent' && (
          <div className="lf-fixed">
            <p className="lf-hint">{i18n.t('landing.flow.filesFixed')}</p>
            {editing && <button type="button" className="btn-quiet lf-upload-again" onClick={() => sendFlow.uploadAgain()}>{i18n.t('landing.flow.uploadAgain')}</button>}
          </div>
        )}
        <DropZone
          toast={toast}
          limits={planLimits}
          variant={variant}
          showStrip={s === 'Editing'}
          onAdd={(entries, walkId) => sendFlow.addFiles(entries, walkId)}
          onFolderReadStart={(walkId) => sendFlow.folderReadStarted(walkId)}
          onFolderCut={() => sendFlow.folderCut()}
        />
      </section>
      {hasRows && s !== 'Sent' && (
        <div className="lf-details">
          {locked ? (
            <WaitingPanel
              flow={flow}
              details={details}
              u={u}
              failedCount={failedCount}
              cause={cause}
              headingRef={null}
              onChangeDetails={() => sendFlow.changeDetails()}
              onTryAgainFiles={(button) => { handOverWhenGone(button, '.lf-panel-heading'); sendFlow.tryAgainFiles() }}
              onTryAgain={() => sendFlow.tryAgain()}
              onStartNew={() => sendFlow.startNewConfirmed()}
            />
          ) : (
            <section className="lf-sheet" aria-label={i18n.t('link.ready.detailsHeading')}>
              <DetailsForm
                values={details}
                onChange={(patch) => useSendFlow.getState().setDetails(patch)}
                scheduleError={scheduleError}
                schedulingPlan={scheduling}
                nowLabel={notReady ? i18n.t('landing.flow.whenUploadFinishes') : undefined}
                scheduleHint={notReady && scheduling.window !== null ? i18n.t('landing.flow.scheduleHint', { count: scheduling.window.minMinutes }) : undefined}
                showErrorsSeq={flow.errorSeq}
                workspaceName={workspace?.name}
              />
              {sheetNotice !== null && sheetNotice.kind === 'activeLimit' && <ActiveTransfersLimit details={sheetNotice.detail} />}
              {sheetNotice !== null && sheetNotice.kind !== 'activeLimit' && sheetNotice.kind !== 'scheduleWindow' && (
                <div className="lf-notice-wrap">
                  <p className="lf-notice" role="alert">{noticeText(sheetNotice.kind, sheetNotice.detail)}</p>
                  {UPLOAD_AGAIN_NOTICES.has(sheetNotice.kind) && (
                    <button type="button" className="btn-quiet lf-upload-again" onClick={() => sendFlow.uploadAgain()}>{i18n.t('landing.flow.uploadAgain')}</button>
                  )}
                </div>
              )}
              <div className="ls-actions">
                <button type="button" className="ls-send-btn" onClick={() => sendFlow.press('email')}>{mainButtonLabel(u, flow.transfer.kind === 'unknown')}</button>
                <button type="button" className="ls-copyonly-btn" onClick={() => sendFlow.press('linkOnly')}>{i18n.t('link.ready.copyLinkOnlyButton')}</button>
              </div>
            </section>
          )}
        </div>
      )}
    </div>
  )
}

export default StagingList
