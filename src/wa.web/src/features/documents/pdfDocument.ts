/**
 * T-031-01-02 (ADR-021, TA-8.4): the ONLY module that imports pdfjs-dist (legacy build, pinned 5.6.205). DocumentPages loads it
 * with import() only, so the pdf.js chunk and its worker reach an active signer and never the landing page.
 * Error messages never carry the URL (it is a SAS, TA-9.4).
 */
import { GlobalWorkerOptions, getDocument } from 'pdfjs-dist/legacy/build/pdf.mjs'
import workerUrl from 'pdfjs-dist/legacy/build/pdf.worker.min.mjs?url'

GlobalWorkerOptions.workerSrc = workerUrl

export interface PdfHandle {
  readonly pageCount: number
  renderPage(pageNumber: number, canvas: HTMLCanvasElement, cssWidth: number): Promise<void>
  close(): void
}

/** Downloads the PDF bytes (blob storage, no credentials) and opens them. Any failure rejects. */
export async function openPdf(url: string): Promise<PdfHandle> {
  const res = await fetch(url)
  if (!res.ok) throw new Error('document fetch ' + res.status)
  const doc = await getDocument({ data: new Uint8Array(await res.arrayBuffer()), isEvalSupported: false }).promise
  return {
    pageCount: doc.numPages,
    async renderPage(pageNumber, canvas, cssWidth) {
      const page = await doc.getPage(pageNumber)
      const base = page.getViewport({ scale: 1 })
      const ratio = Math.min(globalThis.devicePixelRatio || 1, 2)
      const viewport = page.getViewport({ scale: (cssWidth / base.width) * ratio })
      canvas.width = Math.floor(viewport.width)
      canvas.height = Math.floor(viewport.height)
      await page.render({ canvas, viewport }).promise
    },
    close() { void doc.destroy() }
  }
}
