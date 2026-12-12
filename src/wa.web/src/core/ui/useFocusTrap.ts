import { useEffect, useLayoutEffect, useRef } from 'react'
import type { RefObject } from 'react'

/** T-016-03 (EC-016-2, US-016-01 Edge cases): focus trap for modal dialogs — traps Tab within, restores to trigger on unmount. */

export interface UseFocusTrapOptions {
  /** Called when Escape is pressed while the trap is active (e.g. close the dialog). Always the latest render's callback. */
  onEscape?: () => void
}

// The single source of truth for what counts as focusable inside a trap: real controls plus explicit tabindex, minus disabled/hidden/tabindex=-1.
const FOCUSABLE_SELECTOR = 'button:not([disabled]), [href], input:not([type="hidden"]), select, textarea, [tabindex]:not([tabindex="-1"])'

/** Starts trapping focus in `container`; the returned function stops it and gives focus back to the element that had it before. */
function activateTrap(container: HTMLElement, onEscape: () => void): () => void {
  const previous = document.activeElement as HTMLElement | null

  // Focus the FIRST focusable element inside the container on mount — predictable entry point for keyboard users.
  container.querySelector<HTMLElement>(FOCUSABLE_SELECTOR)?.focus()

  const onKeyDown = (event: KeyboardEvent): void => {
    if (event.key === 'Escape') {
      onEscape()
      return
    }
    if (event.key !== 'Tab') return

    const focusable = Array.from(container.querySelectorAll<HTMLElement>(FOCUSABLE_SELECTOR))
    if (focusable.length === 0) return // nothing to trap — let the browser do its thing.

    const index = focusable.indexOf(document.activeElement as HTMLElement)
    if (event.shiftKey && index <= 0) {
      event.preventDefault()
      focusable[focusable.length - 1].focus() // Shift+Tab at/above the first element wraps to the last.
    } else if (!event.shiftKey && (index >= focusable.length - 1 || index === -1)) {
      event.preventDefault()
      focusable[0].focus() // Tab past the last element wraps to the first.
    }
  }

  // On window, not on the container: a click on plain dialog text leaves focus on body, and Escape and Tab must still work from there.
  window.addEventListener('keydown', onKeyDown, true)
  return () => {
    window.removeEventListener('keydown', onKeyDown, true)
    previous?.focus() // the trigger (or wherever focus was); a no-op when that element is gone.
  }
}

export function useFocusTrap(containerRef: RefObject<HTMLElement | null>, options?: UseFocusTrapOptions): void {
  const onEscapeRef = useRef(options?.onEscape)
  const active = useRef<{ container: HTMLElement; release: () => void } | null>(null)

  useLayoutEffect(() => { onEscapeRef.current = options?.onEscape })

  // CHORE-dialog-a11y: runs after every render but acts only when the element itself changed, so the trap activates once per element:
  // a ref is null during the first render, and an effect keyed on containerRef.current re-ran on the next one and stole focus.
  useEffect(() => {
    const container = containerRef.current
    if ((active.current?.container ?? null) === container) return
    active.current?.release()
    active.current = container === null ? null : { container, release: activateTrap(container, () => onEscapeRef.current?.()) }
  })

  useEffect(() => () => {
    active.current?.release()
    active.current = null // StrictMode replays the effects: the next setup activates again.
  }, [])
}
