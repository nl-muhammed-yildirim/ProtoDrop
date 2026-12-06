// @vitest-environment jsdom
import { act } from 'react'
import { createRoot } from 'react-dom/client'
import type { Root } from 'react-dom/client'
import { afterEach, describe, expect, it, vi } from 'vitest'

import i18n from '../../core/i18n/init'
import CollectSection from './CollectSection'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

let host: HTMLElement
let root: Root

function mount(onNavigate = vi.fn()): ReturnType<typeof vi.fn> {
  host = document.createElement('div')
  document.body.appendChild(host)
  root = createRoot(host)
  act(() => { root.render(<CollectSection onNavigate={onNavigate} />) })
  return onNavigate
}

function click(el: Element, init: MouseEventInit = {}): MouseEvent {
  const ev = new MouseEvent('click', { bubbles: true, cancelable: true, button: 0, ...init })
  act(() => { el.dispatchEvent(ev) })
  return ev
}

afterEach(() => {
  act(() => root.unmount())
  host.remove()
})

describe('CollectSection (AC-062-4.1)', () => {
  it('renders a labelled section with the title, plans line and three use cases', () => {
    mount()
    const section = host.querySelector('section#lp-collect')
    expect(section).not.toBeNull()
    const labelId = section!.getAttribute('aria-labelledby')
    expect(host.querySelector(`#${CSS.escape(labelId!)}`)?.textContent).toBe(i18n.t('landing.collect.title'))
    expect(host.textContent).toContain(i18n.t('landing.collect.plans'))
    const cases = host.querySelectorAll('.lp-cases li')
    expect(cases).toHaveLength(3)
    cases.forEach((li) => expect(li.querySelector('h3')?.textContent).toBeTruthy())
  })

  it('the call to action links to the create-collection route and navigates in-app on a plain click (AC-062-4.3)', () => {
    const onNavigate = mount()
    const cta = host.querySelector('a.lp-cta')!
    expect(cta.getAttribute('href')).toBe('/collections/new')
    expect(cta.textContent).toBe(i18n.t('landing.collect.cta'))
    const ev = click(cta)
    expect(onNavigate).toHaveBeenCalledTimes(1)
    expect(onNavigate).toHaveBeenCalledWith('/collections/new')
    expect(ev.defaultPrevented).toBe(true)
  })

  it('a modified click is left to the browser', () => {
    const onNavigate = mount()
    const ev = click(host.querySelector('a.lp-cta')!, { ctrlKey: true })
    expect(onNavigate).not.toHaveBeenCalled()
    expect(ev.defaultPrevented).toBe(false)
  })
})
