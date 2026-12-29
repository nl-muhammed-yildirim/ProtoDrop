// @vitest-environment jsdom
import { act, createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { afterEach, describe, expect, it, vi } from 'vitest'

import '../org/workspaceStrings'
import { EMPTY_DETAILS } from './sendRequest'
import type { Details } from './sendRequest'
import DetailsForm from './DetailsForm'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

vi.mock('../../core/features/featureGates', async (importOriginal) => {
  const actual = await importOriginal<typeof import('../../core/features/featureGates')>()
  return { ...actual, loadFeatureGates: () => Promise.resolve() }
})

const cleanups: Array<() => void> = []
afterEach(() => { while (cleanups.length) cleanups.pop()!() })

function renderForm(values: Details, workspaceName: string | undefined, onChange: (p: Partial<Details>) => void = () => {}): HTMLElement {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => {
    void root.render(createElement(DetailsForm, { values, onChange, scheduleError: null, schedulingPlan: { allowed: false, window: null, failed: false }, workspaceName }))
  })
  cleanups.push(() => { root.unmount(); host.remove() })
  return host
}

const toggle = (host: HTMLElement): HTMLButtonElement | undefined => host.querySelector<HTMLButtonElement>('.ls-personal-btn') ?? undefined

describe('DetailsForm workspace line (T-040-04-02, US-040-04)', () => {
  it('AC1: shows "Sending from General" with the name in strong, and the toggle', () => {
    const host = renderForm(EMPTY_DETAILS, 'General')
    const line = host.querySelector('.ls-workspace .field-help')!
    expect(line.textContent).toBe('Sending from General')
    expect(line.querySelector('strong')!.textContent).toBe('General')
    expect(toggle(host)!.textContent).toBe('Personal send instead')
  })

  it('AC2: the toggle asks for a personal send; with personal on the line is hidden and the button reads Send from General instead', () => {
    const onChange = vi.fn()
    const host = renderForm(EMPTY_DETAILS, 'General', onChange)
    act(() => { toggle(host)!.dispatchEvent(new MouseEvent('click', { bubbles: true })) })
    expect(onChange).toHaveBeenCalledWith({ personal: true })

    const on = renderForm({ ...EMPTY_DETAILS, personal: true }, 'General', onChange)
    expect(on.querySelector('.ls-workspace .field-help')).toBeNull()
    expect(toggle(on)!.textContent).toBe('Send from General instead')
    act(() => { toggle(on)!.dispatchEvent(new MouseEvent('click', { bubbles: true })) })
    expect(onChange).toHaveBeenLastCalledWith({ personal: false })
  })

  it('AC3: without a workspace there is no line and no toggle', () => {
    const host = renderForm(EMPTY_DETAILS, undefined)
    expect(host.querySelector('.ls-workspace')).toBeNull()
    expect(toggle(host)).toBeUndefined()
  })
})
