# T-031-01 review round 2 — FAIL (1 minor)

**Issue:** #470 (parent #469) · **PR:** #972 · **Reviewed head:** 50c07bbc · **Last reviewed:** f939c94b · **Previous:** docs/reviews/T-031-01-review-r1.md

Round 1 findings F1–F6: all FIXED (verified by reviewer). Only one finding remains.

Fix **only** this finding. No scope beyond it. Do not change any limit, budget or env-var value (BUDGET_BYTES stays 310000). Per-task gate, then one commit `fix: T-031-01 review round 2 — 1 finding`.

## Findings

### R2-1 (minor) — moved sign-pad strings escape the locale-quality checks
- Where: `src/wa.web/src/features/documents/signPadStrings.ts:7` (13 `documents.signPad.*` keys, all 8 locales, added via `i18n.addResourceBundle`).
- Problem: the keys were moved out of the locale JSONs, so they are no longer checked by `src/wa.web/src/core/i18n/localeQuality.test.ts:106-141` (no empty value, same placeholders, not left in English, no `!`) or `src/wa.web/src/core/i18n/init.test.ts:51-66` (same key set as `en`, 3-segment keys).
- Done looks like:
  1. Export the strings object from `signPadStrings.ts` as `SIGN_PAD_STRINGS` (shape: `{ [locale]: { [key]: value } }`, same values as now — do not change any text).
  2. Add a test (e.g. `src/wa.web/src/features/documents/signPadStrings.test.ts`) that applies the same rules to `SIGN_PAD_STRINGS`: every one of the 8 locales has exactly the `en` key set; no empty value; no non-`en` value equal to the English value (except where the same word is legitimately identical in that language — if so, list the exception explicitly in the test, do not weaken the rule globally); no `!`; every key has exactly 3 dot segments, starting `documents.signPad.`; placeholders (`{{…}}`) match `en` per key.
  3. The test must fail if one key is removed from one locale (prove by a quick local mutation, then revert).

## Gates
- `npm run lint`, `npm run test:run`, `npm run build` in `src/wa.web`; `node scripts/check-bundle-budget.mjs` must still print ≤ 310000 (no new eager code; the test file is not bundled).
- Do NOT run the full `tests/wa.api.integration` suite. No .NET change expected; if none, do not run .NET tests.
