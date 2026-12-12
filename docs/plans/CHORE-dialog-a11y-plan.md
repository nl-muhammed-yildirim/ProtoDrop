# CHORE-dialog-a11y — Confirm dialogs: screen-reader exposure, working Escape, focus kept inside

Issue #905. Branch `feature/CHORE-dialog-a11y`. Frontend only. Spec background: EC-016-2, US-016-01 (Edge cases), EC-065-3.1. Root causes: docs/reviews/T-028-03-review-r1.md finding 2, docs/reviews/T-028-03-review-r2.md finding 1.

## Goal

Every confirm dialog is visible to assistive tech, keeps focus inside while pending and after a failure, always closes with Escape when idle, and returns focus to its trigger. **Exit check:** AC-1…AC-6; the new tests fail before the production change and pass after it; web lint, test:run and build are green.

## Design & Decisions

| # | Decision | Why |
|---|---|---|
| D1 | One shared `ConfirmDialog` in `core/ui` replaces the six near-identical dialogs (FilesPage, DangerZone, AdminTransfersPage, AdminUsersPage, DoneConfirmDialog, ReopenConfirmDialog). | The trap must be called by a component that renders the container, so the three pages without a trap need an extracted component anyway. Three local copies would repeat the same guards, aria and focus rules; one deep module holds them once and the pages lose code. US-016-01 already asks for enforcement "in the `core/ui` modal component". No dependency added (TA-17 untouched). |
| D2 | `ConfirmDialog` owns the pending state. `onConfirm` returns a promise; a ref set synchronously blocks a second Confirm, Cancel, Escape and the backdrop until it settles. | One guard for every path and every dialog; a ref because two clicks in one tick both see the old state. Owners drop their `deleting` state. `ReopenCollection` keeps `busy`/`busyRef`: they still guard its date form. |
| D3 | Pending buttons are `aria-disabled`, never `disabled`. | A disabled button drops focus to body. |
| D4 | No `autoFocus`; focus lands on Cancel (first button). | With autoFocus the trap would record Confirm as the previous element and never return to the trigger. Cancel is the safer default for a destructive action and matches FilesPage. |
| D5 | `useFocusTrap` keeps its signature. Its effect runs after each render but acts only when the element in the ref changed; unmount cleanup is a separate effect; `onEscape` goes through a ref written in a layout effect. | Covers a plain ref, a container that appears later, is replaced or disappears, re-renders, and StrictMode (cleanup clears the record, the replayed setup activates again). Limit: a container toggled by a child that re-renders without the hook's component is not seen; no such user exists. |
| D6 | The trap listens on window (capture), not on the container. The pages' own window Escape listeners are deleted. | After a click on plain dialog text focus is on body; Escape and Tab must still work. One path means no double call and no stale closure. Closing through `onClose` also clears the old error (DangerZone's Escape did not). |
| D7 | Confirm calls focus() on itself when pressed. | Safari does not focus a clicked button. It also replaces FilesPage's refocus effect. |

Restoring focus to a removed trigger is a no-op; the existing success targets (FilesPage: New transfer; collection dashboard: row action or heading) run after the trap's cleanup and still win. The Mark done trigger is `disabled` only while the PATCH is pending, when the dialog cannot close, so restore works.

Behaviour kept: all copy, i18n keys, classes, ids, theme tokens, requests, success and error texts. `TopBar` is not touched.

This design was run in a scratch copy: before the change 8 tests failed, after it the full suite (1686) was green with no edit to any existing assertion.

## Implementation Plan

### Step 1 — Tests first (AC-5)

1. Create `src/wa.web/src/test/confirmDialogContract.ts`:

```ts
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
```

2. In `src/wa.web/src/core/ui/useFocusTrap.test.tsx` import `StrictMode` next to `useRef` and append inside the describe:

```tsx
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
```

3. Add one contract test to each of the five page test files, with this import after the existing local imports:

```tsx
import { expectConfirmDialogContract, heldResponses } from '../../test/confirmDialogContract'
```

`AdminTransfersPage.test.tsx` and `AdminUsersPage.test.tsx` (same test in both, before the Operator_Role test):

```tsx
  it('CHORE-dialog-a11y: the force-delete dialog meets the confirm dialog contract with a delayed response', async () => {
    const held = heldResponses()
    stubFetch({ calls: [] }, (req) => (req.method === 'DELETE'
      ? held.respond()
      : new Response(JSON.stringify({ items: makeRows(1), nextCursor: null }), { status: 200 })))
    const { host, cleanup } = renderPage('SuperAdmin')
    try {
      await flush()
      const trigger = host.querySelector<HTMLButtonElement>('.ad-row-actions button[aria-label="Force delete"]')!
      await expectConfirmDialogContract(host, trigger, held)
    } finally {
      cleanup()
    }
  })
```

The other three have the same shape; only the setup and the trigger differ:

| Test file | Place | Setup | Trigger |
|---|---|---|---|
| `FilesPage.test.tsx` | before "EC-065-3.2 DeleteFailed401…" | `stubFetch({ calls: [] }, (req) => (req.method === 'DELETE' ? held.respond() : listOne()))`, `renderAppAtFiles()`, `await flush()` | `.mf-actions button[aria-label="Delete"]` |
| `ProfilePage.test.tsx` | before "GDPR copy pinned…" | `stubFetch({}, held.respond)`, `renderProfilePage(BASE_PROFILE)`, `await act(async () => { await Promise.resolve() })` | `.pf-delete-btn` |
| `CollectionDashboardPage.test.tsx` | after "a failed Done keeps the dialog open with an alert" | `stubApi([() => page([item(1)])], held.respond)`, `render()`, `await flush()` | `btn(host, /Mark done: submission from/)` |

4. **Run them before touching production code** and put the result in your report (which fail, and why):

```bash
cd src/wa.web && npx vitest run src/core/ui/useFocusTrap.test.tsx src/features/admin/AdminUsersPage.test.tsx src/features/admin/AdminTransfersPage.test.tsx src/features/profile/ProfilePage.test.tsx src/features/files/FilesPage.test.tsx src/features/collections/CollectionDashboardPage.test.tsx
```

Expected: 8 failures. Hook: re-render moves focus; body keys ignored; a container that appears later is never trapped. (The StrictMode and removed-trigger tests already pass: regression guards.) Contract: all five report the aria-hidden ancestor, a double request and `disabled` buttons; the admin pages and DangerZone also start on Confirm and close while pending; FilesPage loses focus while pending; the Done dialog ignores Escape after a failure. If one of the 8 passes, stop and report.

### Step 2 — Hook (AC-2, AC-3, AC-4)

Replace `src/wa.web/src/core/ui/useFocusTrap.ts` with:

```ts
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
```

### Step 3 — Shared dialog (AC-1, AC-2, AC-3)

Create `src/wa.web/src/core/ui/ConfirmDialog.tsx`:

```tsx
import { useRef, useState } from 'react'
import type { MouseEvent, ReactElement, ReactNode } from 'react'

import { useFocusTrap } from './useFocusTrap'

interface ConfirmDialogProps {
  /** id of the heading; names the dialog (aria-labelledby). */
  titleId: string
  title: string
  /** The copy: one or more pf-modal-copy paragraphs. */
  children: ReactNode
  /** Failure text of the last attempt, or null. */
  error: string | null
  cancelLabel: string
  confirmLabel: string
  /** Confirm label while the request runs; defaults to confirmLabel. */
  busyLabel?: string
  /** Class of the Confirm button: pf-modal-confirm for destructive actions, btn-primary otherwise. */
  confirmClassName: 'pf-modal-confirm' | 'btn-primary'
  /** Extra class on the dialog box. */
  className?: string
  onClose: () => void
  /** Runs the request and resolves when it is settled. It must handle its own failure (set `error`) and unmount the dialog on success. */
  onConfirm: () => Promise<void>
}

/**
 * CHORE-dialog-a11y (EC-016-2, US-016-01): the one confirm dialog. Render it only while open: focus goes to Cancel, stays inside and
 * returns to the trigger on unmount. While onConfirm runs, Confirm, Cancel, Escape and the backdrop do nothing. The buttons are
 * aria-disabled, not disabled, because a disabled button drops focus to body.
 */
export function ConfirmDialog({
  titleId, title, children, error, cancelLabel, confirmLabel, busyLabel = confirmLabel, confirmClassName, className, onClose, onConfirm,
}: ConfirmDialogProps): ReactElement {
  const dialogRef = useRef<HTMLDivElement>(null)
  const [busy, setBusy] = useState(false)
  const inFlight = useRef(false) // set synchronously: a second click in the same tick still sees busy=false

  function close(): void {
    if (!inFlight.current) onClose()
  }

  async function confirm(e: MouseEvent<HTMLButtonElement>): Promise<void> {
    e.currentTarget.focus() // Safari does not focus a clicked button
    if (inFlight.current) return
    inFlight.current = true
    setBusy(true)
    try {
      await onConfirm()
    } finally {
      inFlight.current = false
      setBusy(false)
    }
  }

  useFocusTrap(dialogRef, { onEscape: close })

  return (
    <div className="pf-modal-backdrop" onClick={close}>
      <div className={className ? `pf-modal ${className}` : 'pf-modal'} role="dialog" aria-modal="true" aria-labelledby={titleId} ref={dialogRef} onClick={(e) => e.stopPropagation()}>
        <h2 className="pf-modal-title" id={titleId}>{title}</h2>
        {children}
        {error !== null && <p role="alert" className="pf-modal-error">{error}</p>}
        <div className="pf-modal-actions">
          <button type="button" className="pf-modal-cancel" aria-disabled={busy} onClick={close}>{cancelLabel}</button>
          <button type="button" className={confirmClassName} aria-disabled={busy} aria-busy={busy} onClick={(e) => { void confirm(e) }}>
            {busy ? busyLabel : confirmLabel}
          </button>
        </div>
      </div>
    </div>
  )
}
```

### Step 4 — Use it in the six places

Import `{ ConfirmDialog }` from `../../core/ui/ConfirmDialog` in each file.

**a. DoneConfirmDialog.tsx** — replace the file (the `busy` prop goes, `onConfirm` returns a promise):

```tsx
import type { ReactElement } from 'react'

import i18n from '../../core/i18n/init'
import { ConfirmDialog } from '../../core/ui/ConfirmDialog'

/** US-027-03 (FR-029-1): confirms marking a submission Done — it cannot be undone and the contributor is told. */
export default function DoneConfirmDialog({ failed, onClose, onConfirm }: {
  failed: boolean
  onClose: () => void
  onConfirm: () => Promise<void>
}): ReactElement {
  return (
    <ConfirmDialog
      titleId="cd-done-title"
      title={i18n.t('collect.dashboard.doneTitle')}
      error={failed ? i18n.t('collect.dashboard.statusFailed') : null}
      cancelLabel={i18n.t('collect.dashboard.doneCancel')}
      confirmLabel={i18n.t('collect.dashboard.doneConfirm')}
      confirmClassName="btn-primary"
      onClose={onClose}
      onConfirm={onConfirm}
    >
      <p className="pf-modal-copy">{i18n.t('collect.dashboard.doneCopy')}</p>
    </ConfirmDialog>
  )
}
```

**b. CollectionDashboardPage.tsx** — drop the `busy` prop at the call (:399); make `onConfirm` an async arrow with `if (row) await changeStatus(row, 'done')`; delete the now redundant `if (pendingId !== null) return` in `closeConfirm`. Keep `pendingId` for the row buttons.

**c. ReopenCollection.tsx** — delete `ReopenConfirmDialog` (:10-38) with its useState/useMemo workaround and the unused imports; delete the `busyRef` check in `closeConfirm` only (keep it in `reopen` and `onSubmit`). Render:

```tsx
      {confirming && (
        <ConfirmDialog
          titleId="cd-reopen-title"
          title={i18n.t('collect.dashboard.reopenTitle')}
          error={failed ? i18n.t('collect.dashboard.reopenFailed') : null}
          cancelLabel={i18n.t('collect.dashboard.doneCancel')}
          confirmLabel={i18n.t('collect.dashboard.reopen')}
          confirmClassName="btn-primary"
          onClose={closeConfirm}
          onConfirm={() => reopen(null)}
        >
          <p className="pf-modal-copy">{i18n.t('collect.dashboard.reopenCopy')}</p>
        </ConfirmDialog>
      )}
```

**d. FilesPage.tsx, DangerZone.tsx, AdminTransfersPage.tsx, AdminUsersPage.tsx** — in each:
- delete the `deleting` state, `setDeleting(true)` and the whole `finally` block that resets it;
- delete the window Escape effect; drop the `useEffect` import only in DangerZone (the others still use it);
- replace the dialog JSX with `ConfirmDialog`, `confirmClassName="pf-modal-confirm"`, `error` = the existing error state, `onClose` = the existing close function, `onConfirm` = the existing confirm function passed directly. The existing copy paragraphs (and their comments) become the children unchanged;
- fix comments that say the dialog mirrors DangerZone or reuses its structure.

| File | titleId | title | cancel / confirm / busy label | Extra |
|---|---|---|---|---|
| FilesPage | `mf-delete-title` | files.delete.title | files.delete.cancel / files.action.deleteRow / files.delete.deleting | `className="mf-delete"`; delete `DeleteConfirmDialog` (:33-75) incl. `deletingRef` and the refocus effect; copy uses `deleteTarget` instead of `targetRow`; keep `focusAfterDeleteRef` and its effect; keep the `ReactElement` import (used further down) |
| DangerZone | `pf-delete-title` | profile.delete.title | profile.delete.cancel / profile.delete.confirm / profile.delete.deleting | `close` becomes a plain (non-async) function; `confirm` gets the return type `Promise<void>` |
| AdminTransfersPage | `ad-delete-title` | Force-delete transfer? | Cancel / Force-delete / Force-deleting… | plain strings as today |
| AdminUsersPage | `ad-users-delete-title` | Force-delete user? | Cancel / Force-delete / Force-deleting… | plain strings as today |

(The dotted names are i18n keys: `i18n.t('…')`.)

### Step 5 — CSS

In `src/wa.web/src/index.css` (:2821) extend the rule and add the hover resets right after it. Do not touch the "shared controls" block at the end (its contract test is `sharedControls.test.ts`).

```css
/* T-028-03, CHORE-dialog-a11y: the re-open form button and confirm-dialog buttons keep focus while busy, so they are aria-disabled instead of disabled. */
.cd-reopen .au-ghost-btn[aria-disabled='true'],
.pf-modal-actions .btn-primary[aria-disabled='true'],
.pf-modal-actions .pf-modal-cancel[aria-disabled='true'],
.pf-modal-actions .pf-modal-confirm[aria-disabled='true'] {
  opacity: 0.55;
  cursor: default;
}

/* Busy dialog buttons show no hover change: these restore the rest colours over the shared :hover:not(:disabled) rules. */
.pf-modal-actions .btn-primary[aria-disabled='true']:hover {
  background: var(--accent);
}

.pf-modal-actions .pf-modal-cancel[aria-disabled='true']:hover {
  background: transparent;
}

.pf-modal-actions .pf-modal-confirm[aria-disabled='true']:hover {
  background: transparent;
  color: var(--danger);
}
```

### Step 6 — Verify (AC-4, AC-6)

```bash
cd src/wa.web && npm run lint && npm run test:run && npm run build
```

Also check that these greps over the web source folder find nothing: `autoFocus` in the admin pages and DangerZone; `pf-modal-backdrop` on a line with `aria-hidden` in any tsx file; `setDeleting`. No .NET gate is needed. One commit: `feat: CHORE-dialog-a11y — …`.

**Existing tests that must change: none.** Unit tests that click Confirm, press Escape on window or check the Files focus order hold as written, as does `src/wa.web/e2e/remote/my-files.spec.ts`. If an existing assertion fails, the production change is wrong; do not edit the test.

| AC | Covered by |
|---|---|
| AC-1 | contract test ×5 ("no aria-hidden ancestor"); existing "finding 2" test for Re-open |
| AC-2 | contract test ×5 (Escape after a second failure, also from body); existing "round 2" tests for Re-open |
| AC-3 | contract test ×5 (focus while pending, after failure, back on the trigger) |
| AC-4 | hook tests; workaround removed in 4c, FilesPage refs in 4d |
| AC-5 | step 1.4 |
| AC-6 | step 6; browser pass by the orchestrator |

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `src/wa.web/src/test/confirmDialogContract.ts` | CREATE | Step 1.1: held responses + shared contract |
| `src/wa.web/src/core/ui/useFocusTrap.test.tsx` | MODIFY | Step 1.2: five tests |
| `src/wa.web/src/features/admin/AdminTransfersPage.test.tsx` | MODIFY | Step 1.3 |
| `src/wa.web/src/features/admin/AdminUsersPage.test.tsx` | MODIFY | Step 1.3 |
| `src/wa.web/src/features/files/FilesPage.test.tsx` | MODIFY | Step 1.3 |
| `src/wa.web/src/features/profile/ProfilePage.test.tsx` | MODIFY | Step 1.3 |
| `src/wa.web/src/features/collections/CollectionDashboardPage.test.tsx` | MODIFY | Step 1.3 |
| `src/wa.web/src/core/ui/useFocusTrap.ts` | MODIFY | Step 2: replace |
| `src/wa.web/src/core/ui/ConfirmDialog.tsx` | CREATE | Step 3 |
| `src/wa.web/src/features/collections/DoneConfirmDialog.tsx` | MODIFY | Step 4a: replace |
| `src/wa.web/src/features/collections/CollectionDashboardPage.tsx` | MODIFY | Step 4b |
| `src/wa.web/src/features/collections/ReopenCollection.tsx` | MODIFY | Step 4c |
| `src/wa.web/src/features/files/FilesPage.tsx` | MODIFY | Step 4d |
| `src/wa.web/src/features/profile/DangerZone.tsx` | MODIFY | Step 4d |
| `src/wa.web/src/features/admin/AdminTransfersPage.tsx` | MODIFY | Step 4d |
| `src/wa.web/src/features/admin/AdminUsersPage.tsx` | MODIFY | Step 4d |
| `src/wa.web/src/index.css` | MODIFY | Step 5 |

Where the code to change sits today:
- FilesPage: `DeleteConfirmDialog` :33-75, `deleting` :105, Escape effect :146-152, `confirmDelete` :271-298, dialog render near :510.
- DangerZone: `deleting` :22, Escape effect :25-31, `close`/`confirm` :33-50, dialog :57-76.
- AdminTransfersPage: `deleting` :53, Escape effect :57-63, `confirmDelete` :120-138, dialog :259-277.
- AdminUsersPage: `deleting` :48, Escape effect :52-58, `confirmDelete` :123-141, dialog :263-281.
- CollectionDashboardPage: `closeConfirm` near :242, dialog :397-407.

After 4d the failure path of every confirm function must still end in its set-error call, for example in DangerZone:

```tsx
  async function confirm(): Promise<void> {
    setError(null)
    try {
      const res = await fetch(ME_BASE, { method: 'DELETE', credentials: 'include', headers: { traceparent: getTraceParent() } })
      if (!res.ok) throw new Error(i18n.t('profile.error.deleteAccountFailed'))
      onDeleteAccount()   // App clears session + navigates to / — this component unmounts here; no state after.
    } catch {
      setError(i18n.t('profile.error.deleteAccountFailed'))
    }
  }
```

## Open Questions / Risks

- jsdom keeps focus on a button that becomes `disabled`; browsers do not. The contract therefore also asserts "not disabled". The orchestrator's browser pass should check focus while pending in Chromium.
- Safari does not focus a clicked button, so a trigger opened by mouse there is not recorded and focus returns to body. Existing behaviour, not changed.
- After a *successful* admin force-delete the table is replaced by "Loading…", so the trigger disappears and focus ends on body. Existing behaviour, outside the ACs; possible follow-up.
- `verify_plan.py` reports the accent and danger tokens as missing because it only reads `index.css`; they are defined in `src/wa.web/src/styles/tokens.css:13` and `:18`. False positive.
- Docs: no spec, UI-Reference or REPO-FACTS line states the old behaviour; nothing to update beyond the usual close-out.
