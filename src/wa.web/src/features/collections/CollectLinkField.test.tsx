// @vitest-environment jsdom
import { createElement } from 'react'
import { createRoot } from 'react-dom/client'
import { act } from 'react-dom/test-utils'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import CollectLinkField from './CollectLinkField'

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

function render(props: { url: string; autoFocus?: boolean }): { host: HTMLElement; cleanup: () => void } {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => { root.render(createElement(CollectLinkField, props)) })
  return { host, cleanup: () => { act(() => root.unmount()); host.remove() } }
}

beforeEach(() => { vi.useFakeTimers() })
afterEach(() => { vi.useRealTimers() })

describe('CollectLinkField (US-025-02)', () => {
  it('shows the url, copies it, then reverts after 2 s', async () => {
    const writeText = vi.fn().mockResolvedValue(undefined)
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, writable: true, configurable: true })
    const { host, cleanup } = render({ url: 'http://x/collect/abcd2345' })
    try {
      expect(host.querySelector('.ls-url')!.textContent).toBe('http://x/collect/abcd2345')
      const btn = host.querySelector('.ls-copy-btn') as HTMLButtonElement
      expect(btn.textContent).toBe('Copy link')
      await act(async () => { btn.click() })
      expect(writeText).toHaveBeenCalledWith('http://x/collect/abcd2345')
      expect(btn.textContent).toContain('Copied')
      expect(host.querySelector('.ls-copy-success[role="status"]')).not.toBeNull()
      act(() => { vi.advanceTimersByTime(2000) })
      expect(btn.textContent).toBe('Copy link')
      expect(host.querySelector('.ls-copy-success')).toBeNull()
    } finally { cleanup() }
  })

  it('autoFocus focuses the Copy button', () => {
    const { host, cleanup } = render({ url: 'http://x/collect/abcd2345', autoFocus: true })
    try {
      expect(document.activeElement).toBe(host.querySelector('.ls-copy-btn'))
    } finally { cleanup() }
  })
})
