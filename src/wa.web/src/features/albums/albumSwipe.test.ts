// @vitest-environment node
import { describe, expect, it } from 'vitest'

import { isHorizontalSwipe, swipeAction } from './albumSwipe'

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

describe('swipeAction (US-037-02, FR-037-2)', () => {
  it('left is next, right is previous', () => {
    expect(swipeAction(-60, 0)).toBe('next')
    expect(swipeAction(60, 10)).toBe('prev')
  })

  it('up is dismiss', () => {
    expect(swipeAction(5, -60)).toBe('dismiss')
    expect(swipeAction(0, -48)).toBe('dismiss')
  })

  it('down, short, diagonal do nothing', () => {
    expect(swipeAction(0, 60)).toBeNull()
    expect(swipeAction(0, -47)).toBeNull()
    expect(swipeAction(40, -60)).toBeNull()
    expect(swipeAction(30, 30)).toBeNull()
  })
})
