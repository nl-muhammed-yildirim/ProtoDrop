// @vitest-environment node
import { describe, expect, it } from 'vitest'

import { isHorizontalSwipe } from './albumSwipe'

describe('isHorizontalSwipe (US-037-01, FR-037-1)', () => {
  it('accepts a long, mostly sideways move in either direction', () => {
    expect(isHorizontalSwipe(-48, 0)).toBe(true)
    expect(isHorizontalSwipe(60, 20)).toBe(true)
  })

  it('rejects a short move, a diagonal and a vertical scroll', () => {
    expect(isHorizontalSwipe(47, 0)).toBe(false)
    expect(isHorizontalSwipe(60, 31)).toBe(false)
    expect(isHorizontalSwipe(0, 200)).toBe(false)
  })
})
