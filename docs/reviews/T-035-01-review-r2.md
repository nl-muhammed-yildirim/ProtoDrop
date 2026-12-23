# T-035-01 review round 2 — PR #961 (head 6889472a)

**Verdict:** FAIL (0 blocker, 0 major, 1 minor). Round-1 findings 1–3 verified fixed. CI on 6889472a was still pending at review time.

## Findings

1. **[minor] src/wa.application/UseCases/Albums/AlbumValidationException.cs:56 / src/wa.web/src/features/albums/contribution.ts:160**
   - Wrong: the web detects the too-many case only by matching the server text `/at most (\d+) people/`. No server-side test asserts that message, so a rewording silently degrades the UI to the "invalid" copy.
   - Done when: a server-side test asserts the exact too-many 400 message for `emails` (`You can invite at most {max} people at once.`). An `InviteToAlbumHandlerTests` unit assertion on `ex.Message` / the `emails` field is enough. Test-only; no production change.

## Verification of round-1 findings

| # | Finding | Location | Status |
|---|---|---|---|
| 1 | TA-10.2 `album_shared` read as having properties | docs/03-technical-architecture.md:893 | fixed |
| 2 | EC-035-1 only proven at payload level | SendAlbumShareEmailHandlerTests.cs:81-87 (`OwnersOwnAddress_IsSent`) | fixed |
| 3 | Too-many 400 mapped to `invalid` | contribution.ts:148,156-163; AlbumShareSection.tsx:48-51; tests contribution.test.ts:79-87, AlbumShareSection.test.tsx:70-76 | fixed |

## Gates

- `verify_plan.py --done` CLEAN.
- `SendAlbumShareEmailHandlerTests` 10/10; vitest contribution + AlbumShareSection 36/36.
- CI on 6889472a: pending at review time.
- Integration: skipped (no API/integration diff).
