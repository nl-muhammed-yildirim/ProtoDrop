# QA-SCRIPTS.md — Manual Verification Scripts

**Last updated:** 2026-08-31
You (the human) are the QA for tasks whose exit checks say "manual pass in browser" (T-012, T-013, T-014, T-015, T-017, T-027, …). This file is the click-by-click script for each. Run the environment first: Docker up (`docker compose -f docker-compose.local.yml up -d`), API on `:8080` (F5), web on `:5173` (`npm run dev`).

**Rules of the run:**
1. Do the pass **fresh** — clear browser storage between scenarios (DevTools → Application → Clear site data), or use a private window, unless the script says otherwise.
2. Mark each scenario `PASS`/`FAIL` in the checkbox list at the end of the milestone section. A `FAIL` blocks the task's exit check.
3. Telemetry checks: Serilog console or App Insights dev workspace — the event name must be exactly the TA-10.2 name (e.g. `password_correct`).
4. "Force a condition" helpers are listed once in §0 and referenced by name below.

---

## 0. Helper: forcing conditions in dev

| Helper | How |
|---|---|
| **Force a 5 GB upload** | `fsutil file createNew big.dat 5368709120` (or `New-Item -Path big.dat -ItemType File -Value $([Text.UTF8Encoding]::GetEncoding().GetBytes((New-Object char[] 1024)) | ...)` — `fsutil` is simplest) → use it as the upload file. For a >5 GB file (over-limit test), create `big2.dat` at `5368709121` bytes. |
| **Force expiry now** | Set `ExpiresAtUtc = GETDATE()-1s` on the `Transfer` row in SSMS (Docker SQL), or use the admin flag override path if F-TRF-011 flags screen exists. |
| **Force expired storage deletion** | After expiry, set `ExpiredAtUtc` to 4 days ago (`GRACE_DAYS` is 3) so `f-delete-transfers` picks it up at its next 15-min tick. |
| **Force download-limit reached** | Set `DownloadsCount = 99` and `MaxDownloads = 100` — or set `MaxDownloads = 0` + `DownloadsCount = 1` for an immediate cap. |
| **Force failed ad host** | Block the ad SDK host in the browser (DevTools network → blocklist) or set the flag `feature.ads` off/on via admin flags screen. |
| **Force email down** | Set `Wa:CommunicationHub:Connection` to a bad value in the Local profile, or stop Azurite for blob-down tests. |
| **Fake clock** | Where the spec says "fake clock", the dev override is the env var documented in the task (e.g. `Wa:Time:NowUtc` if the task implements it) — if the task hasn't implemented one, say so in `PROGRESS.md` instead of guessing. |

---

## M1 — Upload & Link (T-012, T-013)

### S-1.1 Guest upload, happy path (T-012)
1. `http://localhost:5173` — landing page renders, drop zone visible.
2. Drag in 3 files (one small, one ≥100 MB if you have one, one with spaces + a unicode name).
3. Check: per-file rows appear with correct name/size; overall progress bar moves; no console errors.
4. The upload starts as soon as files are chosen (T-064-05-02); fill in the details meanwhile. Press **Get a link without emailing** while files still upload: the form locks and the waiting panel shows.
5. Check: when the files are done, the sent screen shows a `…/t/{8-char linkId}` URL with Copy; Copy copies exactly that URL; no email is sent to recipients typed in the form.

**PASS criteria:** AC-001-1…001-4 — drop/paste/click all select; pre-check blocks a file >5 GB *before* upload; progress is per-file **and** overall; retry recovers an injected failure (DevTools → Network → set "Offline" mid-upload once, watch block-level retry, go back online).
**PASS (T-001-09, 2026-10-15):** AC-001-1…AC-001-4 green under Playwright (`e2e/staging.spec.ts`, local stack Vite :5173 → API :8080 + Azurite): sparse uploads to per-file done (AC-001-1), free-plan limit blocks Send with the exact message (AC-001-2), injected stage failure exhausts 5 attempts and Retry recovers — also covers S-1.2's injected-failure check (AC-001-3), empty-folder drop skips without staging rows (AC-001-4).

### S-1.2 Injected upload failure (T-012 exit check)
1. Start a ≥200 MB file upload.
2. At ~30 %, DevTools → Network → throttle to "Offline" for 5 s, then back online.
3. Check: upload shows retrying, then completes; the transfer finalizes with all files present (no partial file in the transfer).

### S-1.3 Send form + confirmation (T-013)
1. From the link screen, add 2 recipient emails, a password, a note, sender name.
2. Click **Send transfer.**
3. Check: confirmation screen renders (link + "sent" state); `GET /t/{linkId}` now shows `passwordRequired: true`.
4. Send a second transfer **link-only** (no emails) — allowed, link works.

**PASS criteria:** AC-002-1…002-3 (email validation/normalization: mixed-case + unlisted domains normalized; bad emails rejected with inline message); copy field copies verbatim; `/t/{linkId}/sent` renders.

---

## M2 — Download, Expiry, Email (T-014…T-016)

### S-2.1 Recipient page states (T-014)
1. Open a fresh transfer link → **active** screen: file list, `downloadsLeft`, download buttons.
2. Open a **bogus** link (`/t/AAAAAAAA`) → not-found screen.
3. Use the "force expiry now" helper on a real transfer → open its link → **expired** screen.
4. Check: 404 vs 410 response **bodies are identical** (DevTools → both show the same JSON except status code) — AC-003-3/003-4.
5. Set download cap (helper) → open link → **download-limit** screen, no file list leak.

### S-2.2 Password gate (T-015)
1. Open a password-protected link.
2. Enter a **wrong** password → shake animation + `password_wrong` event in telemetry.
3. Enter the correct one → unlocks; `password_correct` event.
4. **Refresh the page** → still unlocked (sessionStorage token), no re-prompt — AC-003-2.
5. Clear site data → re-open → prompted again.

### S-2.3 Single-file download + resume (T-016)
1. Download one file from a ≥500 MB transfer.
2. Pause the download at ~50 % (browser download UI or DevTools), resume.
3. Check: resume uses a Range request (DevTools → Request Headers show `Range: bytes=…`); file completes and opens.
4. Check: `DownloadsCount` incremented exactly once for the completed download.

### S-2.4 Download all (zip) — T-017 (automated: `src/wa.web/e2e/mobile.spec.ts` AC-017-2 download-all tests — ready / preparing / cancelled / single-file; run `npx playwright test e2e/mobile.spec.ts` from `src/wa.web`)

---

## M2/M3 — Limits (T-020)

### S-3.1 Free-tier limit screens
1. As a Free user, attempt to send a 5 GB+1 transfer → limit screen at **pre-check** (client) — and again via direct API call with the same payload (server must reject; "server-enforcement" story).
2. Fill storage quota (create transfers until `STORAGE_QUOTA` is hit — use small files, many of them, or temporarily lower the flag value via admin to make it fast).
3. Check: "storage full" screen states the limit; admin overview shows the quota meter.

---

## M3 — Accounts (T-021)

### S-4.1 Auth loop
1. Sign up (email + password) → confirmation, then logged in.
2. Log out → land on anonymous state; **magic link** login works (check the dev log for the link).
3. Forgot-password → link → reset.
4. `GET /auth/me` returns profile; `PATCH` changes name/theme; `DELETE` deletes the account → **transfers survive** (open a link created before deletion; blob intact) — EC-008-2.

---

## M4 — Hardening (T-026, T-027)

### S-5.1 i18n spot-check (T-026)
1. Switch browser language to `de` → reload → UI in German; no missing-key placeholders (`translation_missing` must be zero in telemetry for the P0 screens).
2. Force each of the 8 launch locales via URL/browser setting — landing + recipient + error screens render in-language.

### S-5.2 Dark mode + keyboard-only (T-027)
1. Light → dark → system: no flash of wrong theme on reload (check the first painted frame).
2. **Keyboard-only pass:** Tab through the entire guest flow (upload → send → recipient page → download). No focus traps, visible focus ring on every interactive element.
3. Screen reader (Narrator/NVDA): drop zone, progress, buttons are announced.

### S-5.3 Mobile web matrix (T-027)
- DevTools device toolbar: iPhone 13, Android (Pixel).
- Send a transfer from the phone-sized viewport; open it from a second context (different device profile) → download works.
- **Automated matrix (T-017-04):** from `src/wa.web`, with SQL + Azurite up, API on :8080 (`--launch-profile Local`) and `npm run dev` on :5173: `npx playwright test e2e/mobile.spec.ts` → projects `mobile-iphone-14` (WebKit) + `mobile-pixel-7` (Chromium) green.
- **Real-device spot check (T-017-04 → T-027 close-out), staging, iPhone Safari + Android Chrome:**
  1. Landing → pick 2 photos from Photos/Gallery → progress visible → link screen → **Copy**, paste into Notes.
  2. Open a 2-file link → **Download all** → Safari download bar / Android Downloads shows `all.zip`; extract → original names.
  3. Cancel a zip download → page shows no error; per-file **Download** still works.
  4. 1-file link shows only the row **Download**; saved with the exact original name.
  5. Password link → unlock → download.
  6. Pinch-zoom works on every screen; no horizontal scroll at default zoom.
  7. 4G Range-resume (EC-017-2): start a large file on mobile data, toggle airplane mode briefly → download resumes.
  Record PASS/FAIL + device / OS / browser versions in `PROGRESS.md`.

---

## M4.5 — Phase 1 quick checks (when Phase 1 tasks land)

- **Plan gate:** as Free, try to schedule (T-038) → "Scheduling requires Pro"; upgrade via Stripe test mode (D-12) → allowed within 60 s.
- **Billing emails:** Stripe test portal → mark card failed → expect past-due emails at 0/3/7 d offsets (fake clock).
- **Ads off by default (D-14):** recipient page as Free shows **no** ad slot; block-list the ad host → if a flag is on, slot collapses invisibly.

## M5 — Phase 2 quick checks (when Phase 2 tasks land)

- **Collect:** Free user → "Collect requires Pro"; Pro user creates collection; guest submits without account; due date + 7 d grace banner states render.
- **Sign:** signer 1 can sign now, signer 2 sees "not your turn"; docx sent → converted to PDF (check `DOCX_CONVERT_FAILED` does not fire); void → pending signers' emails stop.
- **Albums:** album link still loads after 30 days; contributor upload works with re-issued token; lightbox swipe on mobile profile.

---

## W — Web redesign release quality (F-UXR-011)

### S-W.1 Accessibility pass (US-070-01, T-070-01-01)

**Automated part.** With the local stack up (`docker compose -f docker-compose.local.yml up -d`), from `src/wa.web` run `A11Y_AUDIT_OUT=<dir> npx playwright test e2e/a11y-audit.spec.ts --project=chromium` (154 tests: WCAG rules, keyboard walk, reflow at 390 and 640 px, reduced motion, on 22 routes). A red test is a finding (EC-070-1.1): it is not waived and not marked to fail. `<dir>/findings.jsonl` lists every finding. The gate also runs `src/wa.web/src/styles/reducedMotion.test.ts`. Report: `docs/reviews/T-070-01-01-a11y-audit.md`.

**Manual part.** Do every step in light and dark, on every route of the report's coverage table plus the filled states. For the filled states, sign in as the local dev admin (AGENT.md §5.2) and create one transfer and one collection.

1. Keyboard only: visible focus, no trap, logical order. Escape closes menus and dialogs, and focus comes back.
2. NVDA or Narrator: headings, landmarks and control names are announced. Upload progress, toasts and errors are announced through live regions.
3. Browser zoom to 200 % at 1280 px, and DevTools at 390 px: nothing cut off, no horizontal scroll except data tables.
4. Text spacing (1.4.12): paste `* { line-height: 1.5 !important; letter-spacing: .12em !important; word-spacing: .16em !important } p { margin-bottom: 2em !important }` into a DevTools style. Nothing is clipped.
5. Color is never the only signal (1.4.1). Borders and icons reach 3:1 (1.4.11).
6. Tooltips and popovers can be dismissed and hovered (1.4.13).
7. Windows Settings, Accessibility, Visual effects, Animation effects off: nothing animates.
8. Form errors name the field and the fix (3.3.1, 3.3.3).

Record PASS/FAIL per route in the report's "Manual pass" table. A FAIL becomes a fix task, not a waiver.

### S-W.2 Language pass (US-070-02, T-070-02-01)

Automated: from `src/wa.web`, with the local stack up, run `npx playwright test e2e/locale-length.spec.ts --project chromium` (set `A11Y_AUDIT_OUT=<dir>` to collect findings). It checks `de` and `tr` on 22 routes at 390 and 1280 px.

Manual (owner), for each of the 8 locales:
1. Profile, language select: switch to the locale.
2. Walk landing, send, link ready, recipient, My files, at 390 px and 1280 px, in light and dark.
3. Check: no English text, no cut-off label, a calm tone, the same term for the same action.
4. Work through the list for that locale in `docs/reviews/T-070-02-01-locale-review.md` section 6 and record reviewer, date and sign-off there.

A FAIL becomes a fix task, not a waiver.

---

## E — Enterprise sign-in (F-ENT-001)

### S-ENT.1 Entra member sign-in (US-038-02, T-038-02)

Status: **OPEN** (needs a real Microsoft Entra tenant; the automated tests use an in-process issuer). Preconditions: an org with an Entra config saved in Settings, Security (US-038-01), a tenant user whose email domain is verified, and the local stack up.

1. Open `/account?org=<slug>` signed out. The button "Sign in with your organization account" shows. Open `/account` without `?org=`: no button.
2. Click the button and sign in at Microsoft as a tenant user with no ProtoDrop account and a verified email domain. You land on My Files, signed in. Sign out and repeat: you sign in directly.
3. Repeat as a tenant user whose email domain is not verified (no `xms_edov` claim): the page shows "cannot sign in here" and no account is created.
4. D-44 link with a password: create a ProtoDrop account and confirm its email. Sign in to Microsoft with the same email. The page says to sign in below, in this browser. Sign in with the password. Then use the work-account button: you sign in directly.
5. D-44 link with an email link: same as step 4, but ask for the email link and open it in the same browser. The next work-account sign-in works directly.
6. Open the email link from step 5 in a second browser: you are signed in there, nothing is linked, and the work-account button in the first browser still asks for the link step.
7. Sign in to Microsoft with an email on `Wa:AdminEmails`: "cannot sign in here".
8. Replay the callback URL after a finished sign-in (browser Back, or paste it again): the page shows the "too long or started twice" message.
9. Check 375 px and 1280 px, light and dark: the panel and the retry button are readable and tap targets are at least 44 px.

Record PASS/FAIL per step. A FAIL becomes a fix task, not a waiver.

### S-ENT.2 Real-tenant enforcement pass (US-038-04, T-038-04)

Status: **OPEN** (needs a real Microsoft Entra tenant; the automated tests use `FakeEntraIssuer`). Preconditions: S-ENT.1 steps 1-2 passed on the same tenant; the org has an Entra config saved (Security card) and at least one member linked through S-ENT.1; a second member with a local password and no link; an OrgAdmin account.

1. Security card, Enforced toggle with zero linked members: the save is refused (400 on `enforced`) and nothing changes.
2. Turn Enforced on (after step 1 has a linked member): the confirm dialog shows "{n} members have not signed in with their organization account yet" with the right count; confirm; the chip reads "enforced".
3. Local password sign-in by the unlinked member: "Sign in with your organization account" is the only button; the password form is hidden. No session is created.
4. Local password sign-in by the OrgAdmin: signs in as before (DECISION-1 A).
5. Magic-link request and redeem for the unlinked member: the redeem shows the organization sign-in button and creates no session. The member who already holds a `wa.sso.link` cookie from S-ENT.1 step 4 still links.
6. Work-account sign-in by a linked member: signs in directly, as before.
7. Session cookie from before the toggle: still works until it expires (no forced logout).
8. Remove the IdP config: the confirm dialog says enforcement turns off; after removal the local password works again and the chip is gone. One transaction: no state where the config is gone and enforcement is still on.
9. Check 375 px and 1280 px, light and dark: the enforced screen and the confirm dialog are readable, tap targets at least 44 px.

Record PASS/FAIL per step. A FAIL becomes a fix task, not a waiver.

### S-ENT.3 Real-tenant group pass (US-038-05, T-038-05)

Status: **OPEN** (needs a real Microsoft Entra tenant; the automated tests use `FakeEntraIssuer`). Preconditions: S-ENT.1 steps 1-2 passed on the same tenant; the org has an Entra config saved (Security card); two members, one in the test group and one not in it; an OrgAdmin account.

1. In the Entra app registration, Token configuration: add the `groups` claim (or set `groupMembershipClaims` in the manifest). With `None`, every member is denied with `claim_missing`.
2. Keep the default object IDs. Save the Security card group field with the test group's object ID. Member in the group signs in: session created.
3. Member not in the group signs in: callback redirects with outcome `not_in_group`; no session; no account created; `sso.login_denied` org audit row present with the email and the group, no group list.
4. Switch the app to send names with "Groups assigned to the application". A cloud-only group display name saves and matches. A direct member of the assigned group passes; a nested-group member is denied (nested groups are not included). A `DOMAIN\name` on-prem group saves and matches.
5. Overage: a user in more than 200 groups is denied (the `groups` claim is missing and `_claim_names` appears).
6. Clear the group field: all tenant users sign in again (including non-org emails, JIT per the documented blast radius).
7. Check the helper text and the claim notes in all 8 locales; light and dark; 375 px and 1280 px; tap targets at least 44 px.

Record PASS/FAIL per step. A FAIL becomes a fix task, not a waiver.

---

## F — SCIM provisioning (F-ENT-002)

### S-SCIM.1 Real-tenant group sync (US-039-02, T-039-02)

Status: **OPEN** (needs a real Microsoft Entra tenant with SCIM provisioning to this org; the automated tests use scripted SCIM requests). Preconditions: the org has a provisioning secret; the Entra enterprise app points at `/scim/{orgSlug}`; two users provisioned to it; one group assigned to the app.

1. Assign the group to the app and push it. The group appears in the ProvisioningCard groups table with the right member count and no server error.
2. Add a user to the group in Entra and re-push. The member count goes up by one; a `scim.group_synced` org audit row is written once.
3. Remove a user from the group. Their sign-in no longer finds the group; the account itself and its sessions are unchanged.
4. Re-push an unchanged group. No new audit row or event.
5. Rename the group in Entra. Only an audit row is written; membership unchanged.
6. Check Entra's "Provision on demand" test and the attribute-mapping page against `/Groups`, `/Schemas`, `/ServiceProviderConfig`, `/ResourceTypes`. Record any Entra error text exactly.
7. Check the groups table in all 8 locales; light and dark; 375 px and 1280 px; a 256-character group name wraps without horizontal scroll.

Record PASS/FAIL per step. A FAIL becomes a fix task, not a waiver.

---

## Runbook per task

1. Find the task's **exit check** in `Milestone-Backlog.md`.
2. Run the matching scenario(s) above.
3. Record `PASS`/`FAIL` + date in `PROGRESS.md` session notes.
4. `FAIL` → back to the AI session with the exact repro steps in `PROGRESS.md` "Known open items".
