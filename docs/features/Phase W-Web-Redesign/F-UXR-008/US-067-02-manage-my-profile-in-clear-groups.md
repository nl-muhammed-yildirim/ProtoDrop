# US-067-02 — Manage my profile in clear groups

**Feature:** F-UXR-008 — Account Pages | **Status:** pending

---

**Story:** As an account owner, I want settings grouped with a preview of what recipients see, so that I change the right thing.
**Actor:** account owner.
**Mockup:** `docs/design/web-redesign/Profile.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [ ] US-061-03

## Acceptance criteria

```gherkin
# AC-067-2.1
Given my profile
  Then groups are: what recipients see, language and appearance, email, data, delete

# AC-067-2.2
Given branding is in my plan
  Then the preview follows name, organization and logo

# AC-067-2.3
Given it is not
  Then the lock explains it and links to plans
```

## Edge cases

- **EC-067-2.1:** Sections hidden by a feature gate leave no empty group.
- **EC-067-2.2:** Delete keeps its confirmation and GDPR lines.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.web/src/features/profile/`
- `src/wa.web/src/core/i18n/locales/*.json`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-067-02-01 — Profile layout and recipient preview (estimate 5)

## Links

- Feature: `F-UXR-008-account-pages.md` (FR-067-2)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
