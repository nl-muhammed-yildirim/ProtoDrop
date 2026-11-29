# F-UXR-010 — Admin Console

**Priority:** P2 | **Phase:** W — Web redesign
**Spec source:** `docs/design/WEB-REDESIGN-proposal.md` | **Architecture:** TA-8 (web client), TA-4.2 (API changes where a story names one)
**Status:** pending

---

## Description

Operators see problems first and act safely.

## Functional requirements

| ID | Requirement |
|---|---|
| FR-069-1 | See problems first (US-069-01): As an operator, I want failures above totals, so that I act before users notice. Binding detail: AC-069-1.* and EC-069-1.*. |
| FR-069-2 | Find and remove a transfer safely (US-069-02): As a SuperAdmin, I want search and a precise delete confirmation, so that I do not remove the wrong transfer. Binding detail: AC-069-2.* and EC-069-2.*. |
| FR-069-3 | Manage users and flags (US-069-03): As a SuperAdmin, I want users and flags in the same table and form style. Binding detail: AC-069-3.* and EC-069-3.*. |
| FR-069-4 | Review suppressions and erasures (US-069-04): As an operator, I want both lists in the shared style, so that I can answer requests quickly. Binding detail: AC-069-4.* and EC-069-4.*. |

## Acceptance criteria

- **AC-069-1.1:** Given failed or dead-letter items, then Needs attention lists them above totals
- **AC-069-1.2:** Given none, then it says everything is delivered
- **AC-069-1.3:** Then the navigation marks the current screen and stacks at 390 px
- **AC-069-2.1:** Given filters, then results and paging behave as today
- **AC-069-2.2:** When I force-delete, then the dialog names link id and size and the consequence
- **AC-069-2.3:** Given an Operator, then the action is disabled with the reason
- **AC-069-3.1:** Given users, then plan change and force-delete work as today
- **AC-069-3.2:** Given a flag, then the form shows key, value and its effect before saving
- **AC-069-4.1:** Given suppressions, then I can remove an address with confirmation text
- **AC-069-4.2:** Given erasures, then pending, swept and lagging are text and color, and export works

## Edge cases

| ID | Case / rule |
|---|---|
| EC-069-1.1 | Only fields in today's overview response are used |
| EC-069-2.1 | Size and date pairs stay both-or-neither |
| EC-069-2.2 | Already deleted counts as success |
| EC-069-3.1 | Failed plan change reverts the select |
| EC-069-3.2 | Operator restrictions unchanged |
| EC-069-4.1 | Email masking rules unchanged |

## Decisions needed before planning

None.

## Rules

- No new npm or NuGet package. Limits and prices are never literals (golden rule 2).
- The mockup is the visual target; the specs win where they differ. Copy must be true for the person reading it.
- Definition of done per story:
  - Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
  - Test gate in docs/AGENT.md section 4 green

## User stories

| ID | Story | File |
|---|---|---|
| US-069-01 | See problems first | `US-069-01-see-problems-first.md` |
| US-069-02 | Find and remove a transfer safely | `US-069-02-find-and-remove-a-transfer-safely.md` |
| US-069-03 | Manage users and flags | `US-069-03-manage-users-and-flags.md` |
| US-069-04 | Review suppressions and erasures | `US-069-04-review-suppressions-and-erasures.md` |
