# CHORE-schedulecontrol-flaky-test — ScheduleControl test teardown

Issue #944 (found in #927 review, round 3). Branch `feature/CHORE-schedulecontrol-flaky-test`. Web tests only (src/wa.web). No spec, no AC-/EC- IDs; the issue's "Done" list is the acceptance list.

## Goal

`ScheduleControl.test.tsx` unmounts every React root it creates, so no plan-read promise can call setState after the jsdom environment is gone. **Exit check:** AC-1…AC-3 below.

### Acceptance (from issue #944 "Done")

- **AC-1** `npx vitest run src/features/sender/ScheduleControl.test.tsx` exits 0 with no unhandled errors, 5 runs in a row.
- **AC-2** Full `npm run test:run` exits 0, 3 runs in a row.
- **AC-3** `docs/AGENT.md` §4 web gates green (lint, test:run, build, theme-tokens, contrast, telemetry-pii).

## Design & Decisions

### Root cause (reproduced 2026-12-21, main checkout, identical file content)

Single-file run: 13/13 pass, `Errors 1 error`, exit 1:

```
ReferenceError: window is not defined
 ❯ getCurrentEventPriority node_modules/react-dom/cjs/react-dom.development.js:10993:22
 ❯ dispatchSetState ...
 ❯ src/features/sender/ScheduleControl.tsx:55:7
This error was caught after test environment was torn down.
```

- The component already guards late resolutions: `alive` ref set false in the unmount cleanup (`src/wa.web/src/features/sender/ScheduleControl.tsx:43-49`), checked before setState (`ScheduleControl.tsx:53-55`).
- The guard never fires in the test: `renderClient` (`ScheduleControl.test.tsx:24-30`) and `renderStore` (`ScheduleControl.test.tsx:163-168`) call `createRoot(host)` but never `root.unmount()`. Both `afterEach` hooks (`ScheduleControl.test.tsx:53`, `:156`) only clear `document.body.innerHTML`. Removing the DOM does not unmount React, so alive.current stays true.
- `loadSchedulingPlan` (`src/wa.web/src/features/sender/schedule.ts:54-69`) awaits fetch, then `res.json()`: more microtask hops than the tests' two `flush()` calls (`ScheduleControl.test.tsx:49`). In at least one test the `.then` at `ScheduleControl.tsx:53` runs after the file finishes and the environment is torn down, hits `setAllowed`, and React reads `window`. The "not wrapped in act(...)" warnings in the same run come from the same late updates.

### Decisions

| # | Decision | Why |
|---|---|---|
| D1 | Fix in the test, not the component. Track every created root; unmount all of them inside `act` in both `afterEach` hooks, before `document.body.innerHTML = ''`. | The component cleanup is correct and runs in the browser on unmount (no user-visible change, issue scope). The leak is a test harness that never unmounts. Unmount sets alive.current = false, so any later resolution returns at line 54: the error becomes impossible, not just less likely. |
| D2 | No fake-timer change. | The file uses no timers (`vi.useFakeTimers` absent); the late work is a promise chain. |
| D3 | No extra `flush()` calls, no assertion edits. | Waiting longer is timing-dependent; unmount is deterministic. Existing assertions stay byte-identical. |
| D4 | Module-level `roots: Root[]` array, shared by both helpers. | One list, cleared in each `afterEach`; `Root` type comes from `react-dom/client` (already imported, line 3). No new package (TA-17 untouched). |

## Implementation Plan

### Step 1 — Track and unmount roots in `src/wa.web/src/features/sender/ScheduleControl.test.tsx`

1. Line 3: change the import to `import { createRoot, type Root } from 'react-dom/client'`.
2. After line 16 (the IS_REACT_ACT_ENVIRONMENT line), add:
   ```ts
   const roots: Root[] = []

   /** Unmounts every root this file created, so the component's alive guard stops late plan reads (issue #944). */
   function unmountAll(): void {
     act(() => { for (const r of roots.splice(0)) r.unmount() })
   }
   ```
3. `renderClient` (lines 24-30): after `const root = createRoot(host)`, add `roots.push(root)`.
4. `renderStore` (lines 163-168): replace `act(() => { createRoot(host).render(createElement(StoreHarness, { plan, initial })) })` with
   ```ts
   const root = createRoot(host)
   roots.push(root)
   act(() => { root.render(createElement(StoreHarness, { plan, initial })) })
   ```
5. Both `afterEach` hooks (line 53 and line 156): call `unmountAll()` first:
   ```ts
   afterEach(() => { unmountAll(); vi.unstubAllGlobals(); resetFeatureGates(); document.body.innerHTML = '' })
   ```
6. Do not touch `src/wa.web/src/features/sender/ScheduleControl.tsx` or any test body/assertion.

Verify (from src/wa.web, Git Bash), AC-1:
```bash
for i in 1 2 3 4 5; do npx vitest run src/features/sender/ScheduleControl.test.tsx > /dev/null 2>&1; echo "run $i exit $?"; done
npx vitest run src/features/sender/ScheduleControl.test.tsx 2>&1 | grep -E "Tests|Errors|window is not defined"
```
Expect five `exit 0`, `13 passed`, no `Errors` line, no `window is not defined`.

### Step 2 — Full web gate (AC-2, AC-3)

From src/wa.web:
```bash
for i in 1 2 3; do npm run test:run > /dev/null 2>&1; echo "full run $i exit $?"; done
npm run lint && npm run build
node ../../scripts/check-theme-tokens.mjs && node ../../scripts/check-contrast.mjs
node ../../scripts/check-telemetry-pii.mjs && node ../../scripts/check-telemetry-pii.mjs selftest
```
No .NET change, so the dotnet gates are not affected (run only if the orchestrator requires the full §4 gate).

### Step 3 — Commit

`git add src/wa.web/src/features/sender/ScheduleControl.test.tsx` then commit `fix: CHORE-schedulecontrol-flaky-test unmount ScheduleControl test roots (#944)`.

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `src/wa.web/src/features/sender/ScheduleControl.test.tsx` | MODIFY | Import `Root` type; module-level `roots` + `unmountAll()`; push roots in `renderClient` and `renderStore`; call `unmountAll()` first in both `afterEach` hooks. |

#### Existing code — `src/wa.web/src/features/sender/ScheduleControl.test.tsx`

Lines 1-30:
```ts
// @vitest-environment jsdom
import { act, createElement, useState } from 'react'
import { createRoot } from 'react-dom/client'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { resetFeatureGates, useFeatureGateStore } from '../../core/features/featureGates'
import ScheduleControl from './ScheduleControl'
import type { SendMode } from './ScheduleControl'
import type { ScheduleError, SchedulingInfo } from './schedule'

vi.mock('../../core/features/featureGates', async (importOriginal) => {
  const actual = await importOriginal<typeof import('../../core/features/featureGates')>()
  return { ...actual, loadFeatureGates: () => Promise.resolve() }
})

;(globalThis as unknown as Record<string, boolean>).IS_REACT_ACT_ENVIRONMENT = true

function Harness({ error }: { error: ScheduleError | null }) {
  const [mode, setMode] = useState<SendMode>('now')
  const [value, setValue] = useState('')
  return createElement(ScheduleControl, { mode, onModeChange: setMode, value, onValueChange: setValue, error, onWindowChange: () => {} })
}

function renderClient(error: ScheduleError | null = null): HTMLDivElement {
  const host = document.createElement('div')
  document.body.appendChild(host)
  const root = createRoot(host)
  act(() => { root.render(createElement(Harness, { error })) })
  return host
}
```

Lines 51-53 (first describe):
```ts
describe('ScheduleControl', () => {
  beforeEach(() => { resetFeatureGates() })
  afterEach(() => { vi.unstubAllGlobals(); resetFeatureGates(); document.body.innerHTML = '' })
```

Lines 155-168 (second describe — the store-driven block):
```ts
  beforeEach(() => { resetFeatureGates(); useFeatureGateStore.setState({ 'feature.scheduling': true }) })
  afterEach(() => { vi.unstubAllGlobals(); resetFeatureGates(); document.body.innerHTML = '' })

  function StoreHarness({ plan, initial = 'now' }: { plan: SchedulingInfo; initial?: SendMode }) {
    ...
  }
  function renderStore(plan: SchedulingInfo, initial: SendMode = 'now'): HTMLDivElement {
    const host = document.createElement('div')
    document.body.appendChild(host)
    act(() => { createRoot(host).render(createElement(StoreHarness, { plan, initial })) })
    return host
  }
```

Context: the component guard that the unmount activates (do not edit) — `src/wa.web/src/features/sender/ScheduleControl.tsx:43-59`:
```ts
  const alive = useRef(true)

  useEffect(() => {
    alive.current = true
    void loadFeatureGates()
    return () => { alive.current = false }
  }, [])

  useEffect(() => {
    if (!gateOn || storeDriven) return
    void loadSchedulingPlan().then((p) => {
      if (!alive.current) return
      setAllowed(p.allowed)
      ...
```

Unmount inside `act` is required: IS_REACT_ACT_ENVIRONMENT = true (line 16), so an unmount outside act logs a warning. `roots.splice(0)` empties the array so a test never unmounts a root twice.

## Open Questions / Risks

- **R1** AC-2 (full suite 3x green) can fail for a different flaky file. That is outside this chore: record the file name and open a new chore, do not widen this fix.
- **R2** The worktree src/wa.web/node_modules is incomplete (`@vitejs/plugin-react` missing, vitest startup error). Run `npm ci` in src/wa.web before Step 1.
- **R3** The "not wrapped in act(...)" stderr warnings may remain for updates that land inside a test after its two flushes. They do not fail the run and are not in the Done list; leave them.
