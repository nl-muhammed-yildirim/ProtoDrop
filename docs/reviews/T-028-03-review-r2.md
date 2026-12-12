# T-028-03 — review round 2

**Verdict:** FAIL — 0 major, 2 minor (Opus reviewer, 2026-12-12). Fix commit `4beaaac` on PR #904.

Round 1 findings 1 (far-future date), 2 (`aria-hidden`), 4 (half-typed date) and 5 (dark date icon) are fixed and verified on a real host and in Chromium. Finding 3 is partly fixed.

## Findings

1. **[minor] Round 1 finding 3, still open: Escape does nothing after a failed re-open.** `src/wa.web/src/features/collections/ReopenCollection.tsx:21`, `:80-84`, with `src/wa.web/src/core/ui/useFocusTrap.ts:53`.
   The trap's effect depends on `containerRef.current`, which is `null` during the first render. It therefore re-runs once, on the `busy=true` render, and keeps that render's `onEscape`, where `busy` is true forever. The same re-run moves focus from Re-open to Cancel, so Enter to retry cancels instead. The current test misses it because its stub answers at once, without a separate pending render.
   **Done when:**
   - after a failure Escape closes the dialog, also after a second failure;
   - Escape, Cancel and the backdrop still do nothing while pending;
   - focus stays on Re-open after a failure;
   - the fix is local to `ReopenCollection.tsx` (the shared `useFocusTrap` serves other dialogs);
   - a test with a delayed POST, flushed separately for the pending state, covers this and fails on `4beaaac`.
2. **[minor] New: focus is lost after a refused or failed re-open with a date.** `ReopenCollection.tsx:95`. The form's Re-open button uses `disabled={busy}`, so focus drops to `<body>`.
   **Done when:** focus stays on the button (`aria-disabled`, with the same dimmed look), a double submit still sends one POST, and a test with a delayed response covers it.

## Gates

Domain 342/342, application 1115/1115, workers 126/126, targeted integration 44/44 (re-open, create, timer), vitest 1673/1673; lint, build, format, tokens, contrast and PII pass. The full `api.integration` suite was not run (owner's instruction).
