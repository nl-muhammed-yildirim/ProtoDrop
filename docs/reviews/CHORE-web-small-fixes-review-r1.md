# CHORE-web-small-fixes (#1027) — review round 1

**Verdict:** FAIL (2 findings, no blockers or majors). Reviewed sha: c75c921d. PR #1031.

## Findings

1. **[minor]** `src/wa.web/src/features/sender/ReSendScreen.test.tsx:415` — the test title "landing on personal, re-send on workspace: workspace cap, toggle flips the hint" says the toggle flips the hint, but the test never toggles. Done looks like: rename the title to "landing on personal, re-send on workspace: workspace cap applies and the send goes through". The assertions stay as they are. Toggling is covered by the next test.
2. **[nit]** `src/wa.web/src/core/i18n/init.test.ts:106` — `setAccountLocale('fr')` leaves `protoDrop.accountLocale=fr` in localStorage. Done looks like: end the test with `await setAccountLocale(null)` and assert `i18n.language` is `en` and `document.documentElement.lang` is `en`, or clear the key in a `finally`.

## AC coverage

| AC | Code | Test |
|---|---|---|
| AC1 org.updated label in 8 languages + filter option | auditLog.ts:13; auditLogStrings.ts 8 blocks | auditLog.test.ts:59-66; OrgAuditPage.test.tsx:89-90 |
| AC2 re-send cap follows its own switch; landing unchanged | planLimits.ts:80-83; LinkScreen.tsx:55,81,165; DetailsForm.tsx:43; ReSendScreen.tsx:52,148; App.tsx:297 | ReSendScreen.test.tsx:398-444; planLimits.test.ts:138-145 |
| AC3 html lang follows language, no reload | init.ts:79-81 | init.test.ts:97-111 |

## Gates
verify_plan --done CLEAN; lint 0; vitest 2875/2875; build 0; bundle 315576/316000 gz PASS. CI on c75c921d: all pass except `web` (pending at review time).
