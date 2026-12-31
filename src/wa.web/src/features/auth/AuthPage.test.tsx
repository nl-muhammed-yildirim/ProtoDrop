// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import AuthPage from './AuthPage'
import { RESEND_COOLDOWN_SECONDS } from './resendCooldown'
import i18n from '../../core/i18n/init'
import { getGuestLimits } from '../../core/upload/planLimits'
import type { StoredProfile } from '../../core/auth/session'
import { clearSession } from '../../core/auth/session'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

// Client mount (not renderToStaticMarkup): the form is stateful with POSTs — SSR would capture the pre-submit state.
function renderAuth(onSignedIn?: (p: StoredProfile) => void): { host: HTMLElement; cleanup: () => void } {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => {
    void root.render(
      createElement(AuthPage, { onSignedIn: onSignedIn ?? (() => {}) }),
    )
  })
  return { host, cleanup: () => { root.unmount(); host.remove() } }
}

function stubFetch(responder?: (req: Request) => Response | Promise<Response>): void {
  vi.stubGlobal(
    'fetch',
    async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
      const req = new Request(typeof input === 'string' ? input : String(input), { method: init?.method ?? 'GET' })
      return responder ? await responder(req) : new Response(null, { status: 200 })
    },
  )
}

interface Call { url: string; method: string; body: unknown; credentials?: RequestCredentials }

/** Records url/method/body/credentials of every fetch (stubFetch's Request has no body). */
function captureFetch(responder?: (call: Call, index: number) => Response): Call[] {
  const calls: Call[] = []
  vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
    const call: Call = {
      url: typeof input === 'string' ? input : String(input),
      method: init?.method ?? 'GET',
      body: typeof init?.body === 'string' ? JSON.parse(init.body) : undefined,
      credentials: init?.credentials,
    }
    calls.push(call)
    return responder ? responder(call, calls.length - 1) : new Response(null, { status: 200 })
  })
  return calls
}

async function pressEnter(el: HTMLElement): Promise<void> {
  await act(async () => {
    el.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }))
    await Promise.resolve()
  })
}

async function click(el: Element): Promise<void> {
  await act(async () => {
    el.dispatchEvent(new MouseEvent('click', { bubbles: true }))
    await Promise.resolve()
  })
}

function setNativeValue(el: HTMLInputElement | HTMLTextAreaElement, value: string): void {
  const proto = Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, 'value')
  ;(proto?.set as ((v: string) => void) | undefined)?.call(el, value)
  el.dispatchEvent(new Event('input', { bubbles: true }))
}

beforeEach(() => {
  clearSession()
})

afterEach(() => {
  vi.useRealTimers()
  vi.unstubAllGlobals()
})

describe('AuthPage', () => {
  it('sign-up tab + valid email+password posts to /auth/signup and calls onSignedIn with the returned profile DTO (AC-008-1 client half)', async () => {
    const dto: StoredProfile = { userId: 'u1', email: 'a@b.c', displayName: 'A', theme: 'system', planCode: 'free' }
    let capturedUrl = ''
    stubFetch((req) => {
      capturedUrl = req.url
      return Promise.resolve(
        new Response(JSON.stringify(dto), { status: 200 }),
      )
    })

    const onSignedIn = vi.fn()
    const { host, cleanup } = renderAuth(onSignedIn)

    // Switch to sign-up tab.
    const tabs = Array.from(host.querySelectorAll('.au-tab')) as HTMLButtonElement[]
    act(() => {
      tabs[1]!.dispatchEvent(new MouseEvent('click', { bubbles: true }))
    })
    expect(host.innerHTML).toContain('>Create your account</h1>')

    // Fill email + password.
    const emailInput = host.querySelector('#auth-email') as HTMLInputElement
    const pwInput = host.querySelector('#auth-password') as HTMLInputElement
    setNativeValue(emailInput, 'a@b.c')
    setNativeValue(pwInput, 'password123')

    // Click Continue.
    const continueBtn = Array.from(host.querySelectorAll('.au-continue-btn'))[0] as HTMLButtonElement
    await act(async () => {
      continueBtn.dispatchEvent(new MouseEvent('click', { bubbles: true }))
      await Promise.resolve()
    })

    cleanup()
    expect(capturedUrl).toContain('/auth/signup')
    expect(onSignedIn).toHaveBeenCalledTimes(1)
    expect(onSignedIn).toHaveBeenCalledWith(dto)
  })

  it('sign-in tab posts to /auth/login with the same form and button (EC-008-4)', async () => {
    let capturedUrl = ''
    stubFetch((req) => {
      capturedUrl = req.url
      return Promise.resolve(new Response(null, { status: 200 }))
    })

    const { host, cleanup } = renderAuth()

    // Fill email + password on sign-in tab (default).
    const emailInput = host.querySelector('#auth-email') as HTMLInputElement
    const pwInput = host.querySelector('#auth-password') as HTMLInputElement
    setNativeValue(emailInput, 'a@b.c')
    setNativeValue(pwInput, 'password123')

    // Click Continue.
    const continueBtn = Array.from(host.querySelectorAll('.au-continue-btn'))[0] as HTMLButtonElement
    await act(async () => {
      continueBtn.dispatchEvent(new MouseEvent('click', { bubbles: true }))
      await Promise.resolve()
    })

    cleanup()
    expect(capturedUrl).toContain('/auth/login')
  })

  it('wrong password shows "Wrong password" inline and never "user not found" (exit check 2)', async () => {
    stubFetch(() => {
      return Promise.resolve(
        new Response(
          JSON.stringify({ code: 'WRONG_PASSWORD', details: 'Wrong password' }),
          { status: 401 },
        ),
      )
    })

    const { host, cleanup } = renderAuth()

    const emailInput = host.querySelector('#auth-email') as HTMLInputElement
    const pwInput = host.querySelector('#auth-password') as HTMLInputElement
    setNativeValue(emailInput, 'a@b.c')
    setNativeValue(pwInput, 'wrongpass123')

    const continueBtn = Array.from(host.querySelectorAll('.au-continue-btn'))[0] as HTMLButtonElement
    await act(async () => {
      continueBtn.dispatchEvent(new MouseEvent('click', { bubbles: true }))
      await Promise.resolve()
    })

    const html = host.innerHTML
    expect(html).toContain('Wrong password') // inline from Problem+JSON.
    cleanup()
    // No "user not found" anywhere in the DOM.
    expect(html).not.toMatch(/user not found/i)
  })

  it('password under 8 chars fails inline before any fetch (FR-008-5)', () => {
    let fetchCalled = false
    stubFetch(() => {
      fetchCalled = true
      return Promise.reject(new Error('should not be called'))
    })

    const { host, cleanup } = renderAuth()

    const emailInput = host.querySelector('#auth-email') as HTMLInputElement
    const pwInput = host.querySelector('#auth-password') as HTMLInputElement
    setNativeValue(emailInput, 'a@b.c')
    setNativeValue(pwInput, 'short') // < 8 chars.

    const continueBtn = Array.from(host.querySelectorAll('.au-continue-btn'))[0] as HTMLButtonElement
    act(() => {
      continueBtn.dispatchEvent(new MouseEvent('click', { bubbles: true }))
    })

    expect(host.innerHTML).toContain('Password must be at least 8 characters')
    expect(fetchCalled).toBe(false)
    cleanup()
  })

  it('sign-in link button posts to /auth/magic-link and replaces the form with "Link sent to {email}" (exit check 4)', async () => {
    let capturedUrl = ''
    stubFetch((req) => {
      capturedUrl = req.url
      return Promise.resolve(
        new Response(null, { status: 200 }),
      )
    })

    const { host, cleanup } = renderAuth()

    const emailInput = host.querySelector('#auth-email') as HTMLInputElement
    setNativeValue(emailInput, 'a@b.c')

    // Click "Email me a sign-in link".
    await click(host.querySelector('.au-link-btn')!)

    const html = host.innerHTML
    expect(html).toContain('Link sent to a@b.c') // email in the state.
    // Password input gone from DOM (form removed entirely).
    expect(host.querySelector('#auth-password')).toBeNull()
    // Resend button disabled initially.
    expect(html).toContain('disabled=""')
    expect(capturedUrl).toContain('/auth/magic-link')
    cleanup()
  })

  it('cooldown disables re-send for the cooldown then re-enables (exit check 4)', async () => {
    vi.useFakeTimers()
    stubFetch(() => Promise.resolve(new Response(null, { status: 200 })))

    const { host, cleanup } = renderAuth()

    const emailInput = host.querySelector('#auth-email') as HTMLInputElement
    setNativeValue(emailInput, 'a@b.c')

    await click(host.querySelector('.au-link-btn')!)

    // Advance all but the last second (wrapped in act so React flushes each tick's setState) → still disabled.
    for (let i = 0; i < RESEND_COOLDOWN_SECONDS - 1; i++) {
      act(() => {
        vi.advanceTimersByTime(1000)
      })
    }
    let resendBtn = Array.from(host.querySelectorAll('.au-ghost-btn'))[0] as HTMLButtonElement
    expect(resendBtn.disabled).toBe(true)

    // Advance the last second → enabled, label "Didn't get it? Send another".
    act(() => {
      vi.advanceTimersByTime(1000)
    })
    resendBtn = Array.from(host.querySelectorAll('.au-ghost-btn'))[0] as HTMLButtonElement
    expect(resendBtn.disabled).toBe(false)
    expect(resendBtn.textContent).toContain('Didn\'t get it? Send another')

    cleanup()
  })

  it('forgot-password: email-only step posts to /auth/forgot-password and shows the identical link-sent state (exit check 5)', async () => {
    let capturedUrl = ''
    stubFetch((req) => {
      capturedUrl = req.url
      return Promise.resolve(
        new Response(null, { status: 200 }),
      )
    })

    const { host, cleanup } = renderAuth()

    // Fill email only.
    const emailInput = host.querySelector('#auth-email') as HTMLInputElement
    setNativeValue(emailInput, 'a@b.c')

    // Click "Forgot password?" ghost.
    await click(host.querySelector('.au-forgot-btn')!)

    // Password field hidden now.
    expect(host.querySelector('#auth-password')).toBeNull()

    // "Send link".
    await click(host.querySelector('.au-send-btn')!)

    const html = host.innerHTML
    expect(html).toContain('Link sent to a@b.c') // identical link-sent state.
    expect(capturedUrl).toContain('/auth/forgot-password')
    cleanup()
  })

  it('mount focuses the email input (T-016-03 D-7)', () => {
    const { host, cleanup } = renderAuth()
    expect(document.activeElement).toBe(host.querySelector('#auth-email'))   // route-change focus: primary input on mount.
    cleanup()
  })

  it('form error links both inputs via aria-describedby (T-016-03 EC-016-4)', () => {
    const { host, cleanup } = renderAuth()

    // Trigger a form-level error: short password fails inline before any fetch.
    const emailInput = host.querySelector('#auth-email') as HTMLInputElement
    const pwInput = host.querySelector('#auth-password') as HTMLInputElement
    setNativeValue(emailInput, 'a@b.c')
    setNativeValue(pwInput, 'short')

    const continueBtn = Array.from(host.querySelectorAll('.au-continue-btn'))[0] as HTMLButtonElement
    act(() => {
      continueBtn.dispatchEvent(new MouseEvent('click', { bubbles: true }))
    })

    expect(host.querySelector('#auth-form-error')).not.toBeNull()   // the error region exists.
    expect(emailInput.getAttribute('aria-describedby')).toBe('auth-form-error')
    expect(pwInput.getAttribute('aria-describedby')).toBe('auth-form-error')
    cleanup()
  })
})

describe('AuthPage — T-067-01-01 (US-067-01)', () => {
  const emailOf = (h: HTMLElement) => h.querySelector('#auth-email') as HTMLInputElement
  const pwOf = (h: HTMLElement) => h.querySelector('#auth-password') as HTMLInputElement
  const follows = (a: Element, b: Element) => Boolean(a.compareDocumentPosition(b) & Node.DOCUMENT_POSITION_FOLLOWING)

  it('AC-067-1.1: email and the sign-in link button come first, password sign-in below (both tabs)', () => {
    captureFetch()
    const { host, cleanup } = renderAuth()
    const check = (passwordLabel: string) => {
      const link = host.querySelector('.au-link-btn')!
      const pw = pwOf(host)
      const pwBtn = host.querySelector('.au-continue-btn')!
      expect(follows(emailOf(host), link)).toBe(true)
      expect(follows(link, pw)).toBe(true)
      expect(follows(pw, pwBtn)).toBe(true)
      expect(link.classList.contains('btn')).toBe(true)
      expect(link.textContent).toBe('Email me a sign-in link')
      expect(pwBtn.textContent).toBe(passwordLabel)
    }
    check('Sign in with password')
    act(() => { (host.querySelectorAll('.au-tab')[1] as HTMLElement).dispatchEvent(new MouseEvent('click', { bubbles: true })) })
    check('Create account with password')
    cleanup()
  })

  it('AC-067-1.1: benefits read the grace days from the limits source, not a literal', () => {
    const { host, cleanup } = renderAuth()
    expect(host.textContent).toContain(i18n.t('auth.benefits.resendBody', { count: getGuestLimits().graceDays }))
    cleanup()
  })

  it('AC-067-1.2: the link-sent state names the address and takes focus', async () => {
    captureFetch()
    const { host, cleanup } = renderAuth()
    setNativeValue(emailOf(host), 'a@b.c')
    await click(host.querySelector('.au-link-btn')!)
    const h1 = host.querySelector('h1')!
    expect(h1.textContent).toBe('Link sent to a@b.c')
    expect(document.activeElement).toBe(h1)
    cleanup()
  })

  it('AC-067-1.2: resend is disabled during the cooldown, then re-posts the same link request and restarts the cooldown', async () => {
    vi.useFakeTimers()
    const calls = captureFetch()
    const { host, cleanup } = renderAuth()
    setNativeValue(emailOf(host), 'a@b.c')
    await click(host.querySelector('.au-link-btn')!)
    const resend = () => host.querySelector('.au-ghost-btn') as HTMLButtonElement

    await click(resend()) // disabled: no request
    expect(calls).toHaveLength(1)
    for (let i = 0; i < RESEND_COOLDOWN_SECONDS; i++) act(() => { vi.advanceTimersByTime(1000) })
    expect(resend().disabled).toBe(false)

    await click(resend())
    expect(calls).toHaveLength(2)
    expect(calls[1]!.url).toMatch(/\/auth\/magic-link$/)
    expect(calls[1]!.body).toEqual({ email: 'a@b.c' })
    expect(resend().disabled).toBe(true)
    cleanup()
  })

  it('AC-067-1.2: resend after forgot password re-posts /auth/forgot-password', async () => {
    vi.useFakeTimers()
    const calls = captureFetch()
    const { host, cleanup } = renderAuth()
    setNativeValue(emailOf(host), 'a@b.c')
    await click(host.querySelector('.au-forgot-btn')!)
    await click(host.querySelector('.au-send-btn')!)
    const resend = () => host.querySelector('.au-ghost-btn') as HTMLButtonElement
    for (let i = 0; i < RESEND_COOLDOWN_SECONDS; i++) act(() => { vi.advanceTimersByTime(1000) })
    await click(resend())
    expect(calls).toHaveLength(2)
    expect(calls[1]!.url).toMatch(/\/auth\/forgot-password$/)
    expect(calls[1]!.body).toEqual({ email: 'a@b.c' })
    cleanup()
  })

  it('AC-067-1.2: a failed resend shows the server detail and keeps the button enabled', async () => {
    vi.useFakeTimers()
    captureFetch((_c, i) => i === 0
      ? new Response(null, { status: 202 })
      : new Response(JSON.stringify({ code: 'RATE_LIMITED', details: 'Slow down' }), { status: 429 }))
    const { host, cleanup } = renderAuth()
    setNativeValue(emailOf(host), 'a@b.c')
    await click(host.querySelector('.au-link-btn')!)
    const resend = () => host.querySelector('.au-ghost-btn') as HTMLButtonElement
    for (let i = 0; i < RESEND_COOLDOWN_SECONDS; i++) act(() => { vi.advanceTimersByTime(1000) })
    await click(resend())
    expect(host.querySelector('[role=alert]')!.textContent).toBe('Slow down')
    expect(resend().disabled).toBe(false)
    cleanup()
  })

  it('AC-067-1.3: a sign-in link request looks the same for a known and an unknown address', async () => {
    captureFetch(() => new Response(null, { status: 202 }))
    const sentHtml = async (address: string) => {
      const { host, cleanup } = renderAuth()
      setNativeValue(emailOf(host), address)
      await click(host.querySelector('.au-link-btn')!)
      const html = host.innerHTML
      cleanup()
      return html
    }
    const known = await sentHtml('known@b.c')
    const unknown = await sentHtml('unknown@b.c')
    expect(known.split('known@b.c').join('X')).toBe(unknown.split('unknown@b.c').join('X'))
  })

  it('AC-067-1.3: forgot password and sign-in link end in the same link-sent state', async () => {
    captureFetch(() => new Response(null, { status: 202 }))
    const a = renderAuth()
    setNativeValue(emailOf(a.host), 'a@b.c')
    await click(a.host.querySelector('.au-link-btn')!)
    const linkHtml = a.host.innerHTML
    a.cleanup()
    const b = renderAuth()
    setNativeValue(emailOf(b.host), 'a@b.c')
    await click(b.host.querySelector('.au-forgot-btn')!)
    await click(b.host.querySelector('.au-send-btn')!)
    const forgotHtml = b.host.innerHTML
    b.cleanup()
    expect(forgotHtml).toBe(linkHtml)
  })

  it("AC-067-1.3: a failed password sign-in shows only the server's wording, never whether the account exists", async () => {
    captureFetch(() => new Response(JSON.stringify({ code: 'WRONG_PASSWORD', details: 'Wrong password' }), { status: 401 }))
    const { host, cleanup } = renderAuth()
    setNativeValue(emailOf(host), 'a@b.c')
    setNativeValue(pwOf(host), 'wrongpass123')
    await click(host.querySelector('.au-continue-btn')!)
    expect(host.querySelector('[role=alert]')!.textContent).toBe('Wrong password')
    expect(host.textContent).not.toMatch(/not found|no account|does not exist|doesn't exist/i)
    cleanup()
  })

  it('EC-067-1.2: email and password carry autofill hints and share one form', () => {
    const { host, cleanup } = renderAuth()
    const e = emailOf(host)
    const p = pwOf(host)
    expect(e.getAttribute('autocomplete')).toBe('username')
    expect(e.name).toBe('email')
    expect(e.type).toBe('email')
    expect(p.getAttribute('autocomplete')).toBe('current-password')
    expect(p.name).toBe('password')
    expect(e.form).not.toBeNull()
    expect(e.form).toBe(p.form)
    act(() => { (host.querySelectorAll('.au-tab')[1] as HTMLElement).dispatchEvent(new MouseEvent('click', { bubbles: true })) })
    expect(pwOf(host).getAttribute('autocomplete')).toBe('new-password')
    cleanup()
  })

  it('EC-067-1.3: Enter in the email field requests a sign-in link', async () => {
    const calls = captureFetch()
    const { host, cleanup } = renderAuth()
    setNativeValue(emailOf(host), 'a@b.c')
    await pressEnter(emailOf(host))
    expect(calls).toHaveLength(1)
    expect(calls[0]!.url).toMatch(/\/auth\/magic-link$/)
    cleanup()
  })

  it('EC-067-1.3: Enter in the password field signs in with the password', async () => {
    const calls = captureFetch(() => new Response(JSON.stringify({ userId: 'u' }), { status: 200 }))
    const { host, cleanup } = renderAuth()
    setNativeValue(emailOf(host), 'a@b.c')
    setNativeValue(pwOf(host), 'password123')
    await pressEnter(pwOf(host))
    expect(calls).toHaveLength(1)
    expect(calls[0]!.url).toMatch(/\/auth\/login$/)
    cleanup()

    const up = renderAuth()
    act(() => { (up.host.querySelectorAll('.au-tab')[1] as HTMLElement).dispatchEvent(new MouseEvent('click', { bubbles: true })) })
    setNativeValue(emailOf(up.host), 'a@b.c')
    setNativeValue(pwOf(up.host), 'password123')
    await pressEnter(pwOf(up.host))
    expect(calls).toHaveLength(2)
    expect(calls[1]!.url).toMatch(/\/auth\/signup$/)
    up.cleanup()
  })

  it('EC-067-1.3: Enter in the email field in forgot mode sends the reset link', async () => {
    const calls = captureFetch()
    const { host, cleanup } = renderAuth()
    setNativeValue(emailOf(host), 'a@b.c')
    await click(host.querySelector('.au-forgot-btn')!)
    await pressEnter(emailOf(host))
    expect(calls).toHaveLength(1)
    expect(calls[0]!.url).toMatch(/\/auth\/forgot-password$/)
    cleanup()
  })

  it('EC-067-1.1: forgot password sends the email only and leaves the password rules intact', async () => {
    const calls = captureFetch()
    const a = renderAuth()
    setNativeValue(emailOf(a.host), 'a@b.c')
    await click(a.host.querySelector('.au-forgot-btn')!)
    await click(a.host.querySelector('.au-send-btn')!)
    expect(calls[0]!.body).toEqual({ email: 'a@b.c' })
    expect(calls[0]!.credentials).toBe('include')
    a.cleanup()

    const b = renderAuth()
    act(() => { (b.host.querySelectorAll('.au-tab')[1] as HTMLElement).dispatchEvent(new MouseEvent('click', { bubbles: true })) })
    setNativeValue(emailOf(b.host), 'a@b.c')
    setNativeValue(pwOf(b.host), 'short')
    await click(b.host.querySelector('.au-continue-btn')!)
    expect(calls).toHaveLength(1) // short password: no request.
    expect(b.host.querySelector('[role=alert]')!.textContent).toBe('Password must be at least 8 characters')
    b.cleanup()
  })

  it('EC-067-1.1: switching tabs leaves forgot mode', async () => {
    const { host, cleanup } = renderAuth()
    await click(host.querySelector('.au-forgot-btn')!)
    expect(host.querySelector('#auth-password')).toBeNull()
    act(() => { (host.querySelectorAll('.au-tab')[0] as HTMLElement).dispatchEvent(new MouseEvent('click', { bubbles: true })) })
    expect(host.querySelector('#auth-password')).not.toBeNull()
    expect(host.querySelector('.au-send-btn')).toBeNull()
    cleanup()
  })

  it('instruction 2: auth requests keep their shape', async () => {
    const calls = captureFetch(() => new Response(JSON.stringify({ userId: 'u' }), { status: 200 }))
    const { host, cleanup } = renderAuth()
    setNativeValue(emailOf(host), 'a@b.c')
    setNativeValue(pwOf(host), 'password123')
    await click(host.querySelector('.au-continue-btn')!)
    expect(calls[0]!.body).toEqual({ email: 'a@b.c', password: 'password123' })
    expect(calls[0]!.credentials).toBe('include')
    cleanup()

    const link = renderAuth()
    setNativeValue(emailOf(link.host), 'a@b.c')
    await click(link.host.querySelector('.au-link-btn')!)
    expect(calls[1]!.url).toMatch(/\/auth\/magic-link$/)
    expect(calls[1]!.body).toEqual({ email: 'a@b.c' })
    expect(calls[1]!.credentials).toBeUndefined()
    link.cleanup()
  })
  describe('password sign-in ssoLink (T-038-02 D-44)', () => {
    const profile = { userId: 'u1', email: 'a@b.c', displayName: 'A', theme: 'system', planCode: 'free' }
    const signIn = async (ssoLink: string) => {
      stubFetch(() => Promise.resolve(new Response(JSON.stringify({ ...profile, ssoLink }), { status: 200 })))
      const onSignedIn = vi.fn()
      const r = renderAuth(onSignedIn)
      setNativeValue(r.host.querySelector('#auth-email') as HTMLInputElement, 'a@b.c')
      setNativeValue(r.host.querySelector('#auth-password') as HTMLInputElement, 'password123')
      const btn = r.host.querySelector('.au-continue-btn') as HTMLButtonElement
      await act(async () => {
        btn.dispatchEvent(new MouseEvent('click', { bubbles: true }))
      })
      for (let i = 0; i < 40 && ssoLink !== 'linked' && r.host.querySelector('p.au-error') === null; i++) {
        await act(async () => { await new Promise((res) => setTimeout(res, 50)) }) // lazy notice chunk
      }
      return { ...r, onSignedIn }
    }

    it('conflict: shows the alert, holds onSignedIn until Continue, focuses Continue', async () => {
      const { host, onSignedIn, cleanup } = await signIn('conflict')
      expect(host.querySelector('p.au-error[role="alert"]')).not.toBeNull()
      expect(host.querySelector('section')?.getAttribute('aria-label')).toBe(i18n.t('auth.sso.noticeAria'))
      expect(onSignedIn).not.toHaveBeenCalled()
      const cont = host.querySelector('button') as HTMLButtonElement
      expect(document.activeElement).toBe(cont)
      await click(cont)
      expect(onSignedIn).toHaveBeenCalledTimes(1)
      cleanup()
    })

    it('linked: no alert, signs in at once', async () => {
      const { host, onSignedIn, cleanup } = await signIn('linked')
      expect(host.querySelector('p.au-error[role="alert"]')).toBeNull()
      expect(onSignedIn).toHaveBeenCalledTimes(1)
      cleanup()
    })
  })
})

