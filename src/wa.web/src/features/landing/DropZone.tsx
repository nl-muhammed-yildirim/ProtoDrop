import { useEffect, useId, useRef, useState } from 'react'
import type { FormEvent } from 'react'

import { useUploadEngine } from '../../core/upload/UploadEngine'
import i18n from '../../core/i18n/init'
import { toastRole } from '../../core/ui/toastRole'
import { DayStrip } from '../../core/ui/DayStrip'
import { formatBytesShort } from '../../core/upload/formatBytes'
import type { PlanLimits } from '../../core/upload/planLimits'
import { readFolderDrop, useFolderDrop } from './folderDrop'

interface Entry { name: string; size: number; file?: File }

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
 * The landing drop surface. With `limits` (US-062-01) it renders the redesigned first screen: the size limit line, Choose files
 * and a day strip with the calculated close date; without it, the compact markup the collection page uses.
 */
export function DropZone({ toast, titleAs: Title = 'h1', limits }: { toast?: string | null; titleAs?: 'h1' | 'h2'; limits?: PlanLimits }) {   // US-026-01: the collection page owns the page's single h1, so it renders the title as an h2   // T-008-09: app-level post-delete toast (App state survives the unmount)
  const [dragOver, setDragOver] = useState(false)
  const [localToast, setLocalToast] = useState<Toast>(null)
  const timerRef = useRef<number | null>(null)
  const fileInputRef = useRef<HTMLInputElement>(null)
  const leadId = useId()
  const stripId = useId()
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

  useEffect(() => {
    function onPaste(e: Event): void {
      // lib.dom's ClipboardEvent omits modifier keys; every browser puts them on the event object.
      const pe = e as PasteEventLike // unchecked: window paste event, well-known DOM shape (ClipboardEvent + key modifiers)
      if (!pe.ctrlKey && !pe.metaKey) return
      const staged = pastedImages(pe.clipboardData?.items ?? EMPTY_ITEMS)
      stageFiles(staged)
      if (staged.length) setLocalToast(i18n.t('landing.dropzone.pasteToast')) // a non-image paste must not clear another visible toast
    }
    window.addEventListener('paste', onPaste)
    return () => { window.removeEventListener('paste', onPaste) }
  }, [])

  // FR-001-1: the whole window is the drop surface. Browsers fire drop only when dragover was cancelled, and a file dropped on an
  // uncancelled spot (or on an overlay such as an open menu's backdrop) would navigate away and lose the staged rows.
  useEffect(() => {
    const unmounted = new AbortController() // cancels a running folder walk: its rows would land in a later transfer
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
      const walk = readFolderDrop(e.dataTransfer, unmounted.signal) // DataTransfer is structurally a DropSource (no cast).
      if (!walk) { stageFiles(collectFiles(e.dataTransfer.files)); return } // no folder: stays synchronous
      useFolderDrop.setState((s) => ({ reading: s.reading + 1 }))
      void walk.then(({ entries, skipped }) => {
        if (unmounted.signal.aborted) return // the page moved on: these rows would land in a later transfer
        try {
          stageFiles(entries)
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
    stageFiles(Array.from(files).map((file) => ({ name: file.name, size: file.size, file }))) // raw File is not the Entry shape — no `.file` field; Array.from first (FileList has no map).
  }

  return (
    <div
      className={`dz${limits ? ' dz-landing' : ''}${dragOver ? ' dz-dragover' : ''}`}
      role="button"
      aria-label={i18n.t('landing.dropzone.ariaLabel')}
      aria-describedby={limits ? `${leadId} ${stripId}` : undefined} // children of role=button are presentational: expose the limit and the close date here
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
          <div className="dz-icon" aria-hidden="true">
            {/* upload icon: arrow into tray */}
            <svg width="48" height="48" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round">
              <path d="M12 3v12" />
              <path d="m7 8 5-5 5 5" />
              <path d="M4 15h3l1.5 4H9.5L8 15H4Z" />
              <path d="M4 20h16" />
            </svg>
          </div>
          <Title className="dz-title">{i18n.t('landing.dropzone.title')}</Title>
          <p className="dz-secondary">{i18n.t('landing.dropzone.orChooseFiles')}</p>
          <button
            type="button"
            className="btn-primary dz-button"
            onClick={(e) => { e.stopPropagation(); fileInputRef.current?.click() }}
          >{i18n.t('landing.dropzone.chooseFiles')}</button>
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
