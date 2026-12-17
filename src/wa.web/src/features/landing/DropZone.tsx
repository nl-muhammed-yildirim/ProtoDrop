import { useEffect, useId, useRef, useState } from 'react'
import type { FormEvent } from 'react'

import { useUploadEngine } from '../../core/upload/UploadEngine'
import i18n from '../../core/i18n/init'
import { toastRole } from '../../core/ui/toastRole'
import { DayStrip } from '../../core/ui/DayStrip'
import { formatBytesShort } from '../../core/upload/formatBytes'
import type { PlanLimits } from '../../core/upload/planLimits'
import { readFolderDrop, useFolderDrop } from './folderDrop'

export interface Entry { name: string; size: number; file?: File }

/** T-064-05-02: how the landing shows the drop zone. `full` = the first screen; `compact` = "Add more files"; `hidden` = no button, drop and paste still work; `closed` = files cannot change: drop and paste are cancelled with a toast. */
export type DropZoneVariant = 'full' | 'compact' | 'hidden' | 'closed'

/** Folder walks get increasing ids, so the send flow can tell a walk that ran at a press from a new one (S-09). */
let walkSeq = 0

/** The plain-file path: every dropped File, in drop order. */
export function collectFiles(files: ArrayLike<File>): Entry[] {
  return Array.from(files, (file) => ({ name: file.name, size: file.size, file }))
}

/** Boundary shape for clipboard slots; lib.dom's DataTransferItem satisfies it (single unchecked cast at the read below). */
interface ClipboardSlotLike { type?: string; getAsFile?: () => File | null }

/** Pasted image → one entry named `pasted-image.png`; non-image or missing slot → empty. */
export function pastedImages(items: ArrayLike<unknown>): Entry[] {
  const item = items[0] as ClipboardSlotLike // unchecked: well-known DOM shape (DataTransferItem), slot may be undefined
  if (!item || typeof item.type !== 'string' || !item.type.startsWith('image/')) return []
  if (typeof item.getAsFile !== 'function') return []
  const file = item.getAsFile()
  return file ? [{ name: 'pasted-image.png', size: file.size, file }] : []
}

export function stageFiles(entries: Array<Entry>): void {
  if (!entries.length) return
  useUploadEngine.getState().addFiles(entries)
}

type Toast = string | null

/** Window paste event as browsers actually emit it; lib.dom's ClipboardEvent omits the key modifiers. */
interface PasteEventLike { ctrlKey?: boolean; metaKey?: boolean; clipboardData?: DataTransfer | null }

const EMPTY_ITEMS: unknown[] = []

/** A drag that carries files; text and link drags keep the browser default. */
function isFileDrag(e: DragEvent): boolean {
  return e.dataTransfer?.types?.includes('Files') ?? false
}

/** Milliseconds per day: the same arithmetic as the server's ExpiresAtUtc = now.AddDays(RetentionDays). */
const DAY_MS = 86_400_000

/**
 * The drop surface. With `limits` (US-062-01) it renders the landing's first screen: the size limit line, Choose files and a day
 * strip with the calculated close date; without it, the plain sheet of the contributor page (US-068-04): title, Choose files, `note`.
 */
export function DropZone({ toast, titleAs: Title = 'h1', limits, title, note, onAdd, variant = 'full', showStrip = true, onFolderReadStart, onFolderCut }: {
  toast?: string | null   // T-008-09: app-level post-delete toast (App state survives the unmount)
  titleAs?: 'h1' | 'h2'   // US-026-01: the collection page owns the page's single h1
  limits?: PlanLimits
  /** Replaces the landing title. */
  title?: string
  /** Short line under Choose files (Required / Optional); also describes the button. */
  note?: string
  /** T-064-05-02: the landing's own add call (replaces `stageFiles`). Returning false means files cannot change now: nothing was staged, a toast says so. */
  onAdd?: (entries: Entry[], walkId?: number) => boolean
  /** Only with `limits`. */
  variant?: DropZoneVariant
  /** `compact` only: the lead line and the close-date strip. */
  showStrip?: boolean
  onFolderReadStart?: (walkId: number) => void
  /** Called when the page is left while one of this zone's folder reads still runs, before `reading` drops to 0 (S-32). */
  onFolderCut?: () => void
}) {
  const [dragOver, setDragOver] = useState(false)
  const [localToast, setLocalToast] = useState<Toast>(null)
  const timerRef = useRef<number | null>(null)
  const fileInputRef = useRef<HTMLInputElement>(null)
  const leadId = useId()
  const stripId = useId()
  const noteId = useId()
  // The window listeners are set up once; they read the latest props through this ref.
  const live = useRef({ onAdd, variant, onFolderReadStart, onFolderCut })
  live.current = { onAdd, variant, onFolderReadStart, onFolderCut }
  const [opened, setOpened] = useState(() => Date.now()) // stable start so DayStrip's prop-change refresh does not fire on every render

  // The close date is "now + retention": slide the start to the current time at each local day boundary (and when a hidden tab
  // returns), so a page left open overnight still shows the date an upload made now would get (AC-062-1.1).
  useEffect(() => {
    const nextMidnight = new Date(opened)
    nextMidnight.setHours(24, 0, 0, 0)
    const timer = window.setTimeout(() => setOpened(Date.now()), Math.max(0, nextMidnight.getTime() - Date.now()) + 1)
    function onVisible(): void {
      if (document.visibilityState === 'visible' && Date.now() >= nextMidnight.getTime()) setOpened(Date.now())
    }
    document.addEventListener('visibilitychange', onVisible)
    return () => {
      window.clearTimeout(timer)
      document.removeEventListener('visibilitychange', onVisible)
    }
  }, [opened])

  /** Hands entries to the landing's add call, or stages them. false = refused: the toast says why. */
  function addEntries(entries: Entry[], walkId?: number): boolean {
    const { onAdd: add, variant: v } = live.current
    if (v === 'closed' || (add && !add(entries, walkId))) { setLocalToast(i18n.t('landing.flow.cannotAdd')); return false }
    if (!add) stageFiles(entries)
    return true
  }

  useEffect(() => {
    function onPaste(e: Event): void {
      // lib.dom's ClipboardEvent omits modifier keys; every browser puts them on the event object.
      const pe = e as PasteEventLike // unchecked: window paste event, well-known DOM shape (ClipboardEvent + key modifiers)
      if (!pe.ctrlKey && !pe.metaKey) return
      const staged = pastedImages(pe.clipboardData?.items ?? EMPTY_ITEMS)
      if (!staged.length) return
      if (addEntries(staged)) setLocalToast(i18n.t('landing.dropzone.pasteToast')) // a non-image paste must not clear another visible toast
    }
    window.addEventListener('paste', onPaste)
    return () => { window.removeEventListener('paste', onPaste) }
  }, [])

  // FR-001-1: the whole window is the drop surface. Browsers fire drop only when dragover was cancelled, and a file dropped on an
  // uncancelled spot (or on an overlay such as an open menu's backdrop) would navigate away and lose the staged rows.
  useEffect(() => {
    const unmounted = new AbortController() // cancels a running folder walk: its rows would land in a later transfer
    let ownWalks = 0 // folder reads of this zone that still run
    let lastTarget: EventTarget | null = null // a child's dragenter precedes its parent's dragleave: only leaving the last target leaves the window
    function onDragOver(e: DragEvent): void { // dragenter and dragover
      if (!isFileDrag(e)) return
      lastTarget = e.target
      setDragOver(true)
      if (e.defaultPrevented) return // a nested drop target owns this spot
      e.preventDefault()
      if (e.dataTransfer) e.dataTransfer.dropEffect = 'copy'
    }
    function onDragLeave(e: DragEvent): void {
      if (e.target !== lastTarget) return
      lastTarget = null
      setDragOver(false)
    }
    function onDrop(e: DragEvent): void {
      lastTarget = null
      setDragOver(false)
      if (e.defaultPrevented || !isFileDrag(e) || !e.dataTransfer) return
      e.preventDefault()
      if (live.current.variant === 'closed') { setLocalToast(i18n.t('landing.flow.cannotAdd')); return } // the drop is cancelled, so the browser does not open the file
      const walk = readFolderDrop(e.dataTransfer, unmounted.signal) // DataTransfer is structurally a DropSource (no cast).
      if (!walk) { addEntries(collectFiles(e.dataTransfer.files)); return } // no folder: stays synchronous
      const walkId = ++walkSeq
      ownWalks += 1
      useFolderDrop.setState((s) => ({ reading: s.reading + 1 }))
      live.current.onFolderReadStart?.(walkId)
      void walk.then(({ entries, skipped }) => {
        if (unmounted.signal.aborted) return // the page moved on: these rows would land in a later transfer
        ownWalks -= 1
        try {
          addEntries(entries, walkId)
        } finally {
          useFolderDrop.setState((s) => ({ reading: s.reading - 1 })) // a throw from staging must not leave Send disabled
        }
        if (skipped > 0) setLocalToast(i18n.t('landing.dropzone.skipToast'))
      })
    }
    window.addEventListener('dragenter', onDragOver)
    window.addEventListener('dragover', onDragOver)
    window.addEventListener('dragleave', onDragLeave)
    window.addEventListener('drop', onDrop)
    return () => {
      unmounted.abort()
      if (ownWalks > 0) live.current.onFolderCut?.() // S-32 comes before `reading` drops to 0
      useFolderDrop.setState({ reading: 0 })
      window.removeEventListener('dragenter', onDragOver)
      window.removeEventListener('dragover', onDragOver)
      window.removeEventListener('dragleave', onDragLeave)
      window.removeEventListener('drop', onDrop)
    }
  }, [])

  useEffect(() => {
    if (!localToast) return
    timerRef.current = window.setTimeout(() => setLocalToast(null), 5000)
    return () => {
      if (timerRef.current !== null) window.clearTimeout(timerRef.current)
    }
  }, [localToast])

  function browse(e: FormEvent<HTMLInputElement>): void {
    const files = e.currentTarget.files ?? []
    addEntries(Array.from(files).map((file) => ({ name: file.name, size: file.size, file }))) // raw File is not the Entry shape — no `.file` field; Array.from first (FileList has no map).
    e.currentTarget.value = '' // the same file can be chosen again later
  }

  const quiet = limits !== undefined && (variant === 'hidden' || variant === 'closed')
  const compact = limits !== undefined && variant === 'compact'
  if (quiet || compact) {
    // T-064-05-02: the same zone, smaller. It stays mounted because it owns the window drop and paste.
    return (
      <div className={quiet ? 'lf-add lf-add-quiet' : `lf-add${dragOver ? ' dz-dragover' : ''}`}>
        {compact && (
          <>
            <button type="button" className="btn-secondary lf-add-button" onClick={() => fileInputRef.current?.click()}>{i18n.t('landing.flow.addMore')}</button>
            {showStrip && (
              <div className="lf-add-strip">
                <p className="dz-lead">{i18n.t('landing.flow.todayLead')}</p>
                <DayStrip start={new Date(opened)} end={new Date(opened + limits.retentionDays * DAY_MS)} className="dz-days" />
              </div>
            )}
          </>
        )}
        <input
          ref={fileInputRef}
          type="file"
          multiple
          aria-label={i18n.t('landing.dropzone.ariaLabel')}
          tabIndex={-1}
          onChange={browse}
          onClick={(e) => e.stopPropagation()}
        />
        {localToast && <div className="dz-toast" role={toastRole('success')}>{localToast}</div>}
        {toast && <div className="dz-toast" role={toastRole('success')}>{toast}</div>}
      </div>
    )
  }

  return (
    <div
      className={`dz${limits ? ' dz-landing' : ''}${dragOver ? ' dz-dragover' : ''}`}
      role="button"
      aria-label={i18n.t('landing.dropzone.ariaLabel')}
      aria-describedby={limits ? `${leadId} ${stripId}` : note ? noteId : undefined} // children of role=button are presentational: expose the limit and the close date here
      onClick={() => fileInputRef.current?.click()}
    >
      {limits ? (
        <>
          <Title className="dz-title">{i18n.t('landing.dropzone.title')}</Title>
          <div className="dz-row">
            <p id={leadId} className="dz-lead">{i18n.t('landing.dropzone.limitLine', { limit: formatBytesShort(limits.maxTransferSize) })}</p>
            <button
              type="button"
              className="btn-primary dz-button"
              onClick={(e) => { e.stopPropagation(); fileInputRef.current?.click() }}
            >{i18n.t('landing.dropzone.chooseFiles')}</button>
          </div>
          <div id={stripId}>
            <DayStrip start={new Date(opened)} end={new Date(opened + limits.retentionDays * DAY_MS)} className="dz-days" />
          </div>
        </>
      ) : (
        <>
          <Title className="dz-title">{title ?? i18n.t('landing.dropzone.title')}</Title>
          <button
            type="button"
            className="btn-primary dz-button"
            aria-describedby={note ? noteId : undefined}
            onClick={(e) => { e.stopPropagation(); fileInputRef.current?.click() }}
          >{i18n.t('landing.dropzone.chooseFiles')}</button>
          {note && <p id={noteId} className="dz-note">{note}</p>}
        </>
      )}
      <input
        ref={fileInputRef}
        type="file"
        multiple
        aria-label={i18n.t('landing.dropzone.ariaLabel')}
        onChange={browse}
        onClick={(e) => e.stopPropagation()} // programmatic .click() bubbles; stop it from re-entering the zone handler
      />
      {/* T-016-02 (FR-016-3): toast role from the single-source mapping — info/success toasts are polite status regions. */}
      {localToast && (
        <div className="dz-toast" role={toastRole('success')}>
          {localToast}
        </div>
      )}
      {/* T-008-09 (D-5): app-level post-delete toast — sibling line beside the internal paste/skip toast. */}
      {toast && (
        <div className="dz-toast" role={toastRole('success')}>
          {toast}
        </div>
      )}
    </div>
  )
}

export default DropZone
