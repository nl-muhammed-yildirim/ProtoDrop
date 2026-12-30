// @vitest-environment jsdom
import { act, createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { afterEach, describe, expect, it, vi } from 'vitest'

import '../org/workspaceStrings'
import { getMaxEmails, resetPlanLimits, setMaxEmails, setWorkspaceLimits, getPlanLimits } from '../../core/upload/planLimits'
import ReSendScreen from './ReSendScreen'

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

// T-010-03 (FR-010-4): endpoint 16 — POST /api/v1/transfers/{id}/resend.
const RESEND_URL = 'http://localhost:8080/api/v1/transfers/a1b2c3d4-e5f6-7890-abcd-ef1234567890/resend'

type ResendResult = {
  id: string
  linkId: string
  status: string
  expiresAt: string
  totalBytes: number
  fileCount: number
  files: Array<{ fileId: string; name: string }>
  recipients: string[]
  note?: string | null
  senderName: string
  senderEmail?: string | null
  passwordRequired: boolean
}

function successResult(): ResendResult {
  return {
    id: 'new-transfer-id',
    linkId: 'NewLink123',
    status: 'Draft',
    expiresAt: '2026-12-01T00:00:00Z',
    totalBytes: 100,
    fileCount: 2,
    files: [{ fileId: 'f1', name: 'a.txt' }, { fileId: 'f2', name: 'b.png' }],
    recipients: ['a@x.com', 'b@y.com'],
    note: 'Original note',
    senderName: 'Ada Lovelace',
    senderEmail: 'ada@example.com',
    passwordRequired: true,
  }
}

type Reply = { status: number; body: unknown } | 'reject'
type Call = { url: string; body: string }

/** Router stub: the resend URL answers from a queue (the last entry repeats); the send URL answers 201 echoing the body's recipients. */
function stubRouter(replies: Reply[]): { resendCalls: () => number; sendCalls: Call[] } {
  let n = 0
  const sendCalls: Call[] = []
  vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = String(input)
    if (url === RESEND_URL) {
      const reply = replies[Math.min(n, replies.length - 1)]
      n += 1
      if (reply === 'reject') throw new TypeError('network')
      return new Response(JSON.stringify(reply.body), { status: reply.status, headers: { 'Content-Type': 'application/problem+json' } })
    }
    if (url.endsWith('/transfers/new-transfer-id/send')) {
      const body = typeof init?.body === 'string' ? init.body : ''
      sendCalls.push({ url, body })
      const emails = (JSON.parse(body) as { emails?: string[] }).emails ?? []
      return new Response(
        JSON.stringify({ id: 'new-transfer-id', linkId: 'NewLink123', status: 'Active', expiresAt: '2026-12-01T00:00:00Z', totalBytes: 100, fileCount: 2, recipients: emails, scheduledSendAt: null }),
        { status: 201, headers: { 'Content-Type': 'application/json' } },
      )
    }
    throw new Error(`unexpected fetch ${url}`)
  })
  return { resendCalls: () => n, sendCalls }
}

function stubFetch(status: number, body: unknown): void {
  stubRouter([{ status, body }])
}

describe('ReSendScreen', () => {
  afterEach(() => {
    vi.unstubAllGlobals()
  })

  it('(4) Loading state → "Loading…" text before response resolves', async () => {
    let resolveFetch!: (r: Response) => void
    vi.stubGlobal(
      'fetch',
      () => new Promise<Response>((resolve) => { resolveFetch = resolve }),
    )

    const host = renderClient(createElement(ReSendScreen, { originalTransferId: 'a1b2c3d4-e5f6-7890-abcd-ef1234567890', onUpload: () => {} }))
    expect(host.innerHTML).toContain('Loading…')

    // Resolve with success to clean up.
    await act(async () => {
      resolveFetch(new Response(JSON.stringify(successResult()), { status: 200 }))
    })
    host.remove()
  })

  it('(1) Success → renders LinkScreen with pre-filled values', async () => {
    stubFetch(200, successResult())

    const host = renderClient(createElement(ReSendScreen, { originalTransferId: 'a1b2c3d4-e5f6-7890-abcd-ef1234567890', onUpload: () => {} }))
    await act(async () => {})

    // Recipients textarea pre-filled.
    const textarea = host.querySelector('.ls-recipients-textarea') as HTMLTextAreaElement
    expect(textarea).not.toBeNull()
    expect(textarea.value).toBe('a@x.com\nb@y.com')

    // Note pre-filled.
    const note = host.querySelector('#note-textarea') as HTMLTextAreaElement
    expect(note).not.toBeNull()
    expect(note.value).toBe('Original note')

    // resendIntro text is shown above the file summary.
    const banner = host.querySelector('.ls-banner') as HTMLElement
    expect(banner).not.toBeNull()
    expect(banner.textContent).toContain('You are sending these files again.')
    host.remove()
  })

  it('(2) FILES_GONE (410 + code "FILES_GONE") → renders "The files are no longer stored" + Upload button; no form visible', async () => {
    stubFetch(410, { type: 'about:blank', title: 'Files gone', status: 410, code: 'FILES_GONE' })

    const host = renderClient(createElement(ReSendScreen, { originalTransferId: 'a1b2c3d4-e5f6-7890-abcd-ef1234567890', onUpload: () => {} }))
    await act(async () => {})

    expect(host.innerHTML).toContain('The files are no longer stored')
    const uploadBtn = host.querySelector('.rs-filesgone-upload') as HTMLButtonElement
    expect(uploadBtn).not.toBeNull()
    expect(uploadBtn.textContent).toBe('Upload')

    // No form visible.
    expect(host.querySelector('.ls-recipients-textarea')).toBeNull()
    expect(host.querySelector('#link-password')).toBeNull()
    host.remove()
  })

  it('(3) Generic error (500) → inline error message + retry button', async () => {
    stubFetch(500, { type: 'about:blank', title: 'Internal Server Error', status: 500 })

    const host = renderClient(createElement(ReSendScreen, { originalTransferId: 'a1b2c3d4-e5f6-7890-abcd-ef1234567890', onUpload: () => {} }))
    await act(async () => {})

    expect(host.innerHTML).toContain('Failed to load re-send details. Please try again.')
    const retryBtn = host.querySelector('.rs-error-retry') as HTMLButtonElement
    expect(retryBtn).not.toBeNull()
    expect(retryBtn.textContent).toBe('Try again')
    host.remove()
  })
})

const ID = 'a1b2c3d4-e5f6-7890-abcd-ef1234567890'
const FILES_GONE = { type: 'about:blank', title: 'Files gone', status: 410, code: 'FILES_GONE' }

function mount(onUpload: () => void = () => {}): HTMLDivElement {
  return renderClient(createElement(ReSendScreen, { originalTransferId: ID, onUpload }))
}

function text(host: HTMLElement, selector: string): string {
  return (host.querySelector(selector) as HTMLElement).textContent ?? ''
}

describe('T-064-04-01 re-send screen (US-064-04)', () => {
  afterEach(() => {
    vi.unstubAllGlobals()
    document.body.innerHTML = ''
  })

  it('AC-064-4.1: ready → the sending details form with original values and the file summary', async () => {
    stubFetch(200, successResult())
    const host = mount()
    await act(async () => {})

    expect((host.querySelector('#recipients-textarea') as HTMLTextAreaElement).value).toBe('a@x.com\nb@y.com')
    expect((host.querySelector('#from-name') as HTMLInputElement).value).toBe('Ada Lovelace')
    expect((host.querySelector('#sender-email') as HTMLInputElement).value).toBe('ada@example.com')
    expect((host.querySelector('#note-textarea') as HTMLTextAreaElement).value).toBe('Original note')
    expect(text(host, '#ls-details-heading')).toBe('Who is it for?')
    expect(text(host, '.ls-banner')).toBe('You are sending these files again. You can change the details before sending.')
    expect(text(host, '#ls-files-total')).toBe('2 files · 100 B')
    expect(Array.from(host.querySelectorAll('.ls-files .sl-name')).map((e) => e.textContent)).toEqual(['a.txt', 'b.png'])
    expect(Array.from(host.querySelectorAll('.ls-files .sl-icon')).map((e) => e.textContent)).toEqual(['TXT', 'PNG'])
  })

  it('AC-064-4.1: a single-file response shows the singular total line', async () => {
    stubFetch(200, { ...successResult(), files: [{ fileId: 'f1', name: 'a.txt' }], fileCount: 1 })
    const host = mount()
    await act(async () => {})
    expect(text(host, '#ls-files-total')).toBe('1 file · 100 B')
  })

  it('AC-064-4.1: Send transfer posts the original values; Send again goes back to upload', async () => {
    const router = stubRouter([{ status: 200, body: successResult() }])
    const onUpload = vi.fn()
    const host = mount(onUpload)
    await act(async () => {})

    await act(async () => {
      (Array.from(host.querySelectorAll('button')).find((b) => b.textContent === 'Send transfer') as HTMLButtonElement).click()
    })
    expect(router.sendCalls.length).toBe(1)
    const body = JSON.parse(router.sendCalls[0].body) as Record<string, unknown>
    expect(body.emails).toEqual(['a@x.com', 'b@y.com'])
    expect(body.senderName).toBe('Ada Lovelace')
    expect(body.senderEmail).toBe('ada@example.com')
    expect(body.note).toBe('Original note')
    expect(text(host, 'h1')).toBe('New link ready.')

    act(() => { (host.querySelector('.ls-sent-actions .ls-send-btn') as HTMLButtonElement).click() })
    expect(onUpload).toHaveBeenCalledTimes(1)
  })

  it('AC-064-4.2: files deleted → told what happened, focus on the heading, can upload again', async () => {
    stubFetch(410, FILES_GONE)
    const onUpload = vi.fn()
    const host = mount(onUpload)
    await act(async () => {})

    const h1 = host.querySelector('h1.ls-heading') as HTMLElement
    expect(h1.textContent).toBe('The files are no longer stored')
    expect(text(host, '.rs-body')).toBe("This transfer's files were deleted, so it cannot be sent again. Upload the files to start a new transfer.")
    expect(document.activeElement).toBe(h1)
    expect(host.querySelector('#recipients-textarea')).toBeNull()
    expect(host.querySelector('#link-password')).toBeNull()

    act(() => { (host.querySelector('.rs-filesgone-upload') as HTMLButtonElement).click() })
    expect(onUpload).toHaveBeenCalledTimes(1)
  })

  it('AC-064-4.3: load fails → error with focused Try again; retry loads the form', async () => {
    const router = stubRouter([{ status: 500, body: { status: 500 } }, { status: 200, body: successResult() }])
    const host = mount()
    await act(async () => {})

    expect(text(host, '.rs-error-message')).toBe('Failed to load re-send details. Please try again.')
    const retry = host.querySelector('.rs-error-retry') as HTMLButtonElement
    expect(document.activeElement).toBe(retry)

    act(() => { retry.click() })
    expect(host.textContent).toContain('Loading…')
    await act(async () => {})
    expect((host.querySelector('#recipients-textarea') as HTMLTextAreaElement).value).toBe('a@x.com\nb@y.com')
    expect(router.resendCalls()).toBe(2)
  })

  it('AC-070-1.1: load-error state keeps the page h1 above the alert', async () => {
    stubRouter([{ status: 500, body: { status: 500 } }])
    const host = mount()
    await act(async () => {})

    const h1s = host.querySelectorAll('h1')
    expect(h1s.length).toBe(1)
    expect(h1s[0].textContent).toBe('Send again')
    const alert = host.querySelector('.rs-error-message') as HTMLElement
    expect(h1s[0].compareDocumentPosition(alert) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
    expect(document.activeElement).toBe(host.querySelector('.rs-error-retry'))
  })

  it('AC-070-1.1: loading state renders the page h1', async () => {
    let resolveFetch!: (r: Response) => void
    vi.stubGlobal('fetch', () => new Promise<Response>((resolve) => { resolveFetch = resolve }))

    const host = renderClient(createElement(ReSendScreen, { originalTransferId: 'a1b2c3d4-e5f6-7890-abcd-ef1234567890', onUpload: () => {} }))
    expect(host.querySelector('h1')?.textContent).toBe('Send again')

    await act(async () => {
      resolveFetch(new Response(JSON.stringify(successResult()), { status: 200 }))
    })
    host.remove()
  })

  it('AC-064-4.3: a rejected fetch lands on the error state', async () => {
    stubRouter(['reject'])
    const host = mount()
    await act(async () => {})
    expect(host.querySelector('.rs-error-retry')).not.toBeNull()
    expect(host.querySelector('.rs-filesgone-upload')).toBeNull()
  })

  it('AC-064-4.3: a 410 without the FILES_GONE code is an error, not files-deleted', async () => {
    stubFetch(410, { type: 'about:blank', title: 'Gone', status: 410 })
    const host = mount()
    await act(async () => {})
    expect(host.querySelector('.rs-error-retry')).not.toBeNull()
    expect(host.querySelector('.rs-filesgone-upload')).toBeNull()
  })

  it('AC-064-4.3: a failed retry puts focus back on Try again', async () => {
    const router = stubRouter([{ status: 500, body: {} }])
    const host = mount()
    await act(async () => {})
    act(() => { (host.querySelector('.rs-error-retry') as HTMLButtonElement).click() })
    await act(async () => {})
    expect(router.resendCalls()).toBe(2)
    const retry = host.querySelector('.rs-error-retry') as HTMLButtonElement
    expect(retry).not.toBeNull()
    expect(document.activeElement).toBe(retry)
  })

  it('EC-064-4.1: the password is never shown or pre-filled and is not sent when left empty', async () => {
    const router = stubRouter([{ status: 200, body: { ...successResult(), passwordRequired: true, password: 'hunter2' } }])
    const host = mount()
    await act(async () => {})

    const input = host.querySelector('#link-password') as HTMLInputElement
    expect(input.value).toBe('')
    expect(input.type).toBe('password')
    expect(text(host, '.ls-password-field label')).toContain('Password (was set on original)')
    expect(host.innerHTML).not.toContain('hunter2')

    await act(async () => {
      (Array.from(host.querySelectorAll('button')).find((b) => b.textContent === 'Send transfer') as HTMLButtonElement).click()
    })
    expect(Object.keys(JSON.parse(router.sendCalls[0].body) as object)).not.toContain('password')
  })
})

function mountWs(workspaceName?: string, workspaceMaxEmails?: number): HTMLDivElement {
  return renderClient(createElement(ReSendScreen, { originalTransferId: ID, onUpload: () => {}, workspaceName, workspaceMaxEmails }))
}

async function sendTransfer(host: HTMLElement): Promise<void> {
  await act(async () => {
    (Array.from(host.querySelectorAll('button')).find((b) => b.textContent === 'Send transfer') as HTMLButtonElement).click()
  })
}

describe('T-040-04-03 re-send as a workspace member (US-040-04)', () => {
  afterEach(() => {
    vi.unstubAllGlobals()
    document.body.innerHTML = ''
  })

  it('AC-1: an org member sees "Sending from" with the workspace name', async () => {
    stubRouter([{ status: 200, body: successResult() }])
    const host = mountWs('General')
    await act(async () => {})
    expect(text(host, '.ls-workspace .field-help')).toBe('Sending from General')
    expect(text(host, '.ls-workspace .field-help strong')).toBe('General')
    expect(text(host, '.ls-personal-btn')).toBe('Personal send instead')
  })

  it('AC-2: personal send on -> the send body carries personal true', async () => {
    const router = stubRouter([{ status: 200, body: successResult() }])
    const host = mountWs('General')
    await act(async () => {})
    act(() => { (host.querySelector('.ls-personal-btn') as HTMLButtonElement).click() })
    expect(host.querySelector('.ls-workspace .field-help')).toBeNull()
    await sendTransfer(host)
    expect(router.sendCalls.length).toBe(1)
    expect((JSON.parse(router.sendCalls[0].body) as Record<string, unknown>).personal).toBe(true)
  })

  it('AC-2: toggle left off -> no personal key (org attribution)', async () => {
    const router = stubRouter([{ status: 200, body: successResult() }])
    const host = mountWs('General')
    await act(async () => {})
    await sendTransfer(host)
    expect(router.sendCalls.length).toBe(1)
    expect('personal' in JSON.parse(router.sendCalls[0].body)).toBe(false)
  })

  it('AC-3: not in an organization -> no line, no toggle, no personal key', async () => {
    const router = stubRouter([{ status: 200, body: successResult() }])
    const host = mountWs(undefined)
    await act(async () => {})
    expect(host.querySelector('.ls-workspace')).toBeNull()
    expect(host.querySelector('.ls-personal-btn')).toBeNull()
    await sendTransfer(host)
    expect(router.sendCalls.length).toBe(1)
    expect('personal' in JSON.parse(router.sendCalls[0].body)).toBe(false)
  })
})

describe('CHORE-web-small-fixes re-send recipient cap follows its own switch', () => {
  afterEach(() => {
    vi.unstubAllGlobals()
    document.body.innerHTML = ''
    resetPlanLimits()
  })

  const togglePersonal = (host: HTMLElement): void => { act(() => { (host.querySelector('.ls-personal-btn') as HTMLButtonElement).click() }) }

  it('landing on workspace, re-send switches to personal: personal cap applies, landing overlay untouched', async () => {
    const router = stubRouter([{ status: 200, body: successResult() }])
    setMaxEmails(1)
    setWorkspaceLimits({ limits: getPlanLimits(), maxEmails: 5 })
    const host = mountWs('General', 5)
    await act(async () => {})
    expect(text(host, '#recipients-helper')).toContain('5')
    expect(host.querySelector('#recipients-cap-error')).toBeNull()
    togglePersonal(host)
    expect(text(host, '#recipients-helper')).toContain('1')
    expect(host.querySelector('#recipients-cap-error')).not.toBeNull()
    await sendTransfer(host)
    expect(router.sendCalls.length).toBe(0)
    expect(document.activeElement?.id).toBe('recipients-textarea')
    expect(getMaxEmails()).toBe(5)
  })

  it('landing on personal, re-send on workspace: workspace cap applies and the send goes through', async () => {
    const router = stubRouter([{ status: 200, body: successResult() }])
    setMaxEmails(1)
    const host = mountWs('General', 5)
    await act(async () => {})
    expect(text(host, '#recipients-helper')).toContain('5')
    expect(host.querySelector('#recipients-cap-error')).toBeNull()
    await sendTransfer(host)
    expect(router.sendCalls.length).toBe(1)
  })

  it('toggling personal and back flips the hint 5 -> 1 -> 5', async () => {
    stubRouter([{ status: 200, body: successResult() }])
    setMaxEmails(1)
    const host = mountWs('General', 5)
    await act(async () => {})
    togglePersonal(host)
    expect(text(host, '#recipients-helper')).toContain('1')
    togglePersonal(host)
    expect(text(host, '#recipients-helper')).toContain('5')
  })

  it('workspace without plan facts falls back to the personal cap', async () => {
    stubRouter([{ status: 200, body: successResult() }])
    setMaxEmails(1)
    const host = mountWs('General', undefined)
    await act(async () => {})
    expect(text(host, '#recipients-helper')).toContain('1')
  })
})
