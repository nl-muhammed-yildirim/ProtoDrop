# T-037-01 review — round 1

**Verdict:** FAIL (1 major, 1 minor). Reviewed sha: 4a80d392 (PR #964, branch feature/T-037-01).

## Findings

1. **[major] `src/wa.web/src/index.css:3988`** — `.al-tile-btn { touch-action: pan-y; }` blocks pinch-zoom for any gesture that starts on a tile. On a phone the grid is one full-width column, so page zoom is blocked over almost the whole album (WCAG 1.4.4 regression).
   - Done looks like: `touch-action: pan-y pinch-zoom;`, comment updated to say the sideways swipe reaches the handler and zoom stays enabled.

2. **[minor] `src/wa.web/src/features/albums/AlbumPage.tsx:37`** — `void loadGrid()` leaves a rejected chunk import unhandled on flaky networks, logging a second "Uncaught (in promise)" error.
   - Done looks like: `void loadGrid().catch(() => undefined)`. `lazy(loadGrid)` still surfaces the real failure.

## AC coverage

| ID | Code | Test |
|---|---|---|
| AC-037-1 | AlbumPage.tsx:36-40 (prefetch), AlbumGrid.tsx:112-125 | AlbumGrid.test.tsx:158,166; albumSwipe.test.ts. TTI p95 manual / TA-15 |
| EC-037-1 | AlbumGrid Tile onError fallback (unchanged) | AlbumGrid.test.tsx:53,110 |
| FR-037-1 | AlbumGrid.tsx:112-121; albumSwipe.ts:8-10 | AlbumGrid.test.tsx:158-171 |
| FR-037-4 | AlbumPage.tsx:89-92; index.css:3996-4000,4101-4112 | AlbumPage.test.tsx:231,239 |
| FR-037-5 | AlbumPage.tsx:10-11; AlbumGrid.tsx:125 | manual pass |
| Decision A | GetPublicAlbumHandler.cs:30; AlbumEndpoints.cs:110; publicAlbum.ts:65-78 | GetPublicAlbumHandlerTests x3; WaTelemetryReporterTests; TelemetryEventsTests; AlbumEndpointTests.PublicGet_MobileFlag_SameBody; publicAlbum.test.ts:43,52 |

## Gates

- `python scripts/gate.py --integration AlbumEndpointTests`: all PASS (domain 370/370, application 1326/1326, workers 135/135, web 2260/2260, AlbumEndpointTests 14/14, lint/build/budget/format/theme/contrast/pii).
- CI on 4a80d392: green except `web` (pending when reviewed).

## Notes (not findings)

- Design fidelity skipped: no album-grid mockup in docs/design/web-redesign/.
- 96 px `scroll-margin-top` is the plan R2 estimate.
- Manual exit check (iPhone 12 profile, Fast 4G, 50 images) not yet recorded.
