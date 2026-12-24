// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import DocumentTrackingPage from './DocumentTrackingPage'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

function render(): { host: HTMLElement; cleanup: () => void } {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => { void root.render(createElement(DocumentTrackingPage, { linkId: 'abcd2345' })) })
  return { host, cleanup: () => { root.unmount(); host.remove() } }
}

async function flush(): Promise<void> {
  for (let i = 0; i < 5; i++) await act(async () => { await Promise.resolve() })
}

afterEach(() => { vi.unstubAllGlobals() })

describe('DocumentTrackingPage (US-030-01)', () => {
  it('shows the title, the status and the signers in order', async () => {
    const body = { id: 'i', linkId: 'abcd2345', title: 'NDA', status: 'sending', createdAt: 'x', signers: [
      { order: 1, email: 'a@example.com', status: 'pending', signedAt: null },
      { order: 2, email: 'b@example.com', status: 'pending', signedAt: null },
    ] }
    vi.stubGlobal('fetch', async () => new Response(JSON.stringify(body), { status: 200 }))
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelector('h1')!.textContent).toBe('NDA')
    const rows = [...host.querySelectorAll('.cd-tracking-row')].map((r) => r.textContent ?? '')
    expect(rows).toHaveLength(2)
    expect(rows[0]).toContain('a@example.com')
    expect(rows[1]).toContain('b@example.com')
    expect(host.textContent).toContain('Document status: Sending')
    cleanup()
  })

  it('a 404 shows the not-found screen', async () => {
    vi.stubGlobal('fetch', async () => new Response('{}', { status: 404 }))
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelector('.es')).not.toBeNull()
    expect(host.querySelector('.cd-tracking')).toBeNull()
    cleanup()
  })
})
