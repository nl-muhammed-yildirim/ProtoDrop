import { describe, expect, it } from 'vitest'

import { EMPTY_DETAILS } from '../sender/sendRequest'
import type { Details, SentInfo } from '../sender/sendRequest'
import type { SchedulingInfo } from '../sender/schedule'
import { initialFlow, reduce, checkPress, detailsLocked, filesChangeable } from './sendFlow'
import type { Effect, FlowEvent, FlowState, Intent, PressCtx } from './sendFlow'
import type { FilesState } from './uploadRun'

const NOW = new Date(2027, 0, 10, 10, 0, 0).getTime()
const WINDOW = { minMinutes: 5, maxDays: 14 }
const SCHED_OK: SchedulingInfo = { allowed: true, window: WINDOW, failed: false }
const SCHED_NONE: SchedulingInfo = { allowed: null, window: null, failed: false }
const DRAFT = { draftId: 'd1', body: '{"files":[]}' }
const SENT: SentInfo = { expiresAt: '2027-01-17T00:00:00Z', recipientCount: 2, scheduledSendAt: null, sentAtMs: NOW }
const MADE = { kind: 'made', id: 't1', linkId: 'l1' } as const

const pad = (n: number): string => String(n).padStart(2, '0')
const local = (ms: number): string => { const d = new Date(ms); return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}` }

function ctx(u: FilesState, over: Partial<PressCtx> = {}, details: Partial<Details> = {}): PressCtx {
  return { now: NOW, u, details: { ...EMPTY_DETAILS, recipientsRaw: 'a@x.com', ...details }, maxEmails: 20, scheduling: SCHED_NONE, walks: [], finalizeDraft: u === 'Ready' ? DRAFT : null, ...over }
}
const press = (s: FlowState, intent: Intent, c: PressCtx) => reduce(s, { type: 'press', intent, ctx: c })
const filesEv = (u: FilesState, over: Partial<Extract<FlowEvent, { type: 'filesState' }>> = {}): FlowEvent => ({
  type: 'filesState', u, now: NOW, details: { ...EMPTY_DETAILS, recipientsRaw: 'a@x.com' }, scheduling: SCHED_NONE, finalizeDraft: u === 'Ready' ? DRAFT : null, ...over,
})
const st = (over: Partial<FlowState>): FlowState => ({ ...initialFlow, ...over })
const types = (effects: Effect[]): string[] => effects.map((e) => e.type)
const waiting = (over: Partial<FlowState> = {}): FlowState => st({ s: 'Waiting', intent: 'email', ...over })
const finalizing = (over: Partial<FlowState> = {}): FlowState => st({ s: 'Finalizing', intent: 'email', finalize: DRAFT, ...over })
const sending = (over: Partial<FlowState> = {}): FlowState => st({ s: 'Sending', intent: 'email', transfer: MADE, finalize: DRAFT, ...over })

describe('T-064-05-02', () => {
  it('S-01 invalid details send nothing', () => {
    const bad = press(initialFlow, 'email', ctx('Ready', {}, { recipientsRaw: 'not-an-address' }))
    expect(bad.state.s).toBe('Editing')
    expect(bad.state.fieldError?.field).toBe('recipients-textarea')
    expect(bad.effects).toEqual([{ type: 'focus', target: 'recipients-textarea', soft: false }])
    expect(types(bad.effects)).not.toContain('finalize')
    // a late schedule needs the permission and the window
    expect(press(initialFlow, 'email', ctx('Ready', {}, { sendMode: 'schedule', scheduleLocal: local(NOW + 3_600_000) })).state.notice?.kind).toBe('planNotChecked')
    expect(press(initialFlow, 'email', ctx('Ready', { scheduling: { allowed: false, window: null, failed: false } }, { sendMode: 'schedule' })).state.notice?.kind).toBe('scheduleNotAllowed')
    expect(press(initialFlow, 'email', ctx('Ready', { scheduling: SCHED_OK }, { sendMode: 'schedule', scheduleLocal: local(NOW + 60_000) })).state.fieldError).toEqual({ field: 'schedule-at', schedule: 'tooSoon' })
    // too many recipients; a bad sender email; a long note
    expect(checkPress('email', ctx('Ready', { maxEmails: 1 }, { recipientsRaw: 'a@x.com, b@x.com' }))?.field).toBe('recipients-textarea')
    expect(checkPress('email', ctx('Ready', {}, { senderEmail: 'nope' }))?.field).toBe('sender-email')
    expect(checkPress('email', ctx('Ready', {}, { note: 'x'.repeat(10_000) }))?.field).toBe('note-textarea')
    // link only does not check recipients or time
    const link = press(initialFlow, 'linkOnly', ctx('Ready', {}, { recipientsRaw: 'garbage', sendMode: 'schedule', scheduleLocal: '' }))
    expect(link.state.s).toBe('Finalizing')
  })

  it('S-02 over the limit sends nothing', () => {
    const r = press(initialFlow, 'email', ctx('OverLimit'))
    expect(r.state.s).toBe('Editing')
    expect(r.effects).toEqual([{ type: 'focus', target: 'limitMessage', soft: false }])
  })

  it('S-03 ready files finalize at once', () => {
    const r = press(initialFlow, 'email', ctx('Ready'))
    expect(r.state).toMatchObject({ s: 'Finalizing', intent: 'email', finalize: DRAFT })
    expect(types(r.effects)).toEqual(['sessionCheck', 'focus'])
    expect(detailsLocked(r.state)).toBe(true)
    expect(press(initialFlow, 'linkOnly', ctx('Ready')).state.copyOnSent).toBe(true)
  })

  it('S-04 early send waits', () => {
    for (const u of ['Starting', 'Uploading', 'Reading'] as const) {
      const r = press(initialFlow, 'email', ctx(u, { walks: [3] }))
      expect(r.state).toMatchObject({ s: 'Waiting', intent: 'email', walksAtPress: [3], copyOnSent: false })
      expect(types(r.effects)).toEqual(['focus'])
    }
  })

  it('S-05 send retries everything that stopped', () => {
    for (const u of ['NeedsYou', 'StartFailed'] as const) {
      const r = press(initialFlow, 'email', ctx(u))
      expect(r.state.s).toBe('Waiting')
      expect(types(r.effects)).toEqual(['retryStopped', 'focus'])
    }
  })

  it('S-06 made transfer is not finalized again', () => {
    const r = press(st({ transfer: MADE }), 'email', ctx('Ready'))
    expect(r.state.s).toBe('Sending')
    expect(r.effects[0]).toEqual({ type: 'send', reuse: false })
    expect(types(r.effects)).not.toContain('finalize')
  })

  it('S-07 undo keeps files and details', () => {
    const r = reduce(waiting(), { type: 'changeDetails' })
    expect(r.state).toMatchObject({ s: 'Editing', intent: null })
    expect(r.effects).toEqual([{ type: 'focus', target: 'detailsHeading', soft: false }])
    expect(reduce(finalizing(), { type: 'changeDetails' }).effects).toEqual([]) // ignored later
  })

  it('S-08 last file removed turns sending off', () => {
    const r = reduce(waiting(), filesEv('Empty'))
    expect(r.state).toMatchObject({ s: 'Editing', intent: null })
    expect(r.effects).toEqual([{ type: 'focus', target: 'chooseFiles', soft: false }])
  })

  it('S-09 adding a file turns sending off', () => {
    const r = reduce(waiting(), { type: 'filesAdded' })
    expect(r.state).toMatchObject({ s: 'Editing', intent: null, notice: { kind: 'filesAdded' } })
    expect(reduce(waiting(), { type: 'folderReadStarted', walkId: 9 }).state.notice?.kind).toBe('filesAdded')
    // a folder read that already ran at the press: those files join and S stays Waiting
    const ran = waiting({ walksAtPress: [4] })
    expect(reduce(ran, { type: 'filesAdded', walkId: 4 }).state.s).toBe('Waiting')
    expect(reduce(ran, { type: 'filesAdded', walkId: 5 }).state.s).toBe('Editing')
  })

  it('S-10 a failed file blocks sending', () => {
    for (const u of ['NeedsYou', 'StartFailed'] as const) {
      const r = reduce(waiting(), filesEv(u))
      expect(r.state.s).toBe('Waiting')
      expect(types(r.effects)).not.toContain('sessionCheck')
    }
  })

  it('S-11 fixed file resumes waiting', () => {
    const r = reduce(waiting(), { type: 'rowAction' })
    expect(r.state.s).toBe('Waiting')
    const ready = reduce(r.state, filesEv('Ready'))
    expect(ready.state.s).toBe('Finalizing') // S-12 follows when this makes U Ready
  })

  it('S-12 ready files send once', () => {
    const r = reduce(waiting(), filesEv('Ready'))
    expect(r.state).toMatchObject({ s: 'Finalizing', finalize: DRAFT })
    expect(types(r.effects)).toEqual(['sessionCheck', 'focus'])
    expect(reduce(r.state, filesEv('Ready')).effects).toEqual([]) // a second Ready event does nothing
  })

  it('S-13 late schedule asks for a time', () => {
    const w = waiting()
    const r = reduce(w, filesEv('Ready', { details: { ...EMPTY_DETAILS, sendMode: 'schedule', scheduleLocal: local(NOW + 60_000) }, scheduling: SCHED_OK }))
    expect(r.state).toMatchObject({ s: 'Editing', intent: null, fieldError: { field: 'schedule-at', schedule: 'tooSoon' } })
    expect(types(r.effects)).not.toContain('sessionCheck')
    // link only has no time to check
    const link = reduce(waiting({ intent: 'linkOnly' }), filesEv('Ready', { details: { ...EMPTY_DETAILS, sendMode: 'schedule', scheduleLocal: '' }, scheduling: SCHED_OK }))
    expect(link.state.s).toBe('Finalizing')
  })

  it('S-14 account change turns sending off', () => {
    const r = reduce(waiting(), { type: 'sessionChanged' })
    expect(r.state).toMatchObject({ s: 'Editing', notice: { kind: 'accountChanged' } })
    for (const s of [finalizing(), sending(), st({ s: 'Unconfirmed' })]) expect(reduce(s, { type: 'sessionChanged' }).state).toBe(s)
  })

  it('S-15 late limit turns sending off', () => {
    const r = reduce(waiting(), filesEv('OverLimit'))
    expect(r.state).toMatchObject({ s: 'Editing', intent: null })
  })

  it('S-16 lost session stops before finalize', () => {
    const r = reduce(finalizing(), { type: 'sessionChecked', ok: false })
    expect(r.state).toMatchObject({ s: 'Editing', notice: { kind: 'signedOut' }, transfer: { kind: 'none' } })
    expect(types(r.effects)).toContain('sessionLost')
    expect(types(r.effects)).not.toContain('finalize')
    expect(reduce(finalizing(), { type: 'sessionChecked', ok: true }).effects).toEqual([{ type: 'finalize' }])
  })

  it('S-17 finalize leads to send', () => {
    const r = reduce(finalizing(), { type: 'finalizeAnswer', outcome: MADE })
    expect(r.state).toMatchObject({ s: 'Sending', transfer: MADE })
    expect(r.effects[0]).toEqual({ type: 'send', reuse: false })
  })

  it('S-18 account limit keeps everything', () => {
    const cases: Array<[Parameters<typeof reduce>[1], string]> = [
      [{ type: 'finalizeAnswer', outcome: { kind: 'activeLimit', details: 'x' } }, 'activeLimit'],
      [{ type: 'finalizeAnswer', outcome: { kind: 'storageLimit' } }, 'storageLimit'],
      [{ type: 'finalizeAnswer', outcome: { kind: 'rate' } }, 'rateLimit'],
    ]
    for (const [ev, kind] of cases) {
      const r = reduce(finalizing({ finalize: DRAFT }), ev)
      expect(r.state).toMatchObject({ s: 'Editing', intent: null, transfer: { kind: 'none' }, finalize: DRAFT, notice: { kind } })
      expect(types(r.effects)).not.toContain('uploadAgain')
    }
  })

  it('S-19 refused files offer upload again', () => {
    const r = reduce(finalizing(), { type: 'finalizeAnswer', outcome: { kind: 'refused', details: 'X' } })
    expect(r.state).toMatchObject({ s: 'Editing', transfer: { kind: 'none' }, notice: { kind: 'filesNotAccepted' } })
  })

  it('S-20 server error keeps the draft', () => {
    const r = reduce(finalizing(), { type: 'finalizeAnswer', outcome: { kind: 'serverError', details: 'Try later.' } })
    expect(r.state).toMatchObject({ s: 'Editing', transfer: { kind: 'none' }, finalize: DRAFT, notice: { kind: 'linkNotMade', detail: 'Try later.' } })
  })

  it('S-21 unknown finalize stays unknown', () => {
    const r = reduce(finalizing(), { type: 'finalizeAnswer', outcome: { kind: 'unknown' } })
    expect(r.state).toMatchObject({ s: 'Editing', transfer: { kind: 'unknown' }, notice: { kind: 'linkNotMade' } })
    expect(filesChangeable(r.state)).toBe(false)
    // with transfer unknown every answer but a usable 2xx stays unknown
    const unknown = finalizing({ transfer: { kind: 'unknown' } })
    for (const outcome of [{ kind: 'serverError', details: 'x' }, { kind: 'rate' }, { kind: 'activeLimit' }, { kind: 'refused' }] as const) {
      expect(reduce(unknown, { type: 'finalizeAnswer', outcome }).state.transfer).toEqual({ kind: 'unknown' })
    }
    expect(reduce(unknown, { type: 'sessionChecked', ok: false }).state.transfer).toEqual({ kind: 'unknown' })
  })

  it('S-22 unknown finalize is replayed', () => {
    const r = press(st({ transfer: { kind: 'unknown' }, finalize: DRAFT }), 'email', ctx('Ready'))
    expect(r.state).toMatchObject({ s: 'Finalizing', finalize: DRAFT, transfer: { kind: 'unknown' } })
    expect(types(r.effects)).toEqual(['sessionCheck', 'focus'])
  })

  it('S-23 sent shows the outcome', () => {
    const r = reduce(sending({ copyOnSent: true }), { type: 'sendAnswer', outcome: { kind: 'sent', info: SENT } })
    expect(r.state).toMatchObject({ s: 'Sent', sent: SENT, copyOnSent: true })
    expect(r.effects).toEqual([{ type: 'focus', target: 'copy', soft: false }])
  })

  it('S-24 refused send keeps the details', () => {
    const active = reduce(sending(), { type: 'sendAnswer', outcome: { kind: 'activeLimit', details: 'You have 2 active transfers (limit 2).' } })
    expect(active.state).toMatchObject({ s: 'Editing', transfer: MADE, notice: { kind: 'activeLimit' } })
    const win = reduce(sending(), { type: 'sendAnswer', outcome: { kind: 'scheduleWindow' } })
    expect(win.state.fieldError).toEqual({ field: 'schedule-at', schedule: 'outOfWindow' })
    expect(win.effects[0]).toMatchObject({ target: 'schedule-at' })
    expect(reduce(sending(), { type: 'sendAnswer', outcome: { kind: 'forbidden' } }).state.notice?.kind).toBe('scheduleNotAllowed')
    const refused = reduce(sending(), { type: 'sendAnswer', outcome: { kind: 'detailsRefused' } })
    expect(refused.state.notice?.kind).toBe('detailsRefused')
    expect(refused.effects[0]).toMatchObject({ target: 'recipients-textarea' })
  })

  it('S-25 unsendable transfer offers upload again', () => {
    for (const [kind, notice] of [['notAvailable', 'notAvailable'], ['tooLarge', 'tooLarge'], ['filesNotAccepted', 'filesNotAccepted']] as const) {
      const r = reduce(sending(), { type: 'sendAnswer', outcome: { kind } })
      expect(r.state).toMatchObject({ s: 'Editing', transfer: MADE, notice: { kind: notice } })
    }
  })

  it('S-26 rate limit keeps everything', () => {
    const r = reduce(sending(), { type: 'sendAnswer', outcome: { kind: 'rate' } })
    expect(r.state).toMatchObject({ s: 'Editing', transfer: MADE, notice: { kind: 'rateLimit' } })
  })

  it('S-27 unknown send stays locked', () => {
    const r = reduce(sending(), { type: 'sendAnswer', outcome: { kind: 'unknown', details: 'Try later.' } })
    expect(r.state).toMatchObject({ s: 'Unconfirmed', unknownSend: true, unconfirmed: { details: 'Try later.', wait: false } })
    expect(detailsLocked(r.state)).toBe(true)
    expect(r.effects).toEqual([{ type: 'focus', target: 'tryAgain', soft: false }])
    // after an unknown send every answer but a readable 2xx stays Unconfirmed
    const again = reduce(r.state, { type: 'tryAgain' }).state
    for (const outcome of [{ kind: 'rate' }, { kind: 'activeLimit' }, { kind: 'tooLarge' }, { kind: 'detailsRefused' }] as const) {
      const out = reduce(again, { type: 'sendAnswer', outcome })
      expect(out.state).toMatchObject({ s: 'Unconfirmed', unconfirmed: { wait: true } })
    }
    expect(reduce(again, { type: 'sendAnswer', outcome: { kind: 'sent', info: SENT } }).state.s).toBe('Sent')
  })

  it('S-27 the text of a 4xx after an unknown send is added to the Unconfirmed text', () => {
    const again = reduce(reduce(sending(), { type: 'sendAnswer', outcome: { kind: 'unknown' } }).state, { type: 'tryAgain' }).state
    const out = reduce(again, { type: 'sendAnswer', outcome: { kind: 'filesNotAccepted', details: 'Already sent.' } })
    expect(out.state).toMatchObject({ s: 'Unconfirmed', unconfirmed: { details: 'Already sent.', wait: true } })
    const none = reduce(again, { type: 'sendAnswer', outcome: { kind: 'rate' } })
    expect(none.state.unconfirmed).toEqual({ details: undefined, wait: true })
  })

  it('S-28 unknown send repeats the same request', () => {
    const u = st({ s: 'Unconfirmed', transfer: MADE, unknownSend: true, unconfirmed: { wait: false } })
    const r = reduce(u, { type: 'tryAgain' })
    expect(r.state.s).toBe('Sending')
    expect(r.effects[0]).toEqual({ type: 'send', reuse: true })
  })

  it('S-29 a new transfer starts empty', () => {
    const sent = st({ s: 'Sent', transfer: MADE, sent: SENT })
    for (const type of ['sendAgain', 'pathLeftAfterSent'] as const) {
      const r = reduce(sent, { type })
      expect(r.state).toEqual(initialFlow)
      expect(types(r.effects)).toContain('reset')
    }
    expect(reduce(st({ s: 'Editing' }), { type: 'sendAgain' }).effects).toEqual([])
  })

  it('S-30 unconfirmed can be left', () => {
    const r = reduce(st({ s: 'Unconfirmed', transfer: MADE, unknownSend: true }), { type: 'startNewConfirmed' })
    expect(r.state).toEqual(initialFlow)
    expect(types(r.effects)).toContain('reset')
  })

  it('S-31 leave clears after the request', () => {
    expect(reduce(waiting(), { type: 'leave' }).state).toEqual(initialFlow)
    expect(reduce(st({ s: 'Unconfirmed', transfer: MADE }), { type: 'leave' }).state).toEqual(initialFlow)
    expect(reduce(st({ s: 'Sent' }), { type: 'leave' }).effects).toEqual([])
    // in Sending the stored intent runs to its end, then the reset follows
    const asked = reduce(sending(), { type: 'leave' })
    expect(asked.state).toMatchObject({ s: 'Sending', leaveRequested: true })
    expect(asked.effects).toEqual([])
    const done = reduce(asked.state, { type: 'sendAnswer', outcome: { kind: 'sent', info: SENT } })
    expect(done.state).toEqual(initialFlow)
    expect(types(done.effects)).toContain('reset')
    // in Finalizing the finalize and the send still run first
    const f = reduce(finalizing(), { type: 'leave' })
    const toSend = reduce(f.state, { type: 'finalizeAnswer', outcome: MADE })
    expect(toSend.state.s).toBe('Sending')
    expect(types(toSend.effects)).toContain('send')
    expect(reduce(toSend.state, { type: 'sendAnswer', outcome: { kind: 'unknown' } }).state).toEqual(initialFlow)
  })

  it('S-32 cut off folder turns sending off', () => {
    const r = reduce(waiting(), { type: 'folderCut' })
    expect(r.state).toMatchObject({ s: 'Editing', intent: null, notice: { kind: 'folderNotAdded' } })
    expect(reduce(finalizing(), { type: 'folderCut' }).effects).toEqual([])
  })

  it('press in Waiting, Finalizing, Sending, Unconfirmed and Sent is ignored', () => {
    for (const s of [waiting(), finalizing(), sending(), st({ s: 'Unconfirmed' }), st({ s: 'Sent' })]) {
      const r = press(s, 'email', ctx('Ready'))
      expect(r.state).toBe(s)
      expect(r.effects).toEqual([])
    }
  })

  it('upload again forgets the transfer, keeps nothing of the old draft and asks the run for a new one', () => {
    const r = reduce(st({ transfer: { kind: 'unknown' }, finalize: DRAFT, notice: { kind: 'linkNotMade' } }), { type: 'uploadAgain' })
    expect(r.state).toMatchObject({ s: 'Editing', transfer: { kind: 'none' }, finalize: null, notice: null })
    expect(types(r.effects)).toEqual(['uploadAgain', 'focus'])
  })
})
