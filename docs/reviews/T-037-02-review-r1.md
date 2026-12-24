# T-037-02 review — round 1

**PR:** #965 (feature/T-037-02 → develop) · **Reviewed head:** e736b237 · **Issue:** #417 (story #416)
**Plan:** docs/plans/T-037-02-plan.md · **Verdict:** FAIL — 1 finding (major)

## Findings

1. **[major] `src/wa.web/src/index.css:4117` (with `:4125-4129`) — pinch-zoom on the photo is probably blocked.**
   - Problem: `.al-lb { touch-action: none }` stays in effect for pinch-zoom on the image. The media box's `manipulation` rule only resets pan, not pinch-zoom, so EC-037-3 ("native pinch-zoom allowed on the image only") is probably unmet on Chromium. This is plan risk Q2; the manual exit-check pinch step has not been run.
   - Done looks like:
     - `.al-lb { touch-action: pinch-zoom; }` (native pan behind the dialog stays blocked);
     - `.al-lb-top, .al-lb-caption { touch-action: none; }` so pinch is confined to the image area;
     - the media box still allows pinch on the image (keep its existing `manipulation` rule);
     - no change to the JS guards in `AlbumLightbox.tsx:87-90`;
     - unit tests stay green; a CSS gesture cannot be unit-tested, so the outcome is recorded in the PR as a manual check.

## AC coverage (round 1)

| ID | Wiring | Test | Result |
|---|---|---|---|
| AC-037-2 swipe left = next, last wraps to first | AlbumLightbox.tsx:92-101, albumSwipe.ts:283-287 | 'a swipe left shows the next item, and from the last the first (AC-037-2)' | PASS |
| AC-037-2 swipe right = prev, first wraps to last | same | 'a swipe right shows the previous item, from the first the last' | PASS |
| AC-037-2 swipe up closes, grid kept | AlbumLightbox.tsx:99, AlbumGrid.tsx:59, index.css:4117 | 'a swipe up closes the lightbox'; AlbumGrid.test 'a swipe up in the lightbox closes it and the grid is where I left it (US-037-02)' | PASS |
| AC-037-5 video inline with controls; video swipes ignored | AlbumLightbox.tsx:115, :89-90 | 'shows a video inline with controls (AC-037-5)'; 'a swipe that starts on the video does not navigate' | PASS |
| EC-037-3 no navigation during pinch or while zoomed | AlbumLightbox.tsx:87-90 | 'a swipe down, a short move or a two-finger pinch does nothing (EC-037-3)'; 'no swipe while the page is pinch-zoomed (EC-037-3)' | PASS |
| EC-037-3 native pinch-zoom on the photo only | index.css:4115-4129 | none (CSS only) | **FAIL (finding 1)** |
| EC-037-2 very large image via SAS | unchanged US-036-03 path | n/a | PASS |
| FR-037-2 phone layout, Download ≥ 44 px, 0.8 alpha | index.css:4084, :4114-4158 | none (CSS only) | PASS (manual pass pending) |

## Gates

- `verify_plan.py --done docs/plans/T-037-02-plan.md`: CLEAN (0 errors, 0 warnings), exit 0.
- File boundary: only the 7 FILES FOR CODER files plus the plan.
- CI on e736b237: lint-web, lint-dotnet, unit, web, theme-check, contrast-check, pii-check, docker, docker-web, iac, k6-inspect pass; integration skipping (develop PR). Nothing pending or failed.
- Integration classes: not run (web-only diff).
- Design fidelity: n/a (Phase 2, not W-Web-Redesign).

## Open items (not findings)

- Q1 Playwright E2E deferred (explicit in plan).
- Q3 Download behaviour belongs to US-037-03.
- Q4 Download legibility over bright photos — check in manual pass.
- Manual DevTools iPhone 12 pass (touch emulation, Shift+drag pinch on image) still needed; must be recorded in the PR.
