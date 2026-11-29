# US-065-02 — Filter, search and start from empty

**Feature:** F-UXR-006 — My Files | **Status:** pending

---

**Story:** As an owner, I want filters, search and a helpful empty page, so that I find or start quickly.
**Actor:** owner.
**Mockup:** `docs/design/web-redesign/Files.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [ ] US-065-01

## Acceptance criteria

```gherkin
# AC-065-2.1
Given filters and search
  Then they behave as today in the new layout

# AC-065-2.2
Given no transfers
  Then I see what will appear here and Choose files

# AC-065-2.3
Given no match
  Then the query is repeated and Clear search is offered
```

## Edge cases

- **EC-065-2.1:** Paging keeps filter and query.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/features/files/FilesPage.tsx`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-065-02-01 — Toolbar, paging and empty states (estimate 3)

## Links

- Feature: `F-UXR-006-my-files.md` (FR-065-2)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
