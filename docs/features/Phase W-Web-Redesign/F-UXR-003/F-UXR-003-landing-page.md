# F-UXR-003 — Landing Page

**Priority:** P1 | **Phase:** W — Web redesign
**Spec source:** `docs/design/WEB-REDESIGN-proposal.md` | **Architecture:** TA-8 (web client), TA-4.2 (API changes where a story names one)
**Status:** pending

---

## Description

First-time visitors understand size, lifetime, price and safety without leaving the first page.

## Functional requirements

| ID | Requirement |
|---|---|
| FR-062-1 | Know the limit and end date before I upload (US-062-01): As a first-time sender, I want the drop zone to state the size limit and when the link closes, so that I know what I get. Binding detail: AC-062-1.* and EC-062-1.*. |
| FR-062-2 | Understand what happens to my files (US-062-02): As a cautious sender, I want the lifecycle and the recipient view explained, so that I trust the service. Binding detail: AC-062-2.* and EC-062-2.*. |
| FR-062-3 | Compare plans before signing up (US-062-03): As a visitor, I want prices and limits on the landing page, so that I can decide without an account. Binding detail: AC-062-3.* and EC-062-3.*. |
| FR-062-4 | Discover that I can collect files (US-062-04): As a person who needs files from others, I want Collect explained on the landing page, so that I know it exists. Binding detail: AC-062-4.* and EC-062-4.*. |
| FR-062-5 | Find answers, legal pages and my language (US-062-05): As a visitor, I want a FAQ and a footer, so that I can check the basics before sending. Binding detail: AC-062-5.* and EC-062-5.*. |

## Acceptance criteria

- **AC-062-1.1:** Given I open /, then the drop zone shows the size limit from my plan limits and the calculated close date with the day strip
- **AC-062-1.2:** When the limit changes in the registry, then the text changes without a deploy
- **AC-062-1.3:** Given I use the keyboard, then Choose files is the first action in the page content
- **AC-062-2.1:** Given I scroll, then I see when the link works, closes and when files are deleted, matching RETENTION_DAYS and GRACE_DAYS
- **AC-062-2.2:** Then I see a preview of the download page built from text, with no real user data
- **AC-062-2.3:** Then every claim is true for a guest; account-only abilities say so
- **AC-062-3.1:** Given I open Plans, then I see Free, Pro and Business with price and limits from the server
- **AC-062-3.2:** When I choose Pro as a guest, then I sign in first and land on the plan page
- **AC-062-3.3:** At 390 px the table scrolls inside its own box
- **AC-062-4.1:** Given feature.collect is on, then the Collect section shows with its call to action
- **AC-062-4.2:** Given feature.collect is off, then the section and its header link are absent
- **AC-062-4.3:** When a guest activates it, then they sign in first; a Free user sees the plan requirement
- **AC-062-5.1:** Given I scroll to the end, then I see the FAQ, privacy and terms links and a language picker
- **AC-062-5.2:** When a guest picks a language, then the page changes and the choice survives reload
- **AC-062-5.3:** Then no placeholder text is visible in any language

## Edge cases

| ID | Case / rule |
|---|---|
| EC-062-1.1 | No limit value is a literal in code or in a locale file |
| EC-062-1.2 | If limits cannot be loaded, show the guest defaults the client already holds |
| EC-062-1.3 | The drop zone stays the whole first screen at 390 px |
| EC-062-2.1 | Section is absent once files are staged |
| EC-062-2.2 | No security claim that the product does not implement; the reviewer checks each sentence |
| EC-062-3.1 | Prices unavailable: hide amounts, keep limits |
| EC-062-3.2 | Collect row follows feature.collect |
| EC-062-4.1 | The gate state must reach guests without a new environment variable |
| EC-062-5.1 | Blocked content: storage region, privacy page and terms page must come from the owner; leave the item out rather than invent it |
| EC-062-5.2 | Storage for the guest language choice follows the existing client storage rules |

## Decisions needed before planning

- [x] D-36 (confirmed 2026-12-05; was "D-36 (was proposed D-31)"): allow content below the landing drop zone (UI-Reference 5.1 updated)

## Rules

- No new npm or NuGet package. Limits and prices are never literals (golden rule 2).
- The mockup is the visual target; the specs win where they differ. Copy must be true for the person reading it.
- Definition of done per story:
  - Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
  - Test gate in docs/AGENT.md section 4 green

## User stories

| ID | Story | File |
|---|---|---|
| US-062-01 | Know the limit and end date before I upload | `US-062-01-know-the-limit-and-end-date-before-i-upload.md` |
| US-062-02 | Understand what happens to my files | `US-062-02-understand-what-happens-to-my-files.md` |
| US-062-03 | Compare plans before signing up | `US-062-03-compare-plans-before-signing-up.md` |
| US-062-04 | Discover that I can collect files | `US-062-04-discover-that-i-can-collect-files.md` |
| US-062-05 | Find answers, legal pages and my language | `US-062-05-find-answers-legal-pages-and-my-language.md` |
