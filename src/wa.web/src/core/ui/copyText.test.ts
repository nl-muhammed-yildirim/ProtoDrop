// @vitest-environment jsdom
import { afterEach, describe, expect, it, vi } from 'vitest'

import { copyText } from './copyText'

type ExecHost = { execCommand?: unknown }
const originalExec = (document as unknown as ExecHost).execCommand

function stubClipboard(writeText: (t: string) => Promise<void>): void {
  Object.defineProperty(navigator, 'clipboard', { value: { writeText }, writable: true, configurable: true })
}

afterEach(() => {
  (document as unknown as ExecHost).execCommand = originalExec
})

describe('copyText (US-025-02)', () => {
  it('uses navigator.clipboard when it resolves', async () => {
    const writeText = vi.fn().mockResolvedValue(undefined)
    stubClipboard(writeText)
    expect(await copyText('hello')).toBe(true)
    expect(writeText).toHaveBeenCalledWith('hello')
  })

  it('falls back to execCommand and leaves no textarea behind', async () => {
    stubClipboard(vi.fn().mockRejectedValue(new Error('denied')));
    (document as unknown as ExecHost).execCommand = vi.fn(() => true)
    expect(await copyText('hello')).toBe(true)
    expect(document.body.querySelector('textarea')).toBeNull()
  })

  it('returns false when both paths fail', async () => {
    stubClipboard(vi.fn().mockRejectedValue(new Error('denied')));
    (document as unknown as ExecHost).execCommand = vi.fn(() => false)
    expect(await copyText('hello')).toBe(false)
    expect(document.body.querySelector('textarea')).toBeNull()
  })
})
