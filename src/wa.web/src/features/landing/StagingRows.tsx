import i18n from '../../core/i18n/init'
import { fileBadge } from '../../core/ui/fileBadge'
import { formatBytes } from '../../core/upload/formatBytes'
import { useUploadEngine } from '../../core/upload/UploadEngine'
import type { StagedFile } from '../../core/upload/UploadEngine'

/**
 * The staged-file rows (T-001-03 / T-001-07 / T-001-08 / T-016-04), extracted from StagingList so the landing page and the collection
 * page (US-026-01) render identical rows: type badge, truncated name, size, status text, an 8 px bar while uploading, row-local failure with Retry, and a
 * remove button that hands focus to the next row (or, when it was the last one, to the Send button if enabled, else to Choose files). Remove and Retry read the
 * upload store directly, as StagingList did.
 */
export function StagingRows({ files, overFileIds }: { files: readonly StagedFile[]; overFileIds: ReadonlySet<string> }) {
  const removeFile = useUploadEngine((s) => s.remove)
  const retryFile = useUploadEngine((s) => s.retry)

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
            <button type="button" className="sl-retry" aria-label={i18n.t('landing.staging.retryAria', { name: f.name })} onClick={() => void retryFile(f.id)}>{i18n.t('landing.staging.retryButton')}</button>
          )}
          {/* EC-064-1.3: the engine cannot cancel the file in flight, so Remove is not offered while it uploads. */}
          {f.status !== 'uploading' && (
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
                requestAnimationFrame(() => (nextRow ?? document.querySelector<HTMLElement>('.sl-send:not(:disabled)') ?? document.querySelector<HTMLElement>('.dz-button'))?.focus())
              }}
            >{i18n.t('landing.staging.removeButton')}</button>
          )}
        </li>
      ))}
    </ul>
  )
}

export default StagingRows
