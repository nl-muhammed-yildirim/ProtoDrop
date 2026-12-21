// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { expectConfirmDialogContract, heldResponses } from '../../test/confirmDialogContract'
import AdminSuppressionsPage from './AdminSuppressionsPage'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

// jsdom's built-in localStorage is present, but the App.test.tsx / FilesPage.test.tsx pattern installs
// an in-memory shim so session helpers round-trip deterministically — mirror it for hermeticity.
function installLocalStorageShim(): void {
  if (typeof window === 'undefined') return
  const store = new Map<string, string>()
  const ls: Storage = {
    get length() { return store.size },
    clear: () => store.clear(),
    getItem: (k: string) => (store.has(k) ? store.get(k)! : null),
    key: (i: number) => Array.from(store.keys())[i] ?? null,
    removeItem: (k: string) => { store.delete(k); },
    setItem: (k: string, v: string) => { store.set(k, String(v)); },
  }
  Object.defineProperty(window, 'localStorage', { value: ls, configurable: true })
}

// Mirror AdminTransfersPage.test.tsx L13–L41: hand-stub fetch with a capture closure (no extra packages).
function stubFetch(
  captured: { calls: string[] },
  responder?: (req: Request) => Response | Promise<Response>,
): void {
  vi.stubGlobal(
    'fetch',
    async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
      const url = typeof input === 'string' ? input : String(input)
      captured.calls.push(url)
      const req = new Request(url, { method: init?.method ?? 'GET' })
      return responder ? await responder(req) : new Response(null, { status: 200 })
    },
  )
}

// T-011-13 (FR-011-2 / FR-011-5): endpoint-24 wire rows — one row pinning senderEmail null → '—'.
const SUPPRESSION_ID = '00000000000000000000000000000001'   // Guid 'n'-form (32 hex chars, no dashes).
const ROWS = [
  {
    id: SUPPRESSION_ID,
    address: 'user@x.com',
    senderEmail: null,   // row 0 pins the "—" null form.
    createdAtUtc: '2026-10-31T12:00:00.000Z',
  },
]

function suppressionsResponder(req: Request): Response {
  if (req.method === 'DELETE') return new Response(null, { status: 200 })   // endpoint 24 DELETE → 200 OK.
  return new Response(JSON.stringify(ROWS), { status: 200 })
}

// Render the page component directly (AdminShell's role narrowing is covered by AdminShell.test.tsx).
function renderPage(role: 'SuperAdmin' | 'Operator'): { host: HTMLElement; cleanup: () => void } {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => {
    void root.render(createElement(AdminSuppressionsPage, { role }))
  })
  return { host, cleanup: () => { root.unmount(); host.remove() } }
}

// Flush microtasks (the fetch promise chain) without running fake timers.
async function flush(): Promise<void> {
  await act(async () => { await Promise.resolve() })
  await act(async () => { await Promise.resolve() })
}

function removeBtn(host: HTMLElement, address: string): HTMLButtonElement {
  return host.querySelector<HTMLButtonElement>(`.ad-row-actions button[aria-label="Remove ${address}"]`)!
}

async function click(el: HTMLElement): Promise<void> {
  await act(async () => { el.dispatchEvent(new MouseEvent('click', { bubbles: true })) })
  await flush()
  await flush()
}

beforeEach(() => {
  installLocalStorageShim()
})

afterEach(() => {
  vi.useRealTimers()
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

describe('AdminSuppressionsPage (T-011-13 / FR-011-2, FR-011-5)', () => {
  it('Rows_RenderAddressSenderDate — address, senderEmail ?? "—", formatted date', async () => {
    const captured: { calls: string[] } = { calls: [] }
    stubFetch(captured, suppressionsResponder)

    const { host, cleanup } = renderPage('SuperAdmin')
    try {
      await flush()

      const rowCells = host.querySelectorAll('.ad-table tbody tr')[0].querySelectorAll('td')
      expect(rowCells[0].textContent).toBe(ROWS[0].address)   // Address.
      expect(rowCells[1].textContent).toBe('—')               // senderEmail null → '—'.
      const d = new Date(ROWS[0].createdAtUtc)
      expect(rowCells[2].textContent).toContain(
        d.toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' }),
      )   // Date — formatCreatedAt (en-US).
    } finally {
      cleanup()
    }
  })

  it('Remove_ConfirmThen200_Refetches — AC-069-4.1: dialog first, DELETE only after confirm, then toast + refetch', async () => {
    const captured: { calls: string[] } = { calls: [] }
    stubFetch(captured, suppressionsResponder)

    const { host, cleanup } = renderPage('SuperAdmin')
    try {
      await flush()
      await click(removeBtn(host, 'user@x.com'))

      expect(host.querySelector('[role="dialog"]')).not.toBeNull()
      expect(host.querySelector('.pf-modal-title')!.textContent).toBe('Remove suppression?')
      expect(host.querySelector('.pf-modal-copy')!.textContent).toBe('user@x.com will get email from us again. The action is written to the audit log.')
      expect(captured.calls.some((c) => c.includes(`/admin/suppressions/${SUPPRESSION_ID}`))).toBe(false)

      await click(host.querySelector<HTMLButtonElement>('.pf-modal-confirm')!)

      expect(captured.calls.some((c) => c.includes(`/admin/suppressions/${SUPPRESSION_ID}`))).toBe(true)
      expect(host.querySelector('[role="dialog"]')).toBeNull()
      expect(host.querySelector('[role="status"]')!.textContent).toBe('Suppression removed.')
      expect(captured.calls.filter((c) => c.endsWith('/admin/suppressions')).length).toBe(2)
    } finally {
      cleanup()
    }
  })

  it('Remove_Cancel_SendsNothing — AC-069-4.1: Cancel closes the dialog, no DELETE', async () => {
    const captured: { calls: string[] } = { calls: [] }
    stubFetch(captured, suppressionsResponder)

    const { host, cleanup } = renderPage('SuperAdmin')
    try {
      await flush()
      await click(removeBtn(host, 'user@x.com'))
      await click(host.querySelector<HTMLButtonElement>('.pf-modal-cancel')!)

      expect(host.querySelector('[role="dialog"]')).toBeNull()
      expect(captured.calls.some((c) => c.includes(`/admin/suppressions/${SUPPRESSION_ID}`))).toBe(false)
    } finally {
      cleanup()
    }
  })

  it('Remove_500_ErrorInDialog_RowStays — failure alert in the dialog, row stays, no toast', async () => {
    const captured: { calls: string[] } = { calls: [] }
    stubFetch(captured, (req) => (req.method === 'DELETE' ? new Response(null, { status: 500 }) : new Response(JSON.stringify(ROWS), { status: 200 })))

    const { host, cleanup } = renderPage('SuperAdmin')
    try {
      await flush()
      await click(removeBtn(host, 'user@x.com'))
      await click(host.querySelector<HTMLButtonElement>('.pf-modal-confirm')!)

      expect(host.querySelector('[role="dialog"]')).not.toBeNull()
      const alert = host.querySelector('.pf-modal-error[role="alert"]')!
      expect(alert.textContent).toBe('Could not remove the suppression. Please try again.')
      expect(host.querySelectorAll('.ad-table tbody tr').length).toBe(1)
      expect(host.querySelector('[role="status"]')).toBeNull()
    } finally {
      cleanup()
    }
  })

  it('Remove_ConfirmDialogContract — CHORE-dialog-a11y with a delayed DELETE', async () => {
    const held = heldResponses()
    stubFetch({ calls: [] }, (req) => (req.method === 'DELETE' ? held.respond() : new Response(JSON.stringify(ROWS), { status: 200 })))
    const { host, cleanup } = renderPage('SuperAdmin')
    try {
      await flush()
      await expectConfirmDialogContract(host, removeBtn(host, 'user@x.com'), held)
    } finally {
      cleanup()
    }
  })

  it('Operator_Role_RemoveDisabled_WithVisibleReason_NotHidden — AC-011-3: present, disabled, reason title + note', async () => {
    const captured: { calls: string[] } = { calls: [] }
    stubFetch(captured, suppressionsResponder)

    const { host, cleanup } = renderPage('Operator')
    try {
      await flush()

      const removeBtns = Array.from(host.querySelectorAll('.ad-row-actions button')) as HTMLButtonElement[]
      expect(removeBtns.length).toBe(1)
      const reason = 'Only a SuperAdmin can remove suppressions.'
      for (const btn of removeBtns) {
        expect(btn.disabled).toBe(true)
        expect(btn.getAttribute('title')).toBe(reason)
        expect(btn.getAttribute('aria-describedby')).toBe('ad-sp-role-note')
      }
      expect(host.querySelector('#ad-sp-role-note')!.textContent).toBe(reason)
    } finally {
      cleanup()
    }
  })

  it('SuperAdmin_Role_RemoveEnabled — SuperAdmin → enabled, no tooltip, no role note', async () => {
    const captured: { calls: string[] } = { calls: [] }
    stubFetch(captured, suppressionsResponder)

    const { host, cleanup } = renderPage('SuperAdmin')
    try {
      await flush()

      const removeBtns = Array.from(host.querySelectorAll('.ad-row-actions button')) as HTMLButtonElement[]
      expect(removeBtns.length).toBe(1)
      for (const btn of removeBtns) {
        expect(btn.disabled).toBe(false)
        expect(btn.getAttribute('title')).toBeNull()
        expect(btn.getAttribute('aria-describedby')).toBeNull()
      }
      expect(host.querySelector('#ad-sp-role-note')).toBeNull()
    } finally {
      cleanup()
    }
  })

  it('Layout_HeadingHelperScrollTable — T-069-04-01 mockup layout', async () => {
    stubFetch({ calls: [] }, suppressionsResponder)
    const { host, cleanup } = renderPage('SuperAdmin')
    try {
      await flush()

      expect(host.querySelector('h1#ad-suppressions-title')!.textContent).toBe('Suppressions')
      const hints = Array.from(host.querySelectorAll('p.ad-hint')).map((p) => p.textContent)
      expect(hints).toContain('Addresses that get no email from us.')
      expect(host.querySelector('.ad-scroll[tabindex="0"][aria-labelledby="ad-suppressions-title"] > table.ad-table')).not.toBeNull()
      expect(host.querySelectorAll('th[scope="col"]').length).toBe(4)
      const btn = removeBtn(host, 'user@x.com')
      expect(btn.className).toContain('btn-secondary')
      expect(btn.textContent).toBe('Remove')
    } finally {
      cleanup()
    }
  })

  it('Masking_AddressRenderedVerbatim — EC-069-4.1: masked and full values shown as the server sends them', async () => {
    const rows = [
      { id: SUPPRESSION_ID, address: 'u****@x.com', senderEmail: null, createdAtUtc: '2026-10-31T12:00:00.000Z' },
      { id: '00000000000000000000000000000002', address: 'full.name@x.com', senderEmail: 's****@y.com', createdAtUtc: '2026-10-30T12:00:00.000Z' },
    ]
    stubFetch({ calls: [] }, () => new Response(JSON.stringify(rows), { status: 200 }))
    const { host, cleanup } = renderPage('SuperAdmin')
    try {
      await flush()

      const trs = host.querySelectorAll('.ad-table tbody tr')
      expect(trs[0].querySelectorAll('td')[0].textContent).toBe('u****@x.com')
      expect(trs[1].querySelectorAll('td')[0].textContent).toBe('full.name@x.com')
      expect(trs[1].querySelectorAll('td')[1].textContent).toBe('s****@y.com')
      expect(removeBtn(host, 'u****@x.com')).not.toBeNull()
    } finally {
      cleanup()
    }
  })
})
