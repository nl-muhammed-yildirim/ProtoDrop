# T-031-01 review round 1 — FAIL (2 blockers, 1 major, 3 minor)

**Issue:** #470 (parent #469, US-031-01) · **PR:** #972 · **Reviewed head:** f939c94b · **Plan:** docs/plans/US-031-01-plan.md

Fix **every** finding below. No scope beyond these findings; the plan still applies. Do not change any limit, budget or env-var value (`scripts/check-bundle-budget.mjs` BUDGET_BYTES, TA-8.4 budget, Limits Registry, Part 2 values). Per-task gate, then one commit `fix: T-031-01 review round 1 — 6 findings`.

## Findings

### F1 (blocker) — CI `web` red: landing bundle over budget
- Where: `scripts/check-bundle-budget.mjs`, CI job `web` (`.github/workflows/ci.yml:92`). Log: landing payload 311527 bytes gz reaches the budget of 310000 (TA-8.4).
- Cause: this diff. develop (PR #971) passed. Likely the 13 `documents.signPad.*` keys × 8 locales eagerly imported by `src/wa.web/src/core/i18n/init.ts`.
- Done looks like: `web` green with BUDGET_BYTES unchanged (310000). Allowed fixes, in this order: (a) keep the sign-pad keys out of the eager landing bundle only if the signer route already lazy-loads its strings — e.g. move `documents.signPad.*` into a namespace loaded with SignerPage (SignerPage is already lazy, `App.tsx:59`); (b) trim the new keys' size without changing their meaning. **Not allowed:** raising the budget, or changing i18n loading for other screens. If neither (a) nor (b) brings the landing payload ≤ 310000, stop: do not commit a fix; report the measured bytes and the options so the owner can answer a DECISION (lazy locales vs budget raise).
- Verify: `node scripts/check-bundle-budget.mjs` (or the `build` script) prints a payload ≤ 310000.

### F2 (blocker) — drawn ink invisible in dark theme
- Where: `src/wa.web/src/features/documents/SignaturePad.tsx:212, 280, 359` — `INK = '#111111'` drawn on `background: var(--bg-subtle)` (dark = #171A21, `tokens.css:27`). Strokes ≈1.1:1 contrast.
- Done looks like: the drawing surface has a fixed light paper background that does not change with the theme (a hard-coded paper colour in the pad only is acceptable here because it is the signature paper, not UI chrome; or use an existing light surface token if one is light in both themes — check `tokens.css`). Dark ink stays dark, so the exported PNG is unchanged. Add a test asserting the pad surface style does not use `var(--bg-subtle)` / any theme-dependent background.

### F3 (major) — last signer parallel double-click returns 409, not 200
- Where: `src/wa.infrastructure/Persistence/DocumentStore.cs:507-510` (document guarded update) and the completion update at `:520-525`.
- Failure: last signer, two simultaneous POSTs. Winner completes the document. Loser waits on the document row lock, matches 0 rows, returns StateChanged → 409 `SIGN_STATE_CHANGED`. Contract (AC-031-4, plan D5 step 1): 200 already-signed.
- Done looks like: when `documentRows == 0`, fall back to `ReadSignedStateAsync`; if the recipient is already signed, return AlreadySigned (→ 200), otherwise StateChanged. Add an integration test in `tests/wa.api.integration/SignDocumentEndpointTests.cs` for the last signer of a 2-signer document: parallel posts expect exactly {201, 200}, one Signature row, one audit entry, document Completed.

### F4 (minor) — Type test does not assert the PNG blob
- Where: `tests/wa.api.integration/SignDocumentEndpointTests.cs:173-182`.
- Done looks like: after the Type sign, assert the blob exists at `BlobPaths.DocumentSignature` for that document/recipient with Content-Type `image/png`.

### F5 (minor) — invented literal `maxLength={80}`
- Where: `src/wa.web/src/features/documents/SignaturePad.tsx:372`. Not in the spec or plan; the server does not enforce it.
- Done looks like: remove the `maxLength` attribute. If a limit is needed, it must come from the spec, not be invented here.

### F6 (minor) — tabs pattern incomplete
- Where: `SignaturePad.tsx:344-386` (`role="tablist"/"tab"/"tabpanel"`).
- Done looks like: each tab has an `id`; each tabpanel has `id` and `aria-labelledby` pointing at its tab; each tab has `aria-controls` pointing at its panel. Arrow-left/right (and Home/End) move focus and selection, or drop the tab roles and use `aria-pressed` toggle buttons instead. Pick one and keep existing tests passing; add a test for the chosen keyboard behaviour.

## Open question (not a fix item)
- EC-031-2 spec says "Type/upload modes still work" without canvas; plan D9/O1 implements Upload only. Keep the plan behaviour. Owner to reword the EC or accept — do not change code for it in this round.

## AC coverage (review r1)

| ID | Status |
|---|---|
| AC-031-1 | covered |
| AC-031-2 | covered, F4 gap |
| AC-031-4 | partial, F3 gap |
| EC-031-1 | covered |
| EC-031-2 | covered per plan O1 (open question above) |
| EC-031-3 | covered |
| EC-031-4 | covered |
| EC-031-5 | covered |

## Gates (review r1)
- Local: domain 447/447, application 1414/1414, workers 140/140, api.integration filtered 29/29, vitest 2339/2339, lint/build/theme/contrast/pii/format pass; bundle budget FAIL 311527/310000.
- CI run 51830221381: `web` FAIL (F1); all others pass; integration skipped.
- EF `has-pending-model-changes`: none.
- Design fidelity: N/A (no sign-pad mockup).
