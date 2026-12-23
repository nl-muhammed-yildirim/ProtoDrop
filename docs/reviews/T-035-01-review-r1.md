# T-035-01 review round 1 — PR #961 (head afde9192)

**Verdict:** FAIL (0 blocker, 0 major, 3 minor). A clean PASS needs zero findings, so a fix round runs.

## Findings

1. **[minor] docs/03-technical-architecture.md:893 (TA-10.2 Events line)**
   - Wrong: `album_shared (… property-free)` was inserted before the trailing parenthetical `(F-COL-002 US-026-01, server-only; sizeBytes, durationMs, retries)`. That parenthetical belongs to `collection_submitted`, so it now reads as if it describes `album_shared`, which contradicts "property-free".
   - Done when: `album_shared` sits after that parenthetical, or the parenthetical is back next to `collection_submitted`. No other text changes.

2. **[minor] tests/wa.application.unit/Albums/SendAlbumShareEmailHandlerTests.cs**
   - Gap: EC-035-1 (owner's own address is sent) is pinned only at payload level. Nothing proves the f-email step mails it.
   - Done when: one unit fact builds an envelope holding `context.OwnerEmail` and asserts exactly one mail goes to that address.

3. **[minor] src/wa.web/src/features/albums/contribution.ts:~1064 + AlbumShareSection.tsx:~944**
   - Wrong: every server 400 maps to `invalid`, so a server MAX_EMAILS 400 (client `maxEmails === null`, or the plan changed between GET and POST) shows "Enter full addresses…".
   - Done when: a 400 whose body reports too-many (`errors[0].field == "emails"` with the too-many detail, or the server's MAX_EMAILS code) maps to the `tooMany` copy, and a test covers that path. Other 400s keep `invalid`.

## AC coverage

| ID | Test | Status |
|---|---|---|
| AC-035-1 | AlbumInviteEmailIntegrationTests.cs:43; AlbumInviteEndpointTests.cs:31; SendAlbumShareEmailHandlerTests.cs:64; InviteToAlbumHandlerTests.cs:25; AlbumShareSection.test.tsx two-address | covered |
| AC-035-4 / FR-035-5 | AlbumInviteEmailIntegrationTests.cs:63; SendAlbumShareEmailHandlerTests.cs:82 | covered |
| EC-035-1 | InviteToAlbumHandlerTests.cs:47; AlbumInviteEndpointTests.cs:48 | payload only (finding 2) |
| EC-035-2 | AlbumPage.test.tsx:49; AlbumInviteEndpointTests.cs:86; InviteToAlbumHandlerTests.cs:89; AlbumDetailPage.test.tsx:94 | covered |
| EC-035-4 | InviteToAlbumHandlerTests.cs:55; AlbumInviteEndpointTests.cs:59; AlbumShareSection.test.tsx tooMany | covered (finding 3 for client 400 mapping) |

## Gates (reviewer run)

- CI on PR #961: contrast-check, docker, docker-web, iac, k6-inspect, lint-dotnet, lint-web, pii-check, theme-check, unit, web all pass; integration skipping (develop PR).
- Local `scripts/gate.py --integration AlbumInviteEndpointTests AlbumInviteEmailIntegrationTests`: exit 0. domain 370/370, application 1312/1312, workers 133/133, api.integration filtered 10/10, web lint/build/bundle, theme, contrast, PII, dotnet format all pass.
- Design fidelity: n/a (no mockup, not a W-Web-Redesign task).
