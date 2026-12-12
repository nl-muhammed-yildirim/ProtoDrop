# CHORE-dialog-a11y — review round 2

**Verdict:** PASS — no findings (Opus reviewer, 2026-12-12). Fix commit `e589c85` on PR #907.

Round 1 findings 1, 2 and 4 are fixed. AC-1 to AC-6 are met.

- Finding 1: all six dialogs, opened by mouse, return focus to the trigger after Escape and after Cancel in WebKit and Chromium. Enter in the Re-open date field keeps focus on the field.
- Finding 2: a late success or failure for row A leaves row B's dialog alone, and still works when A's own dialog was reopened (24 browser runs over My Files and both admin pages). Only FilesPage has a unit test for it.
- Gates: lint, build, vitest 1689/1689.

Still deferred, identical on develop: round 1 finding 3 (T-068-02-01) and finding 5 (T-069-02-01, T-069-03-01). Finding 5 also covers this case: a late force-delete success refetches the admin table while another row's dialog is open, and closing that dialog then leaves focus on body.
