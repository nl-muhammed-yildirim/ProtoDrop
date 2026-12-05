# F-UXR-004 — Recipient Page

**Priority:** P1 | **Phase:** W — Web redesign
**Spec source:** `docs/design/WEB-REDESIGN-proposal.md` | **Architecture:** TA-8 (web client), TA-4.2 (API changes where a story names one)
**Status:** pending

---

## Description

Recipients see who sent what, how long they have, and one clear action.

## Functional requirements

| ID | Requirement |
|---|---|
| FR-063-1 | Provide the close date to the recipient page (US-063-01): As a recipient, I want the page to know when the link closes, so that it can tell me. Binding detail: AC-063-1.* and EC-063-1.*. |
| FR-063-2 | See who sent what and how long I have (US-063-02): As a recipient, I want sender, note, files and time left on one screen, so that I can download with confidence. Binding detail: AC-063-2.* and EC-063-2.*. |
| FR-063-3 | Download easily on my phone (US-063-03): As a recipient on a phone, I want the download button always within reach, so that I do not have to scroll. Binding detail: AC-063-3.* and EC-063-3.*. |
| FR-063-4 | Know what to do when a link does not work (US-063-04): As a recipient, I want password, closed, limit and error screens to say what happened and what to do next. Binding detail: AC-063-4.* and EC-063-4.*. |

## Acceptance criteria

- **AC-063-1.1:** Given an active transfer, when the page loads it, then the response includes the expiry as an ISO UTC instant
- **AC-063-1.2:** Given an expired, download-limit or not-found transfer, then the response body is unchanged
- **AC-063-1.3:** Then existing properties keep their names and meaning
- **AC-063-2.1:** Given an active transfer, then I see the sender headline, organization, note, day strip with date, and each file with size
- **AC-063-2.2:** Given two or more files within the zip limit, then Download all shows the total size and is the only primary button
- **AC-063-2.3:** Given the zip limit is exceeded, then Download all is absent and the existing note explains it
- **AC-063-2.4:** When I download, then preparing, failure and growth prompt behave as before
- **AC-063-3.1:** At 390 px, then Download all is fixed at the bottom and never covers the last file or the ad slot
- **AC-063-3.2:** Then each file button is at least 44 px and has the file name in its accessible name
- **AC-063-4.1:** Given each state (password, wrong password, expired, download limit, not found, rate limited, server error), then the screen has one heading, one explanation and one action
- **AC-063-4.2:** Given an error with a correlation id, then the reference is shown
- **AC-063-4.3:** Then an unknown link and a deleted link stay indistinguishable

## Edge cases

| ID | Case / rule |
|---|---|
| EC-063-1.1 | A scheduled transfer returns its real expiry |
| EC-063-1.2 | Terminal bodies gain no new data |
| EC-063-2.1 | Missing sender name, note, logo or expiry each leave no gap |
| EC-063-2.2 | File names of 255 characters do not break the layout |
| EC-063-2.3 | The ad slot collapses when empty or off |
| EC-063-3.1 | Safe-area inset is respected |
| EC-063-3.2 | With one file the fixed button downloads that file |
| EC-063-4.1 | Server-provided details still win over client copy where TA-4.1.3 says so |
| EC-063-4.2 | Wrong password is announced and focus returns to the field |

## Decisions needed before planning

- [x] D-32 (confirmed 2026-12-05): add the expiry instant to the public transfer response

## Rules

- No new npm or NuGet package. Limits and prices are never literals (golden rule 2).
- The mockup is the visual target; the specs win where they differ. Copy must be true for the person reading it.
- Definition of done per story:
  - Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
  - Test gate in docs/AGENT.md section 4 green

## User stories

| ID | Story | File |
|---|---|---|
| US-063-01 | Provide the close date to the recipient page | `US-063-01-provide-the-close-date-to-the-recipient-page.md` |
| US-063-02 | See who sent what and how long I have | `US-063-02-see-who-sent-what-and-how-long-i-have.md` |
| US-063-03 | Download easily on my phone | `US-063-03-download-easily-on-my-phone.md` |
| US-063-04 | Know what to do when a link does not work | `US-063-04-know-what-to-do-when-a-link-does-not-work.md` |
