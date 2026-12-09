// @vitest-environment jsdom
import { act, createElement, useState } from 'react'
import { createRoot } from 'react-dom/client'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { resetFeatureGates, useFeatureGateStore } from '../../core/features/featureGates'
import ScheduleControl from './ScheduleControl'
import type { SendMode } from './ScheduleControl'
import type { ScheduleError } from './schedule'

vi.mock('../../core/features/featureGates', async (importOriginal) => {
  const actual = await importOriginal<typeof import('../../core/features/featureGates')>()
  return { ...actual, loadFeatureGates: () => Promise.resolve() }
})

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

function Harness({ error }: { error: ScheduleError | null }) {
  const [mode, setMode] = useState<SendMode>('now')
  const [value, setValue] = useState('')
  return createElement(ScheduleControl, { mode, onModeChange: setMode, value, onValueChange: setValue, error, onWindowChange: () => {} })
}

function renderClient(error: ScheduleError | null = null): HTMLDivElement {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => { root.render(createElement(Harness, { error })) })
  return host
}

function stubPlan(scheduling: boolean | 'unauth', withWindow = true): ReturnType<typeof vi.fn> {
  const fetchMock = vi.fn(async () =>
    scheduling === 'unauth'
      ? new Response('{}', { status: 401 })
      : new Response(JSON.stringify({ planCode: 'x', features: { scheduling }, ...(withWindow ? { scheduleWindow: { minMinutes: 5, maxDays: 14 } } : {}) }), { status: 200 }))
  vi.stubGlobal('fetch', fetchMock)
  return fetchMock
}

const SEMANTICS = 'The link works early; emails go out on schedule.'

/** The radio inside the label whose text is `label` (AC-064-2.2: Send now / Schedule are radios in a "When" fieldset). */
function radio(host: HTMLElement, label: string): HTMLInputElement {
  const l = Array.from(host.querySelectorAll('label')).find((x) => x.textContent === label)
  return l?.querySelector('input[type="radio"]') as HTMLInputElement
}

const flush = async (): Promise<void> => { await act(async () => { await Promise.resolve() }) }

describe('ScheduleControl', () => {
  beforeEach(() => { resetFeatureGates() })
  afterEach(() => { vi.unstubAllGlobals(); resetFeatureGates(); document.body.innerHTML = '' })

  it('gate off: renders nothing and never reads the plan (FR-044-7)', async () => {
    const fetchMock = stubPlan(true)
    const host = renderClient()
    await flush()
    expect(host.innerHTML).toBe('')
    expect(fetchMock).not.toHaveBeenCalled()
  })

  it('gate on + plan without scheduling: Schedule radio disabled, "Included with Pro" plan link (AC-022-4, AC-064-2.2)', async () => {
    useFeatureGateStore.setState({ 'feature.scheduling': true })
    stubPlan(false)
    const host = renderClient()
    await flush()
    await flush()

    expect(host.querySelector('fieldset legend')?.textContent).toBe('When')
    expect(radio(host, 'Schedule the email').disabled).toBe(true)
    expect(radio(host, 'Send now').checked).toBe(true)
    const link = host.querySelector('a') as HTMLAnchorElement
    expect(link.textContent).toBe('Included with Pro')
    expect(link.getAttribute('href')).toBe('/account/plan')
    expect(host.querySelector('input[type="datetime-local"]')).toBeNull()
    expect(host.textContent).not.toContain(SEMANTICS)
  })

  it('gate on + guest (401): treated as not allowed', async () => {
    useFeatureGateStore.setState({ 'feature.scheduling': true })
    stubPlan('unauth')
    const host = renderClient()
    await flush()
    await flush()
    expect(radio(host, 'Schedule the email').disabled).toBe(true)
  })

  it('gate on + plan with scheduling: Schedule shows the picker and the exact helper copy (FR-022-1)', async () => {
    useFeatureGateStore.setState({ 'feature.scheduling': true })
    stubPlan(true)
    const host = renderClient()
    await flush()
    await flush()

    const schedule = radio(host, 'Schedule the email')
    expect(schedule.disabled).toBe(false)
    expect(host.querySelector('input[type="datetime-local"]')).toBeNull()
    expect(host.textContent).not.toContain(SEMANTICS)

    act(() => { schedule.click() })

    expect(host.querySelector('input[type="datetime-local"]')).not.toBeNull()
    expect(host.querySelector('label[for="schedule-at"]')?.textContent).toBe('Send at')
    expect(host.textContent).toContain('Between now and 14 days from now.')
    expect(host.textContent).toContain(SEMANTICS)
    expect(schedule.checked).toBe(true)
  })

  it('Schedule then Send now hides the semantics sentence again (no schedule)', async () => {
    useFeatureGateStore.setState({ 'feature.scheduling': true })
    stubPlan(true)
    const host = renderClient()
    await flush()
    await flush()

    act(() => { radio(host, 'Schedule the email').click() })
    expect(host.textContent).toContain(SEMANTICS)

    act(() => { radio(host, 'Send now').click() })
    expect(host.textContent).not.toContain(SEMANTICS)
  })

  it('gate on + scheduling true but no scheduleWindow: Schedule disabled (fail closed)', async () => {
    useFeatureGateStore.setState({ 'feature.scheduling': true })
    stubPlan(true, false)
    const host = renderClient()
    await flush()
    await flush()
    expect(radio(host, 'Schedule the email').disabled).toBe(true)
  })

  it.each([
    ['tooSoon', 'Pick a time at least 5 minutes from now.'],
    ['tooLate', 'Pick a time no more than 14 days from now.'],
  ] as const)('error %s renders the named-window copy with role alert under the field', async (error, copy) => {
    useFeatureGateStore.setState({ 'feature.scheduling': true })
    stubPlan(true)
    const host = renderClient(error)
    await flush()
    await flush()
    act(() => { radio(host, 'Schedule the email').click() })

    const alert = host.querySelector('#schedule-at-error')
    expect(alert?.textContent).toBe(copy)
    expect(alert?.getAttribute('role')).toBe('alert')
    const describedBy = host.querySelector('#schedule-at')?.getAttribute('aria-describedby') ?? ''
    expect(describedBy).toContain('schedule-at-error')
    expect(describedBy).toContain('schedule-at-helper')
    expect(host.querySelector('#schedule-at')?.getAttribute('aria-invalid')).toBe('true')
  })
})
