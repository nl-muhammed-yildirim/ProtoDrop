import { useEffect, useRef, useState } from 'react'

import i18n from '../../core/i18n/init'
import { loadFeatureGates, useFeatureGate } from '../../core/features/featureGates'
import { isPlainLeftClick, navigateInApp } from '../../core/ui/linkClick'
import { PLAN_PATH } from '../billing/planRoute'
import { loadSchedulingPlan } from './schedule'
import type { ScheduleError, ScheduleWindow, SchedulingInfo } from './schedule'

export type SendMode = 'now' | 'schedule'

interface ScheduleControlProps {
  mode: SendMode
  onModeChange: (mode: SendMode) => void
  /** datetime-local value (sender's local wall clock). */
  value: string
  onValueChange: (value: string) => void
  /** Set by the parent when "Send transfer" was rejected (client window check or server 422); null = no error. */
  error: ScheduleError | null
  /** Called once with the server's window after the plan read (null when scheduling is not allowed). */
  onWindowChange: (w: ScheduleWindow | null) => void
  /** T-064-05-02: permission and window from the store. With it the control reads no plan itself and never switches the mode back to "now". */
  plan?: SchedulingInfo
  /** First option text (the landing says "As soon as the upload finishes" while the files are not ready). */
  nowLabel?: string
  /** Extra helper under the time field. */
  hint?: string
}

/**
 * US-022-01 (FR-022-1, FR-022-3, AC-022-4): "When" radios (Send now / Schedule) + datetime picker on the link screen.
 * Global gate feature.scheduling off -> nothing at all (FR-044-7: absent, never disabled). Gate on -> the plan read
 * decides: Pro+ gets the picker, Free / guest / failed read gets the Schedule radio disabled with an "Included with Pro" plan link.
 * The server gate in the send handler stays the authority; the window min/max comes from the same plan read (US-022-03).
 */
export function ScheduleControl({ mode, onModeChange, value, onValueChange, error, onWindowChange, plan, nowLabel, hint }: ScheduleControlProps) {
  const gateOn = useFeatureGate('feature.scheduling')
  const [ownAllowed, setAllowed] = useState<boolean | null>(null)
  const [ownWindow, setWindow] = useState<ScheduleWindow | null>(null)
  const storeDriven = plan !== undefined
  const allowed = storeDriven ? plan.allowed : ownAllowed
  const window_ = storeDriven ? plan.window : ownWindow
  const alive = useRef(true)

  useEffect(() => {
    alive.current = true
    void loadFeatureGates()   // the link screen is the first consumer of the gates on this route; shared single read
    return () => { alive.current = false }
  }, [])

  useEffect(() => {
    if (!gateOn || storeDriven) return
    void loadSchedulingPlan().then((p) => {
      if (!alive.current) return
      setAllowed(p.allowed)
      setWindow(p.window)
      onWindowChange(p.window)
    })
  }, [gateOn, storeDriven, onWindowChange])

  // A plan that cannot schedule never stays in schedule mode.
  useEffect(() => {
    if (!storeDriven && allowed === false && mode === 'schedule') onModeChange('now')
  }, [storeDriven, allowed, mode, onModeChange])

  // Store-driven: stays visible while "Schedule" is chosen, whatever the read says (spec 5.3).
  if (!gateOn || (allowed === null && !(storeDriven && mode === 'schedule'))) return null

  const scheduleOff = storeDriven ? allowed === false && !plan.failed : !allowed
  const params = { minMinutes: window_?.minMinutes, maxDays: window_?.maxDays }
  return (
    <fieldset className="ls-schedule">
      <legend className="ls-sender-label">{i18n.t('link.schedule.legend')}</legend>
      <label className="ls-choice">
        <input type="radio" className="ls-choice-input" name="ls-send-mode" checked={mode === 'now'} onChange={() => onModeChange('now')} />
        {nowLabel ?? i18n.t('link.schedule.sendNow')}
      </label>
      <div className="ls-choice-row">
        <label className={`ls-choice${scheduleOff ? ' ls-choice-disabled' : ''}`}>
          <input
            type="radio"
            className="ls-choice-input"
            name="ls-send-mode"
            checked={mode === 'schedule'}
            disabled={scheduleOff}
            onChange={() => onModeChange('schedule')}
          />
          {i18n.t('link.schedule.schedule')}
        </label>
        {scheduleOff && (
          <a
            className="pf-plan-link"
            href={PLAN_PATH}
            onClick={(e) => { if (!isPlainLeftClick(e)) return; e.preventDefault(); navigateInApp(PLAN_PATH) }} // L-4: a plain click stays in the app, so the upload goes on
          >
            {i18n.t('link.schedule.includedWithPro')}
          </a>
        )}
      </div>
      {(storeDriven ? mode === 'schedule' : allowed === true && mode === 'schedule') && (
        <>
          <label className="ls-sender-label" htmlFor="schedule-at">{i18n.t('link.schedule.label')}</label>
          <input
            id="schedule-at"
            type="datetime-local"
            className="ls-sender-input ls-schedule-input"
            value={value}
            onChange={(e: React.ChangeEvent<HTMLInputElement>) => onValueChange(e.target.value)}
            aria-describedby={error !== null ? 'schedule-at-helper schedule-at-error' : 'schedule-at-helper'}
            aria-invalid={error !== null ? true : undefined}
          />
          <p id="schedule-at-helper" className="ls-recipients-helper">{window_ !== null ? i18n.t('link.schedule.helper', params) : ''}</p>
          {hint !== undefined && <p className="ls-recipients-helper">{hint}</p>}
          <p className="ls-recipients-helper">{i18n.t('link.schedule.semantics')}</p>
          {error !== null && (
            <p id="schedule-at-error" role="alert" className="ls-sender-error">{i18n.t(`link.schedule.${error}`, params)}</p>
          )}
        </>
      )}
    </fieldset>
  )
}

export default ScheduleControl
