import { useEffect, useRef, useState } from 'react'
import type { FormEvent } from 'react'

import { useUploadEngine } from '../../core/upload/UploadEngine'
import i18n from '../../core/i18n/init'
import { toastRole } from '../../core/ui/toastRole'

interface Entry { name: string; size: number; file?: File }

/**
 * Boundary shape for drop sources. lib.dom's DataTransfer satisfies it directly
 * (FileList is ArrayLike<File> via its index signature), so the handler passes
 * `dt` with no cast. `entries` is Chromium-only and absent from lib.dom — plain
 * file drops have none; folder drops carry FileSystemEntry objects whose file
 * contents are already flattened into `files`.
 */
interface DropSource {
  files: ArrayLike<File>
  entries?: ArrayLike<unknown>
}

/** Stage every dropped file; empty folders (entries with no files) count as skipped. */
export function collectFiles(source: DropSource): { entries: Entry[]; skipped: number } {
  const staged: Entry[] = []
  for (let i = 0; i < source.files.length; i++) {
    const file = source.files[i]
    staged.push({ name: file.name, size: file.size, file })
  }
  // AC-001-4 signal: folder drop with no files inside → entries present but zero files.
  const skipped = staged.length ? 0 : (source.entries?.length ?? 0)
  return { entries: staged, skipped }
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

export function DropZone({ toast, titleAs: Title = 'h1' }: { toast?: string | null; titleAs?: 'h1' | 'h2' }) {   // US-026-01: the collection page owns the page's single h1, so it renders the title as an h2   // T-008-09: app-level post-delete toast (App state survives the unmount)
  const [dragOver, setDragOver] = useState(false)
  const [localToast, setLocalToast] = useState<Toast>(null)
  const timerRef = useRef<number | null>(null)
  const fileInputRef = useRef<HTMLInputElement>(null)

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
      const result = collectFiles(e.dataTransfer) // DataTransfer is structurally a DropSource (no cast).
      stageFiles(result.entries)
      if (result.skipped > 0) setLocalToast(i18n.t('landing.dropzone.skipToast'))
    }
    window.addEventListener('dragenter', onDragOver)
    window.addEventListener('dragover', onDragOver)
    window.addEventListener('dragleave', onDragLeave)
    window.addEventListener('drop', onDrop)
    return () => {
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
      className={`dz${dragOver ? ' dz-dragover' : ''}`}
      role="button"
      aria-label={i18n.t('landing.dropzone.ariaLabel')}
      onClick={() => fileInputRef.current?.click()}
    >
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
