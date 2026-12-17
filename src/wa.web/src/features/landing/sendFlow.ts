import { NOTE_MAX_LENGTH } from '../sender/detailLimits'
import { parseRecipients, validateAddress } from '../sender/recipients'
import { checkSchedule } from '../sender/schedule'
import type { ScheduleError, ScheduleWindow, SchedulingInfo } from '../sender/schedule'
import type { Details, Intent, SendOutcome, SentInfo } from '../sender/sendRequest'
import type { FinalizeOutcome } from './finalizeRequest'
import type { FilesState } from './uploadRun'

export type { Details, Intent, SchedulingInfo, SentInfo }

/**
 * T-064-05-02 (spec 5.2, region S): the sending state machine as a pure reducer — `(state, event) -> { state, effects }`.
 * No fetch, no React, no clock: `now` comes in with the event. The store (`sendFlowStore.ts`) runs the effects and feeds the answers back.
 * Transition ids (S-01..S-32) in the comments are those of the spec.
 */

export type SState = 'Editing' | 'Waiting' | 'Finalizing' | 'Sending' | 'Unconfirmed' | 'Sent'
export type TransferMemo = { kind: 'none' } | { kind: 'unknown' } | { kind: 'made'; id: string; linkId: string }
export type Notice =
  | 'filesAdded' | 'accountChanged' | 'folderNotAdded' | 'signedOut' | 'activeLimit' | 'storageLimit' | 'rateLimit'
  | 'filesNotAccepted' | 'linkNotMade' | 'scheduleNotAllowed' | 'planNotChecked' | 'detailsRefused' | 'scheduleWindow'
  | 'notAvailable' | 'tooLarge'
export type FieldId = 'recipients-textarea' | 'sender-email' | 'note-textarea' | 'schedule-at' | 'schedule-mode'
export type FocusTarget = 'panelHeading' | 'mainButton' | 'detailsHeading' | 'chooseFiles' | 'limitMessage' | 'tryAgain' | 'filesHeading' | 'copy' | FieldId

export interface FlowState {
  s: SState
  intent: Intent | null
  transfer: TransferMemo
  /** Editing only; cleared by the next press. */
  notice: { kind: Notice; detail?: string } | null
  fieldError: { field: FieldId; schedule?: ScheduleError } | null
  /** Bumped on every S-01, so the form shows its errors again. */
  errorSeq: number
  /** Stored at S-03 / S-12, replayed by S-22 / S-31. */
  finalize: { draftId: string; body: string } | null
  /** Key, body and transfer id of the last send attempt (spec 5.6). Written through the `sendStored` event. */
  send: { key: string; body: string; transferId: string } | null
  /** S-24..S-26 are guarded by "no unknown send before". */
  unknownSend: boolean
  /** S-27: what Unconfirmed shows. `wait` = a 429 or another 4xx came after an unknown send; `details` = the Problem text of the last answer. */
  unconfirmed: { details?: string; wait: boolean } | null
  /** S-23: link only was pressed while U was Ready, so the browser still allows the copy. */
  copyOnSent: boolean
  /** S-31 in Finalizing / Sending: reset after the answer. */
  leaveRequested: boolean
  /** S-09 exception: folder reads running at the press. */
  walksAtPress: readonly number[]
  sent: SentInfo | null
}

export const initialFlow: FlowState = {
  s: 'Editing', intent: null, transfer: { kind: 'none' }, notice: null, fieldError: null, errorSeq: 0, finalize: null, send: null,
  unknownSend: false, unconfirmed: null, copyOnSent: false, leaveRequested: false, walksAtPress: [], sent: null,
}

export interface FinalizeDraft { draftId: string; body: string }

export interface PressCtx {
  now: number
  u: FilesState
  details: Details
  maxEmails: number
  scheduling: SchedulingInfo
  /** Folder reads running at the press. */
  walks: readonly number[]
  /** The finalize request for the rows as they are now; set when U is Ready. */
  finalizeDraft: FinalizeDraft | null
}

export interface FilesEventCtx {
  u: FilesState
  now: number
  details: Details
  scheduling: SchedulingInfo
  finalizeDraft: FinalizeDraft | null
}

export type FlowEvent =
  | { type: 'press'; intent: Intent; ctx: PressCtx }
  | ({ type: 'filesState' } & FilesEventCtx)
  | { type: 'filesAdded'; walkId?: number }
  | { type: 'folderReadStarted'; walkId: number }
  | { type: 'folderCut' }
  | { type: 'rowAction' }
  | { type: 'changeDetails' }
  | { type: 'sessionChanged' }
  | { type: 'sessionChecked'; ok: boolean }
  | { type: 'finalizeAnswer'; outcome: FinalizeOutcome }
  | { type: 'sendAnswer'; outcome: SendOutcome }
  | { type: 'sendStored'; send: { key: string; body: string; transferId: string } }
  | { type: 'tryAgain' }
  | { type: 'startNewConfirmed' }
  | { type: 'sendAgain' }
  | { type: 'pathLeftAfterSent' }
  | { type: 'leave' }
  | { type: 'uploadAgain' }

export type Effect =
  | { type: 'sessionCheck' }
  | { type: 'finalize' }
  | { type: 'send'; reuse: boolean }
  | { type: 'retryStopped' }
  | { type: 'uploadAgain' }
  | { type: 'reset' }
  | { type: 'sessionLost' }
  /** `soft` = only when focus is in the panel or on the body (the element that had it is gone). */
  | { type: 'focus'; target: FocusTarget; soft?: boolean }

export interface Step { state: FlowState; effects: Effect[] }

/** Files can change only while no transfer exists and nothing is on its way. */
export function filesChangeable(state: FlowState): boolean {
  return state.transfer.kind === 'none' && (state.s === 'Editing' || state.s === 'Waiting')
}

/** The details are locked exactly while S is Waiting, Finalizing, Sending or Unconfirmed (region D). */
export function detailsLocked(state: FlowState): boolean {
  return state.s === 'Waiting' || state.s === 'Finalizing' || state.s === 'Sending' || state.s === 'Unconfirmed'
}

/** S-01: the first invalid thing in DOM order, or null. Link only checks neither recipients nor time. */
export function checkPress(intent: Intent, ctx: PressCtx): { field: FieldId; notice?: Notice; schedule?: ScheduleError } | null {
  const d = ctx.details
  if (intent === 'email') {
    const parsed = parseRecipients(d.recipientsRaw)
    if (parsed.length > ctx.maxEmails || parsed.some((a) => !validateAddress(a))) return { field: 'recipients-textarea' }
  }
  const email = d.senderEmail.trim()
  if (email.length > 0 && !validateAddress(email)) return { field: 'sender-email' }
  if (d.note.length > NOTE_MAX_LENGTH) return { field: 'note-textarea' }
  if (intent === 'email' && d.sendMode === 'schedule') {
    const s = ctx.scheduling
    if (s.failed || s.allowed === null || s.window === null) return s.allowed === false && !s.failed ? { field: 'schedule-mode', notice: 'scheduleNotAllowed' } : { field: 'schedule-mode', notice: 'planNotChecked' }
    if (s.allowed === false) return { field: 'schedule-mode', notice: 'scheduleNotAllowed' }
    const err = checkSchedule(d.scheduleLocal, ctx.now, s.window)
    if (err !== null) return { field: 'schedule-at', schedule: err }
  }
  return null
}

const same = (state: FlowState): Step => ({ state, effects: [] })
const focus = (target: FocusTarget, soft = false): Effect => ({ type: 'focus', target, soft })

/** After a finished flow or a Leave: everything the flow held is gone. */
function resetStep(effects: Effect[] = []): Step {
  return { state: initialFlow, effects: [{ type: 'reset' }, ...effects] }
}

function scheduleLate(d: Details, intent: Intent | null, now: number, window: ScheduleWindow | null): ScheduleError | null {
  if (intent !== 'email' || d.sendMode !== 'schedule' || window === null) return null
  return checkSchedule(d.scheduleLocal, now, window)
}

function finalizeNoticeFor(o: FinalizeOutcome): { kind: Notice; detail?: string } {
  switch (o.kind) {
    case 'activeLimit': return { kind: 'activeLimit', detail: o.details }
    case 'storageLimit': return { kind: 'storageLimit' }
    case 'rate': return { kind: 'rateLimit' }
    case 'refused': return { kind: 'filesNotAccepted', detail: o.details }
    case 'serverError': case 'unknown': return { kind: 'linkNotMade', detail: o.details }
    case 'made': return { kind: 'linkNotMade' }
  }
}

/** Runs one event. Events that mean nothing in the current state return the same state and no effects (spec 5.2 "Ignored on purpose"). */
export function reduce(state: FlowState, event: FlowEvent): Step {
  const step = reduceInner(state, event)
  // S-31 in Finalizing / Sending: the stored intent runs to its end, then the reset follows.
  if (state.leaveRequested && step.state !== state && step.state.s !== 'Finalizing' && step.state.s !== 'Sending' && event.type !== 'leave') {
    return resetStep(step.effects.filter((e) => e.type === 'sessionLost'))
  }
  return step
}

function reduceInner(state: FlowState, event: FlowEvent): Step {
  switch (event.type) {
    case 'press': return press(state, event.intent, event.ctx)
    case 'filesState': return filesStateChanged(state, event)
    case 'filesAdded': // S-09
    case 'folderReadStarted':
      if (state.s !== 'Waiting') return same(state)
      if (event.type === 'filesAdded' && event.walkId !== undefined && state.walksAtPress.includes(event.walkId)) return same(state) // a folder read that ran at the press: those files join
      if (event.type === 'folderReadStarted' && state.walksAtPress.includes(event.walkId)) return same(state)
      return { state: { ...state, s: 'Editing', intent: null, walksAtPress: [], notice: { kind: 'filesAdded' } }, effects: [focus('mainButton', true)] }
    case 'folderCut': // S-32
      if (state.s !== 'Editing' && state.s !== 'Waiting') return same(state)
      return { state: { ...state, s: 'Editing', intent: null, walksAtPress: [], notice: { kind: 'folderNotAdded' } }, effects: [focus('mainButton', true)] }
    case 'rowAction': // S-11: still Waiting; if this makes U Ready, the files event that follows is S-12
      return state.s === 'Waiting' ? { state, effects: [focus('panelHeading', true)] } : same(state)
    case 'changeDetails': // S-07
      if (state.s !== 'Waiting') return same(state)
      return { state: { ...state, s: 'Editing', intent: null, walksAtPress: [] }, effects: [focus('detailsHeading')] }
    case 'sessionChanged': // S-14
      if (state.s !== 'Waiting') return same(state)
      return { state: { ...state, s: 'Editing', intent: null, walksAtPress: [], notice: { kind: 'accountChanged' } }, effects: [focus('mainButton', true)] }
    case 'sessionChecked': return sessionChecked(state, event.ok)
    case 'finalizeAnswer': return finalizeAnswer(state, event.outcome)
    case 'sendAnswer': return sendAnswer(state, event.outcome)
    case 'sendStored': return { state: { ...state, send: event.send }, effects: [] }
    case 'tryAgain': // S-28
      if (state.s !== 'Unconfirmed' || state.transfer.kind !== 'made') return same(state)
      return { state: { ...state, s: 'Sending' }, effects: [{ type: 'send', reuse: true }, focus('panelHeading')] }
    case 'startNewConfirmed': // S-30
      return state.s === 'Unconfirmed' ? resetStep([focus('chooseFiles')]) : same(state)
    case 'sendAgain': // S-29
      return state.s === 'Sent' ? resetStep([focus('chooseFiles')]) : same(state)
    case 'pathLeftAfterSent': // S-29
      return state.s === 'Sent' ? resetStep() : same(state)
    case 'leave': // S-31
      if (state.s === 'Sent') return same(state)
      if (state.s === 'Finalizing' || state.s === 'Sending') return { state: { ...state, leaveRequested: true }, effects: [] }
      return resetStep()
    case 'uploadAgain': // U-16
      if (state.s !== 'Editing') return same(state)
      return {
        state: { ...initialFlow, errorSeq: state.errorSeq },
        effects: [{ type: 'uploadAgain' }, focus('filesHeading')],
      }
  }
}

function press(state: FlowState, intent: Intent, ctx: PressCtx): Step {
  if (state.s !== 'Editing') return same(state) // double click: the first press already moved the state in the same tick
  if (ctx.u === 'Empty') return same(state)
  const bad = checkPress(intent, ctx)
  if (bad !== null) { // S-01
    return {
      state: { ...state, notice: bad.notice ? { kind: bad.notice } : null, fieldError: { field: bad.field, schedule: bad.schedule }, errorSeq: state.errorSeq + 1 },
      effects: [focus(bad.field)],
    }
  }
  const cleared: FlowState = { ...state, notice: null, fieldError: null }
  const copyOnSent = intent === 'linkOnly' && ctx.u === 'Ready'
  if (state.transfer.kind === 'made') { // S-06
    return { state: { ...cleared, s: 'Sending', intent, copyOnSent, walksAtPress: [] }, effects: [{ type: 'send', reuse: false }, focus('panelHeading')] }
  }
  if (state.transfer.kind === 'unknown') { // S-22: same key, same body
    if (state.finalize === null) return same(state)
    return { state: { ...cleared, s: 'Finalizing', intent, copyOnSent, walksAtPress: [] }, effects: [{ type: 'sessionCheck' }, focus('panelHeading')] }
  }
  if (ctx.u === 'OverLimit') { // S-02
    return { state: cleared, effects: [focus('limitMessage')] }
  }
  if (ctx.u === 'Ready') { // S-03
    if (ctx.finalizeDraft === null) return same(state)
    return { state: { ...cleared, s: 'Finalizing', intent, copyOnSent, finalize: ctx.finalizeDraft, walksAtPress: [] }, effects: [{ type: 'sessionCheck' }, focus('panelHeading')] }
  }
  if (ctx.u === 'NeedsYou' || ctx.u === 'StartFailed') { // S-05
    return { state: { ...cleared, s: 'Waiting', intent, copyOnSent: false, walksAtPress: ctx.walks }, effects: [{ type: 'retryStopped' }, focus('panelHeading')] }
  }
  // S-04: Starting, Uploading, Reading
  return { state: { ...cleared, s: 'Waiting', intent, copyOnSent: false, walksAtPress: ctx.walks }, effects: [focus('panelHeading')] }
}

function filesStateChanged(state: FlowState, ev: FilesEventCtx): Step {
  if (state.s !== 'Waiting') return same(state)
  if (ev.u === 'Empty') return { state: { ...state, s: 'Editing', intent: null, walksAtPress: [] }, effects: [focus('chooseFiles')] } // S-08
  if (ev.u === 'OverLimit') return { state: { ...state, s: 'Editing', intent: null, walksAtPress: [] }, effects: [focus('mainButton', true)] } // S-15
  if (ev.u !== 'Ready') return same(state) // S-10: a failed file or a refused draft only blocks; the panel shows the alert
  const late = scheduleLate(ev.details, state.intent, ev.now, ev.scheduling.window)
  if (late !== null) { // S-13: the time is past or too close: do not send, ask for a new time; mode and time stay
    return {
      state: { ...state, s: 'Editing', intent: null, walksAtPress: [], fieldError: { field: 'schedule-at', schedule: late }, errorSeq: state.errorSeq + 1 },
      effects: [focus('schedule-at', true)],
    }
  }
  if (ev.finalizeDraft === null) return same(state)
  return { state: { ...state, s: 'Finalizing', finalize: ev.finalizeDraft, walksAtPress: [] }, effects: [{ type: 'sessionCheck' }, focus('panelHeading', true)] } // S-12
}

function sessionChecked(state: FlowState, ok: boolean): Step {
  if (state.s !== 'Finalizing') return same(state)
  if (ok) return { state, effects: [{ type: 'finalize' }] }
  // S-16: no finalize; `transfer` stays as it was
  return {
    state: { ...state, s: 'Editing', intent: null, notice: { kind: 'signedOut' } },
    effects: [{ type: 'sessionLost' }, focus('mainButton', true)],
  }
}

function finalizeAnswer(state: FlowState, o: FinalizeOutcome): Step {
  if (state.s !== 'Finalizing') return same(state)
  if (o.kind === 'made') { // S-17
    return {
      state: { ...state, s: 'Sending', transfer: { kind: 'made', id: o.id, linkId: o.linkId } },
      effects: [{ type: 'send', reuse: false }, focus('panelHeading', true)],
    }
  }
  const back = { s: 'Editing' as const, intent: null, notice: finalizeNoticeFor(o), walksAtPress: [] as number[] }
  // S-21: with an unknown transfer every answer but a usable 2xx keeps it unknown
  if (state.transfer.kind === 'unknown' || o.kind === 'unknown') {
    return { state: { ...state, ...back, transfer: { kind: 'unknown' } }, effects: [focus('mainButton', true)] }
  }
  return { state: { ...state, ...back }, effects: [focus('mainButton', true)] } // S-18, S-19, S-20: `transfer` stays none, the draft is kept
}

function sendAnswer(state: FlowState, o: SendOutcome): Step {
  if (state.s !== 'Sending') return same(state)
  if (o.kind === 'sent') { // S-23
    return { state: { ...state, s: 'Sent', sent: o.info, unconfirmed: null, notice: null }, effects: [focus('copy')] }
  }
  const unconfirmed = (details?: string, wait = false): Step => ({
    state: { ...state, s: 'Unconfirmed', unknownSend: true, unconfirmed: { details, wait } },
    effects: [focus('tryAgain')],
  })
  if (o.kind === 'unknown') return unconfirmed(o.details) // S-27
  if (state.unknownSend) return unconfirmed(o.details, true) // S-27: the answer's text is added if it has one: after an unknown send every answer but a readable 2xx
  const back = (notice: { kind: Notice; detail?: string }, target: FocusTarget = 'mainButton', fieldError: FlowState['fieldError'] = null): Step => ({
    state: { ...state, s: 'Editing', intent: null, notice, fieldError, errorSeq: fieldError ? state.errorSeq + 1 : state.errorSeq },
    effects: [focus(target, target === 'mainButton')],
  })
  switch (o.kind) { // S-24..S-26: `transfer` stays made, the details are kept
    case 'activeLimit': return back({ kind: 'activeLimit', detail: o.details })
    case 'scheduleWindow': return back({ kind: 'scheduleWindow' }, 'schedule-at', { field: 'schedule-at', schedule: 'outOfWindow' })
    case 'forbidden': return back({ kind: 'scheduleNotAllowed' })
    case 'detailsRefused': return back({ kind: 'detailsRefused' }, 'recipients-textarea')
    case 'notAvailable': return back({ kind: 'notAvailable' })
    case 'tooLarge': return back({ kind: 'tooLarge' })
    case 'filesNotAccepted': return back({ kind: 'filesNotAccepted' })
    case 'rate': return back({ kind: 'rateLimit' })
  }
}
