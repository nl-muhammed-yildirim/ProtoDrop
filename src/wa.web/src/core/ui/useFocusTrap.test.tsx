// @vitest-environment jsdom
import { StrictMode, useRef } from 'react'
import type { ReactElement } from 'react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen } from '@testing-library/react'

import { useFocusTrap } from './useFocusTrap'

/** A modal dialog whose container is trapped by useFocusTrap — the hook under test. */
function DialogHost({ onEscape }: { onEscape?: () => void }): ReactElement {
  const ref = useRef<HTMLDivElement>(null)
  useFocusTrap(ref, { onEscape })
  return (
    <div role="dialog" aria-label="Test dialog" ref={ref}>
      <button type="button">First</button>
      <button type="button">Middle</button>
      <button type="button">Last</button>
    </div>
  )
}

/** Wrapper with the trigger button OUTSIDE the dialog — focus must return to it when the dialog unmounts. */
function Page({ open }: { open: boolean }): ReactElement {
  const triggerRef = useRef<HTMLButtonElement>(null)
  return (
    <>
      <button type="button" ref={triggerRef}>Trigger</button>
      {open && <DialogHost />}
    </>
  )
}

describe('useFocusTrap (T-016-03 — EC-016-2, US-016-01 Edge cases)', () => {
  afterEach(cleanup)

  it('focuses first focusable element on mount', () => {
    render(<DialogHost />)
    expect(document.activeElement).toBe(screen.getByText('First')) // EC-016-2: predictable entry point.
  })

  it('Tab wraps from last to first', () => {
    render(<DialogHost />)
    const container = screen.getByRole('dialog') as HTMLElement
    const buttons = Array.from(container.querySelectorAll<HTMLButtonElement>('button'))
    buttons[buttons.length - 1].focus() // start at the LAST element…
    fireEvent.keyDown(container, { key: 'Tab' }) // …and Tab must wrap to the first.
    expect(document.activeElement).toBe(buttons[0])
  })

  it('Shift+Tab wraps from first to last', () => {
    render(<DialogHost />)
    const container = screen.getByRole('dialog') as HTMLElement
    const buttons = Array.from(container.querySelectorAll<HTMLButtonElement>('button'))
    buttons[0].focus() // start at the FIRST element…
    fireEvent.keyDown(container, { key: 'Tab', shiftKey: true }) // …and Shift+Tab must wrap to the last.
    expect(document.activeElement).toBe(buttons[buttons.length - 1])
  })

  it('restores focus to trigger on unmount', () => {
    const view = render(<Page open={false} />)
    const trigger = screen.getByText('Trigger') as HTMLButtonElement
    trigger.focus() // the element that had focus before the dialog appeared.
    view.rerender(<Page open={true} />); expect(document.activeElement).toBe(screen.getByText('First')) // trap took over…
    view.rerender(<Page open={false} />) // …and unmounting restores it to the trigger (US-016-01 edge case).
    expect(document.activeElement).toBe(trigger)
  })

  it('Escape calls onEscape callback', () => {
    const onEscape = vi.fn()
    render(<DialogHost onEscape={onEscape} />)
    fireEvent.keyDown(screen.getByRole('dialog'), { key: 'Escape' })
    expect(onEscape).toHaveBeenCalledTimes(1) // exactly one call per Escape.
  })

  // CHORE-dialog-a11y: the trap activates once per element, not once per render.
  it('a re-render moves no focus and Escape calls the latest onEscape', () => {
    const calls: string[] = []
    const view = render(<DialogHost onEscape={() => calls.push('first')} />)
    screen.getByText('Middle').focus()
    for (const name of ['second', 'third']) {
      view.rerender(<DialogHost onEscape={() => calls.push(name)} />)
      expect(document.activeElement).toBe(screen.getByText('Middle'))
    }
    fireEvent.keyDown(screen.getByText('Middle'), { key: 'Escape' })
    expect(calls).toEqual(['third'])
  })

  it('handles Escape and Tab while focus is on body (a click on plain dialog text)', () => {
    const onEscape = vi.fn()
    render(<DialogHost onEscape={onEscape} />)
    ;(document.activeElement as HTMLElement).blur()
    fireEvent.keyDown(document.body, { key: 'Tab' })
    expect(document.activeElement).toBe(screen.getByText('First'))
    ;(document.activeElement as HTMLElement).blur()
    fireEvent.keyDown(document.body, { key: 'Escape' })
    expect(onEscape).toHaveBeenCalledTimes(1)
  })

  it('follows a container that appears, is replaced and disappears inside the component that calls the hook', () => {
    function Host({ name }: { name: string | null }): ReactElement {
      const ref = useRef<HTMLDivElement>(null)
      useFocusTrap(ref)
      return (
        <>
          <button type="button">Trigger</button>
          {name !== null && <div key={name} ref={ref}><button type="button">{name}</button></div>}
        </>
      )
    }
    const view = render(<Host name={null} />)
    const trigger = screen.getByText('Trigger')
    trigger.focus()
    view.rerender(<Host name="one" />)
    expect(document.activeElement).toBe(screen.getByText('one'))
    view.rerender(<Host name="two" />)
    expect(document.activeElement).toBe(screen.getByText('two'))
    view.rerender(<Host name={null} />)
    expect(document.activeElement).toBe(trigger)
  })

  it('StrictMode: double effects keep one listener and still restore the trigger', () => {
    const onEscape = vi.fn()
    const tree = (open: boolean): ReactElement => (
      <StrictMode><button type="button">Trigger</button>{open && <DialogHost onEscape={onEscape} />}</StrictMode>
    )
    const view = render(tree(false))
    const trigger = screen.getByText('Trigger')
    trigger.focus()
    view.rerender(tree(true))
    expect(document.activeElement).toBe(screen.getByText('First'))
    fireEvent.keyDown(document.activeElement!, { key: 'Escape' })
    expect(onEscape).toHaveBeenCalledTimes(1)
    view.rerender(tree(false))
    expect(document.activeElement).toBe(trigger)
  })

  it('a trigger that is gone when the dialog closes is harmless', () => {
    const tree = (phase: 'closed' | 'open' | 'deleted'): ReactElement => (
      <>{phase !== 'deleted' && <button type="button">Trigger</button>}{phase === 'open' && <DialogHost />}</>
    )
    const view = render(tree('closed'))
    screen.getByText('Trigger').focus()
    view.rerender(tree('open'))
    view.rerender(tree('deleted')) // e.g. the deleted row: dialog and trigger go in one commit
    expect(document.activeElement).toBe(document.body)
  })
})
