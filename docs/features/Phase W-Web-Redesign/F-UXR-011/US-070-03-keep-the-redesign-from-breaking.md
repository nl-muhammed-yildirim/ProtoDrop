# US-070-03 — Keep the redesign from breaking

**Feature:** F-UXR-011 — Redesign Release Quality | **Status:** pending

---

**Story:** As the team, I want end-to-end checks for the main journeys, so that later work does not undo this.
**Actor:** team.
**Mockup:** `docs/design/web-redesign/Main.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [ ] F-UXR-002 to F-UXR-010

## Acceptance criteria

```gherkin
# AC-070-3.1
Given CI
  Then send, receive, sign in, My files and plan journeys run at 390 px and 1280 px

# AC-070-3.2
Then the landing bundle and font stay within the TA-8.4 budget
```

## Edge cases

- **EC-070-3.1:** No screenshot comparison unless it is stable in CI; assert layout facts instead.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/e2e/`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-070-03-01 — Journey E2E at two widths (estimate 5)
- T-070-03-02 — Performance budget check (estimate 2)

## Links

- Feature: `F-UXR-011-redesign-release-quality.md` (FR-070-3)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
