# T-070-02-01 — Translation and length review for 8 locales

**Feature:** F-UXR-011 (FR-070-2) | **Story:** US-070-02 | **Issue:** #839 | **Branch:** `feature/T-070-02-01` | **Base:** develop e9233a4

## 1. Scope and method

Automated (run on every `npm run test:run`): `src/wa.web/src/core/i18n/localeQuality.test.ts` — no empty value, same `{{placeholders}}` as en, no value equal to English unless on the SAME_AS_EN list (and no stale list entry), no `!` or `¡` (UI-Reference section 7), plural form per `Intl.PluralRules` for counts 0, 1, 2, 5, 21, 1000000 in all 8 locales (AC-070-2.1, AC-070-2.3, EC-070-2.1). Key parity and key scheme stay in `init.test.ts`.

Automated (Playwright, local stack, from `src/wa.web`): `e2e/locale-length.spec.ts` — 22 routes x `de`/`tr`: no label cut off at 390 and 1280 px (`cutOff` + `labelCut`, an ellipsis counts as cut-off) and no English fallback text or raw i18n key at 390 px (AC-070-2.1 runtime, AC-070-2.2). Command: `npx playwright test e2e/locale-length.spec.ts --project chromium`.

Manual (owner): native-speaker review per locale (section 6) and the language pass `docs/QA-SCRIPTS.md` S-W.2. Translation quality in this task was judged by an AI Coder, not a native speaker, so only clear errors were changed (plan D-4); style and taste go on the native list.

## 2. Automated results

Baseline on develop e9233a4 (821 keys in each of the 8 bundles):

| Check | Baseline | Final |
|---|---|---|
| Key parity (init.test.ts) | equal | equal |
| Empty values | 0 | 0 |
| `{{placeholder}}` set differs from en | 0 | 0 |
| `!` or `¡` in a value | 0 | 0 |
| English leak (value equals en, not a name/cognate/format) | 1 (it `plural.test.files_other`) | 0 |
| Plural form differs from `Intl.PluralRules` | 0 | 0 |
| `locale-length.spec.ts` | not run | 132 passed, 0 failed |
| `a11y-audit.spec.ts` after the routes extraction | 154 tests, 4 red (A11Y-01, A11Y-02) | 154 tests, 150 passed, 4 red (same four, see T-070-01-01 report) |

Plural categories: en/nl/de/tr use `one` and `other`; fr/es/pt/it also have CLDR `many` (millions: "1 million de fichiers"). i18next falls back to `_other` in the same locale for `many`, which is correct at every realistic count. The test pins this behavior.

## 3. 390 / 1280 px results for de and tr

Run on the local stack (API :8080, Vite :5173), light theme, `locale-length.spec.ts`: all 132 tests passed. Each row below is one route; per locale 3 checks (390 px label cut-off, 1280 px label cut-off, 390 px English/raw-key).

| Route | de 390 | de 1280 | de leaks | tr 390 | tr 1280 | tr leaks |
|---|---|---|---|---|---|---|
| landing | PASS | PASS | PASS | PASS | PASS | PASS |
| landing-staged | PASS | PASS | PASS | PASS | PASS | PASS |
| sign-in | PASS | PASS | PASS | PASS | PASS | PASS |
| recipient | PASS | PASS | PASS | PASS | PASS | PASS |
| recipient-gate | PASS | PASS | PASS | PASS | PASS | PASS |
| recipient-missing | PASS | PASS | PASS | PASS | PASS | PASS |
| collect-missing | PASS | PASS | PASS | PASS | PASS | PASS |
| unsubscribe | PASS | PASS | PASS | PASS | PASS | PASS |
| magic-link | PASS | PASS | PASS | PASS | PASS | PASS |
| not-found | PASS | PASS | PASS | PASS | PASS | PASS |
| profile | PASS | PASS | PASS | PASS | PASS | PASS |
| plan | PASS | PASS | PASS | PASS | PASS | PASS |
| files | PASS | PASS | PASS | PASS | PASS | PASS |
| new-collection | PASS | PASS | PASS | PASS | PASS | PASS |
| collection-missing | PASS | PASS | PASS | PASS | PASS | PASS |
| resend-missing | PASS | PASS | PASS | PASS | PASS | PASS |
| admin-overview | PASS | PASS | PASS | PASS | PASS | PASS |
| admin-transfers | PASS | PASS | PASS | PASS | PASS | PASS |
| admin-users | PASS | PASS | PASS | PASS | PASS | PASS |
| admin-flags | PASS | PASS | PASS | PASS | PASS | PASS |
| admin-suppressions | PASS | PASS | PASS | PASS | PASS | PASS |
| admin-erasures | PASS | PASS | PASS | PASS | PASS | PASS |

No de or tr label needed shortening. Only the empty/error state of each route is covered; filled states (data tables, collection dashboard, download in progress) are in the manual pass S-W.2.

## 4. Copy changes

| Locale | Key | Old | New | Reason |
|---|---|---|---|---|
| it | `plural.test.files_other` | `{{count}} files` | `{{count}} file` | English leak: Italian "file" does not change in the plural |

No other value was changed. No exclamation point, wrong plural or de/tr overflow was found.

## 5. Glossary per locale

Term as used in the landing, link, recipient, files, collect and auth flows (counts = occurrences in those keys). A different word for one action in one flow is noted, not changed unless clearly wrong.

| Term | nl | fr | es | pt | it | de | tr |
|---|---|---|---|---|---|---|---|
| transfer | transfer | transfert | transferencia | transferência | trasferimento | Transfer | transfer |
| link | link | lien | enlace | link | link | Link / Anmeldelink | bağlantı |
| send | verstuur (verzend for re-send and collect) | envoy- | envi- | envi- | invia | sende / senden (geschickt in recipient headline, Schick in auth) | gönder- |
| upload | upload | charg- / téléverser (on the upload button) | — | carreg- | — | hochlad- / Upload | yükle- |
| download | download | télécharg- | descarg- | baix- / download | scaric- / download | herunterladen / Download | indir- |
| delete | verwijder- | supprim- | elimin- | exclu- (elimin- once) | elimin- (cancella once, search clear) | lösch- | sil- |

Observed variants, held for native review (style, not clear errors):
- nl: "Opnieuw verzenden" / "Verzenden" (re-send, collect) next to "verstuur" (send). Both are natural Dutch.
- fr: "Téléverser" (upload button, aria) next to "Chargement" in other labels.
- de: "geschickt" and "Schick mir ..." (casual) next to "Senden". Tone is intentionally informal; confirm.
- pt: "Elimina uma transferência" in one notice, "Exclui" elsewhere.
- it: "Cancella ricerca" for clearing a search, "Elimina" for deleting files.

## 6. Native review list per locale

Each section: status `pending (owner)`. Items: every changed string, every SAME_AS_EN entry (equal to en on purpose), all plural keys, the 20 longest de/tr labels by length ratio to en, held-back style questions.

### en

| Status | Reviewer | Date |
|---|---|---|
| pending (owner) | | |

Tone check only: calm, plain, no exclamation points; "transfer" = the set of files sent with one link.

Plural keys (19): `admin.flags.days`, `admin.overview.dlqCount`, `admin.overview.emailCount`, `auth.benefits.resendBody`, `billing.compare.days`, `collect.dashboard.waiting`, `collect.guest.sendFiles`, `files.row.downloads`, `files.row.nameMore`, `files.row.sentTo`, `landing.flow.scheduleHint`, `landing.flow.uploading`, `landing.flow.waitEmail`, `landing.flow.waitFailed`, `link.ready.sentSub`, `plural.test.files`, `recipient.active.headline`, `recipient.active.receivedHeadline`, `ui.dayStrip.daysLeft`.

### nl

| Status | Reviewer | Date |
|---|---|---|
| pending (owner) | | |

Same as English on purpose: `admin.erasures.colEmail`, `admin.flags.colActor`, `admin.overview.colLink`, `admin.overview.colStatus`, `admin.transfers.colDownloads`, `admin.transfers.colLink`, `admin.transfers.colStatus`, `admin.transfers.statusLabel`, `billing.compare.rowDownloads`, `billing.meter.unlimited`, `billing.plan.nameBusiness`, `billing.plan.namePro`, `collect.dashboard.actionZip`, `collect.dashboard.colStatus`, `collect.dashboard.statusOpen`, `error.ref.label`, `files.analytics.countColumn`, `files.analytics.toggle`, `files.row.downloads_one`, `files.row.downloads_other`, `landing.flow.summaryAt`, `landing.preview.sampleSender`, `link.ready.emailPlaceholder`, `link.ready.linkLabel`, `link.ready.recipientsPlaceholder`, `profile.language.de`, `profile.language.en`, `profile.language.es`, `profile.language.fr`, `profile.language.it`, `profile.language.nl`, `profile.language.pt`, `profile.language.tr`.

Plural keys (19): `admin.flags.days`, `admin.overview.dlqCount`, `admin.overview.emailCount`, `auth.benefits.resendBody`, `billing.compare.days`, `collect.dashboard.waiting`, `collect.guest.sendFiles`, `files.row.downloads`, `files.row.nameMore`, `files.row.sentTo`, `landing.flow.scheduleHint`, `landing.flow.uploading`, `landing.flow.waitEmail`, `landing.flow.waitFailed`, `link.ready.sentSub`, `plural.test.files`, `recipient.active.headline`, `recipient.active.receivedHeadline`, `ui.dayStrip.daysLeft`.

### fr

| Status | Reviewer | Date |
|---|---|---|
| pending (owner) | | |

Same as English on purpose: `admin.flags.colAction`, `admin.flags.colActions`, `admin.nav.label`, `admin.nav.suppressions`, `admin.overview.dlqCount_one`, `admin.overview.dlqCount_other`, `admin.suppressions.colActions`, `admin.suppressions.colDate`, `admin.suppressions.title`, `admin.transfers.colActions`, `admin.users.colActions`, `billing.meter.unlimited`, `billing.plan.nameBusiness`, `billing.plan.namePro`, `collect.dashboard.actionZip`, `collect.dashboard.colActions`, `files.collections.heading`, `landing.flow.summaryAt`, `landing.flow.summaryNote`, `landing.preview.sampleSender`, `link.ready.emailPlaceholder`, `link.ready.recipientsPlaceholder`, `profile.language.de`, `profile.language.en`, `profile.language.es`, `profile.language.fr`, `profile.language.it`, `profile.language.nl`, `profile.language.pt`, `profile.language.tr`.

Plural keys (19): `admin.flags.days`, `admin.overview.dlqCount`, `admin.overview.emailCount`, `auth.benefits.resendBody`, `billing.compare.days`, `collect.dashboard.waiting`, `collect.guest.sendFiles`, `files.row.downloads`, `files.row.nameMore`, `files.row.sentTo`, `landing.flow.scheduleHint`, `landing.flow.uploading`, `landing.flow.waitEmail`, `landing.flow.waitFailed`, `link.ready.sentSub`, `plural.test.files`, `recipient.active.headline`, `recipient.active.receivedHeadline`, `ui.dayStrip.daysLeft`.

### es

| Status | Reviewer | Date |
|---|---|---|
| pending (owner) | | |

Same as English on purpose: `admin.flags.colActor`, `admin.nav.label`, `admin.users.colPlan`, `billing.meter.unlimited`, `billing.plan.nameBusiness`, `billing.plan.namePro`, `collect.dashboard.actionZip`, `error.ref.label`, `landing.flow.summaryAt`, `landing.preview.sampleSender`, `link.ready.emailPlaceholder`, `link.ready.recipientsPlaceholder`, `profile.language.de`, `profile.language.en`, `profile.language.es`, `profile.language.fr`, `profile.language.it`, `profile.language.nl`, `profile.language.pt`, `profile.language.tr`.

Plural keys (19): `admin.flags.days`, `admin.overview.dlqCount`, `admin.overview.emailCount`, `auth.benefits.resendBody`, `billing.compare.days`, `collect.dashboard.waiting`, `collect.guest.sendFiles`, `files.row.downloads`, `files.row.nameMore`, `files.row.sentTo`, `landing.flow.scheduleHint`, `landing.flow.uploading`, `landing.flow.waitEmail`, `landing.flow.waitFailed`, `link.ready.sentSub`, `plural.test.files`, `recipient.active.headline`, `recipient.active.receivedHeadline`, `ui.dayStrip.daysLeft`.

### pt

| Status | Reviewer | Date |
|---|---|---|
| pending (owner) | | |

Same as English on purpose: `admin.nav.label`, `admin.transfers.colDownloads`, `billing.meter.unlimited`, `billing.plan.nameBusiness`, `billing.plan.namePro`, `collect.dashboard.actionZip`, `collect.dashboard.colStatus`, `error.ref.label`, `files.row.downloads_one`, `files.row.downloads_other`, `landing.flow.summaryAt`, `landing.preview.sampleSender`, `link.ready.emailPlaceholder`, `link.ready.linkLabel`, `link.ready.recipientsPlaceholder`, `profile.language.de`, `profile.language.en`, `profile.language.es`, `profile.language.fr`, `profile.language.it`, `profile.language.nl`, `profile.language.pt`, `profile.language.tr`.

Plural keys (19): `admin.flags.days`, `admin.overview.dlqCount`, `admin.overview.emailCount`, `auth.benefits.resendBody`, `billing.compare.days`, `collect.dashboard.waiting`, `collect.guest.sendFiles`, `files.row.downloads`, `files.row.nameMore`, `files.row.sentTo`, `landing.flow.scheduleHint`, `landing.flow.uploading`, `landing.flow.waitEmail`, `landing.flow.waitFailed`, `link.ready.sentSub`, `plural.test.files`, `recipient.active.headline`, `recipient.active.receivedHeadline`, `ui.dayStrip.daysLeft`.

### it

| Status | Reviewer | Date |
|---|---|---|
| pending (owner) | | |

Changed: `plural.test.files_other` = "{{count}} file".

Same as English on purpose: `admin.erasures.colEmail`, `admin.nav.label`, `admin.overview.colLink`, `admin.transfers.colLink`, `auth.field.passwordLabel`, `billing.meter.unlimited`, `billing.plan.nameBusiness`, `billing.plan.namePro`, `collect.dashboard.actionZip`, `files.analytics.fileColumn`, `files.delete.oneFile`, `files.row.downloads_one`, `files.row.oneFile`, `landing.flow.summaryAt`, `landing.flow.summaryPassword`, `landing.plans.rowPassword`, `landing.preview.sampleSender`, `landing.staging.totalSingle`, `link.ready.emailPlaceholder`, `link.ready.linkLabel`, `link.ready.recipientsPlaceholder`, `plural.test.files_one`, `profile.language.de`, `profile.language.en`, `profile.language.es`, `profile.language.fr`, `profile.language.it`, `profile.language.nl`, `profile.language.pt`, `profile.language.tr`, `recipient.gate.passwordLabel`.

Plural keys (19): `admin.flags.days`, `admin.overview.dlqCount`, `admin.overview.emailCount`, `auth.benefits.resendBody`, `billing.compare.days`, `collect.dashboard.waiting`, `collect.guest.sendFiles`, `files.row.downloads`, `files.row.nameMore`, `files.row.sentTo`, `landing.flow.scheduleHint`, `landing.flow.uploading`, `landing.flow.waitEmail`, `landing.flow.waitFailed`, `link.ready.sentSub`, `plural.test.files`, `recipient.active.headline`, `recipient.active.receivedHeadline`, `ui.dayStrip.daysLeft`.

### de

| Status | Reviewer | Date |
|---|---|---|
| pending (owner) | | |

Same as English on purpose: `admin.flags.limitsTitle`, `admin.flags.title`, `admin.nav.flags`, `admin.nav.label`, `admin.overview.colLink`, `admin.overview.colStatus`, `admin.transfers.colDownloads`, `admin.transfers.colLink`, `admin.transfers.colStatus`, `admin.transfers.statusLabel`, `billing.meter.unlimited`, `billing.plan.nameBusiness`, `billing.plan.namePro`, `billing.plan.upgrade`, `collect.dashboard.colPerson`, `collect.dashboard.colStatus`, `collect.guest.optional`, `files.analytics.countColumn`, `files.analytics.toggle`, `landing.flow.summaryAt`, `landing.preview.sampleSender`, `link.ready.emailPlaceholder`, `link.ready.linkLabel`, `link.ready.optionalPlaceholder`, `link.ready.recipientsPlaceholder`, `profile.language.de`, `profile.language.en`, `profile.language.es`, `profile.language.fr`, `profile.language.it`, `profile.language.nl`, `profile.language.pt`, `profile.language.tr`, `profile.theme.system`.

Plural keys (19): `admin.flags.days`, `admin.overview.dlqCount`, `admin.overview.emailCount`, `auth.benefits.resendBody`, `billing.compare.days`, `collect.dashboard.waiting`, `collect.guest.sendFiles`, `files.row.downloads`, `files.row.nameMore`, `files.row.sentTo`, `landing.flow.scheduleHint`, `landing.flow.uploading`, `landing.flow.waitEmail`, `landing.flow.waitFailed`, `link.ready.sentSub`, `plural.test.files`, `recipient.active.headline`, `recipient.active.receivedHeadline`, `ui.dayStrip.daysLeft`.

Longest labels vs en:

| Key | en | de | ratio |
|---|---|---|---|
| `topbar.nav.ariaLabel` | Main | Hauptnavigation | 3.8 |
| `admin.overview.retry` | Retry | Erneut versuchen | 3.2 |
| `admin.flags.colKey` | Key | Schlüssel | 3.0 |
| `topbar.menu.admin` | Admin | Administration | 2.8 |
| `collect.dashboard.doneConfirm` | Mark done | Als erledigt markieren | 2.4 |
| `collect.dashboard.actionDone` | Mark done | Als erledigt markieren | 2.4 |
| `landing.staging.sectionLabel` | Staged files | Zwischengespeicherte Dateien | 2.3 |
| `landing.flow.summarySet` | Set | Gesetzt | 2.3 |
| `profile.plan.free` | Free | Kostenlos | 2.2 |
| `profile.button.save` | Save | Speichern | 2.2 |
| `link.ready.hideButton` | Hide | Verbergen | 2.2 |
| `landing.flow.summaryNote` | Note | Nachricht | 2.2 |
| `error.ref.label` | Ref: | Referenz: | 2.2 |
| `collect.dashboard.late` | late | verspätet | 2.2 |
| `billing.plan.nameFree` | Free | Kostenlos | 2.2 |
| `auth.page.ariaLabel` | Auth | Anmeldung | 2.2 |
| `admin.flags.save` | Save | Speichern | 2.2 |
| `link.ready.copy` | Copy | Kopieren | 2.0 |
| `collect.dashboard.statusDone` | Done | Erledigt | 2.0 |
| `app.title.adminUsers` | Admin: Users | Administration: Benutzer | 2.0 |

### tr

| Status | Reviewer | Date |
|---|---|---|
| pending (owner) | | |

Same as English on purpose: `admin.users.colPlan`, `billing.meter.unlimited`, `billing.plan.nameBusiness`, `billing.plan.namePro`, `collect.dashboard.actionZip`, `landing.flow.summaryAt`, `landing.preview.sampleSender`, `link.ready.emailPlaceholder`, `link.ready.recipientsPlaceholder`, `profile.language.de`, `profile.language.en`, `profile.language.es`, `profile.language.fr`, `profile.language.it`, `profile.language.nl`, `profile.language.pt`, `profile.language.tr`.

Plural keys (19): `admin.flags.days`, `admin.overview.dlqCount`, `admin.overview.emailCount`, `auth.benefits.resendBody`, `billing.compare.days`, `collect.dashboard.waiting`, `collect.guest.sendFiles`, `files.row.downloads`, `files.row.nameMore`, `files.row.sentTo`, `landing.flow.scheduleHint`, `landing.flow.uploading`, `landing.flow.waitEmail`, `landing.flow.waitFailed`, `link.ready.sentSub`, `plural.test.files`, `recipient.active.headline`, `recipient.active.receivedHeadline`, `ui.dayStrip.daysLeft`.

Longest labels vs en:

| Key | en | tr | ratio |
|---|---|---|---|
| `landing.flow.summarySet` | Set | Ayarlandı | 3.0 |
| `collect.dashboard.doneConfirm` | Mark done | Tamamlandı olarak işaretle | 2.9 |
| `collect.dashboard.actionDone` | Mark done | Tamamlandı olarak işaretle | 2.9 |
| `topbar.nav.ariaLabel` | Main | Ana gezinme | 2.8 |
| `collect.dashboard.doneTitle` | Mark as done? | Tamamlandı olarak işaretlensin mi? | 2.6 |
| `collect.dashboard.statusDone` | Done | Tamamlandı | 2.5 |
| `admin.users.title` | Users | Kullanıcılar | 2.4 |
| `admin.overview.retry` | Retry | Yeniden dene | 2.4 |
| `admin.nav.users` | Users | Kullanıcılar | 2.4 |
| `files.analytics.topBrowser` | Top browser | En çok kullanılan tarayıcı | 2.4 |
| `admin.flags.colKey` | Key | Anahtar | 2.3 |
| `files.action.view` | View | Görüntüle | 2.2 |
| `error.ref.label` | Ref: | Referans: | 2.2 |
| `admin.transfers.view` | View | Görüntüle | 2.2 |
| `admin.transfers.fromLabel` | From | Başlangıç | 2.2 |
| `link.schedule.label` | Send at | Gönderim zamanı | 2.1 |
| `auth.linkSent.sectionAria` | Link sent | Başlantı gönderildi | 2.1 |
| `profile.plan.free` | Free | Ücretsiz | 2.0 |
| `link.schedule.legend` | When | Ne zaman | 2.0 |
| `link.ready.linkLabel` | Link | Bağlantı | 2.0 |

## 7. Open findings and proposed fix tasks

| ID | Finding | Proposed task |
|---|---|---|
| LOC-01 | `<html lang>` is always `en` (`src/wa.web/index.html:2`); nothing sets it when the language changes, so a screen reader reads German or Turkish pages with an English voice (WCAG 3.1.1). | T-070-02-02: set `document.documentElement.lang` on i18n `languageChanged` in `init.ts` |
| LOC-02 | Native-speaker sign-off for all 8 locales not yet recorded. | Owner (section 6) |

## 8. Rule notes

- `labelCut` counts `text-overflow: ellipsis` as a cut-off for labels; `cutOff` (T-070-01-01) deliberately accepts it for long data such as file names.
- `localeLeaks` compares exact trimmed text to en values the locale translates differently (length 4 or more, no placeholders, not a value of that locale), so names and cognates that equal English are never flagged. It also flags text that matches the key scheme (a missed `t()`).
- Theme does not change text length: length tests run in light only; light/dark and keyboard stay in `a11y-audit.spec.ts`.
- The routes moved to `e2e/audit-routes.ts` unchanged (a Playwright spec must not import another spec).
