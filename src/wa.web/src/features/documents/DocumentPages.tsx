import { useCallback, useEffect, useRef, useState } from 'react'
import type { ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import './documentViewStrings'
import type { PdfHandle } from './pdfDocument'

type View = { kind: 'loading' } | { kind: 'ready'; pdf: PdfHandle } | { kind: 'failed' }

function PageCanvas({ pdf, n, onFailed }: { pdf: PdfHandle; n: number; onFailed: () => void }): ReactElement {
  const ref = useRef<HTMLCanvasElement>(null)
  useEffect(() => {
    const canvas = ref.current
    if (!canvas) return
    let live = true
    pdf.renderPage(n, canvas, canvas.parentElement?.clientWidth || 600).catch(() => { if (live) onFailed() })
    return () => { live = false }
  }, [pdf, n, onFailed])
  return <canvas ref={ref} className="sg-doc-page" role="img" aria-label={i18n.t('documents.docView.page', { n, total: pdf.pageCount })} />
}

/**
 * T-031-01-02 (FR-031-1, ADR-021): every page of the PDF as one canvas each. pdf.js loads through import('./pdfDocument') only,
 * so it stays out of the landing chunks (TA-8.4). Any failure shows an alert with Retry; onRetry re-reads the signer state for a fresh link.
 */
export default function DocumentPages({ url, onRetry }: { url: string; onRetry: () => void }): ReactElement {
  const [view, setView] = useState<View>({ kind: 'loading' })
  const failed = useCallback(() => setView({ kind: 'failed' }), [])

  useEffect(() => {
    let cancelled = false
    let opened: PdfHandle | null = null
    setView({ kind: 'loading' })
    import('./pdfDocument')
      .then((m) => m.openPdf(url))
      .then((pdf) => {
        if (cancelled) { pdf.close(); return }
        opened = pdf
        setView({ kind: 'ready', pdf })
      })
      .catch(() => { if (!cancelled) setView({ kind: 'failed' }) })
    return () => { cancelled = true; opened?.close() }
  }, [url])

  if (view.kind === 'loading') return <p role="status" className="es-sub">{i18n.t('documents.docView.loading')}</p>
  if (view.kind === 'failed') {
    return (
      <>
        <p role="alert" className="es-sub">{i18n.t('documents.docView.failed')}</p>
        <button type="button" className="btn-secondary es-action" onClick={onRetry}>{i18n.t('documents.docView.retry')}</button>
      </>
    )
  }
  const pages = Array.from({ length: view.pdf.pageCount }, (_, i) => i + 1)
  return (
    <section className="sg-doc" aria-label={i18n.t('documents.docView.label')}>
      {pages.map((n) => <PageCanvas key={n} pdf={view.pdf} n={n} onFailed={failed} />)}
    </section>
  )
}
