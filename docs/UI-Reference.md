# UI Reference (design contract)

**Last updated:** 2026-11-29
Design tokens, components, and screen layouts. All UI work must conform to this file; changes are decisions (AGENT.md §7). Brand: minimal, whitespace-heavy, large type, one accent color, calm tone — no exclamation points.

---

## 1. Color tokens

| Token | Light | Dark | Notes |
|---|---|---|---|
| `--bg` | `#FFFFFF` | `#0F1115` | page background |
| `--bg-subtle` | `#F5F6F8` | `#171A21` | panels, file rows |
| `--bg-elevated` | `#FFFFFF` | `#1C2028` | modals, admin tables |
| `--fg` | `#101418` | `#E8EAED` | primary text |
| `--fg-muted` | `#5F6B7A` | `#8A94A3` | secondary text, meta |
| `--fg-faint` | `#93A0AF` | `#667080` | placeholders, disabled |
| `--accent` | `#1F5FD6` | `#8FB4FF` | primary buttons, links, focus (D-30, supersedes D-10) |
| `--accent-hover` | `#2F6FD8` | `#74ACF9` | |
| `--accent-soft` | `#EAF1FD` | `#1B2A44` | selected rows, active pills |
| `--on-accent` | `#FFFFFF` | `#101418` | text and icons on --accent (D-30) |
| `--border` | `#DDE2E8` | `#2A2F3A` | inputs, dividers |
| `--success` | `#1B7A45` | `#43B978` | |
| `--warning` | `#8A5200` | `#E0A43C` | |
| `--danger` | `#B8322B` | `#E3645C` | |
| `--danger-soft` | `#FBEBEA` | `#2B1817` | error screen bg tint |
| `--on-danger` | `#FFFFFF` | `#101418` | text and icons on --danger (D-31) |

Contrast: `--fg` on `--bg` ≥ 12:1; `--accent` on `--bg` 5.73:1 light / 9.12:1 dark; `--on-accent` on `--accent` 5.73:1 light / 8.93:1 dark (D-30; verify per WCAG on every use — F-TRF-016-4); status colours (`--danger`, `--success`, `--warning`) and `--accent` ≥ 4.5:1 on `--bg` and `--bg-subtle` in both themes; `--on-danger` on `--danger` 5.95:1 light / 5.50:1 dark (D-31, gated by `scripts/check-contrast.mjs`).

## 2. Type scale

| Token | Size | Use |
|---|---|---|
| `--fs-display` | 40 / 48 | landing headline ("Send your files.") |
| `--fs-h1` | 28 / 34 | screen titles |
| `--fs-h2` | 20 / 26 | section titles |
| `--fs-body` | 16 / 24 | body text (default) |
| `--fs-small` | 14 / 20 | meta, file sizes, table cells |
| `--fs-tiny` | 12 / 16 | footer, captions |

Font stack: body and UI text use the system stack (`-apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, "Helvetica Neue", Arial, sans-serif`). Headings `h1`–`h3` use **Schibsted Grotesk** (self-hosted, SIL OFL 1.1, files and licence in `src/wa.web/public/fonts/`), fallback `"Segoe UI", Arial, sans-serif`, `font-display: swap`, tracking -0.02em (`h3` -0.01em), `text-wrap: balance`; weights 600/700 come from the variable 400–900 axis. Sizes are unchanged (table above). No font request leaves the origin (CSP `font-src 'self'`).

Webfont budget (TA-8.4, T-061-02-01): `@fontsource-variable/schibsted-grotesk` 5.3.0 woff2 subsets — latin 46,752 bytes, latin-ext 20,924 bytes, total 67,676 bytes. The latin-ext file is fetched only when a page contains Latin Extended code points (`unicode-range`). woff2 is already compressed and sits outside the "index.html + JS < 300 KB gz" figure.

Landing budget (TA-8.4, T-070-03-02): counted = `index.html` + every JS file it loads, gzipped (zlib level 6), limit 300,000 bytes. Pre-redesign (develop `857a913`): 195,026 bytes (index.html 701 + theme-init.js 743 + entry JS 193,582; CSS 6,007; no webfont). BEFORE (develop `e5b345d`): 287,145 bytes (index.html 686 + theme-init.js 723 + entry JS 285,736; CSS 11,121; woff2 67,676 raw), headroom 12,855 (4.3 %). AFTER (this task, no bundle change): 287,145 bytes, same as BEFORE. The redesign window grew the counted total by about 92 KB, and the task is within budget, so no reduction was needed. Gated by `scripts/check-bundle-budget.mjs` in the CI `web` job and `scripts/gate.py`; CSS and woff2 are reported, not counted; the font gate requires one family, `font-display: swap`, same-origin files.

## 3. Spacing / radii / elevation / motion

| Token | Value |
|---|---|
| Spacing scale | 4, 8, 12, 16, 24, 32, 48, 64 px |
| `--radius-sm` | 6 px (inputs, small buttons) |
| `--radius-md` | 10 px (cards, panels) |
| `--radius-lg` | 16 px (drop zone, modals) |
| Elevation | border + 1px shadow `0 1px 2px rgba(0,0,0,.06)` (light) / `0 0 0 1px var(--border)` (dark) |
| Motion | 120 ms ease-out for hover/focus; 200 ms for modals/toasts; respect `prefers-reduced-motion` |
| Focus ring | 2 px solid `--accent` offset 2 px, on every focusable element |
| Touch targets | ≥ 44 × 44 px (F-TRF-017-4) |

## 4. Components

### 4.1 Drop zone (landing)
- Full-viewport, centered. Dashed border `2px var(--border)` (idle) → solid `--accent` (drag over), bg tint `--accent-soft`.
- Idle: `--fs-display` line and a visible **Choose files** button (keyboard path, F-TRF-016-2). On the contributor page (5.10) it is a left-aligned sheet with a Required / Optional note that also describes the button.
- Drag over: border + bg change only (no scale animation).
- ARIA: `role=button`, `aria-label` with localized "Upload files".
- Landing (T-064-05-02): one drop zone stays mounted on `/` in every state (it owns the window drop and paste), in four forms: full (no files), compact "Add more files" button (full column width) under the file list, hidden, and closed (after Send).

### 4.2 File row (staging list & recipient list)
- 44 px min height, `--bg-subtle`, `--radius-sm` (recipient list; staging rows since T-064-01-01: no fill, a border between rows).
- Left: file-type icon (inline SVG set; staging rows show an extension text badge, SVG icon as fallback). Middle: name (truncated, `title` attr), size + meta in `--fs-small` `--fg-muted`.
- Right: per-file controls (progress bar while uploading; download button on recipient page; a text **Remove** button in staging).
- Progress (staging, T-064-01-01): type badge (extension on `--accent-soft`), status text "X of Y" / "Uploaded, X" (`--success`); 8 px `--accent` bar only while uploading; failed rows: `--danger` message + **Retry** and **Remove** (name stays normal text); Remove hidden while a row uploads, except on the landing, where Remove stops the upload of that row (T-064-05-02). Landing summary above the list: total line, percent and 14 px `role="progressbar"` bar.

### 4.3 Toasts
- Top-center, `--bg-elevated`, auto-dismiss 5 s (info) / persistent (error with action).
- Kinds: `success` / `error` / `info` — left border 3 px in the kind color.
- ARIA: `role=status` (info/success), `role=alert` (error).

### 4.4 Copy field
- Read-only input with the link + **Copy** button; on success: button text → "Copied ✓" for 2 s; uses `navigator.clipboard` with `execCommand` fallback.

### 4.5 Buttons, fields and chips (T-061-03-01, FR-061-3)
Shared classes live at the end of `src/wa.web/src/index.css`; existing component classes are grouped into them.
- All buttons: 44 px min height, 8 px radius, weight 600, `--fs-body`. Focus = the global `:focus-visible` ring (the block never sets `outline`). Transitions only under `prefers-reduced-motion: no-preference`.
- `primary`: `--accent` bg, `--on-accent` text (white in light, ink in dark — D-30), hover `--accent-hover`.
- `secondary`: `--bg-elevated` bg, `--fg` text, `--fg-muted` border, hover `--bg-subtle`.
- `quiet`: transparent, `--accent` text, hover `--accent-soft`.
- `danger`: transparent, `--danger` text and border; hover solid `--danger` with `--on-danger` text (white in light, ink in dark — D-31).
- Disabled: opacity 0.55, `cursor: default`, never `pointer-events: none` alone (tooltip still needed).
- Fields: label weight 600 `--fs-small` `--fg`; help `--fg-muted`; error `--danger`, linked to its input with `aria-describedby`; input 44 px, `--fs-body`, border `--fg-muted`, `--bg-elevated`; `aria-invalid="true"` gives a `--danger` border.
- Chips: text plus color on `--bg-subtle` (ok `--success`, warn `--warning`, bad `--danger`, info `--accent`, off `--fg-muted`); a chip always carries text.

### 4.6 Error screens (F-TRF-013)
- Full page, centered, one icon, one line (`--fs-h2`), one action (button), and `Ref: {id8}` in `--fs-tiny` `--fg-muted`.
- No stack traces, no raw codes.

### 4.7 Admin table
- `--bg-elevated`, header sticky, rows `--border` separated, `--fs-small` cells, actions in row `ghost` buttons; filter bar above (search + status select + date range).
- Pagination: "Prev / Next" + `nextCursor` state.

## 5. Screen layouts

### 5.1 Landing (`/`)
- Top bar: logo (wordmark "ProtoDrop", left), right: `Files` (if signed in), `Sign in` / avatar.
- Center: drop zone (4.1). Once files are chosen (T-064-05-02, spec FR-064-5 in F-UXR-005): they upload at once; two columns from 640 px (one column below): left the files (heading per state, total line, rows, Add more files, day strip), right the details form of 5.2 on a card (`.lf-sheet`, same look as `.ls-card`). The main button can be pressed while files upload: the form locks and a waiting panel with a summary takes its place ("Change details or files" unlocks it) until the files are done; then finalize and send run by themselves. The sent screen (5.2) is a centred card. Leaving: browser warning on close/reload while a transfer is open; another ProtoDrop page keeps everything; Back to a contributor page asks first.
- The drop zone is the whole first screen: no hero, no decoration above it. Below the fold (D-36, 2026-12-05): lifecycle with the day strip, recipient preview, plan table, Collect section (gated), FAQ, footer with the guest language picker — per mockups `docs/design/web-redesign/Main.dc.html` and `LandingMobile.dc.html`.

### 5.2 Link screen (`/t/{linkId}/sent` flow, pre-send)
- Since T-064-05-02 the landing shows the form before the link exists (5.1); the card with "Your link is ready" remains for re-send. "Get a link without emailing" never emails the typed recipients.
- Card (max-width 560 px): "Your link is ready", copy field (4.4).
- Form (T-064-02-01): group "Who is it for?"; every field has label + helper (`--fs-small`), validated fields add a linked error (aria-describedby, aria-invalid): recipients (textarea; comma/space/newline paste; helper states the plan cap from `getMaxEmails()`), "From" name (pre-filled if signed in), sender email, note (optional, counter "N of 500 characters"), password (optional, show/hide).
- "When" fieldset: Send now / Schedule the email radios (44 px custom radios, ring `--fg-muted`); on Free the Schedule radio is visible but disabled with an "Included with Pro" link to `/account/plan`; hidden when `feature.scheduling` is off.
- **Send transfer** primary and "Get a link without emailing" secondary, full width; both stay enabled, submit focuses the first invalid field (recipients → email → note → schedule).

- Sent state (T-064-03-01): heading names the outcome (sent to N / link only / scheduled with send date-time and "link already works"); "Link" caption + URL (`user-select: all`) + Copy; DayStrip (large) to `expiresAt` with close date; "View as recipient" secondary (new tab); guests only: one quiet `aside.ls-invite` "Create account" → `/account`.
- Re-send (T-064-04-01): same details form + link screen; original values incl. sender email (password never pre-filled); file summary = intro + total line + type-badge rows; files-deleted and load-failed are `.ls-card` states with focus on the heading / Try again.

### 5.3 Recipient (`/t/{linkId}`)
- Header: "From: {senderName}" (+ org logo slot P1), note blockquote if present.
- File rows (4.2) with per-file **Download**; **Download all** primary when ≥2 files (F-TRF-004).
- "Downloads left: N" line in `--fs-small` when applicable (F-TRF-003-5).
- Password state: single card with password input + unlock (no file list visible — AC-003-2).
- Expired / not-found / download-limit: 4.6-style single screen, "Send something" button (growth loop, F-TRF-003-7).
- Free tier: one leaderboard ad slot below file list (P1, collapses on error — F-PRF-004).
- Mobile: single column, sticky bottom **Download** button (F-TRF-003-10).

### 5.4 My Files (`/files`)
- Header: "My Files" + **New transfer** primary.
- Filter pills: All / Active / Expired (F-TRF-009-4).
- Rows: name/first-file, file count, size, recipients count, status chip (green/amber/gray), expiry countdown, downloads, row actions: copy, view, re-send, delete (confirm modal naming file count + size — AC-009-2).
- Rows (T-065-01-01): `.mf-main` (first file + "and N more", meta: count · size · "Sent to N people" · "N of M downloads"), `.mf-life` (DayStrip compact from page open to expiry; h/m countdown only under 24 h), `.mf-status` chip, `.mf-actions` (first action `btn-secondary`, rest `btn-quiet`: live → Copy link first, expired/limit reached → Send again first, deleted → no Send again). ≥1000 px fixed columns 160/180/400 px so rows align; ≤640 px the row stacks; `.mf` is width 100% up to 1136 px.
- Toolbar (T-065-02-01): `.mf-toolbar` row = filter pills + labelled search (`.mf-search-box`, full width ≤640 px). Cursor paging: `btn-secondary` Previous / Next. Empty state `.mf-empty` sheet (28 px heading): no match → query repeated + Clear search; Active/Expired filter empty → "No active/expired transfers" + Show all transfers; first use → "Send your first files" + explanation + Choose files (to `/`).
- Downloads panel + delete (T-065-03-01): `.mf-dl-row` is the last child of `li.mf-row` (flex 1 1 100%, own line); Pro shows statistics in `.mf-dl-panel`; Free/403 `.mf-dl-pro` = title + text + "Included with Pro" `btn-secondary` to `/account/plan`. Delete confirm `.mf-delete` sheet (count + size in `strong.mf-delete-what`); failure stays in the dialog with reason (signed out / offline / generic), focus to Confirm; success → toast, focus to New transfer.

### 5.5 Auth (`/account/*`)
- Single card: `Sign in` / `Sign up` tabs (sign-up = sign-in, F-TRF-008-3).
- Fields: email, password (min 8, helper), **Continue**; secondary "Email me a magic link" ghost.
- Forgot password: email field → "Link sent to {email}" state.
- Profile: display name, theme select (system/light/dark), plan line, danger zone: **Delete account** (confirm modal, GDPR copy).

### 5.6 Admin (`/admin/*`)
- Left nav: Overview / Transfers / Users / Flags / Suppressions (F-TRF-011-2).
- Overview: 4 stat cards (active transfers, storage used, new users today, emails sent/failed 7d) + recent transfers table.
- Transfers: 4.7 table + search (linkId/email/status/size/date range) + force-delete action (confirm).
- Users: table (email, plan select, storage used, created) + plan edit + force-delete.
- Flags: key/value editor with `--fs-small` JSON preview; save → audit (F-TRF-011-5).
- Suppressions: list + remove.

### 5.7 Billing (P1)
- Plan screen: current plan card, limits meter (used/allowed for storage & active transfers), upgrade CTA, monthly/annual toggle.

### 5.8 New collection (`/collections/new`, T-068-01-01)
- Form left, live preview right from about 860 px; stacked below (form first). Counters under title and description; the due-date helper states the last day for late files.
- Preview sheet = `CollectionRequest` (who asks, title, description, due line; shared with the contributor page, T-068-04-01) + field list with Required / Optional. No name to show: "You have been asked to send files".
- Field switches: 20 px `--accent` box drawn inside a 44 px input (`.cc-check`).
- Created state: copy field with **Copy link** focused and the only primary; View submissions `secondary`, Back to My Files `quiet`.

### 5.9 Submissions dashboard (`/collections/{id}`, T-068-02-01)
- Header: Back to My Files, title with the status chip, count line ("4 submissions · 2 waiting for your answer"); right: **Copy link** (`primary` while there are rows and the collection is not closed, else `secondary`) and View as contributor (`secondary`, new tab).
- Strip: `.day-strip` cells (last cell before the due date `is-last`, late-file days `is-grace`), dates as text underneath: Opened, Due, Closes (Closed {date} once closed). Only with a creation, due and grace date.
- Row buttons: Received: Accept `primary`, Decline `secondary`. Accepted: Mark done `secondary`, Decline `quiet`. Declined: Accept `secondary`. Done: none. Zip stays a quiet download at the end of every row.
- Table above 900 px with a sticky header row (the page scrolls, no inner scroller); at 900 px and below every row is a card (person and status, files and time, then the buttons). Nothing scrolls sideways.
- A status or zip error shows in its own row; the Done dialog keeps its own copy of the row, so Confirm works after the table refreshes.
- Empty: icon, "No submissions yet.", a hint and **Copy link**, the only primary button; closed and empty: Copy link is `secondary` and the hint says to re-open.

### 5.10 Contributor page (`/collect/{linkId}`, T-068-04-01)

- Two columns from about 864 px: the request left, the form right; stacked below that. Order: who asks, title (h1), description, due date, last day for late files, "No account needed.", drop zone, file rows, name, email, Send.
- The late line uses the server's `graceEndsAt` and shows only with a due date that has not passed; past due shows the banner instead. Every line works without a name or due date.
- Send is full width and names the number of files ("Send 2 files"), or just "Send" without files. The email error shows on blur, not while typing.
- Confirmation: "Your files are in." and "Your files were delivered to {name}."; without files "Your submission is in." and "Your submission was delivered to {name}."; both have a nameless form. It never says the collector was notified (owner decision 2026-12-14).
- Closed: one card with "Files for {title}" and "This collection is closed."; no form.
- Focus: the page section gets focus on load without a frame; a failed Send returns focus to Send; removing the last file moves it to Send if enabled, else to Choose files.

## 6. Icon set

Inline SVG, 1.5 px stroke, 24 px grid: `upload`, `file-generic`, `file-image`, `file-video`, `file-audio`, `file-pdf`, `file-zip`, `file-code`, `download`, `copy`, `check`, `trash`, `clock`, `user`, `shield`, `link`, `alert`, `chevron-down`, `close`.
No icon fonts, no external icon packs (TA-2.6 rule).

## 7. String tone

- Calm, confident, no exclamation points: "Send your files." / "Your link is ready." / "This transfer has expired."
- Errors name the limit and the fix: "Transfer size 5.2 GB exceeds the 5 GB limit."
- Never blame the user ("Oops" allowed only on 404).
- All strings from i18n files (F-TRF-014-2), keys `{area}.{screen}.{control}`.

## 8. Accessibility rules (summary of F-TRF-016)

- WCAG 2.1 AA on all P0 surfaces.
- Full keyboard flow; visible focus everywhere (3. focus ring).
- ARIA live regions: upload progress, toasts, password errors.
- Color never the only signal (status chips have text).
- `prefers-reduced-motion` disables all animation.
