import { describe, expect, it } from 'vitest'

import { isPlainLeftClick } from './linkClick'

const base = { button: 0, metaKey: false, ctrlKey: false, shiftKey: false, altKey: false, defaultPrevented: false }

describe('isPlainLeftClick (EC-060-1.2)', () => {
  it('is true for a plain left click', () => {
    expect(isPlainLeftClick(base)).toBe(true)
  })

  it.each(['metaKey', 'ctrlKey', 'shiftKey', 'altKey'] as const)('is false when %s is held', (key) => {
    expect(isPlainLeftClick({ ...base, [key]: true })).toBe(false)
  })

  it('is false for the middle button', () => {
    expect(isPlainLeftClick({ ...base, button: 1 })).toBe(false)
  })

  it('is false when the event is already default-prevented', () => {
    expect(isPlainLeftClick({ ...base, defaultPrevented: true })).toBe(false)
  })
})
