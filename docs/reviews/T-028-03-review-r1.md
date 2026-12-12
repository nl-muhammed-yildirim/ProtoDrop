# T-028-03 — review round 1

**Verdict:** FAIL — 1 major, 4 minor (Opus reviewer, 2026-12-12). PR #904, commits `0a52aff..1994368`. Every AC is met and all gates that were run are green.

## Findings

1. **[major] A due date in the last 7 days of year 9999 permanently breaks the collection.** `src/wa.application/UseCases/Collections/CollectionDueAt.cs:12-18`, `ReopenCollectionHandler.cs:39`, `src/wa.api/Endpoints/CollectionEndpoints.cs:144`, `src/wa.domain/Collections/CollectionLifecycle.cs:36`.
   `GraceEndsAtUtc(due)` overflows `DateTime` after the store has committed and the event is out. Reproduced with `{"dueAt":"9999-12-31T22:59:59.999Z"}` (what the SPA sends for 31-12-9999): the re-open returns 500, then the owner's `GET …/entries` and the public `GET` return 500, and a second re-open is a no-op, so the owner cannot repair it. Create uses the same parser (same defect by reading the code).
   **Done when:**
   - a date whose grace end is not representable is refused in the shared `CollectionDueAt.Parse` with 400 VALIDATION field `dueAt`, before any write, for re-open and create;
   - the rule derives from `CollectionLifecycle.DueGrace` and `DateTime.MaxValue`, not from an invented limit;
   - unit tests cover the boundary (last representable date accepted, one tick later refused), and endpoint tests for re-open and create prove 400, with the row unchanged and no event for re-open;
   - the SPA never answers such a date with "Pick today or a later date.".
2. **[minor] The confirm dialog sits inside `aria-hidden="true"`.** `src/wa.web/src/features/collections/ReopenCollection.tsx:20`. The backdrop wraps the `role="dialog"` element, so assistive technology cannot see it.
   **Done when:** the attribute is gone from this component and a test asserts that the dialog has no `aria-hidden` ancestor. The older copies (`DoneConfirmDialog`, FilesPage, DangerZone, admin) are out of scope.
3. **[minor] Keyboard focus is lost after a failed re-open in the dialog.** `ReopenCollection.tsx:15-29`, `:47-56`. Disabling the clicked button drops focus to `<body>`, and Escape no longer closes the dialog.
   **Done when:** focus is back inside the dialog after a failure and Escape closes it, with a test.
4. **[minor] A half-typed date is treated as "no date".** `ReopenCollection.tsx:58-67`. With only the month typed, `value === ''` and `validity.badInput === true`; submit opens the "stays open" dialog and the typed part is dropped.
   **Done when:** `badInput` shows the inline date error instead of the dialog, with a test.
5. **[minor] The calendar icon is almost invisible in the dark theme.** `ReopenCollection.tsx:80`, `.cc-input` in `src/wa.web/src/index.css:3091`.
   **Done when:** the picker icon is clearly visible in dark (explicit dark theme and system dark), for example with `color-scheme: dark` on `.cc-input` date inputs; light is unchanged.

## AC / EC coverage

| ID | Test |
|---|---|
| AC-028-3 | `Run_GraceEnded_ClosesAtBoundary_WithClosedAt`, `IsGraceOver_*`, CollectPage closed case |
| AC-028-4 | `Closed_NoDate_OpenAgain_ContributorCanSubmit`, dashboard re-open cases |
| AC-028-5 | `Run_Twice_SameWindow_OneClose`, `Run_TwoHostsConcurrently_ClosedOnce` |
| EC-028-2 | `Run_AfterOutage_OpenGoesThroughPastDueToClosed` |
| EC-028-3 / EC-026-2 | `ClosesDuringCopy_EntryDeclined_EC028_3`, `ClosedBetweenDraftAndFinalize_201Declined_EntryKept` |
| EC-028-4 | `PastDue_FutureDate_Open_AndTimerLeavesIt`, `Reopen_PastDueWithFutureDate_StaysOpen_ThenFollowsTheNewDate` |
| EC-028-5 | `ReopenThreeTimes_ThreeEvents` |
| Re-open stays Open | `Reopen_WithoutDate_StaysOpenAcrossRuns` |
| Closed stays viewable | `ClosedCollection_StillListsEntries_StatusClosed`, `ClosedCollection_EntryStatusStillChanges`, `ClosedCollection_ZipStillWorks` |

## Gates

Domain 341/341, application 1107/1107, workers 126/126, targeted integration 113/113 (7 collection classes), vitest 1667/1667; lint, build, format, tokens, contrast and PII pass. The full `api.integration` suite was **not** completed (skipped on the owner's instruction).

**Screens:** `docs/reviews/screens/T-028-03/` (Vite with stubbed API data). Neither mockup has a closed state; other differences from the mockups are older and belong to T-068-02-01 / T-068-04-01.
