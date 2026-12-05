# F-UXR-005 — Send Flow

**Priority:** P1 | **Phase:** W — Web redesign
**Spec source:** `docs/design/WEB-REDESIGN-proposal.md` | **Architecture:** TA-8 (web client), TA-4.2 (API changes where a story names one)
**Status:** pending

---

## Description

Senders see progress, describe the transfer, and leave with a link they trust.

## Functional requirements

| ID | Requirement |
|---|---|
| FR-064-1 | Follow my upload and fix failures (US-064-01): As a sender, I want total and per-file progress with clear failures, so that I know what is happening. Binding detail: AC-064-1.* and EC-064-1.*. |
| FR-064-2 | Describe my transfer clearly (US-064-02): As a sender, I want a clear form for recipients, name, note, password and time, so that I send it right the first time. Binding detail: AC-064-2.* and EC-064-2.*. |
| FR-064-3 | Leave with a link I trust (US-064-03): As a sender, I want a confirmation with the link and close date, so that I know it worked. Binding detail: AC-064-3.* and EC-064-3.*. |
| FR-064-4 | Send a transfer again in the same design (US-064-04): As a signed-in sender, I want re-send to look like sending, so that I do not learn a second screen. Binding detail: AC-064-4.* and EC-064-4.*. |
| FR-064-5 | Fill in details while files upload (US-064-05): As a sender of large files, I want to fill in details during upload, so that I do not wait for a progress bar. Binding detail: AC-064-5.* and EC-064-5.*. |

## Acceptance criteria

- **AC-064-1.1:** Given files upload, then I see total progress, bytes, and a bar per file
- **AC-064-1.2:** Given one file fails, then only that row shows the problem and Retry
- **AC-064-1.3:** When I add more files before sending, then they join the same list
- **AC-064-2.1:** Given the form, then every field has a label, helper and linked error
- **AC-064-2.2:** Given a Free plan, then scheduling is visible, unavailable, and links to plans
- **AC-064-2.3:** Then the helper states the recipient limit from my plan and the note counter follows the limit
- **AC-064-3.1:** Given I sent or chose link only, then the heading says which, with the link, Copy, day strip and close date
- **AC-064-3.2:** Given a scheduled send, then it says when emails go out and that the link already works
- **AC-064-3.3:** Given I am a guest, then I see one quiet invitation to create an account
- **AC-064-4.1:** Given files exist, then re-send shows the details form with the original values and file summary
- **AC-064-4.2:** Given files were deleted, then I am told and can upload again
- **AC-064-4.3:** Given loading fails, then I can retry
- **AC-064-5.1:** Given an upload runs, when I fill in details, then nothing is lost when it finishes
- **AC-064-5.2:** When I press Send early, then the transfer is sent once all files are done
- **AC-064-5.3:** Given a file fails, then Send does not happen until I retry or remove it

## Edge cases

| ID | Case / rule |
|---|---|
| EC-064-1.1 | Limit messages name the limit and the fix |
| EC-064-1.2 | Progress announcements keep the existing throttle |
| EC-064-1.3 | Remove is unavailable for a file while today's engine cannot cancel it |
| EC-064-2.1 | Paste with commas, spaces and new lines still parses |
| EC-064-2.2 | First invalid field receives focus on submit |
| EC-064-3.1 | Copy fallback keeps working without clipboard permission |
| EC-064-3.2 | Signed-in users never see the invitation |
| EC-064-4.1 | Password is never shown or pre-filled |
| EC-064-5.1 | Finalize stays idempotent |
| EC-064-5.2 | Limits errors at finalize keep what I typed |
| EC-064-5.3 | Navigating away warns while work is unsaved |

## Decisions needed before planning

- [x] D-35 (confirmed 2026-12-05): start uploading and fill in recipient details at the same time (flow change)

## Rules

- No new npm or NuGet package. Limits and prices are never literals (golden rule 2).
- The mockup is the visual target; the specs win where they differ. Copy must be true for the person reading it.
- Definition of done per story:
  - Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
  - Test gate in docs/AGENT.md section 4 green

## User stories

| ID | Story | File |
|---|---|---|
| US-064-01 | Follow my upload and fix failures | `US-064-01-follow-my-upload-and-fix-failures.md` |
| US-064-02 | Describe my transfer clearly | `US-064-02-describe-my-transfer-clearly.md` |
| US-064-03 | Leave with a link I trust | `US-064-03-leave-with-a-link-i-trust.md` |
| US-064-04 | Send a transfer again in the same design | `US-064-04-send-a-transfer-again-in-the-same-design.md` |
| US-064-05 | Fill in details while files upload | `US-064-05-fill-in-details-while-files-upload.md` |
