// @vitest-environment jsdom
import { act, createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import App from '../../App'
import en from '../../core/i18n/locales/en.json'
import { useRecipientStore } from './RecipientStore'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

// T-063-04-01 (US-063-04): the seven non-active recipient states. Harness copied from RecipientPage.test.tsx (per-file stubs).
const LINK_ID = 'ab3def5g'
const roots: Array<ReturnType<typeof createRoot>> = []

const gatedBody = (overrides?: Record<string, unknown>) => ({
  from: 'Studio Nova',
  note: null,
  files: [],
  hasDownloadAll: false,
  downloadsLeft: null,
  passwordRequired: true,
  ...overrides,
})

function problem(status: number, code: string, extra?: Record<string, unknown>) {
  return { type: 'about:blank', title: code, status, code, ...extra }
}

function respond(status: number, body: unknown): Response {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/problem+json' } })
}

/** GET → `getResponse`; POST (unlock) → `postResponse` when given. Counts GET calls. */
function stubFetch(getResponse: () => Response, postResponse?: () => Response): { gets: string[] } {
  const gets: string[] = []
  vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit) => {
    if ((init?.method ?? '').toUpperCase() === 'POST' && postResponse) return postResponse()
    gets.push(String(input))
    return getResponse()
  })
  return { gets }
}

async function renderApp(settled: () => boolean): Promise<HTMLDivElement> {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  roots.push(root)
  await act(async () => {
    void root.render(createElement(App))
    for (let i = 0; i < 400 && !settled(); i++) await Promise.resolve()
  })
  return host
}

const status = () => useRecipientStore.getState().status
const isSettled = () => status() !== 'loading'

async function unlockWrong(host: HTMLElement, settled: () => boolean): Promise<void> {
  const input = host.querySelector('#rp-password-input') as HTMLInputElement
  await act(async () => {
    const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!
    setter.call(input, 'nope')
    input.dispatchEvent(new Event('input', { bubbles: true }))
    await Promise.resolve()
  })
  await act(async () => {
    ;(host.querySelector('.rp-password-card') as HTMLFormElement).requestSubmit()
    for (let i = 0; i < 400 && !settled(); i++) await Promise.resolve()
  })
}

describe('RecipientPage states (T-063-04-01)', () => {
  beforeEach(() => {
    window.history.pushState('', '', `/t/${LINK_ID}`)
    window.sessionStorage.clear()
  })
  afterEach(() => {
    for (const r of roots.splice(0)) act(() => r.unmount())
    document.body.innerHTML = ''
    vi.unstubAllGlobals()
  })

  describe('AC-063-4.1: one heading, one explanation, one action', () => {
    type Scenario = { name: string; arrange: () => void; settled: () => boolean; ownsExplanation: boolean }
    const wrongPasswordSettled = () => useRecipientStore.getState().unlockError !== null
    const scenarios: Scenario[] = [
      { name: 'password', arrange: () => stubFetch(() => new Response(JSON.stringify(gatedBody()), { status: 200 })), settled: () => status() === 'active', ownsExplanation: true },
      { name: 'expired', arrange: () => stubFetch(() => respond(410, problem(410, 'TRANSFER_EXPIRED'))), settled: isSettled, ownsExplanation: true },
      { name: 'download limit', arrange: () => stubFetch(() => respond(410, problem(410, 'MAX_DOWNLOADS_REACHED'))), settled: isSettled, ownsExplanation: true },
      { name: 'not found', arrange: () => stubFetch(() => respond(404, problem(404, 'TRANSFER_EXPIRED'))), settled: isSettled, ownsExplanation: true },
      // Rate limited / server error: the explanation line arrives with T-063-04-02 (ErrorScreen); heading + action asserted here.
      { name: 'rate limited', arrange: () => stubFetch(() => respond(429, problem(429, 'RATE_LIMITED'))), settled: isSettled, ownsExplanation: false },
      { name: 'server error', arrange: () => stubFetch(() => respond(500, problem(500, 'INTERNAL'))), settled: isSettled, ownsExplanation: false },
    ]

    it.each(scenarios)('$name', async ({ arrange, settled, ownsExplanation }) => {
      arrange()
      const host = await renderApp(settled)
      expect(host.querySelectorAll('h1')).toHaveLength(1)
      expect(host.querySelectorAll('.btn-primary')).toHaveLength(1)
      if (ownsExplanation) expect(host.querySelectorAll('.rp-sub')).toHaveLength(1)
    })

    it('wrong password', async () => {
      stubFetch(() => new Response(JSON.stringify(gatedBody()), { status: 200 }), () => respond(401, problem(401, 'WRONG_PASSWORD')))
      const host = await renderApp(() => status() === 'active')
      await unlockWrong(host, wrongPasswordSettled)
      expect(host.querySelectorAll('h1')).toHaveLength(1)
      expect(host.querySelectorAll('.btn-primary')).toHaveLength(1)
      expect(host.querySelectorAll('.rp-sub')).toHaveLength(1)
      expect(host.querySelectorAll('.rp-password-error')).toHaveLength(1)
    })
  })

  describe('AC-063-4.2: the reference', () => {
    it('shows the correlation id of a server error and retries without changing the URL', async () => {
      const { gets } = stubFetch(() => respond(500, problem(500, 'INTERNAL', { correlationId: '8f31c02a' })))
      const host = await renderApp(isSettled)
      expect(host.querySelector('.es-ref')?.textContent).toContain('8f31c02a')

      await act(async () => {
        ;(host.querySelector('.es-action') as HTMLButtonElement).click()
        for (let i = 0; i < 20; i++) await Promise.resolve()
      })
      expect(gets).toHaveLength(2)
      expect(window.location.pathname).toBe(`/t/${LINK_ID}`)
    })

    it('shows the correlation id of a rate-limited response', async () => {
      stubFetch(() => respond(429, problem(429, 'RATE_LIMITED', { correlationId: 'aa11bb22' })))
      const host = await renderApp(isSettled)
      expect(host.querySelector('.es-ref')?.textContent).toContain('aa11bb22')
    })

    it('shows the correlation id of a failed unlock', async () => {
      stubFetch(() => new Response(JSON.stringify(gatedBody()), { status: 200 }), () => respond(500, problem(500, 'INTERNAL', { correlationId: 'cc33dd44' })))
      const host = await renderApp(() => status() === 'active')
      await unlockWrong(host, () => status() === 'error')
      expect(host.querySelector('.es-ref')?.textContent).toContain('cc33dd44')
    })

    it('renders no reference when the request never reached the server', async () => {
      vi.stubGlobal('fetch', () => Promise.reject(new TypeError('Failed to fetch')))
      const host = await renderApp(isSettled)
      expect(host.querySelector('.es')).not.toBeNull()
      expect(host.querySelector('.es-ref')).toBeNull()
    })
  })

  describe('AC-063-4.3: unknown and deleted links look the same', () => {
    it('404 and 410 with the same details render identical screens', async () => {
      const details = 'This transfer has expired. Contact the sender for a new link.'
      stubFetch(() => respond(410, problem(410, 'TRANSFER_EXPIRED', { details })))
      const host410 = await renderApp(isSettled)
      const html410 = host410.querySelector('.rp-terminal')!.outerHTML
      expect(host410.querySelector('h1')?.textContent).toBe(en['recipient.terminal.expiredHeading'])

      for (const r of roots.splice(0)) act(() => r.unmount())
      host410.remove()
      stubFetch(() => respond(404, problem(404, 'TRANSFER_EXPIRED', { details })))
      const host404 = await renderApp(isSettled)
      expect(host404.querySelector('.rp-terminal')!.outerHTML).toBe(html410)
    })
  })

  describe('EC-063-4.1: server details win for the explanation', () => {
    it.each([
      ['TRANSFER_EXPIRED', 'recipient.terminal.expiredText', 'recipient.terminal.expiredHeading'],
      ['MAX_DOWNLOADS_REACHED', 'recipient.terminal.limitText', 'recipient.terminal.limitHeading'],
    ] as const)('%s', async (code, textKey, headingKey) => {
      const details = 'Contact alice@example.com for a new link.'
      stubFetch(() => respond(410, problem(410, code, { details })))
      const host = await renderApp(isSettled)
      expect(host.querySelector('.rp-sub')?.textContent).toBe(details)
      expect(host.querySelector('h1')?.textContent).toBe(en[headingKey])

      for (const r of roots.splice(0)) act(() => r.unmount())
      host.remove()
      stubFetch(() => respond(410, problem(410, code)))
      const bare = await renderApp(isSettled)
      expect(bare.querySelector('.rp-sub')?.textContent).toBe(en[textKey])
      expect(bare.querySelector('h1')?.textContent).toBe(en[headingKey])
    })
  })

  describe('EC-063-4.2: wrong password is announced and focus returns to the field', () => {
    it('announces each wrong attempt and focuses the input', async () => {
      stubFetch(() => new Response(JSON.stringify(gatedBody()), { status: 200 }), () => respond(401, problem(401, 'WRONG_PASSWORD')))
      const host = await renderApp(() => status() === 'active')
      ;(host.querySelector('.rp-password-submit') as HTMLButtonElement).focus()

      await unlockWrong(host, () => useRecipientStore.getState().unlockError !== null)

      const alert = host.querySelector('.rp-password-error[role="alert"]')
      expect(alert?.textContent).toBe(en['recipient.gate.wrongPassword'])
      const input = host.querySelector('#rp-password-input') as HTMLInputElement
      expect(document.activeElement).toBe(input)
      expect(input.getAttribute('aria-invalid')).toBe('true')
      expect(input.getAttribute('aria-describedby')).toBe('rp-password-error')

      // Second wrong attempt: the alert is present again (the store clears it first, so it re-mounts and is re-announced).
      await act(async () => {
        ;(host.querySelector('.rp-password-card') as HTMLFormElement).requestSubmit()
        for (let i = 0; i < 400; i++) await Promise.resolve()
      })
      expect(host.querySelector('.rp-password-error[role="alert"]')?.textContent).toBe(en['recipient.gate.wrongPassword'])
    })
  })

  describe('gate copy', () => {
    it('names the sender in the headline and labels the button', async () => {
      stubFetch(() => new Response(JSON.stringify(gatedBody()), { status: 200 }))
      const host = await renderApp(() => status() === 'active')
      expect(host.querySelector('h1')?.textContent).toBe('Studio Nova protected these files')
      expect(host.querySelector('.rp-password-submit')?.textContent).toBe(en['recipient.gate.unlockButton'])
    })

    it('falls back to the anonymous headline without a sender', async () => {
      stubFetch(() => new Response(JSON.stringify(gatedBody({ from: '' })), { status: 200 }))
      const host = await renderApp(() => status() === 'active')
      expect(host.querySelector('h1')?.textContent).toBe(en['recipient.gate.headlineAnonymous'])
    })
  })
})
