// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import SignerPage from './SignerPage'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

const TOKEN = 'a'.repeat(64)

function render(): { host: HTMLElement; cleanup: () => void } {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => { void root.render(createElement(SignerPage, { linkId: 'abcd2345', token: TOKEN })) })
  return { host, cleanup: () => { root.unmount(); host.remove() } }
}

async function flush(): Promise<void> {
  for (let i = 0; i < 5; i++) await act(async () => { await Promise.resolve() })
}

const body = (over: Record<string, unknown>) => ({ state: 'active', linkId: 'abcd2345', title: 'NDA 2026', waitingFor: null, senderName: null, signedAt: null, ...over })
const stub = (b: unknown, status = 200) => vi.stubGlobal('fetch', async () => new Response(JSON.stringify(b), { status }))

afterEach(() => { vi.unstubAllGlobals() })

describe('SignerPage (US-031-04)', () => {
  it('your turn', async () => {
    stub(body({}))
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelector('h1')!.textContent).toBe("It's your turn to sign NDA 2026.")
    expect(host.querySelector('.es-ref')!.textContent).toBe('Ref: abcd2345')
    cleanup()
  })

  it('not your turn shows the earlier signer and the note (AC-031-3)', async () => {
    stub(body({ state: 'waiting', waitingFor: 'first' }))
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelector('h1')!.textContent).toBe("It's not your turn yet — first signs first.")
    expect(host.textContent).toContain("You'll be notified when it's your time.")
    expect(host.querySelector('.es-ref')!.textContent).toBe('Ref: abcd2345')
    cleanup()
  })

  it('already signed shows the date (EC-031-1)', async () => {
    stub(body({ state: 'signed', signedAt: '2026-12-24T09:30:00Z' }))
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelector('h1')!.textContent).toBe("You've already signed NDA 2026.")
    expect(host.textContent).toMatch(/Signed on .*2026/)
    expect(host.querySelector('.es-ref')!.textContent).toBe('Ref: abcd2345')
    cleanup()
  })

  it('declined', async () => {
    stub(body({ state: 'declined' }))
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelector('h1')!.textContent).toBe('This signature was declined.')
    expect(host.querySelector('.es-ref')!.textContent).toBe('Ref: abcd2345')
    cleanup()
  })

  it('voided names the sender (EC-031-5)', async () => {
    stub(body({ state: 'voided', senderName: 'Doc User' }))
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelector('h1')!.textContent).toBe('This document was voided.')
    expect(host.textContent).toContain('Sent by Doc User')
    expect(host.querySelector('.es-ref')!.textContent).toBe('Ref: abcd2345')
    cleanup()
  })

  it('404 shows the link-changed screen', async () => {
    stub({ code: 'NOT_FOUND' }, 404)
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelector('h1')!.textContent).toBe("This signing link isn't valid any more.")
    expect(host.querySelector('.es-ref')!.textContent).toBe('Ref: abcd2345')
    cleanup()
  })

  it('500 then Try again then 200 shows the active screen', async () => {
    let calls = 0
    vi.stubGlobal('fetch', async () => (++calls === 1 ? new Response('{}', { status: 500 }) : new Response(JSON.stringify(body({})), { status: 200 })))
    const { host, cleanup } = render()
    await flush()
    expect(host.querySelector('.es-ref')!.textContent).toBe('Ref: abcd2345')
    const retry = [...host.querySelectorAll('button')].find((b) => b.textContent === 'Try again')!
    await act(async () => { retry.click() })
    await flush()
    expect(host.querySelector('h1')!.textContent).toBe("It's your turn to sign NDA 2026.")
    expect(calls).toBe(2)
    cleanup()
  })
})
