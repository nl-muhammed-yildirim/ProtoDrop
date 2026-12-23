# T-036-04 review round 1 — PR #960 @ 18616929

**Verdict:** PASS with 2 minor findings. Merge is held: the protocol merges only on zero findings. No blockers, no majors.

**Gates (reviewer):** gate.py --integration (AlbumStatusEndpointTests, AlbumContributionEndpointTests, AlbumContributorTokenTests) PASS, 25/25; domain 370, application 1293, workers 131, web vitest 2233 pass; lint, build, bundle budget, format, theme, contrast, PII pass. verify_plan.py --done CLEAN.

**CI at review:** all checks pass; integration skipping (develop PR).

## Findings

1. **minor** — `docs/03-technical-architecture.md` (TA-5.3 event table, TA-4.2 route table) and REPO-FACTS endpoint list do not yet list `album.status_changed { albumId, from, to }` (21st TA-5.3 member) or `PATCH /api/v1/albums/{id}` (owner-only, body `{ status }`, `active|closed`). Done means: add a TA-5.3 row for `album.status_changed` with that payload, add a TA-4.2 row for the PATCH route, and add the matching endpoint row in REPO-FACTS. Only these rows; no other TA edits.
2. **minor** — `docs/features/Phase 2-Collect-Sign-Albums/F-ALB-003/US-036-04-close-album.md` (Acceptance criteria / Edge cases) says a closed upload returns "409". Shipped behaviour is 403 FORBIDDEN (since T-036-01, plan Q3). Done means: change the wording in that story file to 403 FORBIDDEN. No code change.

## AC coverage

| ID | Wiring | Test |
|---|---|---|
| AC-036-4 / FR-036-6 close | AlbumEndpoints.cs:211, SetAlbumStatusHandler.cs:24, AlbumContributionStore.cs:99 | AlbumStatusEndpointTests.AC036_4_Close_OldLinkSeesClosed_UploadRefused_OwnerStillUploads; SetAlbumStatusHandlerTests |
| AC2 re-open | same | AC036_4_Reopen_SameLinkUploadsAgain; web "closed album: Re-open…" |
| Owner upload while closed | unchanged owner path | AC036_4_Close… (201) |
| EC zero items | no item check | CloseWithZeroItems_Allowed |
| EC-035-2 old invite link | links not revoked | AC036_4_Close…; Close_DoesNotRevokeLinks |
| PATCH 401/404/400/no-op/gate | AlbumEndpoints.cs:213-221 | NoSession_401_OtherUser_404_Malformed_404; BadStatus_400_FieldStatus; SameStatus_200_NoEvent; GateOff_Patch_FeatureDisabled |
| Event 21st member | EventType.cs:120 | EnvelopeShapeTests (21); EmailAudienceClassificationTests |

Design fidelity: N/A (Phase 2, no mockup).
