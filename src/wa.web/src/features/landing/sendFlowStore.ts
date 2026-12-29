import { useMemo } from 'react'
import { create } from 'zustand'

import { API_BASE } from '../../core/config/apiBase'
import { getTraceParent } from '../../core/traceparent'
import { useUploadEngine } from '../../core/upload/UploadEngine'
import type { StagedFile } from '../../core/upload/UploadEngine'
import { getMaxEmails, setWorkspaceLimits } from '../../core/upload/planLimits'
import { loadSendingWorkspace } from '../org/sendingWorkspace'
import type { SendingWorkspace } from '../org/sendingWorkspace'
import { loadSchedulingPlan, toUtcIso } from '../sender/schedule'
import type { SchedulingInfo } from '../sender/schedule'
import { EMPTY_DETAILS, buildSendBody, postSend, sendKeyFor } from '../sender/sendRequest'
import type { Details, Intent } from '../sender/sendRequest'
import { buildFinalizePayload } from './finalize'
import { postFinalize } from './finalizeRequest'
import { useFolderDrop } from './folderDrop'
import { filesChangeable, detailsLocked, initialFlow, reduce } from './sendFlow'
import type { Effect, FinalizeDraft, FlowEvent, FlowState, FocusTarget } from './sendFlow'
import * as uploadRun from './uploadRun'
import type { FilesState } from './uploadRun'

/**
 * T-064-05-02: the one store of the landing flow. It holds region S (`flow`, from the pure reducer in `sendFlow.ts`), the typed
 * details, the scheduling permission and window, and runs the effects the reducer asks for. Region U lives in `uploadRun.ts`; this
 * store listens to it, to the engine and to the folder reads. Module level, so the flow keeps going while another page is shown
 * and while the list is unmounted (choice 5, L-2). Details are never written to browser storage: they hold a password and other
 * people's addresses.
 */

export interface FocusRequest { target: FocusTarget; soft: boolean; seq: number }

interface SendFlowStore {
  flow: FlowState
  details: Details
  scheduling: SchedulingInfo
  /** Signed-in user id, null for a guest. */
  signedInUserId: string | null
  /** Bumped when the session check finds the session gone: App drops its local copy. */
  sessionLostTick: number
  focusRequest: FocusRequest | null
  lastFiles: FilesState
  /** T-040-04-02: the org workspace of the signed-in user (GET /auth/me), null for a guest, a non-member or a failed read. */
  workspace: SendingWorkspace | null
  /** Bumped when the limits in force change (workspace plan applied or dropped): App re-renders so the list gets fresh limits. */
  limitsTick: number
  setDetails: (patch: Partial<Details>) => void
}

const NO_SCHEDULING: SchedulingInfo = { allowed: null, window: null, failed: false }

export const useSendFlow = create<SendFlowStore>((set, get) => ({
  flow: initialFlow,
  details: EMPTY_DETAILS,
  scheduling: NO_SCHEDULING,
  signedInUserId: null,
  sessionLostTick: 0,
  focusRequest: null,
  lastFiles: 'Empty',
  workspace: null,
  limitsTick: 0,
  setDetails: (patch) => {
    if (detailsLocked(get().flow)) return // locked while Waiting, Finalizing, Sending, Unconfirmed
    set((s) => {
      // The schedule error (too soon, outside the window) belongs to the time that was typed: a new time or mode ends it.
      const changesTime = patch.scheduleLocal !== undefined || patch.sendMode !== undefined
      const stale = changesTime && s.flow.fieldError?.field === 'schedule-at'
      return { details: { ...s.details, ...patch }, ...(stale ? { flow: { ...s.flow, fieldError: null } } : {}) }
    })
  },
}))

const store = () => useSendFlow.getState()

// ---- module state that is not part of the view ----

/** Folder reads that are running: their ids, for the S-09 exception. */
let runningWalks: number[] = []
let sessionSeen = false
let schedulingRead: 'none' | 'running' | 'done' = 'none'
let schedulingEpoch = 0
let workspaceEpoch = 0
/** The workspace whose plan is applied as the limits overlay; null = personal limits. */
let appliedOverlay: SendingWorkspace | null = null

// ---- events and effects ----

function dispatch(event: FlowEvent): void {
  const before = store().flow
  const { state, effects } = reduce(before, event)
  if (state !== before) useSendFlow.setState({ flow: state })
  for (const effect of effects) runEffect(effect)
}

function runEffect(effect: Effect): void {
  switch (effect.type) {
    case 'sessionCheck': void checkSession(); break
    case 'finalize': void runFinalize(); break
    case 'send': void runSend(effect.reuse); break
    case 'retryStopped': uploadRun.retryAllStopped(); break
    case 'uploadAgain': uploadRun.uploadAgain(); break
    case 'reset': resetAll(); break
    case 'sessionLost': useSendFlow.setState((s) => ({ sessionLostTick: s.sessionLostTick + 1 })); break
    case 'focus': useSendFlow.setState((s) => ({ focusRequest: { target: effect.target, soft: effect.soft === true, seq: (s.focusRequest?.seq ?? 0) + 1 } })); break
  }
}

/** The files and details of the flow are gone (S-29..S-31): the draft is forgotten, the typed details are cleared. Scheduling permission stays: it belongs to the session. */
function resetAll(): void {
  runningWalks = []
  uploadRun.resetRun()
  useSendFlow.setState({ details: EMPTY_DETAILS, lastFiles: 'Empty' })
}

/** S-16: a signed-in page reads GET /billing/plan before finalize; only 401 stops. Guests skip the check. */
async function checkSession(): Promise<void> {
  if (store().signedInUserId === null) { dispatch({ type: 'sessionChecked', ok: true }); return }
  let ok = true
  try {
    const res = await fetch(`${API_BASE}/billing/plan`, { credentials: 'include', headers: { traceparent: getTraceParent() } })
    ok = res.status !== 401
  } catch {
    ok = true // any other answer, a lost request included, goes on: the server decides
  }
  dispatch({ type: 'sessionChecked', ok })
}

async function runFinalize(): Promise<void> {
  const memo = store().flow.finalize
  if (memo === null) return
  dispatch({ type: 'finalizeAnswer', outcome: await postFinalize(memo.draftId, memo.body) })
}

async function runSend(reuse: boolean): Promise<void> {
  const { flow, details } = store()
  if (flow.transfer.kind !== 'made') return
  const transferId = flow.transfer.id
  let key: string
  let body: string
  if (reuse && flow.send !== null) {
    ({ key, body } = flow.send) // S-28: the same key and the same body
  } else {
    const intent: Intent = flow.intent ?? 'email'
    const iso = intent === 'email' && details.sendMode === 'schedule' ? toUtcIso(details.scheduleLocal) : null
    body = buildSendBody(details, intent, iso)
    key = sendKeyFor(flow.send, body, transferId)
    dispatch({ type: 'sendStored', send: { key, body, transferId } })
  }
  dispatch({ type: 'sendAnswer', outcome: await postSend(transferId, key, body) })
}

// ---- files state, observed from the engine, the run and the folder reads ----

function finalizeDraft(): FinalizeDraft | null {
  const run = uploadRun.useUploadRun.getState()
  const rows = uploadRun.landingRows()
  if (run.draftId === null || rows.length === 0 || rows.some((r) => r.status !== 'done')) return null
  if (rows.some((r) => run.fileIds[r.id] === undefined)) return null
  const body = JSON.stringify({
    ...buildFinalizePayload(rows.map((f) => ({ stagedId: f.id, name: f.name, sizeBytes: f.size, fileId: run.fileIds[f.id] }))),
    ...(store().details.personal === true ? { personal: true } : {}), // US-040-04
  })
  return { draftId: run.draftId, body }
}

function recomputeFiles(): void {
  const u = uploadRun.currentFilesState()
  if (u === store().lastFiles) return
  useSendFlow.setState({ lastFiles: u })
  const { details, scheduling } = store()
  dispatch({ type: 'filesState', u, now: Date.now(), details, scheduling, finalizeDraft: u === 'Ready' ? finalizeDraft() : null })
}
useUploadEngine.subscribe(recomputeFiles)
uploadRun.useUploadRun.subscribe(recomputeFiles)
useFolderDrop.subscribe(recomputeFiles)

// ---- actions ----

/** A plain function set next to the store: components import these. */
export const sendFlow = {
  /** Either button. */
  press(intent: Intent): void {
    const { details, scheduling } = store()
    const u = uploadRun.currentFilesState()
    dispatch({
      type: 'press', intent,
      ctx: { now: Date.now(), u, details, maxEmails: getMaxEmails(), scheduling, walks: [...runningWalks], finalizeDraft: u === 'Ready' ? finalizeDraft() : null },
    })
    if (scheduling.failed) void sendFlow.ensureScheduling() // a press after a failed read reads again
  },

  /**
   * The landing's own add call (DropZone `onAdd`). false = files cannot change now: nothing is staged and the DropZone shows its toast.
   * The flow hears about it first, so an early Send is turned off before the new rows exist (S-09).
   */
  addFiles(entries: Array<{ name: string; size: number; file?: File }>, walkId?: number): boolean {
    if (walkId !== undefined) runningWalks = runningWalks.filter((w) => w !== walkId)
    if (!filesChangeable(store().flow)) return false
    if (entries.length === 0) return true
    dispatch({ type: 'filesAdded', walkId })
    uploadRun.addLandingFiles(entries)
    return true
  },

  folderReadStarted(walkId: number): void {
    if (!filesChangeable(store().flow)) return
    runningWalks = [...runningWalks, walkId]
    dispatch({ type: 'folderReadStarted', walkId })
  },

  /** The page is left while a folder is read (S-32). Comes before `reading` drops to 0. */
  folderCut(): void {
    runningWalks = []
    dispatch({ type: 'folderCut' })
  },

  removeRow(id: string): void {
    if (!filesChangeable(store().flow)) return
    dispatch({ type: 'rowAction' })
    uploadRun.removeRow(id)
  },

  retryRow(id: string): void {
    if (!filesChangeable(store().flow)) return
    dispatch({ type: 'rowAction' })
    uploadRun.retryRow(id)
  },

  tryAgainFiles(): void {
    if (!filesChangeable(store().flow)) return
    dispatch({ type: 'rowAction' })
    uploadRun.tryAgain()
  },

  uploadAgain(): void { dispatch({ type: 'uploadAgain' }) },
  changeDetails(): void { dispatch({ type: 'changeDetails' }) },
  tryAgain(): void { dispatch({ type: 'tryAgain' }) },
  startNewConfirmed(): void { dispatch({ type: 'startNewConfirmed' }) },
  sendAgain(): void { dispatch({ type: 'sendAgain' }) },
  pathLeftAfterSent(): void { dispatch({ type: 'pathLeftAfterSent' }) },
  leave(): void { dispatch({ type: 'leave' }) },

  /** App tells the store who is signed in (S-14). The first call only records it. */
  setSession(userId: string | null): void {
    uploadRun.setRunSignedIn(userId !== null)
    const first = !sessionSeen
    sessionSeen = true
    if (store().signedInUserId === userId) return
    schedulingEpoch += 1
    schedulingRead = 'none' // the permission belongs to the session: read again
    workspaceEpoch += 1
    useSendFlow.setState({ signedInUserId: userId, scheduling: NO_SCHEDULING, workspace: null, details: { ...store().details, personal: undefined } }) // personal belongs to the session's workspace
    if (userId !== null) void readWorkspace(userId, workspaceEpoch)
    if (!first) dispatch({ type: 'sessionChanged' })
  },

  /** The plan limits were loaded (U-02, U-03): rows without a URL may start now. */
  limitsChanged(): void {
    void uploadRun.ensureMint()
    recomputeFiles()
  },

  /**
   * Scheduling permission and window: read once per session; again after a session change, and after a failed read whenever the form
   * opens or a button is pressed (spec 5.3). A failed read changes neither mode nor time. Never blocks the upload.
   */
  async ensureScheduling(): Promise<void> {
    if (schedulingRead === 'running') return
    if (schedulingRead === 'done' && !store().scheduling.failed) return
    schedulingRead = 'running'
    const epoch = schedulingEpoch
    const plan = await loadSchedulingPlan()
    if (epoch !== schedulingEpoch) return // the session changed meanwhile
    schedulingRead = 'done'
    useSendFlow.setState({ scheduling: plan.failed ? { allowed: null, window: null, failed: true } : { allowed: plan.allowed, window: plan.window, failed: false } })
  },
}

/** T-040-04-02: reads the sending workspace once per session; an answer of an older session is dropped. */
async function readWorkspace(userId: string, epoch: number): Promise<void> {
  const workspace = await loadSendingWorkspace(userId)
  if (epoch !== workspaceEpoch) return
  useSendFlow.setState({ workspace })
}

/**
 * T-040-04-02 (D4): the limits in force follow the attribution. Org plan while a workspace is known and the send is not personal,
 * else the personal plan. A change re-runs the pre-check; the server stays the authority.
 */
useSendFlow.subscribe((s) => {
  const personal = s.workspace !== null && s.details.personal === true
  uploadRun.setRunPersonal(personal)
  const target = s.workspace?.plan && !personal ? s.workspace : null
  if (target === appliedOverlay) return
  appliedOverlay = target
  const plan = target?.plan ?? null
  setWorkspaceLimits(plan === null ? null : { limits: { maxTransferSize: plan.maxTransferSize, maxSingleFile: plan.maxSingleFile, retentionDays: plan.retentionDays }, maxEmails: plan.maxEmails })
  useSendFlow.setState({ limitsTick: s.limitsTick + 1 })
  sendFlow.limitsChanged()
})

// ---- selectors ----

/** The rows the landing added, in engine order. */
export function useLandingRows(): StagedFile[] {
  const files = useUploadEngine((s) => s.files)
  const ids = uploadRun.useUploadRun((s) => s.landingIds)
  return useMemo(() => uploadRun.landingRows(files, ids), [files, ids])
}

/** L-1: a leave warning stands while the landing has a file and S is not Sent, and always in Finalizing, Sending and Unconfirmed. */
export function useLeaveWarning(): boolean {
  const hasRow = uploadRun.useUploadRun((s) => s.landingIds.length > 0)
  const s = useSendFlow((st) => st.flow.s)
  if (s === 'Finalizing' || s === 'Sending' || s === 'Unconfirmed') return true
  return hasRow && s !== 'Sent'
}

/** Tests: a clean module. */
export function resetSendFlowForTests(): void {
  runningWalks = []
  sessionSeen = false
  schedulingRead = 'none'
  schedulingEpoch += 1
  workspaceEpoch += 1
  appliedOverlay = null
  setWorkspaceLimits(null)
  uploadRun.resetRunForTests()
  useSendFlow.setState({ flow: initialFlow, details: EMPTY_DETAILS, scheduling: NO_SCHEDULING, signedInUserId: null, sessionLostTick: 0, focusRequest: null, lastFiles: 'Empty', workspace: null, limitsTick: 0 })
}
