# CHORE-dialog-a11y — review round 1

**Verdict:** FAIL — 1 major, 4 minor, of which 2 are older and deferred (Opus reviewer, 2026-12-12). PR #907, commits `60643cc..92f0f2f`.

## Findings to fix

1. **[major] In Safari focus does not return to the trigger when the dialog was opened with the mouse.** `src/wa.web/src/core/ui/useFocusTrap.ts:16` and the six triggers. Safari does not focus a clicked button, so the trap records `body`. Reproduced in Playwright WebKit on all six dialogs, with Escape and with Cancel. The earlier browser run opened the dialogs by keyboard only.
   **Fix:** focus the trigger in its own click handler before opening, as `toggle` in `TopBar.tsx` does: Files Delete, both admin Force delete buttons, Delete account, Mark done. For Re-open, focus the submit button only when it was clicked and nothing has focus (`document.activeElement` is body); submitting with Enter from the date field must leave focus on the field.
   **Done when:** the contract test also opens each dialog by `click()` with focus on body and expects the trigger to be focused after Escape and after Cancel; a Re-open test covers the same plus the Enter-from-field case; these fail before the fix.
2. **[minor, regression] A late answer for row A can close row B's dialog.** `src/wa.web/src/features/files/FilesPage.tsx:218-242`, same shape in `AdminTransfersPage.tsx:112` and `AdminUsersPage.tsx:115`. If a list refresh drops row A while its DELETE is pending, A's dialog unmounts and B's can open. A's success then closes B's dialog, and a failure of B is silent.
   **Done when:** the answer for A closes the dialog, sets the error and sets the focus target only if A is still the dialog's target (decided on the current value, not a stale closure); A's success toast and list refresh still happen. One test on FilesPage that fails before the fix; the same guard on both admin pages.
4. **[minor] Stale comments.** `AdminTransfersPage.tsx:26,52`, `AdminUsersPage.tsx:24,47` still describe the confirm modal by its "DangerZone" / "AdminTransfersPage" precedent.
   **Done when:** they name the shared ConfirmDialog.

## Deferred (identical on develop)

3. **[minor] Mark done after a resync removed the row.** `CollectionDashboardPage.tsx:400-403`: a second Confirm sends nothing and the old alert stays; if the row is already Done its trigger is gone and focus drops to body. For T-068-02-01 (dashboard redesign).
5. **[minor] Focus ends on body after a successful admin force-delete**, because the refetch removes the trigger and there is no fallback target. For T-069-02-01 and T-069-03-01 (admin redesign).

## AC coverage

| AC | Result |
|---|---|
| AC-1, AC-2, AC-4, AC-5, AC-6 | Met |
| AC-3 | Partial: not for a mouse open in WebKit (finding 1) |

## Gates

Lint, build and vitest 1686/1686 pass. With develop's production files exactly the 8 planned tests fail. `verify_plan.py` reports `--accent` and `--danger`: false positive, they are defined in `styles/tokens.css`.
