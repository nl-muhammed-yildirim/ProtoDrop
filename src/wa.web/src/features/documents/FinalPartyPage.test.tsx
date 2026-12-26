// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import FinalPartyPage from './FinalPartyPage'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const TOKEN = 'a'.repeat(64)

function render(): { host: HTMLElement; cleanup: () => void } {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => { void root.render(createElement(FinalPartyPage, { linkId: 'abcd2345', token: TOKEN })) })
  return { host, cleanup: () => { root.unmount(); host.remove() } }
}

async function flush(): Promise<void> {
  for (let i = 0; i < 5; i++) await act(async () => { await Promise.resolve() })
}

afterEach(() => { vi.unstubAllGlobals() })

describe('FinalPartyPage (US-033-02)', () => {
  it('shows the heading and an enabled download that makes a fresh link per click (D-40)', async () => {
    const urls: string[] = []
    let n = 0
    vi.stubGlobal('fetch', async (url: string) => {
      urls.push(String(url))
      n += 1
      return new Response(JSON.stringify({ url: `https://blob/final-${n}.pdf` }), { status: 200 })
    })
    const assign = vi.fn()
    vi.stubGlobal('location', { ...window.location, assign })
    const { host, cleanup } = render()
    await flush()

    expect(host.querySelector('h1')!.textContent).toBe('Your signed document')
    const button = host.querySelector('button')!
    expect(button.textContent).toBe('Download final')
    expect(button.disabled).toBe(false)

    await act(async () => { button.click() })
    await flush()

    expect(assign).toHaveBeenCalledTimes(1)
    expect(assign).toHaveBeenCalledWith(expect.stringMatching(/^https:\/\/blob\/final-\d+\.pdf$/))
    expect(urls.length).toBeGreaterThanOrEqual(2)
    expect(urls.every((u) => u.includes('/sign/abcd2345/final/'))).toBe(true)
    cleanup()
  })

  it('a 404 shows a disabled Expired button and the note', async () => {
    const fetchMock = vi.fn(async () => new Response('{}', { status: 404 }))
    vi.stubGlobal('fetch', fetchMock)
    const { host, cleanup } = render()
    await flush()

    const button = host.querySelector('button')!
    expect(button.textContent).toBe('Expired')
    expect(button.disabled).toBe(true)
    expect(host.textContent).toContain('The final document has expired.')
    expect(String((fetchMock.mock.calls[0] as unknown[])[0])).toContain('/sign/abcd2345/final/')
    cleanup()
  })
})
