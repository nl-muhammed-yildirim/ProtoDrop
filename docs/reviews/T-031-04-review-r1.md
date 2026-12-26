# T-031-04 review — round 1

**PR:** #971 · **Head:** 8adb41b1 · **Issue:** #476 (story US-031-04, parent #475) · **Plan:** docs/plans/US-031-04-plan.md
**Verdict:** FAIL (0 blocker, 0 major, 2 minor)

## Findings

1. **[minor] copy differs from story text — `src/wa.web/src/core/i18n/locales/en.json:968-972`**
   - `documents.sign.declined` is "This signature was declined." Story US-031-04 says "This document was declined."
   - `documents.sign.linkChanged` is "This signing link isn't valid any more." Story says "Your link has changed — ask the sender." (the ask-the-sender advice is missing).
   - `documents.sign.signed` is "You've already signed {{title}}." Story says "You've signed {document}."
   - Done when: en.json values for these three keys match the story copy (placeholder `{{title}}` kept), and the same three keys in de, es, fr, it, nl, pt, tr are translated from the new English. No other key changes. Keep key names unchanged.

2. **[minor] declined state not proven end to end — `tests/wa.application.unit/Documents/GetSignerStateHandlerTests.cs`, `tests/wa.api.integration/DocumentEndpointTests.cs`**
   - Only the pure domain function (`SignerPageStatesTests.cs:33`) and the stubbed web test cover Declined.
   - Done when: one handler fact seeds recipient 1 as Declined and asserts the state is Declined for the second signer; and one integration fact (in DocumentEndpointTests, reusing existing seed helpers) seeds recipient 1 as Declined and asserts the JSON `state` is `"declined"` for both signers. Both facts use the existing helpers; no new production code.

## AC coverage

| ID | Status |
|---|---|
| FR-031-4 | covered |
| AC-031-3 | covered |
| AC-031-4 (read side) / EC-031-1 | covered |
| EC-031-5 (voided at load) | covered |
| Declined state | gap → finding 2 |
| EC-030-3 (turn per recipient) | covered |

## Gates

- `python scripts/gate.py --integration DocumentEndpointTests`: PASS (18/18), domain 431/431, application 1402/1402, workers 140/140, web vitest 2330/2330, lint, build, budget, theme, contrast, PII, format: PASS.
- CI on 8adb41b1: all green; `integration` skipped (PR into develop).
