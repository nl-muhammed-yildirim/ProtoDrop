import { act } from 'react-dom/test-utils'
import { expect } from 'vitest'

/** Requests whose answers the test releases by hand, so the pending render is observable on its own. */
export function heldResponses(): { respond: () => Promise<Response>; sent: () => number; release: (r: Response) => Promise<void> } {
  const waiting: ((r: Response) => void)[] = []
  let sent = 0
  return {
    respond: () => new Promise<Response>((resolve) => { sent++; waiting.push(resolve) }),
    sent: () => sent,
    release: async (r) => {
      await act(async () => { waiting.shift()!(r) })
      await act(async () => { await Promise.resolve() })
    },
  }
}

const escape = (target: EventTarget): Promise<void> =>
  act(async () => { target.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true })) })

/**
 * CHORE-dialog-a11y: what every confirm dialog must do — exposed to assistive tech, focus kept inside while pending and after a
 * failure, not closable and not re-submittable in flight, Escape works after one and after two failures, focus returns to the trigger.
 * Soft assertions: one run lists every broken rule.
 */
export async function expectConfirmDialogContract(host: HTMLElement, trigger: HTMLButtonElement, held: ReturnType<typeof heldResponses>): Promise<void> {
  const dialog = (): HTMLElement | null => host.querySelector('[role="dialog"]')
  // Safari does not focus a clicked button, so a mouse open leaves focus on body: the trigger must still get it back.
  for (const how of ['Escape', 'Cancel']) {
    ;(document.activeElement as HTMLElement | null)?.blur()
    await act(async () => { trigger.click() })
    expect(dialog(), `mouse open (${how})`).not.toBeNull()
    if (how === 'Escape') await escape(document.body)
    else await act(async () => { dialog()!.querySelector('button')!.click() })
    expect.soft(dialog(), `mouse open: closed by ${how}`).toBeNull()
    expect.soft(document.activeElement, `mouse open: focus returns to the trigger after ${how}`).toBe(trigger)
  }
  trigger.focus()
  await act(async () => { trigger.click() })
  expect(dialog()).not.toBeNull()
  expect.soft(dialog()!.closest('[aria-hidden]'), 'no aria-hidden ancestor').toBeNull()
  const [cancel, confirm] = Array.from(dialog()!.querySelectorAll('button'))
  expect.soft(document.activeElement, 'focus lands on Cancel').toBe(cancel)

  for (const round of [1, 2]) {
    confirm.focus()
    await act(async () => { confirm.click(); confirm.click() }) // same tick: state alone cannot stop the second click
    expect.soft(held.sent(), `round ${round}: one request`).toBe(round)
    for (const button of [cancel, confirm]) {
      expect.soft(button.disabled, `round ${round}: pending, not disabled`).toBe(false)
      expect.soft(button.getAttribute('aria-disabled'), `round ${round}: pending, aria-disabled`).toBe('true')
    }
    expect.soft(document.activeElement, `round ${round}: focus while pending`).toBe(confirm)
    await escape(confirm)
    await escape(document.body)
    await act(async () => { cancel.click() })
    await act(async () => { dialog()?.parentElement!.click() })
    expect(dialog(), `round ${round}: stays open while pending`).not.toBeNull()

    if (round === 2) (document.activeElement as HTMLElement | null)?.blur() // a click on the backdrop or dialog text moves focus to body
    await held.release(new Response('{}', { status: 500 }))
    expect.soft(dialog()!.querySelector('[role="alert"]'), `round ${round}: failure shown`).not.toBeNull()
    expect.soft(document.activeElement, `round ${round}: focus after failure`).toBe(confirm)
    expect.soft(confirm.getAttribute('aria-disabled'), `round ${round}: enabled again`).toBe('false')
  }

  await escape(confirm) // after two failures
  expect(dialog(), 'Escape closes after a second failure').toBeNull()
  expect.soft(document.activeElement, 'focus returns to the trigger').toBe(trigger)

  await act(async () => { trigger.click() })
  expect.soft(dialog()!.querySelector('[role="alert"]'), 'a fresh open shows no old failure').toBeNull()
  ;(document.activeElement as HTMLElement | null)?.blur() // e.g. after a click on the dialog text: focus is on body
  await escape(document.body)
  expect.soft(dialog(), 'Escape closes when focus is on body').toBeNull()
}
