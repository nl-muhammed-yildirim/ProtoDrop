# CHORE-web-small-fixes plan — web small fixes (audit label, re-send recipient cap, html lang)

Issue #1027 · Features F-ENT-003, F-TRF-014 · web only · branch `feature/CHORE-web-small-fixes` (from develop 8826ca39).

## 1. Goal

Close three web gaps: the Audit log names org.updated in 8 languages and offers it in the action filter; the re-send screen's recipient hint and client check follow its own workspace/personal switch; `<html lang>` follows the i18n language at start and on every change. Exit check: the new unit tests below pass, the web gate is green and the landing payload stays under 316,000 bytes gz (baseline 315,432, measured on this branch 2026-12-30).

## 2. Design & Decisions

**D1 Audit label (F-ENT-003).** The server writes org.updated (`src/wa.domain/OrgAuditEntry.cs:27`, OrgUpdatedAction). Add it to AUDIT_ACTIONS (`src/wa.web/src/features/org/auditLog.ts:11-22`), right after org.created. The action filter is AUDIT_ACTIONS mapped to options (`src/wa.web/src/features/org/OrgAuditPage.tsx:164`), so the filter offers it with no page change. The labels live in the lazy AUDIT_LOG_STRINGS module (`src/wa.web/src/features/org/auditLogStrings.ts`), not in `core/i18n/locales/*.json`. The issue's "8 locale files" means these 8 blocks. Keeping the strings out of the eager bundle follows TA-8.4. The key scheme audit.{action} follows TA-8.5 and is the one the existing test checks (`auditLogStrings.test.ts:38`). Wording mirrors audit.workspace.updated:

| lng | audit.org.updated |
|---|---|
| en | Organization updated |
| nl | Organisatie bijgewerkt |
| fr | Organisation mise à jour |
| es | Organización actualizada |
| pt | Organização atualizada |
| it | Organizzazione aggiornata |
| de | Organisation aktualisiert |
| tr | Kuruluş güncellendi |

This adds 0 bytes to the landing payload: OrgAuditPage is lazy (`src/wa.web/src/App.tsx:61`).

**D2 Re-send recipient cap (F-ENT-003 US-040-04).**
- **Today.** `getMaxEmails()` returns the workspace overlay, else the personal cap (`src/wa.web/src/core/upload/planLimits.ts:76-78`). The overlay is set only by the landing store's subscription, which follows the landing details.personal (`src/wa.web/src/features/landing/sendFlowStore.ts:290-300`). The re-send screen keeps its own details.personal in LinkScreen state (`src/wa.web/src/features/sender/LinkScreen.tsx:52`). DetailsForm (`DetailsForm.tsx:47,94,99`) and LinkScreen's pre-send check (`LinkScreen.tsx:78`) both call `getMaxEmails()`, so they follow the landing choice. This gap is recorded in section 4 of `docs/plans/T-040-04-03-plan.md`.
- **Fix: compute the cap in LinkScreen from its own switch.** `cap = details.personal !== true && workspaceMaxEmails !== undefined ? workspaceMaxEmails : getPersonalMaxEmails()`.
- **Where the workspace value comes from.** `workspaceMaxEmails` is the org plan's MAX_EMAILS from the same `SendingWorkspace` that App already reads (`App.tsx:98`, `sendingWorkspace?.plan?.maxEmails`). App threads it through ReSendScreen to LinkScreen, beside the existing `workspaceName` prop (`App.tsx:297`).
- **Personal cap.** `getPersonalMaxEmails()` is a new one-line export in planLimits.ts. It returns the personal (`/billing/plan`) value and never the overlay.
- **DetailsForm.** It gets an optional `maxEmails?: number` prop with the local `const max = maxEmails ?? getMaxEmails()`. The landing (StagingList) does not pass it, so landing behaviour is unchanged.
- **Plan facts missing.** When the workspace has no plan facts (`plan` null), the cap falls back to personal. This is the store's own rule (`sendFlowStore.ts:293`: no plan means no overlay).
- **Landing choice untouched.** Nothing on the re-send path writes the store or the overlay.
- **Why this design.** The alternative is to make planLimits keep the workspace plan even while the landing is personal. That changes the shared overlay contract that `getPlanLimits` and the landing pre-check use (T-040-04-02 D4), which is more risk and more bytes. The server stays the authority (`SendTransferHandler` re-checks), so this is a UX pre-flight only (TA-3.4 Limits Registry: no literal value is added).

**D3 Page language (F-TRF-014, TA-8.5).** `src/wa.web/index.html:2` hard-codes `lang="en"` and nothing updates it (grep `documentElement.lang`: no hits). In `src/wa.web/src/core/i18n/init.ts`, register a `languageChanged` listener before `i18n.init(...)`. The listener sets `document.documentElement.lang`, guarded by `typeof document !== 'undefined'`, the same SSR/test guard as `init.ts:59`. With inline resources i18next 27 runs init synchronously and emits `languageChanged` from `changeLanguage` during init. So the listener sets the lang before the first render (main.tsx imports init before createRoot), on every Profile or footer switch (`setAccountLocale` calls `i18n.changeLanguage`) and on "Browser default". No reload is needed. This is the single home of the language, so no App.tsx change. `index.html` keeps `lang="en"` as the no-JS default.

**Bundle (TA-8.4; budget 316,000, the check fails at `>=`, `scripts/check-bundle-budget.mjs:22,67`).** D1 costs 0 bytes (lazy). D3 lives in init.ts, which is eager: the estimate is about 50 bytes gz. D2 touches eager modules, because `ReSendScreen` is a static import in `App.tsx:45`, so LinkScreen and DetailsForm are in the landing chunk: the estimate is about 80-150 bytes gz. The total estimate is about 200 bytes against 567 bytes free. The Coder measures after each item (step 5). If the total reaches 316,000, the Coder stops and reports. The Coder must not raise BUDGET_BYTES, because the issue forbids it.

No escalation is needed: no package, limit value, env var, storage key, API, schema or PII change (AGENT.md §7).

## 3. Implementation Plan

0. **Setup.** The worktree already has src/wa.web/node_modules (the Architect ran `npm ci` here). If it is missing, run `cd src/wa.web && npm ci`.

1. **Audit label (D1).**
   - `auditLog.ts`: insert `'org.updated',` after `'org.created',` in AUDIT_ACTIONS.
   - `auditLogStrings.ts`: in each of the 8 blocks, insert `"audit.org.updated": "<table D1>",` right after that block's `"audit.org.created"` line (lines 47, 96, 145, 194, 243, 292, 341 and 390).
   - The existing parity, key-shape and "every action has its key" tests (`auditLogStrings.test.ts:30-46`) now cover the new action.
   - Tests in `auditLog.test.ts`: `actionLabel('org.updated', null)` returns 'Organization updated' in en, and 'Organisation aktualisiert' after `await i18n.changeLanguage('de')` (restore 'en' afterwards). Assert AUDIT_ACTIONS contains 'org.updated'.
   - Test in `OrgAuditPage.test.tsx`: add one assertion to an existing render test that the action select has an `<option value="org.updated">` with text 'Organization updated' (AC: "the action filter offers it").
   - Verify: `npx vitest run src/features/org`.

2. **Personal cap accessor (D2).** In `planLimits.ts`, add after `getMaxEmails`:
   ```ts
   /** The personal plan's recipient cap, ignoring the workspace overlay (re-send screen with personal send on). */
   export function getPersonalMaxEmails(): number {
     return maxEmails
   }
   ```
   - Test in `planLimits.test.ts`: call `setMaxEmails(3)` and `setWorkspaceLimits({ limits: <any PlanLimits>, maxEmails: 5 })`. Then `getMaxEmails()` is 5 and `getPersonalMaxEmails()` is 3. Call `resetPlanLimits()` in cleanup.

3. **Thread the cap (D2).**
   - `DetailsForm.tsx`: add the prop `/** Re-send: the recipient cap of the attribution chosen on this screen; omitted = getMaxEmails() (landing). */ maxEmails?: number`. Destructure it. Add `const max = maxEmails ?? getMaxEmails()` and use `max` at lines 47, 94 and 99.
   - `LinkScreen.tsx`: add the prop `/** US-040-04: MAX_EMAILS of the workspace's org plan; omitted = no plan facts (personal cap applies). */ workspaceMaxEmails?: number` and destructure it.
   - `LinkScreen.tsx`: after the `details` state, add `const maxEmails = details.personal !== true && workspaceMaxEmails !== undefined ? workspaceMaxEmails : getPersonalMaxEmails()`. Use it in `findFirstInvalid` (line 78) and pass `maxEmails={maxEmails}` to DetailsForm (lines 154-162).
   - `LinkScreen.tsx`: change the import at line 4 to `getPersonalMaxEmails`. `getMaxEmails` is then unused in LinkScreen, so remove it (eslint fails on an unused import).
   - `ReSendScreen.tsx`: add the prop `workspaceMaxEmails?: number` with a doc comment, destructure it, and pass it to LinkScreen.
   - `App.tsx:297`: add `workspaceMaxEmails={sendingWorkspace?.plan?.maxEmails}`.
   - Existing LinkScreen tests call `setMaxEmails` with no workspace. They keep passing, because the cap then resolves to the personal value, which equals `getMaxEmails()` while no overlay is set.

4. **Tests for D2.** Add them in `ReSendScreen.test.tsx`, in the `T-040-04-03` describe or a new `CHORE-web-small-fixes` describe. Widen `mountWs(workspaceName?: string, workspaceMaxEmails?: number)` and pass it into the props. Call `resetPlanLimits()` in afterEach. `successResult()` has 2 recipients.
   - (a) **Landing on workspace, re-send switches to personal.** Set `setMaxEmails(1)` (personal) and `setWorkspaceLimits({ limits: {...}, maxEmails: 5 })` (landing overlay). Mount with `('General', 5)`. Then `#recipients-helper` contains "5" and `#recipients-cap-error` is absent. Click `.ls-personal-btn`. Then the helper contains "1" and the cap error is present. Press Send transfer: `router.sendCalls.length === 0` and focus is on `#recipients-textarea`. After the run, `getMaxEmails()` is still 5 (the landing choice did not change).
   - (b) **Landing on personal (no overlay), re-send on workspace.** Set `setMaxEmails(1)` only. Mount with `('General', 5)`. Then the helper contains "5" with no cap error. Send goes out (1 send call). Click the toggle: the helper shows "1". Click again: the helper shows "5".
   - (c) **Workspace without plan facts.** Set `setMaxEmails(1)`. Mount with `('General', undefined)`. Then the helper shows "1".
   - Also assert in (a) that `useSendFlow.getState().details.personal` is unchanged, if the store import is cheap in this test. Otherwise the `getMaxEmails()` check is enough.
   - Verify: `npx vitest run src/features/sender src/core/upload`.

5. **Page language (D3).** In `init.ts`, before `i18n.init({`:
   ```ts
   // CHORE-web-small-fixes (F-TRF-014): <html lang> follows the UI language at start and on every switch (screen reader pronunciation).
   i18n.on('languageChanged', (lng: string) => {
     if (typeof document !== 'undefined') document.documentElement.lang = lng
   })
   ```
   - Tests in `init.test.ts` (new describe):
     - After import, `document.documentElement.lang` equals i18n.language.
     - `await i18n.changeLanguage('de')` sets lang to 'de' (AC: German gives "de").
     - `await setAccountLocale('fr')` sets lang to 'fr' (AC: change without reload).
     - Restore with `await i18n.changeLanguage('en')`. Do not call setAccountLocale(null): jsdom has no localStorage (pitfalls, wa.web). The try/catch in setAccountLocale already covers the case without localStorage.
   - If the first assertion fails because init is not synchronous, also call the same setter once after `i18n.init(...)` with i18n.language. Note this deviation in the commit.
   - Verify: `npx vitest run src/core/i18n`.

6. **Bundle measurement.** Run `npm run build && node ../../scripts/check-bundle-budget.mjs` from src/wa.web. Record the `index.html + JS: N / 316000` line. Baseline: 315432. Report N and the delta (N - 315432) in the commit body. If N >= 316000: first trim the code (shorter doc comments do not count, because comments are stripped; inline the ternary; drop the `max` local). If it is still over, stop and report a DECISION to the orchestrator. Do not raise the budget.

7. **Gate.** Run from src/wa.web:
   ```
   npm run lint && npm run test:run && npm run build
   node ../../scripts/check-bundle-budget.mjs && node ../../scripts/check-bundle-budget.mjs selftest
   node ../../scripts/check-telemetry-pii.mjs && node ../../scripts/check-telemetry-pii.mjs selftest
   ```
   You can also run `python scripts/gate.py` from the repo root. There is no CSS or token change, so the theme and contrast scripts are optional. There are no .NET or integration tests: no API change.
   - Commit: `feat: CHORE-web-small-fixes audit label, re-send recipient cap, html lang`.

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `src/wa.web/src/features/org/auditLog.ts` | MODIFY | Add 'org.updated' to AUDIT_ACTIONS after 'org.created' |
| `src/wa.web/src/features/org/auditLogStrings.ts` | MODIFY | audit.org.updated in all 8 blocks (table D1) |
| `src/wa.web/src/features/org/auditLog.test.ts` | MODIFY | actionLabel en/de + AUDIT_ACTIONS contains it |
| `src/wa.web/src/features/org/OrgAuditPage.test.tsx` | MODIFY | Action select offers org.updated with its label |
| `src/wa.web/src/core/upload/planLimits.ts` | MODIFY | New export getPersonalMaxEmails() |
| `src/wa.web/src/core/upload/planLimits.test.ts` | MODIFY | getPersonalMaxEmails ignores the overlay |
| `src/wa.web/src/features/sender/DetailsForm.tsx` | MODIFY | Optional `maxEmails` prop; `max` local in 3 places |
| `src/wa.web/src/features/sender/LinkScreen.tsx` | MODIFY | `workspaceMaxEmails` prop; cap from own details.personal; pass to DetailsForm + findFirstInvalid |
| `src/wa.web/src/features/sender/ReSendScreen.tsx` | MODIFY | `workspaceMaxEmails` prop passed through to LinkScreen |
| `src/wa.web/src/features/sender/ReSendScreen.test.tsx` | MODIFY | Tests 4(a)-(c) |
| `src/wa.web/src/App.tsx` | MODIFY | Pass `sendingWorkspace?.plan?.maxEmails` to ReSendScreen (line 297) |
| `src/wa.web/src/core/i18n/init.ts` | MODIFY | languageChanged listener sets documentElement lang, registered before init |
| `src/wa.web/src/core/i18n/init.test.ts` | MODIFY | lang at start, after changeLanguage('de'), after setAccountLocale('fr') |

**`src/wa.web/src/features/org/auditLog.ts:11-22`**
```ts
export const AUDIT_ACTIONS = [
  'org.created',
  'org.member.invited',
  ...
  'workspace.member_changed',
] as const
```
AUDIT_ACTIONS is also used by `auditLogStrings.test.ts:4,38,45` and `OrgAuditPage.tsx:9,164`. Both pick up the new member automatically.

**`src/wa.web/src/features/org/auditLogStrings.ts`**: blocks `"en"`:9, `"nl"`:58, `"fr"`:107, `"es"`:156, `"pt"`:205, `"it"`:254, `"de"`:303, `"tr"`:352. Each has `"audit.org.created": ...` at 47/96/145/194/243/292/341/390. Key order must stay the same across blocks (the parity test sorts keys, but keep it tidy).

**`src/wa.web/src/core/upload/planLimits.ts:62-90`**
```ts
let maxEmails = FREE_MAX_EMAILS
let workspaceOverlay: { limits: PlanLimits; maxEmails: number } | null = null
export function setWorkspaceLimits(next: { limits: PlanLimits; maxEmails: number } | null): void { workspaceOverlay = next }
export function getMaxEmails(): number {
  return workspaceOverlay?.maxEmails ?? maxEmails
}
export function setMaxEmails(next: number): void { maxEmails = next }
export function resetPlanLimits(): void { limits = FREE_LIMITS; maxEmails = FREE_MAX_EMAILS; workspaceOverlay = null }
```

**`src/wa.web/src/features/sender/DetailsForm.tsx`**: props interface at 11-30 (last prop `workspaceName?: string` at 29). Signature at 40:
```tsx
export function DetailsForm({ values, onChange, passwordRequired, scheduleError, onWindowChange, schedulingPlan, nowLabel, scheduleHint, showErrorsSeq = 0, headingRef, workspaceName }: DetailsFormProps) {
```
Append `maxEmails` to this destructure. Uses of the cap:
```tsx
47  const capExceeded = parsed.length > getMaxEmails()
94  <p id="recipients-helper" ...>{i18n.t('link.ready.helperText', { max: getMaxEmails() })}</p>
99  <p id="recipients-cap-error" ...>{i18n.t('link.ready.maxRecipients', { max: getMaxEmails() })}</p>
```
The other caller is `features/landing/StagingList.tsx` (landing form). It does not pass `maxEmails` and stays as it is.

**`src/wa.web/src/features/sender/LinkScreen.tsx`**: import line 4 is `import { getMaxEmails } from '../../core/upload/planLimits'`. The prop `workspaceName?: string` is at 34-35. The signature is at 46 (destructure list ends `guest, workspaceName }`). The `details` state is at 52. In `findFirstInvalid`:
```tsx
78      if (parsed.length > getMaxEmails() || parsed.some((addr) => !validateAddress(addr))) return 'recipients-textarea'
```
The DetailsForm element is at 154-162 (`workspaceName={workspaceName}` is its last prop). LinkScreen's only production caller is ReSendScreen.

**`src/wa.web/src/features/sender/ReSendScreen.tsx`**: props at 8-13 (`workspaceName?: string` at 11-12). The signature is at 50: `export function ReSendScreen({ originalTransferId, onUpload, workspaceName }: ReSendScreenProps)`. LinkScreen is rendered at 134-146 with `workspaceName={workspaceName}` as the last prop.

**`src/wa.web/src/App.tsx:297`**
```tsx
<ReSendScreen originalTransferId={resendTransferId} onUpload={goHome} workspaceName={sendingWorkspace?.name} />
```
`sendingWorkspace` is `useSendFlow((st) => st.workspace)` at 98, of type SendingWorkspace (`features/org/sendingWorkspace.ts`). `plan` is a `WorkspacePlan | null` with `maxEmails: number`.

**`src/wa.web/src/core/i18n/init.ts:85-97`**: `const i18n = i18next.createInstance()` then `i18n.init({ resources, lng: resolveInitialLanguage(), fallbackLng: 'en', saveMissing: true, interpolation: { escapeValue: false } })`. Insert the listener between these two statements. The existing `missingKey` listener (after init) stays.

**Test helpers in `ReSendScreen.test.tsx`**: `successResult()` (line 39, recipients `['a@x.com','b@y.com']`), `stubRouter`, `renderClient`, `text`, `mountWs` (331), `sendTransfer` (334). The T-040-04-03 describe is at 341.

## 4. Open Questions / Risks

- **Bundle headroom.** Only 567 bytes are free. The estimate is about 200 bytes. If another merged task eats the headroom before this one merges, step 6 catches it. Do not raise the budget: that is an owner decision.
- **Re-send active-transfer and size limits.** These are not in scope. The issue AC covers only the recipient cap. The re-send has no file staging, so the byte caps do not apply on that screen.
- **`index.html` `lang="en"`** stays as the pre-JS default. A visitor with JS off gets English markup anyway.

## Close-out

- Implemented in `feat` commit c75c921d; review round 1 (FAIL, 2 minor/nit) fixed in 621aae81; review round 2 PASS with zero findings (reviewed sha 621aae81).
- PR #1031 into `develop`. Review files: `docs/reviews/CHORE-web-small-fixes-review-r1.md`.
- Landing bundle at close-out: 315576 / 316000 bytes gz; budget not raised.
