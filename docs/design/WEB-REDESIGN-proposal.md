# Web redesign: proposal and rollout

**Date:** 2026-11-29. **Status:** proposal, nothing decided. **Mockups:** `docs/design/web-redesign/` (CSS: `pd.css`).

## 1. What is wrong today

| # | Finding | Evidence |
|---|---|---|
| 1 | No link to My Files in the top bar or account menu, although UI-Reference §5.1 requires one. Users must type `/files`. | `src/wa.web/src/core/TopBar.tsx` |
| 2 | The wordmark is plain text, so there is no way home from any page. | same |
| 3 | White text on the primary button is 3.57:1 (light) and 2.81:1 (dark). AA needs 4.5:1. The contrast script carries this as an exception. UI-Reference says ~4.8:1, which is wrong. | `scripts/check-contrast.mjs` |
| 4 | The recipient page client does not read or show an expiry date. | `src/wa.web/src/features/recipient/` |
| 5 | The landing page states no size limit, no expiry and no price. "Upgrade" shows no price and no plan comparison. | `DropZone.tsx`, `PlanPage.tsx` |
| 6 | Browser tab title is `wa.web`. | `src/wa.web/index.html` |
| 7 | `/account` shows the sign-in form to a signed-in user. | observed in the running app |

## 2. Competitors (read 2026-11-29)

| | ProtoDrop | WeTransfer | SwissTransfer | Smash |
|---|---|---|---|---|
| Free size | 5 GB per transfer | 3 GB per month, 10 transfers | 50 GB per transfer | 2 GB per transfer; larger goes to a slower queue |
| Free expiry | 7 days | up to 3 days | up to 30 days | 7 days |
| Entry paid price | $9 a month | €8 (Starter), €23 (Ultimate) | not on the page read | not readable |
| Content we lack | - | price table, FAQ, safety answer | 3-step guide, data location, FAQ | comparison table, reviews, FAQ |

Sources: wetransfer.com/pricing, swisstransfer.com/en, fromsmash.com/pricing. TransferNow and Dropbox pages could not be read.

**Position:** do not claim the biggest size, because SwissTransfer wins that. Claim clarity: both sides always see when the link closes and when the files are deleted.

## 3. Design direction

- **One signature:** the day strip. One cell per day, amber on the last day. Same element on landing, link, recipient, My files and collections. Always paired with a text date.
- **Type:** Schibsted Grotesk (OFL, self-hosted woff2) for headings, system stack for body. Within UI-Reference §2 and CSP `font-src 'self'`. No package.
- **Accent:** `#1F5FD6` light with white text (5.73:1), `#8FB4FF` dark with ink text (8.76:1).
- **No new npm or NuGet package.**

## 4. Decisions needed from the owner

```
DECISION: Change brand accent D-10 from #4185F4 to #1F5FD6 (dark #8FB4FF with dark button text)?
CONTEXT: Today's primary button fails WCAG AA in both themes.
OPTIONS:
  A) Change it. Removes the contrast exceptions; the script and its gate must be updated.
  B) Keep #4185F4. No brand change, AA failure stays.
RECOMMEND: A, it keeps the hue and fixes the failure.
DECIDED: A, 2026-11-29 (D-30)
BLOCKS: none (was US-061-01)
```

```
DECISION: Allow content below the drop zone on the landing page?
CONTEXT: UI-Reference §5.1 and product analysis §10 say no hero and no feature grid.
OPTIONS:
  A) Allow it. The drop zone stays the first screen; content is below it.
  B) Keep landing empty. Only size and expiry text is added inside the drop zone.
RECOMMEND: A, the three competitor pages read all have a FAQ and state their limits and security.
BLOCKS: F-UXR-003 (US-062-02 to US-062-05)
```

```
DECISION: Add expiry (UTC) to the public transfer response?
CONTEXT: The recipient day strip needs it. The client does not read one today; the architect must confirm the API shape.
OPTIONS:
  A) Add it. Public data grows by one field.
  B) Do not. The recipient page ships without the strip.
RECOMMEND: A, it is the core of the direction.
BLOCKS: US-063-01
```

Facts still missing: storage region, privacy page, terms page, public domain. They are visible placeholders in the mockups.

## 5. Rollout

Superseded by the board: 11 features, 42 stories, 51 tasks in milestone `Phase W-Web-Redesign` (issues #739 to #842). Specs: `docs/features/Phase W-Web-Redesign/`. Mockup sources: `docs/design/web-redesign/`.

Order: F-UXR-001 navigation and F-UXR-002 foundation first; then F-UXR-004 recipient, F-UXR-005 send, F-UXR-006 My files; F-UXR-007 plans before the landing plan table in F-UXR-003; then account, collect, admin; F-UXR-011 last.

Further decisions found while writing the stories: D-33 (expose plan limits and prices to the client), D-34 (collector name and due date on the public collection page), D-35 (details during upload). The three above are D-30, D-31 and D-32.

## 6. Skills

Already installed and enough: `frontend-design`, `design-skills:*` (ux-writing, accessibility-audit, design-critique), `design:design-handoff`, `react-best-practices`, Playwright. Nothing was downloaded.
