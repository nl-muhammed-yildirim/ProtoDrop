# T-036-01 review round 1 — PR #956

**Verdict:** FAIL (0 blocker, 0 major, 2 minor). Reviewed head dafda31.
**Gates:** CI 11/11 run checks green, integration skipped. Local: integration 69/69, domain 363, application 1247, workers 131, web 2167. bicep not run locally (az missing); CI iac green.

## Findings (fix every item, no scope beyond these)

1. **minor — `src/wa.web/src/index.css` `.al-detail` (~line 3883):** owner album page has no vertical padding; card touches the top bar at 375x812 with no files staged, and at 1280x800 after 3 staged files.
   Done when: `.al-detail` has block padding (like `.cp-split`), giving a visible gap above the card and below Send at both sizes. Keep the existing 16 px phone gutter. Use existing spacing tokens only.

2. **minor — `tests/wa.api.integration/AlbumContributorTokenTests.cs` lines 15-19 (`AssertLinkUpdatedAsync`):** asserts only 410 and `LINK_EXPIRED`; EC-036-4 text not asserted.
   Done when: the helper also asserts the parsed JSON body contains "Your contributor link has been updated" (text as in `src/wa.application/UseCases/Albums/AlbumContributionException.cs:38`). Test-only change.

## AC coverage
| ID | Test | Result |
|---|---|---|
| AC-036-1 | AlbumContributionEndpointTests.cs:218 | covered |
| AC-036-2 | AlbumContributionEndpointTests.cs:241 | covered |
| AC-036-4 | AlbumContributionEndpointTests.cs:252 | covered |
| AC-036-5 | AlbumContributorTokenTests.cs:22, :41 | covered |
| EC-036-1/2 | AlbumContributionEndpointTests.cs:267 | covered |
| EC-036-3 | AlbumContributionEndpointTests.cs:281, :297 | covered |
| EC-036-4 | AlbumContributorTokenTests.cs:22 | server text not asserted (finding 2) |
