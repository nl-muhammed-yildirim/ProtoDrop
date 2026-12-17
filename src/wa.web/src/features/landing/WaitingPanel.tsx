import { useState } from 'react'

import i18n from '../../core/i18n/init'
import { formatDate, formatTime } from '../../core/i18n/format'
import { ConfirmDialog } from '../../core/ui/ConfirmDialog'
import { formatBytesShort } from '../../core/upload/formatBytes'
import { getPlanLimits } from '../../core/upload/planLimits'
import { parseRecipients } from '../sender/recipients'
import { toUtcIso } from '../sender/schedule'
import type { Details } from '../sender/sendRequest'
import type { FlowState } from './sendFlow'
import type { DraftCause, FilesState } from './uploadRun'

/** Spec 5.4 cause texts of a refused or lost draft request. */
export function draftCauseText(cause: DraftCause | null): string {
  if (cause === 'tooLarge') return i18n.t('landing.flow.causeTooLarge', { limit: formatBytesShort(getPlanLimits().maxTransferSize) })
  if (cause === 'rate') return i18n.t('landing.flow.causeRate')
  return i18n.t('landing.flow.causeNetwork')
}

interface WaitingPanelProps {
  flow: FlowState
  details: Details
  u: FilesState
  failedCount: number
  cause: DraftCause | null
  headingRef: React.Ref<HTMLHeadingElement>
  onChangeDetails: () => void
  onTryAgainFiles: () => void
  onTryAgain: () => void
  onStartNew: () => void
}

/**
 * T-064-05-02 (spec 5.4 "Right column, locked"): one panel for Waiting, Finalizing, Sending and Unconfirmed, in the place of the form, so focus
 * can stay inside it. Heading, one text, the summary of what was locked at the press, then the button. No text claims more than is known:
 * "sent" appears only on the sent screen, after a 2xx.
 */
export function WaitingPanel({ flow, details, u, failedCount, cause, headingRef, onChangeDetails, onTryAgainFiles, onTryAgain, onStartNew }: WaitingPanelProps) {
  const [confirmNew, setConfirmNew] = useState(false)
  const linkOnly = flow.intent === 'linkOnly'
  const recipients = linkOnly ? [] : parseRecipients(details.recipientsRaw)
  const scheduledIso = !linkOnly && details.sendMode === 'schedule' ? toUtcIso(details.scheduleLocal) : null
  const at = scheduledIso === null ? null : { date: formatDate(scheduledIso), time: formatTime(scheduledIso) }

  let heading: string
  let text: string
  let alert = false
  if (flow.s === 'Waiting') {
    if (recipients.length === 0) { heading = i18n.t('landing.flow.linkNotReadyYet'); text = i18n.t('landing.flow.waitLink') }
    else if (at !== null) { heading = i18n.t('landing.flow.notScheduledYet'); text = i18n.t('landing.flow.waitScheduled', at) }
    else { heading = i18n.t('landing.flow.notSentYet'); text = i18n.t('landing.flow.waitEmail', { count: recipients.length }) }
    if (u === 'NeedsYou') { alert = true; text = i18n.t('landing.flow.waitFailed', { count: failedCount }) }
    else if (u === 'StartFailed') { alert = true; text = `${i18n.t('landing.flow.waitStartFailed')} ${draftCauseText(cause)}` }
  } else if (flow.s === 'Unconfirmed') {
    heading = i18n.t('landing.flow.unconfirmedHeading')
    text = i18n.t('landing.flow.unconfirmedText')
    if (flow.unconfirmed?.wait === true) text = `${text} ${i18n.t('landing.flow.unconfirmedWait')}`
    if (flow.unconfirmed?.cause !== undefined) text = `${text} ${i18n.t('landing.flow.causeCode', { cause: flow.unconfirmed.cause })}`
    alert = true
  } else {
    heading = i18n.t('landing.flow.finishingHeading')
    text = i18n.t('landing.flow.finishingText')
  }

  const rows: Array<[string, string]> = []
  if (recipients.length > 0) rows.push([i18n.t('landing.flow.summaryTo'), recipients.join(', ')])
  if (details.fromName.trim() !== '') rows.push([i18n.t('landing.flow.summaryName'), details.fromName])
  if (details.senderEmail.trim() !== '') rows.push([i18n.t('landing.flow.summaryEmail'), details.senderEmail])
  if (details.note.trim() !== '') rows.push([i18n.t('landing.flow.summaryNote'), details.note])
  rows.push([i18n.t('landing.flow.summaryPassword'), details.password !== '' ? i18n.t('landing.flow.summarySet') : i18n.t('landing.flow.summaryNone')])
  if (!linkOnly && recipients.length > 0) rows.push([i18n.t('landing.flow.summaryWhen'), at !== null ? i18n.t('landing.flow.summaryAt', at) : i18n.t('landing.flow.whenUploadFinishes')])

  const link = flow.transfer.kind === 'made' ? `${window.location.origin}/t/${flow.transfer.linkId}` : null

  return (
    <section className="lf-panel" aria-labelledby="lf-panel-heading">
      <h2 id="lf-panel-heading" className="lf-panel-heading" ref={headingRef} tabIndex={-1}>{heading}</h2>
      {/* The alert says what needs the sender; the plain text of Finishing is polite (spec 5.4, focus table). */}
      <p className="lf-panel-text" role={alert ? 'alert' : flow.s === 'Finalizing' || flow.s === 'Sending' ? 'status' : undefined}>{text}</p>
      <dl className="lf-summary">
        {rows.map(([label, value]) => (
          <div key={label} className="lf-summary-row">
            <dt>{label}</dt>
            <dd>{value}</dd>
          </div>
        ))}
      </dl>
      <div className="lf-panel-actions">
        {flow.s === 'Waiting' && u === 'StartFailed' && (
          <button type="button" className="ls-send-btn lf-panel-main" onClick={onTryAgainFiles}>{i18n.t('landing.staging.tryAgain')}</button>
        )}
        {flow.s === 'Waiting' && (
          <button type="button" className="btn-secondary lf-panel-change" onClick={onChangeDetails}>{i18n.t('landing.flow.changeDetails')}</button>
        )}
        {flow.s === 'Unconfirmed' && (
          <>
            <button type="button" className="ls-send-btn lf-panel-main lf-try-again" onClick={onTryAgain}>{i18n.t('landing.staging.tryAgain')}</button>
            {link !== null && (
              <a className="btn-secondary lf-panel-open" href={link} target="_blank" rel="noopener noreferrer">{i18n.t('landing.flow.openLink')}</a>
            )}
            <button type="button" className="lf-quiet-button lf-start-new" onClick={() => setConfirmNew(true)}>{i18n.t('landing.flow.startNew')}</button>
          </>
        )}
      </div>
      {confirmNew && (
        <ConfirmDialog
          titleId="lf-start-new-title"
          title={i18n.t('landing.flow.startNewTitle')}
          error={null}
          cancelLabel={i18n.t('landing.flow.cancel')}
          confirmLabel={i18n.t('landing.flow.startNewConfirm')}
          confirmClassName="btn-primary"
          onClose={() => setConfirmNew(false)}
          onConfirm={async () => { setConfirmNew(false); onStartNew() }}
        >
          <p className="pf-modal-copy">{i18n.t('landing.flow.startNewCopy')}</p>
        </ConfirmDialog>
      )}
    </section>
  )
}

export default WaitingPanel
