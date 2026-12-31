// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'

import SsoTestResultPage from './SsoTestResultPage'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

function render(search: string, opener: unknown) {
  window.history.replaceState(null, '', `/org/sso-test${search}`)
  Object.defineProperty(window, 'opener', { value: opener, configurable: true, writable: true })
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => { root.render(createElement(SsoTestResultPage)) })
  return { host, cleanup: () => { act(() => root.unmount()); host.remove() } }
}

afterEach(() => {
  vi.restoreAllMocks()
  Object.defineProperty(window, 'opener', { value: null, configurable: true, writable: true })
  document.body.innerHTML = ''
})

describe('SsoTestResultPage (T-038-01)', () => {
  it('posts the outcome to the opener with its own origin as target, then closes', () => {
    const postMessage = vi.fn()
    const close = vi.spyOn(window, 'close').mockImplementation(() => {})
    const { cleanup } = render('?outcome=ok', { postMessage, closed: false })
    try {
      expect(postMessage).toHaveBeenCalledWith({ type: 'wa.sso.test', outcome: 'ok' }, window.location.origin)
      expect(close).toHaveBeenCalled()
    } finally { cleanup() }
  })

  it('without an opener it shows the outcome text and posts nothing', () => {
    const close = vi.spyOn(window, 'close').mockImplementation(() => {})
    const { host, cleanup } = render('?outcome=upstream', null)
    try {
      expect(host.querySelector('[data-testid="sso-test-result"]')!.textContent).toContain('could not be reached')
      expect(close).not.toHaveBeenCalled()
    } finally { cleanup() }
  })

  it('an unknown outcome is never relayed and never shown raw', () => {
    const postMessage = vi.fn()
    const { host, cleanup } = render('?outcome=hacked', { postMessage, closed: false })
    try {
      expect(postMessage).not.toHaveBeenCalled()
      expect(host.textContent).not.toContain('hacked')
      expect(host.textContent).toContain('no sign-in result')
    } finally { cleanup() }
  })
})
