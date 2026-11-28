import i18n from '../../core/i18n/init'
import { formatBytes } from '../../core/upload/formatBytes'
import { useUploadEngine } from '../../core/upload/UploadEngine'
import type { StagedFile } from '../../core/upload/UploadEngine'

/**
 * The staged-file rows (T-001-03 / T-001-07 / T-001-08 / T-016-04), extracted from StagingList so the landing page and the collection
 * page (US-026-01) render identical rows: icon, truncated name, size, per-row progress + check, row-local failure with Retry, and a
 * remove button that hands focus to the next row (or to the Send button when it was the last one). Remove and Retry read the
 * upload store directly, as StagingList did.
 */
export function StagingRows({ files, overFileIds }: { files: readonly StagedFile[]; overFileIds: ReadonlySet<string> }) {
  const removeFile = useUploadEngine((s) => s.remove)
  const retryFile = useUploadEngine((s) => s.retry)

  return (
    <ul className="sl-list">
      {files.map((f) => (
        <li key={f.id} className={`sl-row${overFileIds.has(f.id) ? ' sl-row-over' : ''}${f.status === 'failed' ? ' sl-row-failed' : ''}${f.status === 'done' ? ' sl-done' : ''}`}>
          <span className="sl-icon" aria-hidden="true">
            {/* generic file icon */}
            <svg width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round">
              <path d="M14 3H6a1 1 0 0 0-1 1v16a1 1 0 0 0 1 1h12a1 1 0 0 0 1-1V9Z" />
              <path d="M14 3v6h5" />
            </svg>
          </span>
          <span className="sl-name" title={f.name}>{f.name}</span>
          <span className="sl-size">{formatBytes(f.size)}</span>
          {(f.status === 'uploading' || f.status === 'done') && (
            <>
              <span className="sl-percent">{Math.round(f.progress * 100)}%</span>
              {/* 3 px bar pinned to the row's bottom edge; aria-hidden — the percent span carries the value. */}
              <div className="sl-progress-track" aria-hidden="true">
                <div className="sl-bar" style={{ width: `${f.progress * 100}%` }} />
              </div>
            </>
          )}
          {f.status === 'done' && <span className="sl-done" aria-hidden="true">✓</span>}
          {/* FR-001-6 (T-001-08): row-local failure — danger text + Retry; the engine resumes from completed blocks. */}
          {/* T-013-04 (FR-013-3): a blob-503 failure after the retry ladder renders the degraded copy instead. */}
          {f.status === 'failed' && (
            <>
              <span className="sl-failed-msg" aria-live="polite">{f.isBlobUnavailable ? i18n.t('landing.dropzone.uploadDegraded') : i18n.t('landing.staging.failedMsg')}</span>
              <button type="button" className="sl-retry" aria-label={i18n.t('landing.staging.retryAria', { name: f.name })} onClick={() => void retryFile(f.id)}>{i18n.t('landing.staging.retryButton')}</button>
            </>
          )}
          <button
            type="button"
            className="sl-remove"
            aria-label={i18n.t('landing.staging.removeFile', { name: f.name })}
            // T-016-04 (D-2): removing the focused button drops focus to <body> — hand it to the next row's remove
            // button, or Send when this was the last one. Markup-level fix; no positive tabindex anywhere.
            onClick={(e) => {
              const rows = Array.from(document.querySelectorAll('.sl-remove'))
              const idx = rows.indexOf(e.currentTarget as HTMLButtonElement)
              const nextTarget = rows[idx + 1] ?? document.querySelector('.sl-send')
              removeFile(f.id)
              requestAnimationFrame(() => (nextTarget as HTMLElement | null)?.focus())
            }}
          >✕</button>
        </li>
      ))}
    </ul>
  )
}

export default StagingRows
