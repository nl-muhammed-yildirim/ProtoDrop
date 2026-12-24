/** Smallest sideways travel, in CSS px, that counts as a swipe (US-037-01, FR-037-1). A UI gesture value, not a product limit (TA-3.4). */
export const SWIPE_MIN_PX = 48

/**
 * US-037-01 (FR-037-1): true when a touch moved far enough sideways and clearly more sideways than up or down, so a vertical scroll
 * never reads as a swipe.
 */
export function isHorizontalSwipe(dx: number, dy: number): boolean {
  return Math.abs(dx) >= SWIPE_MIN_PX && Math.abs(dx) > 2 * Math.abs(dy)
}
