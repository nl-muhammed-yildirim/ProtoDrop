# US-063-01 — Provide the close date to the recipient page

**Feature:** F-UXR-004 — Recipient Page | **Status:** pending

---

**Story:** As a recipient, I want the page to know when the link closes, so that it can tell me.
**Actor:** recipient.
**Mockup:** `docs/design/web-redesign/Recipient.dc.html` (styles: `docs/design/web-redesign/pd.css`)

## Blocked by

- [x] D-32 (confirmed 2026-12-05): add the expiry instant to the public transfer response

## Acceptance criteria

```gherkin
# AC-063-1.1
Given an active transfer
  When the page loads it
  Then the response includes the expiry as an ISO UTC instant

# AC-063-1.2
Given an expired, download-limit or not-found transfer
  Then the response body is unchanged

# AC-063-1.3
Then existing properties keep their names and meaning
```

## Edge cases

- **EC-063-1.1:** A scheduled transfer returns its real expiry.
- **EC-063-1.2:** Terminal bodies gain no new data.

## Technical notes

Likely files (the Architect confirms them in the plan):

- `src/wa.application/UseCases/Transfers/GetPublicTransferResult.cs`
- `src/wa.application/UseCases/Transfers/GetPublicTransferHandler.cs`
- `src/wa.api/Endpoints/PublicTransferEndpoints.cs`
- `src/wa.web/src/features/recipient/RecipientStore.ts`
- `docs/03-technical-architecture.md`

## Definition of done

- [ ] Where UI or copy changes: all 8 locale files (key parity), light and dark theme, 390 px and 1280 px without overflow, keyboard pass with visible focus
- [ ] Test gate in docs/AGENT.md section 4 green

## Tasks

- T-063-01-01 — API: expiry on the active public response (estimate 2)
- T-063-01-02 — Client: read the expiry (estimate 1)

## Links

- Feature: `F-UXR-004-recipient-page.md` (FR-063-1)
- Design: `docs/design/WEB-REDESIGN-proposal.md`, `docs/UI-Reference.md`
