// @vitest-environment jsdom
import { StrictMode, act, createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { useUploadEngine } from '../../core/upload/UploadEngine'
import { getMaxEmails, resetPlanLimits, setMaxEmails } from '../../core/upload/planLimits'
import { parseRecipients, validateAddress } from './recipients'
import { NOTE_MAX_LENGTH, NOTE_WARN_AT } from './detailLimits'
import { resetFeatureGates, useFeatureGateStore } from '../../core/features/featureGates'
import { toUtcIso } from './schedule'
import { formatDate, formatTime } from '../../core/i18n/format'
import LinkScreen from './LinkScreen'

// US-022-01: ScheduleControl kicks the shared gate read on mount; stubbed so the existing fetch call-count assertions never see GET /features.
vi.mock('../../core/features/featureGates', async (importOriginal) => {
  const actual = await importOriginal<typeof import('../../core/features/featureGates')>()
  return { ...actual, loadFeatureGates: () => Promise.resolve() }
})

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

function renderClient(el: React.ReactElement): HTMLDivElement {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => {
    void root.render(el)
  })
  return host
}

describe('LinkScreen', () => {
  beforeEach(() => {
    vi.useFakeTimers()
  })

  afterEach(() => {
    vi.useRealTimers()
  })

  type SendCall = { url: string; method: string; headers: Record<string, string>; body: string; credentials?: RequestCredentials }

  // Local copy of the StagingList stub-fetch pattern (same harness rules — no cross-file coupling).
  function stubSendFetch(status: number, log?: string[]): SendCall[] {
    const calls: SendCall[] = []
    vi.stubGlobal(
      'fetch',
      async (input: RequestInfo | URL, init?: RequestInit) => {
        log?.push('send')
        calls.push({
          url: String(input),
          method: typeof init?.method === 'string' ? init.method : 'GET',
          credentials: init?.credentials,
          headers: (init?.headers as Record<string, string>) ?? {},
          body: typeof init?.body === 'string' ? init.body : '',
        })
        const problemJson = status < 400
          ? { id: '1', linkId: 'Ab3dEf5g', status: '1', expiresAt: '2026-01-01T00:00:00Z', totalBytes: 0, fileCount: 0, recipients: [] as string[] }
          : { type: 'about:blank', title: 'Not found', status: 404 } // Problem+JSON on the error path
        return new Response(JSON.stringify(problemJson), { status, headers: { 'Content-Type': 'application/problem+json' } })
      },
    )
    return calls
  }

  const setRecipients = (host: HTMLDivElement, value: string): void => {
    const textarea = host.querySelector('.ls-recipients-textarea') as HTMLTextAreaElement
    const nativeSetter = Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value')!.set!
    act(() => {
      nativeSetter.call(textarea, value)
      textarea.dispatchEvent(new Event('input', { bubbles: true }))
    })
  }

  const findButton = (host: HTMLDivElement, text: string): HTMLButtonElement | undefined =>
    Array.from(host.querySelectorAll('button')).find((b) => b.textContent === text)

  // The form offers no link: reach the sent screen through a real send (stubbed 201).
  const reachSent = async (host: HTMLDivElement): Promise<void> => {
    await act(async () => {
      (findButton(host, 'Send transfer') as HTMLButtonElement).click()
    })
  }

  type ExecHost = { execCommand?: unknown }
  const originalExec = (document as unknown as ExecHost).execCommand
  afterEach(() => {
    (document as unknown as ExecHost).execCommand = originalExec
  })

  it('renders "Your link is ready" heading and offers no link before send', () => {
    const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
    expect(host.innerHTML).toContain('Your link is ready')
    expect(host.innerHTML).not.toContain(`${window.location.origin}/t/Ab3dEf5g`)
    expect(host.querySelector('.ls-url')).toBeNull()
    expect(host.querySelector('.ls-copy-btn')).toBeNull()
    expect(host.querySelector('.ls-copy-success')).toBeNull()
    host.remove()
  })

  it('clicking Copy on the sent screen puts the URL on clipboard', async () => {
    const writeText = vi.fn().mockResolvedValue(undefined)
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, writable: true })
    stubSendFetch(201)

    const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
    await reachSent(host)
    const btn = host.querySelector('.ls-copy-btn') as HTMLButtonElement
    expect(btn).not.toBeNull()
    expect(writeText).not.toHaveBeenCalled()

    await act(async () => {
      btn.click()
    })

    expect(writeText).toHaveBeenCalledWith(`${window.location.origin}/t/Ab3dEf5g`)
    host.remove()
  })

  it('shows "Copied ✓" for 2 seconds then reverts to "Copy"', async () => {
    const writeText = vi.fn().mockResolvedValue(undefined)
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, writable: true })
    stubSendFetch(201)

    const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
    await reachSent(host)
    const btn = host.querySelector('.ls-copy-btn') as HTMLButtonElement

    await act(async () => {
      btn.click()
    })

    // After copy: button shows "Copied ✓" and success message is visible.
    expect(btn.textContent).toBe('Copied ✓')
    expect(host.innerHTML).toContain('class="ls-copy-success"')

    // Advance past 2 s: reverts to "Copy".
    act(() => {
      vi.advanceTimersByTime(2000)
    })
    expect(btn.textContent).toBe('Copy')
    expect(host.innerHTML).not.toContain('class="ls-copy-success"')

    host.remove()
  })

  it('the sent URL has no query parameters or tracking fragments', async () => {
    stubSendFetch(201)
    const host = renderClient(createElement(LinkScreen, { linkId: 'Xy9zWv3u', transferId: '1' }))
    await reachSent(host)
    const urlEl = host.querySelector('.ls-url') as HTMLElement
    expect(urlEl).not.toBeNull()
    const text = urlEl.textContent!
    // No query string or fragment.
    expect(text).not.toContain('?')
    expect(text).not.toContain('#')
    // Exact shape: origin + /t/ + linkId.
    expect(text).toBe(`${window.location.origin}/t/Xy9zWv3u`)
    host.remove()
  })

  it('mount focuses the heading (T-016-03 D-7)', () => {
    const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
    expect(document.activeElement).toBe(host.querySelector('.ls-heading'))   // the form's heading is the mount-focus target.
    host.remove()
  })

  it('sender email error links via aria-describedby (T-016-03 EC-016-4)', () => {
    const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
    const emailInput = host.querySelector('#sender-email') as HTMLInputElement

    // No error yet — the helper only.
    expect(emailInput.getAttribute('aria-describedby')).toBe('sender-email-helper')

    const nativeSetter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!
    act(() => {
      nativeSetter.call(emailInput, 'not-an-email')
      emailInput.dispatchEvent(new Event('input', { bubbles: true }))
    })
    act(() => {
      emailInput.dispatchEvent(new FocusEvent('blur'))   // blur triggers validation.
    })

    expect(host.querySelector('#sender-email-error')).not.toBeNull()   // the error region exists.
    expect(emailInput.getAttribute('aria-describedby')).toContain('sender-email-error')
    host.remove()
  })

  it('recipients summary renders with count when invalid addresses present (T-016-03 EC-016-4)', () => {
    const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
    const textarea = host.querySelector('#recipients-textarea') as HTMLTextAreaElement

    // No invalid addresses yet — no summary.
    expect(host.querySelector('#recipients-error-summary')).toBeNull()
    expect(textarea.getAttribute('aria-describedby')).toBe('recipients-helper')

    const nativeSetter = Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value')!.set!
    act(() => {
      nativeSetter.call(textarea, 'bad-address\nok@x.com')
      textarea.dispatchEvent(new Event('input', { bubbles: true }))
    })
    act(() => {
      textarea.dispatchEvent(new FocusEvent('blur'))   // blur triggers validation.
    })

    const summary = host.querySelector('#recipients-error-summary') as HTMLElement
    expect(summary).not.toBeNull()
    expect(summary.getAttribute('role')).toBe('alert')
    expect(summary.textContent!.trim()).toContain('1 recipient address(es) have errors')   // count interpolated (en default).
    expect(textarea.getAttribute('aria-describedby')).toContain('recipients-error-summary')
    host.remove()
  })

  it('links the note-too-long error to the note textarea (T-061-03-01 AC-061-3.2)', () => {
    const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
    const note = host.querySelector('#note-textarea') as HTMLTextAreaElement
    expect(note.getAttribute('aria-describedby')).toBe('note-counter')

    const nativeSetter = Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value')!.set!
    act(() => {
      nativeSetter.call(note, 'x'.repeat(NOTE_MAX_LENGTH + 1))
      note.dispatchEvent(new Event('input', { bubbles: true }))
    })

    expect(host.querySelector('#note-error')).not.toBeNull()
    expect(note.getAttribute('aria-describedby')).toContain('note-error')
    host.remove()
  })

  it('links the recipients cap error to the recipients textarea (T-061-03-01 AC-061-3.2)', () => {
    const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
    const textarea = host.querySelector('#recipients-textarea') as HTMLTextAreaElement

    const nativeSetter = Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value')!.set!
    const many = Array.from({ length: getMaxEmails() + 1 }, (_, i) => `a${i}@x.com`).join(',')
    act(() => {
      nativeSetter.call(textarea, many)
      textarea.dispatchEvent(new Event('input', { bubbles: true }))
    })
    act(() => {
      textarea.dispatchEvent(new FocusEvent('blur'))
    })

    expect(host.querySelector('#recipients-cap-error')).not.toBeNull()
    expect(textarea.getAttribute('aria-describedby')).toContain('recipients-cap-error')
    host.remove()
  })

  it('renders the recipients textarea with helper text', () => {
    const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
    const textarea = host.querySelector('.ls-recipients-textarea') as HTMLTextAreaElement
    expect(textarea).not.toBeNull()
    expect(host.innerHTML).toContain('One address per line, up to 20. Leave empty to share the link yourself.')
    host.remove()
  })

  it('parses comma-separated addresses and ignores trailing spaces', () => {
    const parsed = parseRecipients('a@x.com, b@y.com ')
    expect(parsed).toEqual(['a@x.com', 'b@y.com'])
    expect(validateAddress('a@x.com')).toBe(true)
    expect(validateAddress('b@y.com')).toBe(true)
  })

  it('shows a per-address inline error for invalid addresses while valid ones proceed', () => {
    const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
    const textarea = host.querySelector('.ls-recipients-textarea') as HTMLTextAreaElement

    const nativeSetter = Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value')!.set!
    act(() => {
      nativeSetter.call(textarea, 'bad-address\nok@x.com')
      textarea.dispatchEvent(new Event('input', { bubbles: true }))
    })

    act(() => {
      textarea.dispatchEvent(new FocusEvent('blur'))
    })

    const errors = host.querySelectorAll('.ls-recipients-error')
    expect(errors.length).toBe(1)
    expect(errors[0].textContent).toBe('bad-address')
    host.remove()
  })

  it('shows an inline cap error when more than 20 unique valid addresses are entered', () => {
    const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
    const textarea = host.querySelector('.ls-recipients-textarea') as HTMLTextAreaElement

    const nativeSetter = Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value')!.set!
    act(() => {
      nativeSetter.call(textarea, Array.from({ length: 25 }, (_, i) => `user${i}@x.com`).join('\n'))
      textarea.dispatchEvent(new Event('input', { bubbles: true }))
    })

    act(() => {
      textarea.dispatchEvent(new FocusEvent('blur'))
    })

    const errors = host.querySelectorAll('.ls-recipients-error')
    expect(errors.length).toBe(1)
    expect(errors[0].textContent).toContain('Maximum 20 recipients')
    host.remove()
  })

  // ---- T-002-07: sender name, email, and note fields ----

  it('renders From field pre-filled with senderName prop', () => {
    const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', senderName: 'Ada Lovelace', transferId: '1' }))
    const input = host.querySelector('#from-name') as HTMLInputElement
    expect(input).not.toBeNull()
    expect(input.value).toBe('Ada Lovelace')
    host.remove()
  })

  it('guest with empty name renders empty From field', () => {
    const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
    const input = host.querySelector('#from-name') as HTMLInputElement
    expect(input).not.toBeNull()
    expect(input.value).toBe('')
    host.remove()
  })

  it('note counter shows "N of 500 characters" (AC-064-2.3)', () => {
    const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
    const textarea = host.querySelector('#note-textarea') as HTMLTextAreaElement
    expect(textarea).not.toBeNull()

    const nativeSetter = Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value')!.set!
    act(() => {
      nativeSetter.call(textarea, 'hello world')
      textarea.dispatchEvent(new Event('input', { bubbles: true }))
    })

    const counter = host.querySelector('.ls-char-counter') as HTMLElement
    expect(counter).not.toBeNull()
    expect(counter.textContent).toBe(`11 of ${NOTE_MAX_LENGTH} characters`)
    host.remove()
  })

  it('note counter turns warning at NOTE_WARN_AT chars', () => {
    const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
    const textarea = host.querySelector('#note-textarea') as HTMLTextAreaElement
    expect(textarea).not.toBeNull()

    const nativeSetter = Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value')!.set!
    act(() => {
      nativeSetter.call(textarea, 'a'.repeat(NOTE_WARN_AT))
      textarea.dispatchEvent(new Event('input', { bubbles: true }))
    })

    const counter = host.querySelector('.ls-char-counter') as HTMLElement
    expect(counter).not.toBeNull()
    expect(counter.className).toContain('ls-char-counter--warning')
    host.remove()
  })

  it('invalid sender email shows an inline error on blur', () => {
    const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
    const emailInput = host.querySelector('#sender-email') as HTMLInputElement
    expect(emailInput).not.toBeNull()

    const nativeSetter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!
    act(() => {
      nativeSetter.call(emailInput, 'not-an-email')
      emailInput.dispatchEvent(new Event('input', { bubbles: true }))
    })

    act(() => {
      emailInput.dispatchEvent(new FocusEvent('blur'))
    })

    const error = host.querySelector('.ls-sender-error') as HTMLElement
    expect(error).not.toBeNull()
    expect(error.textContent).toContain('valid email')
    host.remove()
  })

  // ---- T-002-08: Copy link only + confirmation screen (FR-002-6/7, AC-002-3) ----

  describe('Copy link only + confirmation', () => {
    beforeEach(() => { useUploadEngine.getState().reset() })
    afterEach(() => { useUploadEngine.getState().reset() }) // module-level store cleanup for tests 4–5.

    it('renders "Copy link only" ghost button next to Send transfer', () => {
      const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
      const copyOnly = host.querySelector('.ls-copyonly-btn') as HTMLButtonElement
      expect(copyOnly).not.toBeNull()
      expect(copyOnly.textContent).toBe('Get a link without emailing')
      expect(findButton(host, 'Send transfer')).toBeDefined()
      host.remove()
    })

    it('AC-002-3: Copy link only POSTs emails [] with an Idempotency-Key and confirms in place', async () => {
      const log: string[] = []
      const writeText = vi.fn().mockImplementation(() => { log.push('copy'); return Promise.resolve() })
      Object.defineProperty(navigator, 'clipboard', { value: { writeText }, writable: true })
      const calls = stubSendFetch(201, log)

      const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
      const copyOnly = host.querySelector('.ls-copyonly-btn') as HTMLButtonElement

      await act(async () => {
        copyOnly.click()
      })

      expect(log).toEqual(['send', 'copy']) // activate first, copy only after the send succeeded
      expect(calls).toHaveLength(1)
      expect(calls[0].url).toBe('http://localhost:8080/api/v1/transfers/1/send')
      expect(calls[0].method).toBe('POST')
      expect(calls[0].credentials).toBe('include') // session cookie so the send is attributed to the signed-in user
      expect(calls[0].headers['Idempotency-Key']).toBeTruthy()
      const body = JSON.parse(calls[0].body) as { emails: string[] }
      expect(body.emails).toEqual([])

      expect(writeText).toHaveBeenCalledWith(`${window.location.origin}/t/Ab3dEf5g`)
      expect(host.querySelector('.ls-url')).not.toBeNull()
      expect((host.querySelector('.ls-copy-btn') as HTMLButtonElement).textContent).toBe('Copied ✓')
      // Form phase gone — recipients textarea (and the whole form) swapped out.
      expect(host.querySelector('#recipients-textarea')).toBeNull()
      host.remove()
    })

    it('whitespace-only recipients field sends emails [] via the same link-only path', async () => {
      const writeText = vi.fn().mockResolvedValue(undefined)
      Object.defineProperty(navigator, 'clipboard', { value: { writeText }, writable: true })
      const calls = stubSendFetch(201)

      const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
      setRecipients(host, '  \n\t ')
      const copyOnly = host.querySelector('.ls-copyonly-btn') as HTMLButtonElement

      await act(async () => {
        copyOnly.click()
      })

      const body = JSON.parse(calls[0].body) as { emails: string[] }
      expect(body.emails).toEqual([])
      expect(host.querySelectorAll('.ls-recipients-error').length).toBe(0)
      expect(host.querySelector('.ls-url')).not.toBeNull()
      host.remove()
    })

    it('Send transfer posts the parsed emails and lands on the same confirmation', async () => {
      const writeText = vi.fn().mockResolvedValue(undefined)
      Object.defineProperty(navigator, 'clipboard', { value: { writeText }, writable: true })
      const calls = stubSendFetch(201)

      const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
      setRecipients(host, 'a@x.com')
      const sendBtn = findButton(host, 'Send transfer') as HTMLButtonElement

      await act(async () => {
        sendBtn.click()
      })

      const body = JSON.parse(calls[0].body) as { emails: string[] }
      expect(body.emails).toEqual(['a@x.com'])
      expect(host.querySelector('.ls-url')).not.toBeNull()

      // The confirmation's link-row Copy works.
      const copyBtn = host.querySelector('.ls-copy-btn') as HTMLButtonElement
      await act(async () => {
        copyBtn.click()
      })
      expect(writeText).toHaveBeenCalledWith(`${window.location.origin}/t/Ab3dEf5g`)

      expect(findButton(host, 'Send again')).toBeDefined()
      host.remove()
    })

    it('"Send again" calls onSendAgain with the staged files as {name, size}', async () => {
      const writeText = vi.fn().mockResolvedValue(undefined)
      Object.defineProperty(navigator, 'clipboard', { value: { writeText }, writable: true })
      stubSendFetch(201)

      // Seed via the store's exported API (same as StagingList tests' stage() helper).
      useUploadEngine.getState().addFiles([{ name: 'a.txt', size: 10 }, { name: 'b.png', size: 5 }])
      const onSendAgain = vi.fn()

      const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1', onSendAgain }))
      const copyOnly = host.querySelector('.ls-copyonly-btn') as HTMLButtonElement
      await act(async () => {
        copyOnly.click()
      })

      const sendAgain = findButton(host, 'Send again') as HTMLButtonElement
      await act(async () => {
        sendAgain.click()
      })

      expect(onSendAgain).toHaveBeenCalledTimes(1)
      expect(onSendAgain).toHaveBeenCalledWith([{ name: 'a.txt', size: 10 }, { name: 'b.png', size: 5 }])
      host.remove()
    })

    it('a failed send keeps the form and shows an inline error, no confirmation', async () => {
      const writeText = vi.fn().mockResolvedValue(undefined)
      Object.defineProperty(navigator, 'clipboard', { value: { writeText }, writable: true })
      stubSendFetch(404)

      const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
      const copyOnly = host.querySelector('.ls-copyonly-btn') as HTMLButtonElement
      await act(async () => {
        copyOnly.click()
      })

      expect(host.innerHTML).toContain('Your link is ready') // form still visible
      const error = host.querySelector('.ls-send-error') as HTMLElement
      expect(error).not.toBeNull()
      expect(error.getAttribute('role')).toBe('alert')
      expect(host.querySelector('.ls-url')).toBeNull()
      expect(writeText).not.toHaveBeenCalled() // a failed send copies nothing
      host.remove()
    })

    it('a fetch() rejection (network down) keeps the form and shows an inline error, no confirmation', async () => {
      const writeText = vi.fn().mockResolvedValue(undefined)
      Object.defineProperty(navigator, 'clipboard', { value: { writeText }, writable: true })
      vi.stubGlobal('fetch', () => Promise.reject(new TypeError('Failed to fetch')))

      const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
      const copyOnly = host.querySelector('.ls-copyonly-btn') as HTMLButtonElement
      await act(async () => {
        copyOnly.click()
      })

      expect(host.innerHTML).toContain('Your link is ready') // form still visible
      const error = host.querySelector('.ls-send-error[role="alert"]') as HTMLElement
      expect(error).not.toBeNull()
      expect(host.querySelector('.ls-url')).toBeNull()
      expect(writeText).not.toHaveBeenCalled()
      host.remove()
    })

    it('clipboard refused after the send (write rejects, execCommand false): sent screen shows, Copy focused, no "Copied"', async () => {
      const writeText = vi.fn().mockRejectedValue(new Error('NotAllowedError'))
      Object.defineProperty(navigator, 'clipboard', { value: { writeText }, writable: true })
      ;(document as unknown as ExecHost).execCommand = vi.fn(() => false)
      stubSendFetch(201)

      const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
      await act(async () => {
        (host.querySelector('.ls-copyonly-btn') as HTMLButtonElement).click()
      })

      expect(host.querySelector('.ls-url')).not.toBeNull()
      expect(host.querySelector('.ls-copy-success')).toBeNull()
      const copyBtn = host.querySelector('.ls-copy-btn') as HTMLButtonElement
      expect(copyBtn.textContent).toBe('Copy')
      expect(document.activeElement).toBe(copyBtn)
      expect(Array.from(document.body.querySelectorAll('textarea')).every((t) => host.contains(t))).toBe(true) // no temporary textarea left
      host.remove()
    })

    it('EC-064-3.1: clipboard write rejected but execCommand succeeds: "Copied ✓" and Copy focused', async () => {
      const writeText = vi.fn().mockRejectedValue(new Error('NotAllowedError'))
      Object.defineProperty(navigator, 'clipboard', { value: { writeText }, writable: true })
      ;(document as unknown as ExecHost).execCommand = vi.fn(() => true)
      stubSendFetch(201)

      const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
      await act(async () => {
        (host.querySelector('.ls-copyonly-btn') as HTMLButtonElement).click()
      })

      const copyBtn = host.querySelector('.ls-copy-btn') as HTMLButtonElement
      expect(copyBtn.textContent).toBe('Copied ✓')
      expect(host.querySelector('.ls-copy-success')).not.toBeNull()
      expect(document.activeElement).toBe(copyBtn)
      host.remove()
    })

    it('clipboard fallback that moves focus: Copy ends up focused', async () => {
      Object.defineProperty(navigator, 'clipboard', { value: { writeText: vi.fn().mockRejectedValue(new Error('NotAllowedError')) }, writable: true })
      ;(document as unknown as ExecHost).execCommand = vi.fn(() => {
        const temp = Array.from(document.body.querySelectorAll('textarea')).pop() as HTMLTextAreaElement
        temp.focus() // the temporary textarea takes focus, then copyText removes it
        return true
      })
      stubSendFetch(201)

      const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
      await reachSent(host)
      const copyBtn = host.querySelector('.ls-copy-btn') as HTMLButtonElement
      await act(async () => {
        copyBtn.click()
      })

      expect(copyBtn.textContent).toBe('Copied ✓')
      expect(document.activeElement).toBe(copyBtn)
      host.remove()
    })

    it('focus moved to another control while the clipboard write is pending is not pulled back', async () => {
      let resolveWrite: () => void = () => {}
      const writeText = vi.fn(() => new Promise<void>((resolve) => { resolveWrite = resolve }))
      Object.defineProperty(navigator, 'clipboard', { value: { writeText }, writable: true })
      stubSendFetch(201)

      const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
      await reachSent(host)
      act(() => {
        (host.querySelector('.ls-copy-btn') as HTMLButtonElement).click()
      })
      const sendAgain = findButton(host, 'Send again') as HTMLButtonElement
      sendAgain.focus()
      expect(document.activeElement).toBe(sendAgain)

      await act(async () => {
        resolveWrite()
      })

      expect(document.activeElement).toBe(sendAgain)
      expect((host.querySelector('.ls-copy-btn') as HTMLButtonElement).textContent).toBe('Copied ✓')
      host.remove()
    })

    it('a second copy at 1.9 s keeps "Copied" for its own full 2 s', async () => {
      Object.defineProperty(navigator, 'clipboard', { value: { writeText: vi.fn().mockResolvedValue(undefined) }, writable: true })
      stubSendFetch(201)

      const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
      await reachSent(host)
      const copyBtn = host.querySelector('.ls-copy-btn') as HTMLButtonElement
      await act(async () => { copyBtn.click() })
      act(() => { vi.advanceTimersByTime(1900) })
      expect(copyBtn.textContent).toBe('Copied ✓')

      await act(async () => { copyBtn.click() })
      act(() => { vi.advanceTimersByTime(1900) }) // 3.8 s after the first copy, 1.9 s after the second
      expect(copyBtn.textContent).toBe('Copied ✓')
      act(() => { vi.advanceTimersByTime(200) })
      expect(copyBtn.textContent).toBe('Copy')
      host.remove()
    })

    it('unmounting leaves no timer, also when the copy resolves after the unmount', async () => {
      let resolveWrite: () => void = () => {}
      Object.defineProperty(navigator, 'clipboard', { value: { writeText: vi.fn(() => new Promise<void>((resolve) => { resolveWrite = resolve })) }, writable: true })
      stubSendFetch(201)

      const host = document.createElement('div')
      document.body.appendChild(host)
      const root = createRoot(host)
      act(() => { root.render(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' })) })
      await reachSent(host)
      const before = vi.getTimerCount()
      act(() => { (host.querySelector('.ls-copy-btn') as HTMLButtonElement).click() })
      act(() => { root.unmount() })
      await act(async () => { resolveWrite() })

      expect(vi.getTimerCount()).toBe(before)

      host.remove()
    })

    it('unmounting while "Copied" is showing clears its live timer', async () => {
      Object.defineProperty(navigator, 'clipboard', { value: { writeText: vi.fn().mockResolvedValue(undefined) }, writable: true })
      stubSendFetch(201)

      const host = document.createElement('div')
      document.body.appendChild(host)
      const root = createRoot(host)
      act(() => { root.render(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' })) })
      await reachSent(host)
      const base = vi.getTimerCount()
      await act(async () => { (host.querySelector('.ls-copy-btn') as HTMLButtonElement).click() })
      expect((host.querySelector('.ls-copy-btn') as HTMLButtonElement).textContent).toBe('Copied ✓')
      expect(vi.getTimerCount()).toBeGreaterThan(base)

      act(() => { root.unmount() })

      expect(vi.getTimerCount()).toBe(base)
      host.remove()
    })

    it('under React.StrictMode (mount, unmount, mount) a copy still shows "Copied ✓"', async () => {
      Object.defineProperty(navigator, 'clipboard', { value: { writeText: vi.fn().mockResolvedValue(undefined) }, writable: true })
      stubSendFetch(201)

      const host = renderClient(createElement(StrictMode, null, createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' })))
      await reachSent(host)
      const copyBtn = host.querySelector('.ls-copy-btn') as HTMLButtonElement
      await act(async () => { copyBtn.click() })

      expect(copyBtn.textContent).toBe('Copied ✓')
      act(() => { vi.advanceTimersByTime(2000) })
      expect(copyBtn.textContent).toBe('Copy')
      host.remove()
    })

    // ---- Double activation while the send is pending ----

    function stubPendingSend(): { calls: number; resolve: () => void } {
      const state = { calls: 0, resolve: () => {} }
      vi.stubGlobal('fetch', () => {
        state.calls++
        return new Promise<Response>((resolve) => {
          state.resolve = () => resolve(new Response(JSON.stringify({ id: '1', linkId: 'Ab3dEf5g', status: '1', expiresAt: '2026-01-01T00:00:00Z', totalBytes: 0, fileCount: 0, recipients: [] }), { status: 201 }))
        })
      })
      return state
    }

    it.each([
      ['Copy link only twice', ['copyonly', 'copyonly']],
      ['Send transfer twice', ['send', 'send']],
      ['one click on each', ['copyonly', 'send']],
      ['one click on each, reversed', ['send', 'copyonly']],
    ])('%s while the send is pending: exactly one request, no clipboard write until it resolves', async (_name, clicks) => {
      const writeText = vi.fn().mockResolvedValue(undefined)
      Object.defineProperty(navigator, 'clipboard', { value: { writeText }, writable: true })
      const pending = stubPendingSend()

      const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
      for (const which of clicks) {
        await act(async () => {
          const btn = which === 'copyonly' ? host.querySelector('.ls-copyonly-btn') : findButton(host, 'Send transfer')
          ;(btn as HTMLButtonElement).click()
        })
      }

      expect(pending.calls).toBe(1)
      expect(writeText).not.toHaveBeenCalled()

      await act(async () => {
        pending.resolve()
      })

      expect(pending.calls).toBe(1)
      expect(host.querySelector('.ls-url')).not.toBeNull()
      expect(writeText).toHaveBeenCalledTimes(clicks[0] === 'copyonly' ? 1 : 0)
      host.remove()
    })

    it('FR-020-6: a 409 ACTIVE_TRANSFERS_EXCEEDED shows the exact number + Upgrade link to /account/plan, not the generic failure', async () => {
      const writeText = vi.fn().mockResolvedValue(undefined)
      Object.defineProperty(navigator, 'clipboard', { value: { writeText }, writable: true })
      vi.stubGlobal('fetch', async () => new Response(JSON.stringify({
        type: 'about:blank', title: 'Active transfers limit reached', status: 409, code: 'ACTIVE_TRANSFERS_EXCEEDED',
        details: 'You have 20 active transfers (limit 20). Upgrade to keep sending.',
      }), { status: 409, headers: { 'Content-Type': 'application/problem+json' } }))

      const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
      await act(async () => {
        (host.querySelector('.ls-copyonly-btn') as HTMLButtonElement).click()
      })

      expect(host.innerHTML).toContain('Your link is ready') // form still visible
      expect(host.querySelector('.ls-send-error')).toBeNull() // no generic "Sending failed"
      expect(host.querySelector('.atl-msg')!.textContent).toBe('You have 20 active transfers (limit 20). Upgrade to keep sending.')
      const upgrade = host.querySelector('a.atl-upgrade') as HTMLAnchorElement
      expect(upgrade.getAttribute('href')).toBe('/account/plan')
      expect(upgrade.textContent).toBe('Upgrade')
      host.remove()
    })

    it('EC-064-2.2: invalid recipients keep both buttons enabled; Send focuses the recipients field and sends nothing', async () => {
      const calls = stubSendFetch(201)
      const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
      setRecipients(host, 'bad')
      act(() => {
        (host.querySelector('.ls-recipients-textarea') as HTMLTextAreaElement).dispatchEvent(new FocusEvent('blur'))
      })
      expect((host.querySelector('.ls-copyonly-btn') as HTMLButtonElement).disabled).toBe(false)
      expect(findButton(host, 'Send transfer')!.disabled).toBe(false)

      await act(async () => { findButton(host, 'Send transfer')!.click() })

      expect(calls).toHaveLength(0)
      expect(document.activeElement).toBe(host.querySelector('#recipients-textarea'))
      expect(host.querySelector('#recipients-error-summary')).not.toBeNull()
      host.remove()
    })

    it('EC-064-2.2: exceeding the cap, Send transfer focuses recipients and sends nothing', async () => {
      const calls = stubSendFetch(201)
      const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
      setRecipients(host, Array.from({ length: getMaxEmails() + 1 }, (_, i) => `user${i}@x.com`).join('\n'))

      await act(async () => { (host.querySelector('.ls-send-btn') as HTMLButtonElement).click() })

      expect(calls).toHaveLength(0)
      expect(document.activeElement).toBe(host.querySelector('#recipients-textarea'))
      expect(host.querySelector('#recipients-cap-error')).not.toBeNull()
      host.remove()
    })

    it('T-064-05-02 link-only bug: Get a link without emailing never blocks on, nor posts, the typed recipients', async () => {
      const calls = stubSendFetch(201)
      const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
      setRecipients(host, Array.from({ length: getMaxEmails() + 1 }, (_, i) => `user${i}@x.com`).join('\n'))

      await act(async () => { (host.querySelector('.ls-copyonly-btn') as HTMLButtonElement).click() })

      expect(calls).toHaveLength(1)
      const body = JSON.parse(calls[0]!.body) as { emails: string[]; scheduledSendAt?: string }
      expect(body.emails).toEqual([])
      expect(body.scheduledSendAt).toBeUndefined()
      host.remove()
    })

    it('T-064-05-02 spec 5.6: a press that repeats the same body keeps its Idempotency key; a changed body gets a new one', async () => {
      const calls = stubSendFetch(500)
      const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
      setRecipients(host, 'a@x.com')
      const press = async (): Promise<void> => { await act(async () => { (host.querySelector('.ls-send-btn') as HTMLButtonElement).click() }) }
      await press()
      await press()
      expect(calls).toHaveLength(2)
      expect(calls[1]!.headers['Idempotency-Key']).toBe(calls[0]!.headers['Idempotency-Key'])
      expect(calls[1]!.body).toBe(calls[0]!.body)
      setRecipients(host, 'a@x.com\nb@x.com')
      await press()
      expect(calls[2]!.headers['Idempotency-Key']).not.toBe(calls[0]!.headers['Idempotency-Key'])
      host.remove()
    })
  })

  // ---- T-010-03 (FR-010-2/4): re-send pre-fill props — banner, pre-filled fields, password field ----

  it('AC-010-2 client: initialRecipients/initialNote pre-fill the form (editable)', () => {
    const host = renderClient(createElement(LinkScreen, {
      linkId: 'Ab3dEf5g', transferId: '1',
      initialRecipients: 'a@x.com\nb@y.com',
      initialNote: 'Original note',
    }))
    const textarea = host.querySelector('.ls-recipients-textarea') as HTMLTextAreaElement
    expect(textarea.value).toBe('a@x.com\nb@y.com')
    const note = host.querySelector('#note-textarea') as HTMLTextAreaElement
    expect(note.value).toBe('Original note')
    host.remove()
  })

  it('AC-010-2 client: sentHeading overrides the confirmation heading', async () => {
    const writeText = vi.fn().mockResolvedValue(undefined)
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, writable: true })
    stubSendFetch(201)

    const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1', sentHeading: 'New link ready.' }))
    const copyOnly = host.querySelector('.ls-copyonly-btn') as HTMLButtonElement
    await act(async () => { copyOnly.click() })

    expect(host.innerHTML).toContain('New link ready.')
    host.remove()
  })

  it('AC-064-4.1: resendFiles renders the intro, the total line and one type-badge row per file', () => {
    const host = renderClient(createElement(LinkScreen, {
      linkId: 'Ab3dEf5g', transferId: '1',
      resendFiles: { files: [{ fileId: 'f1', name: 'a.txt' }, { fileId: 'f2', name: 'b.png' }, { fileId: 'f3', name: 'README' }], totalBytes: 2048 },
    }))
    expect((host.querySelector('.ls-banner') as HTMLElement).textContent).toBe('You are sending these files again. You can change the details before sending.')
    expect((host.querySelector('#ls-files-total') as HTMLElement).textContent).toBe('3 files · 2.00 KB')
    const rows = host.querySelectorAll('.ls-files .sl-row')
    expect(rows.length).toBe(3)
    expect(rows[2].querySelector('.sl-icon svg')).not.toBeNull()
    expect(Array.from(host.querySelectorAll('.ls-files .sl-icon')).slice(0, 2).map((e) => e.textContent)).toEqual(['TXT', 'PNG'])
    host.remove()
  })

  it('AC-064-4.1: no resendFiles → no file summary on the normal send flow', () => {
    const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
    expect(host.querySelector('.ls-files')).toBeNull()
    expect(host.querySelector('.ls-banner')).toBeNull()
    host.remove()
  })

  it('AC-064-4.1: initialSenderEmail pre-fills the sender email field', () => {
    const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1', initialSenderEmail: 'ada@example.com' }))
    expect((host.querySelector('#sender-email') as HTMLInputElement).value).toBe('ada@example.com')
    host.remove()
  })

  it('FR-010-2: password field starts empty; label notes a password was set on the original', () => {
    const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1', passwordRequired: true }))
    const input = host.querySelector('#link-password') as HTMLInputElement
    expect(input).not.toBeNull()
    expect(input.value).toBe('')
    const label = host.querySelector('.ls-password-field label') as HTMLElement
    expect(label.textContent).toContain('Password (was set on original)')
    host.remove()
  })

  it('FR-010-2: password field renders without suffix when passwordRequired is false', () => {
    const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1', passwordRequired: false }))
    const input = host.querySelector('#link-password') as HTMLInputElement
    expect(input).not.toBeNull()
    const label = host.querySelector('.ls-password-field label') as HTMLElement
    expect(label.textContent).toBe('Password (optional)')
    host.remove()
  })

  it('FR-010-2: show/hide toggle switches input type and label', () => {
    const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1', passwordRequired: true }))
    const input = host.querySelector('#link-password') as HTMLInputElement
    const toggle = host.querySelector('.ls-password-toggle') as HTMLButtonElement
    expect(input.type).toBe('password')
    expect(toggle.textContent).toBe('Show')

    act(() => { toggle.click() })
    expect(input.type).toBe('text')
    expect(toggle.textContent).toBe('Hide')

    act(() => { toggle.click() })
    expect(input.type).toBe('password')
    host.remove()
  })

  it('FR-010-2: send body includes the password when set, omits it when empty', async () => {
    const writeText = vi.fn().mockResolvedValue(undefined)
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, writable: true })
    const calls = stubSendFetch(201)

    const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1', passwordRequired: true }))
    const input = host.querySelector('#link-password') as HTMLInputElement
    const nativeSetter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!
    act(() => {
      nativeSetter.call(input, 's3cret')
      input.dispatchEvent(new Event('input', { bubbles: true }))
    })
    const copyOnly = host.querySelector('.ls-copyonly-btn') as HTMLButtonElement
    await act(async () => { copyOnly.click() })

    const body = JSON.parse(calls[0].body) as { password?: string }
    expect(body.password).toBe('s3cret')
    host.remove()
  })
})

// ---- US-022-01 (F-PRF-002): schedule at create ----
describe('schedule', () => {
  type Call = { url: string; body: string }

  // Plan read (GET /billing/plan) answers the scheduling feature; the send POST answers 201 with the echoed due time.
  function stubFetch(planScheduling: boolean, echoScheduled: boolean, sendOverride?: { status: number; body: unknown }): Call[] {
    const calls: Call[] = []
    vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = String(input)
      if (url.endsWith('/billing/plan'))
        return new Response(JSON.stringify({ features: { scheduling: planScheduling }, scheduleWindow: { minMinutes: 5, maxDays: 14 } }), { status: 200 })
      const body = typeof init?.body === 'string' ? init.body : ''
      calls.push({ url, body })
      if (sendOverride) return new Response(JSON.stringify(sendOverride.body), { status: sendOverride.status })
      const parsed = body ? (JSON.parse(body) as { scheduledSendAt?: string; emails?: string[] }) : {}
      return new Response(JSON.stringify({
        id: '1', linkId: 'Ab3dEf5g', status: 'Scheduled', expiresAt: '2026-12-31T00:00:00Z', totalBytes: 0, fileCount: 0,
        recipients: (parsed as { emails?: string[] }).emails ?? [],
        scheduledSendAt: echoScheduled ? (parsed.scheduledSendAt ?? null) : null,
      }), { status: 201 })
    })
    return calls
  }

  const flush = async (): Promise<void> => { await act(async () => { await Promise.resolve() }) }
  const btn = (host: HTMLDivElement, text: string): HTMLButtonElement =>
    Array.from(host.querySelectorAll('button')).find((b) => b.textContent === text) as HTMLButtonElement

  const scheduleRadio = (host: HTMLDivElement): HTMLInputElement =>
    Array.from(host.querySelectorAll('label')).find((l) => l.textContent === 'Schedule the email')?.querySelector('input') as HTMLInputElement

  const setPicker = (host: HTMLDivElement, value: string): void => {
    const input = host.querySelector('#schedule-at') as HTMLInputElement
    const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!
    act(() => {
      setter.call(input, value)
      input.dispatchEvent(new Event('input', { bubbles: true }))
    })
  }

  // Local wall-clock datetime-local value for (Date.now() + ms), whole minutes.
  const pad2 = (n: number): string => String(n).padStart(2, '0')
  const localPlus = (ms: number): string => {
    const d = new Date(Date.now() + ms)
    return `${d.getFullYear()}-${pad2(d.getMonth() + 1)}-${pad2(d.getDate())}T${pad2(d.getHours())}:${pad2(d.getMinutes())}`
  }
  const MIN = 60_000
  const HOUR = 60 * MIN
  const DAY = 24 * HOUR

  const mountScheduling = async (): Promise<HTMLDivElement> => {
    useFeatureGateStore.setState({ 'feature.scheduling': true })
    const host = renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1' }))
    await flush()
    await flush()
    return host
  }

  beforeEach(() => {
    vi.useRealTimers()
    useUploadEngine.getState().reset()
    Object.defineProperty(navigator, 'clipboard', { value: { writeText: vi.fn().mockResolvedValue(undefined) }, writable: true })
  })
  afterEach(() => {
    vi.useRealTimers()
    vi.unstubAllGlobals()
    resetFeatureGates()
    useUploadEngine.getState().reset()
    document.body.innerHTML = ''
  })

  it('Schedule + datetime + Send transfer: one POST whose body carries the UTC instant (story AC client half)', async () => {
    const calls = stubFetch(true, true)
    const host = await mountScheduling()
    act(() => { scheduleRadio(host).click() })
    const local = localPlus(2 * HOUR)
    setPicker(host, local)

    await act(async () => { btn(host, 'Send transfer').click() })

    expect(calls).toHaveLength(1)
    expect(calls[0].url).toBe('http://localhost:8080/api/v1/transfers/1/send')
    expect((JSON.parse(calls[0].body) as { scheduledSendAt: string }).scheduledSendAt).toBe(toUtcIso(local))
  })

  it('empty picker: inline error, nothing sent', async () => {
    const calls = stubFetch(true, true)
    const host = await mountScheduling()
    act(() => { scheduleRadio(host).click() })

    await act(async () => { btn(host, 'Send transfer').click() })

    expect(calls).toHaveLength(0)
    expect(host.querySelector('#schedule-at-error')?.textContent).toBe('Pick a date and time.')
  })

  it('Copy link only in schedule mode always sends now (no scheduledSendAt)', async () => {
    const calls = stubFetch(true, false)
    const host = await mountScheduling()
    act(() => { scheduleRadio(host).click() })
    setPicker(host, localPlus(2 * HOUR))

    await act(async () => { btn(host, 'Get a link without emailing').click() })

    expect(calls).toHaveLength(1)
    expect(JSON.parse(calls[0].body)).not.toHaveProperty('scheduledSendAt')
  })

  const setRecipientsText = (host: HTMLDivElement, value: string): void => {
    const textarea = host.querySelector('.ls-recipients-textarea') as HTMLTextAreaElement
    const setter = Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value')!.set!
    act(() => {
      setter.call(textarea, value)
      textarea.dispatchEvent(new Event('input', { bubbles: true }))
    })
  }

  it('AC-064-3.2: 201 with scheduledSendAt and recipients: scheduled heading, sub names the echoed date and time', async () => {
    stubFetch(true, true)
    const host = await mountScheduling()
    setRecipientsText(host, 'a@x.com')
    act(() => { scheduleRadio(host).click() })
    const local = localPlus(2 * HOUR)
    setPicker(host, local)

    await act(async () => { btn(host, 'Send transfer').click() })

    expect(host.querySelector('h1')?.textContent).toBe('Your transfer is scheduled.')
    const sub = host.querySelector('.ls-sent-sub')?.textContent ?? ''
    // The echoed instant is formatted by the same locale helpers the component uses (timezone-safe: same runtime zone).
    expect(sub).toContain(formatDate(toUtcIso(local)!))
    expect(sub).toContain(formatTime(toUtcIso(local)!))
    expect(sub).toContain('Emails go out')
    expect(sub).toContain('The link already works')
    expect(host.querySelector('.day-strip-large')).not.toBeNull()
  })

  it('regression: a plain send with no recipients is the link-only variant and the body has no scheduledSendAt', async () => {
    const calls = stubFetch(true, false)
    const host = await mountScheduling()

    await act(async () => { btn(host, 'Send transfer').click() })

    expect(JSON.parse(calls[0].body)).not.toHaveProperty('scheduledSendAt')
    expect(host.querySelector('.ls-sent-sub')?.textContent).toBe('No emails were sent. Copy the link and share it your way.')
  })

  // US-022-03 (FR-022-2): window check on submit, named copy, inclusive boundaries, server re-validation.
  it('+2 min: inline error naming the 5-minute minimum, nothing sent (AC-022-2)', async () => {
    const calls = stubFetch(true, true)
    const host = await mountScheduling()
    act(() => { scheduleRadio(host).click() })
    setPicker(host, localPlus(2 * MIN))

    await act(async () => { btn(host, 'Send transfer').click() })

    expect(calls).toHaveLength(0)
    expect(host.querySelector('#schedule-at-error')?.textContent).toBe('Pick a time at least 5 minutes from now.')
  })

  it('+30 days: inline error naming the 14-day maximum, nothing sent (AC-022-3)', async () => {
    const calls = stubFetch(true, true)
    const host = await mountScheduling()
    act(() => { scheduleRadio(host).click() })
    setPicker(host, localPlus(30 * DAY))

    await act(async () => { btn(host, 'Send transfer').click() })

    expect(calls).toHaveLength(0)
    expect(host.querySelector('#schedule-at-error')?.textContent).toBe('Pick a time no more than 14 days from now.')
  })

  it.each([
    ['exactly +5 min', 5 * MIN],
    ['exactly +14 days', 14 * DAY],
  ])('%s is accepted: one POST (boundary AC)', async (_label, offset) => {
    vi.useFakeTimers({ toFake: ['Date'] })
    vi.setSystemTime(new Date(2026, 11, 1, 10, 0, 0, 0))   // whole minute so the picker value is exact
    const calls = stubFetch(true, true)
    const host = await mountScheduling()
    act(() => { scheduleRadio(host).click() })
    setPicker(host, localPlus(offset))

    await act(async () => { btn(host, 'Send transfer').click() })

    expect(calls).toHaveLength(1)
    expect(host.querySelector('#schedule-at-error')).toBeNull()
  })

  it('server 422 SCHEDULE_OUT_OF_WINDOW (clock skew): inline window copy, no generic failure, still the form', async () => {
    const calls = stubFetch(true, true, { status: 422, body: { code: 'SCHEDULE_OUT_OF_WINDOW', title: 'Schedule out of window', status: 422 } })
    const host = await mountScheduling()
    act(() => { scheduleRadio(host).click() })
    setPicker(host, localPlus(2 * HOUR))

    await act(async () => { btn(host, 'Send transfer').click() })
    await flush()

    expect(calls).toHaveLength(1)
    expect(host.querySelector('#schedule-at-error')?.textContent).toBe('Pick a time between 5 minutes and 14 days from now.')
    expect(host.textContent).not.toContain('Sending failed')
    expect(host.querySelector('.ls-sent-sub')).toBeNull()
  })

  it('EC-064-2.2: schedule mode with an empty picker focuses the picker', async () => {
    const calls = stubFetch(true, true)
    const host = await mountScheduling()
    act(() => { scheduleRadio(host).click() })

    await act(async () => { btn(host, 'Send transfer').click() })

    expect(calls).toHaveLength(0)
    expect(document.activeElement).toBe(host.querySelector('#schedule-at'))
  })

  it('AC-064-2.2: Free plan shows "When" with Schedule visible, disabled and linked to the plans page', async () => {
    stubFetch(false, false)
    const host = await mountScheduling()

    expect(host.querySelector('fieldset legend')?.textContent).toBe('When')
    expect(scheduleRadio(host).disabled).toBe(true)
    const sendNow = Array.from(host.querySelectorAll('label')).find((l) => l.textContent === 'Send now')?.querySelector('input') as HTMLInputElement
    expect(sendNow.checked).toBe(true)
    const link = Array.from(host.querySelectorAll('a')).find((a) => a.textContent === 'Included with Pro') as HTMLAnchorElement
    expect(link.getAttribute('href')).toBe('/account/plan')
  })
})

// T-064-02-01 (US-064-02): details form — label + helper + linked error per field, plan-driven recipient cap, focus on first invalid field.
describe('T-064-02-01 details form (US-064-02)', () => {
  type Call = { url: string; body: string }

  function stubSend(): Call[] {
    const calls: Call[] = []
    vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit) => {
      calls.push({ url: String(input), body: typeof init?.body === 'string' ? init.body : '' })
      return new Response(JSON.stringify({ id: '1', linkId: 'Ab3dEf5g', status: '1', expiresAt: '2026-01-01T00:00:00Z', totalBytes: 0, fileCount: 0, recipients: [] }), { status: 201 })
    })
    return calls
  }

  const mount = (props: Partial<React.ComponentProps<typeof LinkScreen>> = {}): HTMLDivElement =>
    renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1', ...props }))

  const el = <T extends HTMLElement>(host: HTMLElement, id: string): T => host.querySelector(`#${id}`) as T

  const type = (input: HTMLInputElement | HTMLTextAreaElement, value: string): void => {
    const proto = input instanceof HTMLTextAreaElement ? HTMLTextAreaElement.prototype : HTMLInputElement.prototype
    act(() => {
      Object.getOwnPropertyDescriptor(proto, 'value')!.set!.call(input, value)
      input.dispatchEvent(new Event('input', { bubbles: true }))
    })
  }
  const blur = (input: HTMLElement): void => { act(() => { input.dispatchEvent(new FocusEvent('blur')) }) }
  const send = async (host: HTMLElement): Promise<void> => {
    await act(async () => { (host.querySelector('.ls-send-btn') as HTMLButtonElement).click() })
  }
  const ids = (input: HTMLElement): string[] => (input.getAttribute('aria-describedby') ?? '').split(' ').filter(Boolean)

  beforeEach(() => { useUploadEngine.getState().reset() })
  afterEach(() => {
    vi.unstubAllGlobals()
    resetPlanLimits()
    useUploadEngine.getState().reset()
    document.body.innerHTML = ''
  })

  it.each(['recipients-textarea', 'from-name', 'sender-email', 'note-textarea', 'link-password'])(
    'AC-064-2.1: %s has a label and a helper that its aria-describedby resolves',
    (id) => {
      const host = mount()
      const input = el<HTMLInputElement>(host, id)
      expect(host.querySelector(`label[for="${id}"]`)?.textContent?.trim()).toBeTruthy()
      const described = ids(input)
      expect(described.length).toBeGreaterThan(0)
      for (const d of described) expect(el(host, d)?.textContent?.trim()).toBeTruthy()
    },
  )

  it('AC-064-2.1: the validated fields link their error and mark aria-invalid when it shows', () => {
    const host = mount({ initialNote: 'x'.repeat(NOTE_MAX_LENGTH + 1) })
    const recipients = el<HTMLTextAreaElement>(host, 'recipients-textarea')
    type(recipients, 'bad')
    blur(recipients)
    expect(ids(recipients)).toContain('recipients-error-summary')
    expect(recipients.getAttribute('aria-invalid')).toBe('true')

    const email = el<HTMLInputElement>(host, 'sender-email')
    type(email, 'not-an-email')
    blur(email)
    expect(ids(email)).toContain('sender-email-error')
    expect(email.getAttribute('aria-invalid')).toBe('true')

    const note = el<HTMLTextAreaElement>(host, 'note-textarea')
    expect(ids(note)).toContain('note-error')
    expect(note.getAttribute('aria-invalid')).toBe('true')
    expect(el(host, 'note-error').textContent?.trim()).toBeTruthy()
  })

  it('AC-064-2.3: the recipients helper and the cap follow the plan value', () => {
    const host = mount()
    expect(el(host, 'recipients-helper').textContent).toContain('up to 20')
    host.remove()

    setMaxEmails(100)
    const pro = mount()
    expect(el(pro, 'recipients-helper').textContent).toContain('up to 100')
    const textarea = el<HTMLTextAreaElement>(pro, 'recipients-textarea')
    type(textarea, Array.from({ length: 100 }, (_, i) => `a${i}@x.com`).join(','))
    blur(textarea)
    expect(el(pro, 'recipients-cap-error')).toBeNull()
    type(textarea, Array.from({ length: 101 }, (_, i) => `a${i}@x.com`).join(','))
    blur(textarea)
    expect(el(pro, 'recipients-cap-error').textContent).toContain('Maximum 100 recipients')
  })

  it('AC-064-2.3: the note counter and maxLength follow NOTE_MAX_LENGTH', () => {
    const host = mount()
    const note = el<HTMLTextAreaElement>(host, 'note-textarea')
    expect(note.maxLength).toBe(NOTE_MAX_LENGTH)
    type(note, 'x'.repeat(59))
    expect(el(host, 'note-counter').textContent).toBe(`59 of ${NOTE_MAX_LENGTH} characters`)
    expect(el(host, 'note-counter').className).not.toContain('warning')
    type(note, 'x'.repeat(NOTE_WARN_AT))
    expect(el(host, 'note-counter').className).toContain('ls-char-counter--warning')
  })

  it('EC-064-2.1: pasted commas, spaces and newlines parse into one address each and send', async () => {
    const calls = stubSend()
    const host = mount()
    const textarea = el<HTMLTextAreaElement>(host, 'recipients-textarea')
    type(textarea, 'a@x.com, b@x.com\nc@x.com  d@x.com')
    blur(textarea)
    expect(el(host, 'recipients-error-summary')).toBeNull()
    expect(host.querySelectorAll('.ls-recipients-error')).toHaveLength(0)

    await send(host)

    expect(calls).toHaveLength(1)
    expect((JSON.parse(calls[0].body) as { emails: string[] }).emails).toEqual(['a@x.com', 'b@x.com', 'c@x.com', 'd@x.com'])
  })

  it('EC-064-2.2: invalid recipients — Send sends nothing and focuses the recipients field', async () => {
    const calls = stubSend()
    const host = mount()
    type(el(host, 'recipients-textarea'), 'bad')

    await send(host)

    expect(calls).toHaveLength(0)
    expect(document.activeElement).toBe(el(host, 'recipients-textarea'))
    expect(el(host, 'recipients-error-summary')).not.toBeNull()
  })

  it('EC-064-2.2: valid recipients, invalid sender email typed without blur — focus lands on the email field with its error', async () => {
    const calls = stubSend()
    const host = mount()
    type(el(host, 'recipients-textarea'), 'a@x.com')
    type(el(host, 'sender-email'), 'not-an-email')

    await send(host)

    expect(calls).toHaveLength(0)
    expect(document.activeElement).toBe(el(host, 'sender-email'))
    expect(el(host, 'sender-email-error')).not.toBeNull()
  })

  it('EC-064-2.2: an over-long note focuses the note field', async () => {
    const calls = stubSend()
    const host = mount({ initialNote: 'x'.repeat(NOTE_MAX_LENGTH + 1) })

    await send(host)

    expect(calls).toHaveLength(0)
    expect(document.activeElement).toBe(el(host, 'note-textarea'))
  })

  it('EC-064-2.2: the first invalid field in DOM order wins (recipients before email)', async () => {
    stubSend()
    const host = mount()
    type(el(host, 'recipients-textarea'), 'bad')
    type(el(host, 'sender-email'), 'not-an-email')

    await send(host)

    expect(document.activeElement).toBe(el(host, 'recipients-textarea'))
  })
})

// T-064-03-01 (US-064-03): link ready screen — outcome heading, link + Copy, large day strip, View as recipient, guest-only invitation.
describe('T-064-03-01 link ready (US-064-03)', () => {
  type ExecHost = { execCommand?: unknown }
  const originalExec = (document as unknown as ExecHost).execCommand
  const origin = (): string => `${window.location.origin}/t/Ab3dEf5g`

  function stubSend(): void {
    vi.stubGlobal('fetch', async (_input: RequestInfo | URL, init?: RequestInit) => {
      const body = typeof init?.body === 'string' ? (JSON.parse(init.body) as { emails: string[] }) : { emails: [] }
      return new Response(JSON.stringify({
        id: '1', linkId: 'Ab3dEf5g', status: '1', expiresAt: new Date(2026, 11, 8, 10).toISOString(), totalBytes: 0, fileCount: 0,
        recipients: body.emails, scheduledSendAt: null,
      }), { status: 201 })
    })
  }

  const mount = (props: Partial<React.ComponentProps<typeof LinkScreen>> = {}): HTMLDivElement =>
    renderClient(createElement(LinkScreen, { linkId: 'Ab3dEf5g', transferId: '1', ...props }))

  const setRecipients = (host: HTMLDivElement, value: string): void => {
    const textarea = host.querySelector('.ls-recipients-textarea') as HTMLTextAreaElement
    const setter = Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value')!.set!
    act(() => {
      setter.call(textarea, value)
      textarea.dispatchEvent(new Event('input', { bubbles: true }))
    })
  }
  const sendTo = async (host: HTMLDivElement, recipients: string): Promise<void> => {
    if (recipients !== '') setRecipients(host, recipients)
    await act(async () => { (host.querySelector('.ls-send-btn') as HTMLButtonElement).click() })
  }
  const linkOnly = async (host: HTMLDivElement): Promise<void> => {
    await act(async () => { (host.querySelector('.ls-copyonly-btn') as HTMLButtonElement).click() })
  }

  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'] })
    vi.setSystemTime(new Date(2026, 11, 1, 10, 0, 0))
    useUploadEngine.getState().reset()
    Object.defineProperty(navigator, 'clipboard', { value: { writeText: vi.fn().mockResolvedValue(undefined) }, writable: true })
    stubSend()
  })
  afterEach(() => {
    vi.useRealTimers()
    vi.unstubAllGlobals()
    ;(document as unknown as ExecHost).execCommand = originalExec
    useUploadEngine.getState().reset()
    document.body.innerHTML = ''
  })

  it('AC-064-3.1 sent: heading, plural sub, link, Copy and the day strip with the close date', async () => {
    const host = mount()
    await sendTo(host, 'a@x.com, b@x.com')

    expect(host.querySelector('h1')?.textContent).toBe('Your transfer is on its way.')
    expect(host.querySelector('.ls-sent-sub')?.textContent).toBe('We are emailing 2 people. You can share the link too, and it already works.')
    expect(host.querySelector('.ls-url')?.textContent).toBe(origin())
    expect(host.querySelector('.ls-copy-btn')?.textContent).toBe('Copy')
    expect(host.querySelector('.day-strip-large')).not.toBeNull()
    const text = host.querySelector('.day-strip-text')?.textContent ?? ''
    expect(text).toContain('7 days left')
    expect(text).toContain('Closes')
    expect(text).toContain('December')
  })

  it('AC-064-3.1 sent: one recipient reads "1 person"', async () => {
    const host = mount()
    await sendTo(host, 'a@x.com')
    expect(host.querySelector('.ls-sent-sub')?.textContent).toBe('We are emailing 1 person. You can share the link too, and it already works.')
  })

  it('AC-064-3.1 link only: heading, link, Copy and the day strip', async () => {
    const host = mount()
    await linkOnly(host)

    expect(host.querySelector('h1')?.textContent).toBe('Your link is ready to share.')
    expect(host.querySelector('.ls-sent-sub')?.textContent).toBe('No emails were sent. Copy the link and share it your way.')
    expect(host.querySelector('.ls-url')?.textContent).toBe(origin())
    expect(host.querySelector('.ls-copy-btn')).not.toBeNull()
    expect(host.querySelector('.day-strip-large')).not.toBeNull()
    expect(host.querySelector('.day-strip-text')?.textContent).toContain('7 days left')
  })

  it('AC-064-3.2 View as recipient: opens the public URL in a new tab; tab order Copy, View as recipient, Send again', async () => {
    const host = mount()
    await sendTo(host, 'a@x.com')

    const link = host.querySelector('a.ls-view-link') as HTMLAnchorElement
    expect(link.textContent).toBe('View as recipient')
    expect(link.getAttribute('href')).toBe(origin())
    expect(link.getAttribute('target')).toBe('_blank')
    expect(link.getAttribute('rel')).toContain('noopener')
    const order = Array.from(host.querySelectorAll('.ls-copy-btn, .ls-view-link, .ls-sent-actions .ls-send-btn'))
    expect(order.map((n) => n.textContent)).toEqual(['Copy', 'View as recipient', 'Send again'])
    expect(order.every((n) => (n as HTMLElement).tabIndex >= 0)).toBe(true)
  })

  it('AC-064-3.3 guest: exactly one quiet invitation after send, none while the form shows', async () => {
    const host = mount({ guest: true })
    expect(host.querySelector('.ls-invite')).toBeNull()
    await linkOnly(host)

    expect(host.querySelectorAll('.ls-invite')).toHaveLength(1)
    expect(host.querySelector('.ls-invite h2')?.textContent).toBe('Sent without an account?')
    const cta = host.querySelector('.ls-invite a') as HTMLAnchorElement
    expect(cta.textContent).toBe('Create account')
    expect(cta.getAttribute('href')).toBe('/account')
  })

  it.each([['guest false', { guest: false }], ['guest omitted', {}]])('EC-064-3.2 %s: signed-in sender never sees the invitation', async (_label, props) => {
    const host = mount(props)
    await linkOnly(host)

    expect(host.querySelector('.ls-url')).not.toBeNull()
    expect(host.querySelector('.ls-invite')).toBeNull()
    expect(host.textContent).not.toContain('Create account')
  })

  it('EC-064-3.1: no Clipboard API at all falls back to execCommand and still confirms "Copied ✓"', async () => {
    Object.defineProperty(navigator, 'clipboard', { value: undefined, writable: true })
    ;(document as unknown as ExecHost).execCommand = vi.fn(() => true)
    const host = mount()
    await sendTo(host, 'a@x.com')

    await act(async () => { (host.querySelector('.ls-copy-btn') as HTMLButtonElement).click() })

    expect(host.querySelector('.ls-copy-btn')?.textContent).toBe('Copied ✓')
  })
})
