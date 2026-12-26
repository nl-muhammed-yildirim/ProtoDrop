// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import DocumentPages from './DocumentPages'
import { openPdf } from './pdfDocument'
import type { PdfHandle } from './pdfDocument'

vi.mock('./pdfDocument', () => ({ openPdf: vi.fn() }))

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const URL = 'https://blob.example/documents/x/source.pdf?sig=x'

function render(onRetry = vi.fn()): { host: HTMLElement; cleanup: () => void; onRetry: () => void } {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => { void root.render(createElement(DocumentPages, { url: URL, onRetry })) })
  return { host, cleanup: () => { root.unmount(); host.remove() }, onRetry }
}

async function flush(): Promise<void> {
  for (let i = 0; i < 8; i++) await act(async () => { await Promise.resolve() })
}

function handle(pageCount: number, renderPage = vi.fn<PdfHandle['renderPage']>(() => Promise.resolve())): PdfHandle & { renderPage: typeof renderPage; close: ReturnType<typeof vi.fn> } {
  return { pageCount, renderPage, close: vi.fn() }
}

afterEach(() => { vi.mocked(openPdf).mockReset() })

describe('DocumentPages (T-031-01-02)', () => {
  it('shows the loading status while the PDF opens', async () => {
    vi.mocked(openPdf).mockReturnValue(new Promise(() => undefined))
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelector('[role=status]')!.textContent).toBe('Loading the pages…')
    cleanup()
  })

  it('renders every page in order (AC-A)', async () => {
    const pdf = handle(3)
    vi.mocked(openPdf).mockResolvedValue(pdf)
    const { host, cleanup } = render()
    await flush()
    const canvases = [...host.querySelectorAll('canvas')]
    expect(canvases.map((c) => c.getAttribute('aria-label'))).toEqual(['Page 1 of 3', 'Page 2 of 3', 'Page 3 of 3'])
    expect(pdf.renderPage.mock.calls.map((c) => c[0])).toEqual([1, 2, 3])
    expect(openPdf).toHaveBeenCalledWith(URL)
    cleanup()
  })

  it('open failure shows an alert with Retry (AC-B)', async () => {
    vi.mocked(openPdf).mockRejectedValue(new Error('document fetch 403'))
    const { host, cleanup, onRetry } = render()
    await flush()
    expect(host.querySelector('[role=alert]')!.textContent).toBe("We couldn't load the document.")
    const retry = [...host.querySelectorAll('button')].find((b) => b.textContent === 'Try again')!
    act(() => { retry.click() })
    expect(onRetry).toHaveBeenCalledTimes(1)
    cleanup()
  })

  it('a page render failure shows the alert (AC-B)', async () => {
    const renderPage = vi.fn((n: number) => (n === 2 ? Promise.reject(new Error('bad page')) : Promise.resolve()))
    vi.mocked(openPdf).mockResolvedValue(handle(3, renderPage))
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelector('[role=alert]')).not.toBeNull()
    expect(host.querySelector('canvas')).toBeNull()
    cleanup()
  })

  it('closes the document on unmount', async () => {
    const pdf = handle(1)
    vi.mocked(openPdf).mockResolvedValue(pdf)
    const { cleanup } = render()
    await flush()
    cleanup()
    expect(pdf.close).toHaveBeenCalled()
  })
})
