// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import AdminFlagsPage from './AdminFlagsPage'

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
  captured: { calls: string[]; bodies: string[] },
  responder?: (req: Request) => Response | Promise<Response>,
): void {
  vi.stubGlobal(
    'fetch',
    async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
      const url = typeof input === 'string' ? input : String(input)
      captured.calls.push(url)
      captured.bodies.push(typeof init?.body === 'string' ? init.body : '')
      const req = new Request(url, { method: init?.method ?? 'GET', body: init?.body as string | undefined })
      return responder ? await responder(req) : new Response(null, { status: 200 })
    },
  )
}

// T-011-13 (FR-011-2 / FR-011-5): endpoint-23 wire rows — one key pinning a JSON value; endpoint-25
// audit-recent row pinning actorEmail/action/entityType/entityId.
const FLAG_KEY = 'feature.ads'
const FLAG_VALUE = '{"enabled":false}'
const AUDIT_ROW = {
  id: 1,
  actorEmail: 'admin@x.com',
  action: 'flag.set',
  entityType: 'FeatureFlag',
  entityId: FLAG_KEY,
  detailsJson: null,
  createdAtUtc: '2026-10-31T12:00:00.000Z',
}

function flagsResponder(req: Request): Response {
  if (req.method === 'PUT') return new Response(null, { status: 204 })   // endpoint 23 PUT success.
  if (req.url.endsWith('/admin/flags')) {
    return new Response(JSON.stringify([{ key: FLAG_KEY, value: FLAG_VALUE }]), { status: 200 })
  }
  return new Response(JSON.stringify([AUDIT_ROW]), { status: 200 })   // /admin/audit-recent.
}

// Render the page component directly (AdminShell's role narrowing is covered by AdminShell.test.tsx).
function renderPage(role: 'SuperAdmin' | 'Operator'): { host: HTMLElement; cleanup: () => void } {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => {
    void root.render(createElement(AdminFlagsPage, { role }))
  })
  return { host, cleanup: () => { root.unmount(); host.remove() } }
}

// Flush microtasks (the fetch promise chain) without running fake timers.
async function flush(): Promise<void> {
  await act(async () => { await Promise.resolve() })
  await act(async () => { await Promise.resolve() })
}

beforeEach(() => {
  installLocalStorageShim()
})

afterEach(() => {
  vi.useRealTimers()
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

describe('AdminFlagsPage (T-011-13 / FR-011-2, FR-011-5)', () => {
  it('Rows_RenderKeyAndJsonPreview — key + the --fs-small monospace preview of the current value', async () => {
    const captured: { calls: string[]; bodies: string[] } = { calls: [], bodies: [] }
    stubFetch(captured, flagsResponder)

    const { host, cleanup } = renderPage('SuperAdmin')
    try {
      await flush()

      const rowCells = host.querySelectorAll('.ad-table tbody tr')[0].querySelectorAll('td')
      expect(rowCells[0].textContent).toBe(FLAG_KEY)   // the key renders.
      expect(host.querySelector('label[for="ad-fl-feature-ads"]')?.textContent).toBe(FLAG_KEY)   // AC-069-3.2: visible key label.
      const previewEl = host.querySelector('.ad-json-preview') as HTMLElement
      expect(previewEl.textContent).toBe(FLAG_VALUE)   // the current value, read-only.
      const textarea = host.querySelector('textarea.input') as HTMLTextAreaElement
      expect(textarea.value).toBe(FLAG_VALUE)          // the editable raw string starts at the wire value.
    } finally {
      cleanup()
    }
  })

  it('Save_SendsRawBodyVerbatim_NotJsonStringified — AC-011-2: PUT body is the raw string exactly', async () => {
    const captured: { calls: string[]; bodies: string[] } = { calls: [], bodies: [] }
    stubFetch(captured, flagsResponder)

    const { host, cleanup } = renderPage('SuperAdmin')
    try {
      await flush()

      const saveBtn = host.querySelector('.ad-row-actions button') as HTMLButtonElement
      await act(async () => {
        saveBtn.dispatchEvent(new MouseEvent('click', { bubbles: true }))
        await Promise.resolve()
        await Promise.resolve()
      })

      const putCall = captured.calls.find((c) => c.endsWith(`/admin/flags/${FLAG_KEY}`))
      expect(putCall).toBeDefined()   // the PUT was sent to /admin/flags/{key}.
      const putIndex = captured.calls.indexOf(putCall as string)
      expect(captured.bodies[putIndex]).toBe(FLAG_VALUE)   // raw string verbatim — NOT JSON.stringify'd.
    } finally {
      cleanup()
    }
  })

  it('Save_204_RefetchesFlagsAndAuditRecent — AC-011-2 end-to-end: after 204 both GETs re-run', async () => {
    const captured: { calls: string[]; bodies: string[] } = { calls: [], bodies: [] }
    stubFetch(captured, flagsResponder)

    const { host, cleanup } = renderPage('SuperAdmin')
    try {
      await flush()
      const initialFlagsGets = captured.calls.filter((c) => c.endsWith('/admin/flags')).length
      const initialAuditGets = captured.calls.filter((c) => c.endsWith('/admin/audit-recent')).length

      const saveBtn = host.querySelector('.ad-row-actions button') as HTMLButtonElement
      await act(async () => {
        saveBtn.dispatchEvent(new MouseEvent('click', { bubbles: true }))
        await Promise.resolve()
        await Promise.resolve()
      })

      // After the 204, BOTH GETs re-run (the panel must show the new audit row).
      expect(captured.calls.filter((c) => c.endsWith('/admin/flags')).length).toBe(initialFlagsGets + 1)
      expect(captured.calls.filter((c) => c.endsWith('/admin/audit-recent')).length).toBe(initialAuditGets + 1)
    } finally {
      cleanup()
    }
  })

  it('BadJson_400Validation_ShowsInlineInvalidJson_AndOldValueStaysLive — EC-011-4', async () => {
    const captured: { calls: string[]; bodies: string[] } = { calls: [], bodies: [] }
    stubFetch(captured, (req) => {
      if (req.method === 'PUT') return new Response(null, { status: 400 })   // bad JSON → 400 VALIDATION.
      return flagsResponder(req)
    })

    const { host, cleanup } = renderPage('SuperAdmin')
    try {
      await flush()

      const saveBtn = host.querySelector('.ad-row-actions button') as HTMLButtonElement
      await act(async () => {
        saveBtn.dispatchEvent(new MouseEvent('click', { bubbles: true }))
        await Promise.resolve()
        await Promise.resolve()
      })

      const alertEl = host.querySelector('[role="alert"]') as HTMLElement
      expect(alertEl.textContent).toBe('Invalid value (400 FLAG_INVALID) — the previous value stays live.')   // EC-044-1 inline copy.
      const textarea = host.querySelector('textarea.input') as HTMLTextAreaElement
      expect(textarea.value).toBe(FLAG_VALUE)            // the old value stays live in the field.
    } finally {
      cleanup()
    }
  })

  it('Save_Failure_RendersInlineAlert_AndOldValueStaysLive — any non-204 failure', async () => {
    const captured: { calls: string[]; bodies: string[] } = { calls: [], bodies: [] }
    stubFetch(captured, (req) => {
      if (req.method === 'PUT') return new Response(null, { status: 500 })   // a genuine failure.
      return flagsResponder(req)
    })

    const { host, cleanup } = renderPage('SuperAdmin')
    try {
      await flush()

      const saveBtn = host.querySelector('.ad-row-actions button') as HTMLButtonElement
      await act(async () => {
        saveBtn.dispatchEvent(new MouseEvent('click', { bubbles: true }))
        await Promise.resolve()
        await Promise.resolve()
      })

      const alertEl = host.querySelector('[role="alert"]') as HTMLElement
      expect(alertEl.textContent).toBe('Could not save the flag. Please try again.')   // role=alert.
      const textarea = host.querySelector('textarea.input') as HTMLTextAreaElement
      expect(textarea.value).toBe(FLAG_VALUE)            // the old value stays live in the field.
    } finally {
      cleanup()
    }
  })

  it('AuditPanel_RendersActorActionTargetAndTimeInFsSmall — FR-011-5: all four columns render', async () => {
    const captured: { calls: string[]; bodies: string[] } = { calls: [], bodies: [] }
    stubFetch(captured, flagsResponder)

    const { host, cleanup } = renderPage('SuperAdmin')
    try {
      await flush()

      // The Recent actions panel is the SECOND .ad-table on this screen.
      const tables = host.querySelectorAll('.ad-table')
      expect(tables.length).toBe(2)
      const auditRowCells = tables[1].querySelectorAll('tbody tr')[0].querySelectorAll('td')
      expect(auditRowCells[0].textContent).toBe(AUDIT_ROW.actorEmail)   // Actor.
      expect(auditRowCells[1].textContent).toBe(AUDIT_ROW.action)       // Action.
      expect(auditRowCells[2].textContent).toBe(`${AUDIT_ROW.entityType} ${AUDIT_ROW.entityId}`)   // Target.
      const d = new Date(AUDIT_ROW.createdAtUtc)
      expect(auditRowCells[3].textContent).toContain(
        d.toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' }),
      )   // Time — formatCreatedAt (en-US), --fs-small via .ad-table tbody td.
    } finally {
      cleanup()
    }
  })

  it('Operator_Role_SaveDisabled_WithTooltip_NotHidden — EC-069-3.2: Save present, disabled, reason visible', async () => {
    const captured: { calls: string[]; bodies: string[] } = { calls: [], bodies: [] }
    stubFetch(captured, flagsResponder)

    const { host, cleanup } = renderPage('Operator')
    try {
      await flush()

      const saveBtns = Array.from(host.querySelectorAll('.ad-row-actions button')) as HTMLButtonElement[]
      expect(saveBtns.length).toBe(1)   // the Save button is present in the DOM (NOT hidden).
      for (const btn of saveBtns) {
        expect(btn.disabled).toBe(true)   // Operator → disabled.
        expect(btn.getAttribute('title')).toBe('Only a SuperAdmin can change flags.')   // tooltip is set.
        expect(btn.getAttribute('aria-describedby')).toBe('ad-fl-role-note')
      }
      expect(host.querySelector('#ad-fl-role-note')?.textContent).toBe('Only a SuperAdmin can change flags.')   // visible reason.
    } finally {
      cleanup()
    }
  })

  // US-044-01 (FR-044-5 / AC-044-1 UI): Limits group — full DTO rows with type / planDefault / overridden.
  const LIMIT_KEY = 'limits.free.maxTransferSize'
  const LIMIT_ROWS = [
    { key: 'limits.free.maxDownloads', value: '10', updatedAt: '2026-11-01T00:00:00Z', type: 'int', planDefault: '10', overridden: false },
    { key: LIMIT_KEY, value: '10737418240', updatedAt: '2026-11-01T00:00:00Z', type: 'int', planDefault: '5368709120', overridden: true },
  ]

  function limitsResponder(req: Request, putStatus = 200): Response {
    if (req.method === 'PUT') return new Response(putStatus === 200 ? JSON.stringify({ key: LIMIT_KEY, value: '1' }) : null, { status: putStatus })
    if (req.url.endsWith('/admin/flags')) return new Response(JSON.stringify(LIMIT_ROWS), { status: 200 })
    return new Response(JSON.stringify([AUDIT_ROW]), { status: 200 })
  }

  it('LimitsGroup_RendersPerPlanTables_WithOverriddenMarker — one overridden row shows the marker and the plan default', async () => {
    const captured: { calls: string[]; bodies: string[] } = { calls: [], bodies: [] }
    stubFetch(captured, (req) => limitsResponder(req))

    const { host, cleanup } = renderPage('SuperAdmin')
    try {
      await flush()

      expect(host.querySelector('h2')?.textContent).toBe('Limits')
      const freeTable = host.querySelector('table[data-plan="free"]') as HTMLElement
      expect(freeTable.querySelector('caption')?.textContent).toBe('free')
      const text = freeTable.textContent ?? ''
      expect(text.match(/\(overridden\)/g)?.length).toBe(1)   // exactly one overridden row.
      expect(text).toContain('5368709120')                    // plan default column shows the seed.
      const input = host.querySelector(`input[aria-label="${LIMIT_KEY}"]`) as HTMLInputElement
      expect(input.value).toBe('10737418240')
    } finally {
      cleanup()
    }
  })

  it('LimitsGroup_Save_PutsOnlyThatKey — edit one input, Save → one PUT with the raw draft', async () => {
    const captured: { calls: string[]; bodies: string[] } = { calls: [], bodies: [] }
    stubFetch(captured, (req) => limitsResponder(req))

    const { host, cleanup } = renderPage('SuperAdmin')
    try {
      await flush()

      const input = host.querySelector(`input[aria-label="${LIMIT_KEY}"]`) as HTMLInputElement
      await act(async () => {
        const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')?.set as (v: string) => void
        setter.call(input, '12345')
        input.dispatchEvent(new Event('input', { bubbles: true }))
      })
      const row = input.closest('tr') as HTMLElement
      const saveBtn = row.querySelector('button') as HTMLButtonElement
      await act(async () => {
        saveBtn.dispatchEvent(new MouseEvent('click', { bubbles: true }))
        await Promise.resolve()
        await Promise.resolve()
      })

      const putIndexes = captured.calls
        .map((c, i) => (c.includes('/admin/flags/') ? i : -1))
        .filter((i) => i >= 0)
      expect(putIndexes.length).toBe(1)
      expect(captured.calls[putIndexes[0]].endsWith(`/admin/flags/${LIMIT_KEY}`)).toBe(true)
      expect(captured.bodies[putIndexes[0]]).toBe('12345')
    } finally {
      cleanup()
    }
  })

  it('LimitsGroup_400_ShowsFlagInvalidInlineInRow_ValueStaysLive — error renders in that row only', async () => {
    const captured: { calls: string[]; bodies: string[] } = { calls: [], bodies: [] }
    stubFetch(captured, (req) => limitsResponder(req, 400))

    const { host, cleanup } = renderPage('SuperAdmin')
    try {
      await flush()

      const input = host.querySelector(`input[aria-label="${LIMIT_KEY}"]`) as HTMLInputElement
      await act(async () => {
        const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')?.set as (v: string) => void
        setter.call(input, 'abc')
        input.dispatchEvent(new Event('input', { bubbles: true }))
      })
      expect(input.value).toBe('abc')
      const row = input.closest('tr') as HTMLElement
      expect(row.querySelector('.ad-flag-effect')?.textContent).toBe('Not a valid value for this field. Saving will be rejected and the current value stays.')
      await act(async () => {
        ;(row.querySelector('button') as HTMLButtonElement).dispatchEvent(new MouseEvent('click', { bubbles: true }))
        await Promise.resolve()
        await Promise.resolve()
      })

      const alertEl = row.querySelector('[role="alert"]') as HTMLElement
      expect(alertEl.textContent).toBe('Invalid value (400 FLAG_INVALID) — the previous value stays live.')
      expect(host.querySelectorAll('[role="alert"]').length).toBe(1)   // only that row.
      expect((host.querySelector(`input[aria-label="${LIMIT_KEY}"]`) as HTMLInputElement).value).toBe('10737418240')
    } finally {
      cleanup()
    }
  })

  it('Effect_Limit_ShowsKeyValueAndEffect_BeforeSave — AC-069-3.2', async () => {
    const captured: { calls: string[]; bodies: string[] } = { calls: [], bodies: [] }
    stubFetch(captured, (req) => limitsResponder(req))

    const { host, cleanup } = renderPage('SuperAdmin')
    try {
      await flush()
      const id = 'ad-fl-limits-free-maxTransferSize'
      expect(host.querySelector(`label[for="${id}"]`)?.textContent).toBe(LIMIT_KEY)
      const input = host.querySelector(`input[aria-label="${LIMIT_KEY}"]`) as HTMLInputElement
      expect(input.getAttribute('aria-describedby')).toBe(`${id}-effect`)
      expect(host.querySelector(`#${id}-effect`)?.textContent).toBe('Now: 10 GB.')
      await act(async () => {
        const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')?.set as (v: string) => void
        setter.call(input, '5368709120')
        input.dispatchEvent(new Event('input', { bubbles: true }))
      })
      expect(host.querySelector(`#${id}-effect`)?.textContent).toBe('After saving: 5 GB (now 10 GB).')
      expect(captured.calls.some((c) => c.includes('/admin/flags/'))).toBe(false)   // nothing saved yet.
    } finally {
      cleanup()
    }
  })

  it('SuperAdmin_Role_SaveEnabled_NoTooltip — SuperAdmin → enabled, no tooltip', async () => {
    const captured: { calls: string[]; bodies: string[] } = { calls: [], bodies: [] }
    stubFetch(captured, flagsResponder)

    const { host, cleanup } = renderPage('SuperAdmin')
    try {
      await flush()

      const saveBtns = Array.from(host.querySelectorAll('.ad-row-actions button')) as HTMLButtonElement[]
      expect(saveBtns.length).toBe(1)
      for (const btn of saveBtns) {
        expect(btn.disabled).toBe(false)   // SuperAdmin → enabled.
        expect(btn.getAttribute('title')).toBeNull()   // no tooltip needed.
        expect(btn.getAttribute('aria-describedby')).toBeNull()
      }
      expect(host.querySelector('#ad-fl-role-note')).toBeNull()
    } finally {
      cleanup()
    }
  })
})

// US-044-02 (FR-044-7): Features group — full DTO rows (type/description) so the bool "feature." rows leave the generic table.
const FEATURE_ROWS = [
  { key: 'feature.dataExport', value: 'false', updatedAt: '2026-11-01T00:00:00Z', type: 'bool', planDefault: null, overridden: false, description: 'Data export gate (F-XCT-004)' },
  { key: 'feature.search', value: 'true', updatedAt: '2026-11-01T00:00:00Z', type: 'bool', planDefault: null, overridden: false, description: 'Search global gate (F-XCT-002)' },
  { key: 'limits.free.maxFiles', value: '100', updatedAt: '2026-11-01T00:00:00Z', type: 'int', planDefault: '100', overridden: false, description: null },
]

function featuresResponder(req: Request): Response {
  if (req.method === 'PUT') return new Response(JSON.stringify({ key: 'feature.dataExport', value: 'true' }), { status: 200 })
  if (req.url.endsWith('/admin/flags')) return new Response(JSON.stringify(FEATURE_ROWS), { status: 200 })
  return new Response(JSON.stringify([AUDIT_ROW]), { status: 200 })
}

describe('AdminFlagsPage Features group (US-044-02)', () => {
  it('FeaturesGroup_RendersSwitchPerFeatureKey_WithDescriptionTooltip', async () => {
    stubFetch({ calls: [], bodies: [] }, featuresResponder)

    const { host, cleanup } = renderPage('SuperAdmin')
    try {
      await flush()
      const switches = Array.from(host.querySelectorAll('input[role="switch"]')) as HTMLInputElement[]
      expect(switches.length).toBe(2)
      const exportSwitch = host.querySelector('input[role="switch"][aria-label="feature.dataExport"]') as HTMLInputElement
      const searchSwitch = host.querySelector('input[role="switch"][aria-label="feature.search"]') as HTMLInputElement
      expect(exportSwitch.title).toBe('Data export gate (F-XCT-004)')
      expect(exportSwitch.checked).toBe(false)
      expect(searchSwitch.checked).toBe(true)
      expect(Array.from(host.querySelectorAll('h2')).map((h) => h.textContent)).toContain('Features')
    } finally {
      cleanup()
    }
  })

  it('FeaturesGroup_ToggleThenSave_PutsRawTrue', async () => {
    const captured: { calls: string[]; bodies: string[] } = { calls: [], bodies: [] }
    stubFetch(captured, featuresResponder)

    const { host, cleanup } = renderPage('SuperAdmin')
    try {
      await flush()
      const sw = host.querySelector('input[role="switch"][aria-label="feature.dataExport"]') as HTMLInputElement
      await act(async () => { sw.click() })
      const saveBtn = sw.closest('tr')!.querySelector('button') as HTMLButtonElement
      await act(async () => { saveBtn.click() })
      await flush()

      const puts = captured.calls.map((c, i) => ({ c, b: captured.bodies[i] })).filter((x) => x.c.endsWith('/admin/flags/feature.dataExport'))
      expect(puts.length).toBe(1)
      expect(puts[0].b).toBe('true')
    } finally {
      cleanup()
    }
  })

  it('FeaturesGroup_Operator_SwitchAndSaveDisabled', async () => {
    stubFetch({ calls: [], bodies: [] }, featuresResponder)

    const { host, cleanup } = renderPage('Operator')
    try {
      await flush()
      const sw = host.querySelector('input[role="switch"][aria-label="feature.dataExport"]') as HTMLInputElement
      expect(sw.disabled).toBe(true)
      const saveBtn = sw.closest('tr')!.querySelector('button') as HTMLButtonElement
      expect(saveBtn.disabled).toBe(true)
      expect(sw.getAttribute('aria-describedby')).toBe('ad-fl-feature-dataExport-effect ad-fl-role-note')   // EC-069-3.2.
    } finally {
      cleanup()
    }
  })

  it('Effect_Feature_ToggleShowsOnOff_AndDescriptionVisible — AC-069-3.2', async () => {
    const captured: { calls: string[]; bodies: string[] } = { calls: [], bodies: [] }
    stubFetch(captured, featuresResponder)

    const { host, cleanup } = renderPage('SuperAdmin')
    try {
      await flush()
      const sw = host.querySelector('input[role="switch"][aria-label="feature.dataExport"]') as HTMLInputElement
      expect(sw.closest('tr')!.querySelector('td p.ad-hint')?.textContent).toBe('Data export gate (F-XCT-004)')
      await act(async () => { sw.click() })
      expect(host.querySelector('#ad-fl-feature-dataExport-effect')?.textContent).toBe('After saving: On (now Off).')
      expect(captured.calls.some((c) => c.includes('/admin/flags/'))).toBe(false)   // nothing saved yet.
    } finally {
      cleanup()
    }
  })
})

describe('AdminFlagsPage layout and effect (T-069-03-02)', () => {
  it('Layout_TitleHintsScrollTablesNamedSave', async () => {
    stubFetch({ calls: [], bodies: [] }, flagsResponder)

    const { host, cleanup } = renderPage('SuperAdmin')
    try {
      await flush()
      expect(host.querySelector('h1#ad-flags-title')?.textContent).toBe('Flags')
      expect(host.querySelector('.ad-flags-intro')?.textContent).toBe('Changes take effect within 30 seconds. Changes are logged.')
      const tables = Array.from(host.querySelectorAll('.ad-table'))
      expect(tables.length).toBeGreaterThan(0)
      for (const t of tables) {
        const wrap = t.parentElement as HTMLElement
        expect(wrap.matches('.ad-scroll[tabindex="0"]')).toBe(true)
        expect((wrap.getAttribute('aria-labelledby') ?? '').length).toBeGreaterThan(0)
      }
      for (const th of Array.from(host.querySelectorAll('th'))) expect(th.getAttribute('scope')).toBe('col')
      const save = host.querySelector('.ad-row-actions button') as HTMLButtonElement
      expect(save.getAttribute('aria-label')).toBe('Save feature.ads')
      expect(save.className).toContain('btn-secondary')
    } finally {
      cleanup()
    }
  })
})
