import i18n from '../../core/i18n/init'
import { fileBadge } from '../../core/ui/fileBadge'
import { formatBytes } from '../../core/upload/formatBytes'
import { useUploadEngine } from '../../core/upload/UploadEngine'
import type { StagedFile } from '../../core/upload/UploadEngine'

/** CHORE-retry-keeps-focus: where focus goes when a row's Retry disappears — this row's Remove, the landing panel heading, the next row's Remove, an enabled Send, else Choose files. */
function retryFocusTarget(row: Element | null): HTMLElement | null {
  const live = row?.isConnected ? row : null
  const own = live?.querySelector<HTMLElement>('.sl-remove')
  if (own) return own
  const heading = document.querySelector<HTMLElement>('.lf-panel-heading')
  if (heading) return heading
  for (let next = live?.nextElementSibling ?? null; next; next = next.nextElementSibling) {
    const remove = next.querySelector<HTMLElement>('.sl-remove')
    if (remove) return remove
  }
  return document.querySelector<HTMLElement>('.sl-send:not(:disabled), .ls-send-btn:not(:disabled)') ?? document.querySelector<HTMLElement>('.dz-button')
}

/**
 * The staged-file rows (T-001-03 / T-001-07 / T-001-08 / T-016-04), extracted from StagingList so the landing page and the collection
 * page (US-026-01) render identical rows: type badge, truncated name, size, status text, an 8 px bar while uploading, row-local failure with Retry, and a
 * remove button that hands focus to the next row (or, when it was the last one, to the Send button if enabled, else to Choose files). Retry hands focus the same way (CHORE-retry-keeps-focus). Remove and Retry read the
 * upload store directly, as StagingList did.
 */
export function StagingRows({ files, overFileIds, onRemove, onRetry, removeWhileUploading = false, canRemove }: {
  files: readonly StagedFile[]
  overFileIds: ReadonlySet<string>
  /** T-064-05-02: the landing's own Remove / Retry (they go through the send flow). Without them the rows use the engine, as the contributor page does. */
  onRemove?: (id: string) => void
  onRetry?: (id: string) => void
  /** The landing stops a file in flight (the engine aborts it), so Remove is also offered on the row in flight. */
  removeWhileUploading?: boolean
  /** The landing hides Remove on rows that cannot go while an early Send waits. */
  canRemove?: (row: StagedFile) => boolean
}) {
  const engineRemove = useUploadEngine((s) => s.remove)
  const engineRetry = useUploadEngine((s) => s.retry)
  const removeFile = onRemove ?? engineRemove
  const retryFile = onRetry ?? engineRetry

  return (
    <ul className="sl-list">
      {files.map((f) => (
        <li key={f.id} className={`sl-row${overFileIds.has(f.id) ? ' sl-row-over' : ''}${f.status === 'failed' ? ' sl-row-failed' : ''}${f.status === 'done' ? ' sl-done' : ''}`}>
          <span className="sl-icon" aria-hidden="true">{fileBadge(f.name)}</span>
          <div className="sl-body">
            <span className="sl-name" title={f.name}>{f.name}</span>
            {/* FR-001-6 (T-001-08): row-local failure — danger text + Retry; the engine resumes from completed blocks. */}
            {/* T-013-04 (FR-013-3): a blob-503 failure after the retry ladder renders the degraded copy instead. */}
            {f.status === 'failed' ? (
              <span className="sl-failed-msg" aria-live="polite">{f.isBlobUnavailable ? i18n.t('landing.dropzone.uploadDegraded') : i18n.t('landing.staging.failedMsg')}</span>
            ) : f.status === 'uploading' ? (
              <span className="sl-size">{i18n.t('landing.staging.rowProgress', { done: formatBytes(Math.round(f.size * f.progress)), total: formatBytes(f.size) })}</span>
            ) : f.status === 'done' ? (
              <span className="sl-size sl-size-done">{i18n.t('landing.staging.rowDone', { size: formatBytes(f.size) })}</span>
            ) : (
              <span className="sl-size">{formatBytes(f.size)}</span>
            )}
            {/* 8 px bar only while the row is in flight; aria-hidden — the status line carries the values. */}
            {f.status === 'uploading' && (
              <div className="sl-progress-track" aria-hidden="true">
                <div className="sl-bar" style={{ width: `${f.progress * 100}%` }} />
              </div>
            )}
          </div>
          {f.status === 'failed' && (
            <button type="button" className="sl-retry" aria-label={i18n.t('landing.staging.retryAria', { name: f.name })} onClick={(e) => {
              const retry = e.currentTarget
              const row = retry.closest('li')
              void retryFile(f.id)
              // T-064-05-02 (U-12) + CHORE-retry-keeps-focus: Retry goes away, so on the next frame hand focus to a control that is still there.
              // Only when focus fell to the page: a user who already moved focus keeps it.
              requestAnimationFrame(() => {
                const active = document.activeElement
                if (retry.isConnected || (active !== null && active !== document.body)) return
                retryFocusTarget(row)?.focus()
              })
            }}>{i18n.t('landing.staging.retryButton')}</button>
          )}
          {/* EC-064-1.3: the engine cannot cancel the file in flight, so Remove is not offered while it uploads — except where the caller aborts it (the landing). */}
          {(removeWhileUploading || f.status !== 'uploading') && (canRemove?.(f) ?? true) && (
            <button
              type="button"
              className="sl-remove"
              aria-label={i18n.t('landing.staging.removeFile', { name: f.name })}
              // T-016-04 (D-2): removing the focused button drops focus to <body> — hand it to the next row's remove
              // button, or Send, or Choose files, when this was the last one. Markup-level fix; no positive tabindex anywhere.
              onClick={(e) => {
                const rows = Array.from(document.querySelectorAll<HTMLElement>('.sl-remove'))
                const nextRow: HTMLElement | undefined = rows[rows.indexOf(e.currentTarget) + 1]
                removeFile(f.id)
                // Looked up after the render: a Send that just became disabled cannot take focus.
                requestAnimationFrame(() => (nextRow ?? document.querySelector<HTMLElement>('.sl-send:not(:disabled), .ls-send-btn:not(:disabled)') ?? document.querySelector<HTMLElement>('.lf-panel-heading') ?? document.querySelector<HTMLElement>('.dz-button'))?.focus())
              }}
            >{i18n.t('landing.staging.removeButton')}</button>
          )}
        </li>
      ))}
    </ul>
  )
}

export default StagingRows
