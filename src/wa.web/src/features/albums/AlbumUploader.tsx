import { useEffect, useRef, useState } from 'react'
import type { FormEvent, ReactElement, ReactNode } from 'react'

import i18n from '../../core/i18n/init'
import { formatBytes } from '../../core/upload/formatBytes'
import { checkLimits, limitMessage } from '../../core/upload/planLimits'
import type { PlanLimits } from '../../core/upload/planLimits'
import { useUploadEngine } from '../../core/upload/UploadEngine'
import DropZone from '../landing/DropZone'
import StagingRows from '../landing/StagingRows'
import { useFolderDrop } from '../landing/folderDrop'
import { resetPendingContribution } from './contribution'
import type { ContributionOutcome } from './contribution'

/**
 * US-036-01 (F-ALB-003): the upload form of an album, shared by the contributor page and the owner's album page. Built from the
 * same parts as the collection page (CollectPage.tsx). After a successful send the list is empty again and the form stays usable.
 * The upload store is global, so the form empties it on mount and unmount: files staged elsewhere never leak in.
 */
export default function AlbumUploader({ limits, cap, onSend, children }: {
  limits: PlanLimits
  /** The owner's page only (AC-034-4 client pre-check): the album cap and the bytes already in it; the server stays the authority. */
  cap?: { maxSizeBytes: number; usedBytes: number } | null
  onSend: () => Promise<ContributionOutcome>
  /** Extra fields above the drop zone (the contributor's name). */
  children?: ReactNode
}): ReactElement {
  const [sending, setSending] = useState(false)
  const [problem, setProblem] = useState<string | null>(null)
  const [added, setAdded] = useState<number | null>(null)
  const sendRef = useRef<HTMLButtonElement>(null)
  const statusRef = useRef<HTMLParagraphElement>(null)
  const wasSending = useRef(false)
  const files = useUploadEngine((s) => s.files)
  const overall = useUploadEngine((s) => s.overall)
  const reading = useFolderDrop((s) => s.reading > 0) // a dropped folder is still being read: Send waits so its files are not left out

  useEffect(() => {
    useUploadEngine.getState().reset()
    resetPendingContribution()
    return () => { useUploadEngine.getState().reset(); resetPendingContribution() }
  }, [])

  useEffect(() => { // Send is disabled while it runs, which drops its focus to <body>; give it back, or to the success line when nothing is left to send
    if (wasSending.current && !sending && document.activeElement === document.body) {
      if (added !== null) statusRef.current?.focus()
      else sendRef.current?.focus()
    }
    wasSending.current = sending
  }, [sending, added])

  const check = checkLimits(files, limits)
  const message = limitMessage(files, check, limits)
  const overCap = cap != null && cap.usedBytes + overall.totalBytes > cap.maxSizeBytes
  const shown = message ?? (overCap && cap != null ? i18n.t('albums.upload.overCap', { cap: formatBytes(cap.maxSizeBytes) }) : null) // plan message first, like the server

  const send = async (e: FormEvent<HTMLFormElement>): Promise<void> => {
    e.preventDefault()
    if (sending || files.length === 0 || shown !== null || useFolderDrop.getState().reading > 0) return
    setSending(true)
    setProblem(null)
    setAdded(null)
    try {
      const outcome = await onSend()
      if (outcome.kind === 'added') {
        // Every sent row is done; a row added meanwhile is queued and stays.
        const store = useUploadEngine.getState()
        for (const f of store.files) if (f.status === 'done') store.remove(f.id)
        setAdded(outcome.count)
      }
      else if (outcome.kind === 'tooLarge') setProblem(outcome.details ?? i18n.t('albums.upload.failed')) // EC-036-3: the server names the cap
      else if (outcome.kind === 'storageFull') setProblem(outcome.details ?? i18n.t('albums.upload.storageFull'))
      else if (outcome.kind === 'error') setProblem(i18n.t('albums.upload.failed'))
      // closed / linkUpdated / notFound swap the page; invalidName shows at the field; an incomplete upload shows its failed rows with Retry.
    } finally {
      setSending(false)
    }
  }

  return (
    <form className="cp-form" noValidate onSubmit={(e) => void send(e)}>
      <div className="cp-fields">
        {children}
        <div className="cp-field">
          <DropZone titleAs="h2" title={i18n.t('albums.upload.dropTitle')} />
          {files.length > 0 && (
            <>
              <StagingRows files={files} overFileIds={check.overFileIds} />
              <p className="sl-total">{files.length === 1
                ? i18n.t('landing.staging.totalSingle', { total: formatBytes(overall.totalBytes) })
                : i18n.t('landing.staging.totalMany', { count: files.length, total: formatBytes(overall.totalBytes) })}</p>
            </>
          )}
          {shown && <p className="sl-limit-msg" role="alert">{shown}</p>}
        </div>
      </div>
      {problem && <p className="cp-problem" role="alert">{problem}</p>}
      <p ref={statusRef} className="al-added" role="status" tabIndex={-1}>{added !== null && files.length === 0 ? i18n.t('albums.upload.added', { count: added }) : ''}</p>
      <div className="cp-actions">
        {sending && files.length > 0 && (
          <p className="sl-overall" role="status">{i18n.t('landing.staging.uploading', { done: formatBytes(overall.sentBytes), total: formatBytes(overall.totalBytes) })}</p>
        )}
        <button ref={sendRef} type="submit" className="btn-primary sl-send cp-submit" disabled={sending || shown !== null || files.length === 0 || reading}>
          {files.length > 0 ? i18n.t('albums.upload.sendFiles', { count: files.length }) : i18n.t('albums.upload.send')}
        </button>
      </div>
    </form>
  )
}
