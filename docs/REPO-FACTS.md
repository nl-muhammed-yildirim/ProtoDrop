# REPO-FACTS — living snapshot for agents (updated in every code commit's docs step)

**Purpose:** Architect reads this instead of exploring from scratch. Coder cites it. Reviewer checks against it.
**Rule:** any API shape below that changes MUST change here in the same commit; `verify_plan.py` fails on drift between plans and these facts.
**Last updated:** 2027-01-01 (T-039-01 #506 SCIM users: +endpoint #48 (`/scim/{orgSlug}/Users`), +`scim.user_synced`, +`scim_sync` telemetry, +ADR-030 ScimUser, 31 event types, 57 telemetry names; T-039-03 #510: +1 ProblemCode `SCIM_UNAUTHORIZED` (401), 40 → 41; +1 telemetry `scim_sync_failed` and metric `scim.last_sync_age_seconds`, 55 → 56 names; +audit action `scim.secret_changed`; +endpoint #49 (POST/DELETE `/api/v1/orgs/{orgId}/scim/secret`); +`scim` object on GET #73; +ADR-028, ADR-029; alerts six → seven) (T-038-04 #499 require SSO: +1 ProblemCode `SSO_ENFORCED` (403), +ADR-027, +`enforced` on POST #46, +`unlinkedMembers` on GET #73, 39 → 40 ProblemCodes; T-038-01 #493 connect Entra ID: +3 endpoints `GET/POST/DELETE /orgs/{orgId}/idp` (TA-4.2 #73 and the save/remove rows), +ADR-026 Microsoft.IdentityModel packages, +`sso.config_changed` audit; T-030-01-02 #1026 my documents list: +1 endpoint `GET /documents` (TA-4.2 #72), 93 → 94 mappings; T-040-01-04 #1019 rename organization: +1 endpoint `PATCH /orgs/{orgId}` (TA-4.2 #58), +RESIDENCY_IMMUTABLE, +org.updated, 92 → 93 mappings; T-040-02-03 #1015 members and invites: +1 endpoint `GET /orgs/{orgId}/members` (TA-4.2 #52), 91 → 92 mappings; T-040-01-03 #1014 list my organizations: +1 endpoint `GET /orgs` (TA-4.2 #51), 91 mappings; T-043-05 #1007 workspace docs: +5 endpoints #67–71 (`/orgs/{orgId}/workspaces` CRUD, archive, member assignment), row 14 `workspaceId` filter, +ADR-025, +`OrgMember.WorkspaceId`; 2026-12-27 (docs close-out #515/#978: +3 ProblemCodes, +`org_invite_expired`, +`org.member.invited`, +4 endpoints, +`f-document-retention`, +`f-org-invite-expire`; 2026-12-26 (T-040-01 create organization: +1 endpoint `POST /orgs`, +ORG_SLUG_TAKEN, +org_created, +org.created, +4 PII columns, +4 tables, +1 idempotent POST; T-068-03-01 collector name on the public collection: no endpoint added; 2026-12-12: US-028-03 re-open collection: +1 endpoint; 2026-12-04: US-027-02 per-entry zip: +1 endpoint, +f-zip entry trigger, +collections entry zip blob; US-027-03 set entry status: +1 endpoint, +collection_status_changed, +collection.entry.status_changed; US-027-01 submissions dashboard: +1 endpoint; US-026-01 guest submission: +2 endpoints, +collection_submitted, +collection.entry.created, +2 PII columns, +collections container; US-025-01 create collection: +2 endpoints, +collection_created; 2026-11-19: F-PRF-001 branding close-out; 2026-11-17: Phase 0 gap sweep: endpoint table, telemetry count, token location; T-014-05 accountLocale key)

## 1. Closed sets (counts are load-bearing — cite them, don't re-enumerate in plans)

### ProblemCodes (`src/wa.domain/Errors/ProblemCodes.cs`) — **41 members**
`VALIDATION`, `UNAUTHENTICATED`, `FORBIDDEN`, `NOT_FOUND`, `TRANSFER_NOT_FINALIZED`,
`TRANSFER_SIZE_EXCEEDED`, `STORAGE_QUOTA_EXCEEDED`, `MAX_DOWNLOADS_REACHED`, `WRONG_PASSWORD`,
`TRANSFER_EXPIRED`, `TRANSFER_DELETED`, `FILES_GONE`, `IDEMPOTENCY_CONFLICT`, `RATE_LIMITED`,
`STRIPE_WEBHOOK_MISMATCH`, `EMAIL_UNSUBSCRIBED`, `LINK_EXPIRED`, `BILLING_UNAVAILABLE`,
`ACTIVE_TRANSFERS_EXCEEDED`, `FLAG_INVALID`, `FLAG_UNKNOWN`, `FEATURE_DISABLED`, `EXPORT_IN_FLIGHT`,
`LOGO_TOO_LARGE`, `LOGO_TYPE_INVALID`, `SCHEDULE_OUT_OF_WINDOW`, `Q_TOO_LONG`, `COLLECTION_FULL`, `SIGNATURE_TOO_LARGE`, `SIGN_STATE_CHANGED`, `ORG_SLUG_TAKEN` (US-040-01), `INVITE_REDEEMED`, `SELF_INVITE`, `ORG_LAST_ADMIN` (T-040-02), `AUDIT_EXPORT_TOO_LARGE`, `WORKSPACE_NAME_TAKEN`, `WORKSPACE_DISABLED`, `RESIDENCY_IMMUTABLE` (T-040-01-04), `SSO_ENFORCED` (T-038-04), `SCIM_UNAUTHORIZED` (T-039-03), `INTERNAL`.

### Telemetry (`src/wa.domain/Telemetry/TelemetryEvents.cs`) — **57 names** (TA-10.2, incl. `scim_sync` from T-039-01, "names are code")
Events: `upload_started`, `upload_completed`, `upload_failed`, `transfer_page_viewed`,
`transfer_not_found`, `password_correct`, `password_wrong`, `download_started`,
`download_completed`, `zip_generated`, `zip_failed`, `email_sent`, `email_failed`,
`user_created`, `login_success`, `login_failed`, `account_deleted`, `plan_changed`,
`translation_missing`, `admin_action`, `dlq_count`, `email.template_fallback`, `template_render_error`,
`branding_logo_missing`, `ad_impression`, `ad_error` (client-only, F-PRF-004), `collection_created` (server-only, property-free, US-025-01), `collection_submitted` (server-only; sizeBytes, durationMs, retries; US-026-01), `collection_status_changed` (server-only, property-free; submission status US-027-03, collection status US-028-03), `album_created` (server-only, property-free, US-034-01), `album_unlock_failed` (server-only; albumId, US-034-02), `album_uploaded` (server-emitted; sizeBytes, durationMs, retries, US-036-01), `album_item_viewed` (server-emitted; albumId, isVideo, US-036-03), `album_shared` (server-only, property-free, US-035-01), `album_opened` (server-emitted; albumId, isMobile, US-037-01), `org_created` (server-only, property-free, US-040-01), `album_download`, `document_sent`, `sign_state_viewed`, `signature_created`, `document_declined`, `document_voided`, `document_final_generated`, `org_invite_expired`, `org_audit_export`, `sso_login`, `sso_login_failed`, `scim_sync_failed` (server-emitted; orgSlug, reason, US-039-03).
Metrics: `upload.success_rate`, `link_to_download_seconds`, `expiry_job_lag_seconds`,
`email_failures_1h`, `active_transfers`, `storage_bytes_active`, `api.requests{status}`, `scim.last_sync_age_seconds`.

### Event types (`src/wa.domain/EventType.cs`) — **31 members** (TA-5.3 wire names)
transfer.created, transfer.expired, transfer.deleted, email.sent, email.failed, download.completed, zip.generated, user.created, account.deleted, plan.changed, admin.action, auth.magic_link_requested, billing.email_requested, document.created, document.signed, document.voided, document.completed, document.final_failed, sso.login, collection.created, collection.entry.created (US-026-01), collection.entry.status_changed (US-027-03), collection.status_changed (US-028-01), album.created (US-034-01), album.contributor_invited and album.item_added (US-036-01), album.status_changed (US-036-04), album.invited (US-035-01), org.created (US-040-01), org.member.invited (T-040-02), scim.user_synced (T-039-01). Unbackticked on purpose: verify_plan.py checks backticked dotted names against TelemetryEvents.

### PII closed list (`src/wa.domain/Privacy/ErasureScope.cs`) — **33 columns** (T-069; T-039-01: no PII column added, count corrected from the stale 21; +2 `CollectionEntry.SenderName/SenderEmail`, US-026-01; +4 Retained org columns, US-040-01: `Organization.Name`, `OrgMember.InvitedByEmail`, `OrgAuditEntry.ActorEmail/DetailsJson`)
`ErasureScope.AllColumns` = every `[Pii]` column (3 AccountSoftDelete, 2 TransferHardDelete, 12 Retained); `[NotPii]` only on `DownloadEvent.IpHash` and `Plan.Name`. Tests in `tests/wa.application.unit/Privacy/` pin the count and the two-way sync. Event payload keys allowed to carry a raw address (R8, `scripts/check-telemetry-pii.mjs`): **5** — `emails`, `senderEmail`, `email`, `to`, `actor`.

### CSS custom properties — **24 tokens** (16 color + 8 typography/shape)
**Colors live in `src/wa.web/src/styles/tokens.css`** (T-015-01): all 16 defined in each of `:root` (light default), `html[data-theme='dark']` and `html[data-theme='light']`; gated by `scripts/check-theme-tokens.mjs` + `check-contrast.mjs`. Typography/shape stay in `src/wa.web/src/index.css` `:root`. Light values:
Colors: `--bg #FFFFFF`, `--bg-subtle #F5F6F8`, `--bg-elevated #FFFFFF`, `--fg #101418`,
`--fg-muted #5F6B7A`, `--fg-faint #93A0AF`, `--accent #1F5FD6`, `--accent-hover #2F6FD8`,
`--accent-soft #EAF1FD`, `--on-accent #FFFFFF` (dark #101418, D-30), `--border #DDE2E8`, `--danger #B8322B`, `--danger-soft #FBEBEA`,
`--on-danger #FFFFFF` (dark #101418, D-31), `--success #1B7A45`, `--warning #8A5200` (light values; D-31).
Typography/shape: `--fs-display 40px`, `--fs-h1 28px`, `--fs-body 16px`, `--fs-small 14px`,
`--fs-tiny 12px`, `--radius-sm 6px`, `--radius-md 10px`, `--radius-lg 16px`.

## 2. API surface (`src/wa.api/Endpoints/*Endpoints.cs`, mapped from `Program.cs` since CHORE-code-style-2; DI in `ApiServices.cs`) — **94 route+method mappings** (T-030-01-02 #1026: +`GET /documents`, TA-4.2 #72) (recounted 2026-12-30 by grep of `.Map(Get|Post|Put|Patch|Delete)(` in `src/wa.api/Endpoints` and `Program.cs`, which includes #67-71; the earlier "62 (61 always-on + 1 Development-only)" was stale and the always-on / Development-only split is not re-verified. Earlier history: T-040-02 +4 org member/invite endpoints; the audit GETs from #987 are not listed yet; recounted from `Map*` calls 2026-12-12 — the earlier 45 had drifted and the table lacked `GET /features`, `GET /transfers/{id}/analytics`, `GET`+`POST /auth/me/export`, `GET /admin/erasures`. History: end of Phase 0 = 36; +3 F-BIL-002: checkout, portal, Stripe webhook; +1 F-BIL-003 US-020-03: `GET /billing/plan`; 39 always-on + 1 Development-only; +3 F-PRF-001 US-021-04: `GET/PUT/DELETE /auth/me/logo` = 42 always-on + 1 Development-only; +2 F-COL-001 US-025-01: `POST /collections`, `GET /public/collections/{linkId}`; +2 F-COL-002 US-026-01: submission draft + finalize; +1 F-UXR-007 US-066-01: `GET /plans` (anonymous, TA-4.2 #34); +1 F-COL-004 US-028-03: `POST /collections/{id}/reopen`)

| Area | Route | Method |
|---|---|---|
| Infra | `/` · `/health` | GET · GET |
| Features | `/api/v1/features` | GET |
| Billing | `/api/v1/plans` | GET |
|  | `/api/v1/billing/plan` (cookie; plan, usage, limits, features, nullable `collectorName` by the D-34 rule, US-068-01) | GET |
| Infra (Development only) | `/api/v1/dev/chaos?kind=internal\|rate_limited` | GET |
| Upload/send | `/api/v1/transfers/draft` (optional `draftId` adds files to an existing draft, T-064-05-02) | POST |
| | `/api/v1/transfers/draft/{draftId}/finalize` | POST |
| | `/api/v1/transfers/{id}/send` | POST |
| | `/api/v1/transfers/{id}/resend` | POST |
| My Files (owner) | `/api/v1/transfers` | GET |
| | `/api/v1/transfers/{id}` | GET / DELETE |
| | `/api/v1/transfers/{id}/analytics` | GET |
| Public (recipient) | `/api/v1/public/transfers/{linkId}` | GET |
| | `/api/v1/public/transfers/{linkId}/unlock` | POST |
| | `/api/v1/public/transfers/{linkId}/files/{fileId}/download-url` | GET |
| | `/api/v1/public/transfers/{linkId}/download-all-url` | GET |
| Albums | `/api/v1/albums` (owner, `feature.albums` gate; GET items carry coverThumbUrl; T-034-01-02) | GET / POST |
| Albums | `/api/v1/albums/{id}` (owner, `feature.albums` gate; body `{ status?, coverItemId? }` active\|closed, cover item; US-036-04, US-036-02) | PATCH |
| Albums | `/api/v1/albums/{id}/items` and `.../items/{itemId}/download-url` (owner, cookie, no album password, `feature.albums` gate; TA-4.2 rows 36-37) | GET |
| Albums | `/api/v1/albums/{id}/invite` (owner, `feature.albums` gate; body `{ emails[] }`; US-035-01) | POST |
| Public (album) | `/api/v1/public/albums/{linkId}` | GET |
| | `/api/v1/public/albums/{linkId}/unlock` | POST |
| Collections | `/api/v1/collections` (Pro+, `feature.collect` gate) | POST |
| | `/api/v1/collections/{id}/entries` (owner, `feature.collect` gate; cursor paging, limit ≤ 25; US-027-04 `q` name/email search + `status` filter; US-068-02 `collection.createdAt` and `receivedCount`) | GET |
| | `/api/v1/collections/{id}/reopen` (owner, `feature.collect` gate; body `{ dueAt? }`; US-028-03) | POST |
| | `/api/v1/collections/{id}/entries/{entryId}` (owner, `feature.collect` gate; body `{ status }`) | PATCH |
| | `/api/v1/collections/{id}/entries/{entryId}/download-all-url` (owner, `feature.collect` gate; 200 `{ url }` / 202 `{ pollAfterSec }`) | GET |
| | `/api/v1/public/collections/{linkId}` (`feature.collect` gate; returns nullable `collectorName` and `dueAt`, owner-plan `limits`) | GET |
| | `/api/v1/public/collections/{linkId}/submissions/draft` (anonymous, `feature.collect` gate) | POST |
| | `/api/v1/public/collections/{linkId}/submissions/draft/{draftId}/finalize` (anonymous, `feature.collect` gate, `Idempotency-Key`; 201 `collectorName` is nullable) | POST |
| Organizations | `/api/v1/orgs` (cookie, Business plan, `Idempotency-Key`; body `{ name, slug?, region? }`; 201 `{ id, slug, name, region, plan, role, generalWorkspaceId, createdAt }`; 409 ORG_SLUG_TAKEN with suggestions in `errors[]`; US-040-01) | POST · GET |
| Organizations | `/api/v1/orgs/{orgId}` (cookie, OrgAdmin; #58 body `{ name }`; 200 `{ id, slug, name, region, plan, role }`; 409 RESIDENCY_IMMUTABLE on a region; audit `org.updated`) | PATCH |
|  | `/api/v1/orgs/{orgId}/members` (cookie, OrgAdmin; #52 `{ items }`; T-040-02-03) | GET |
|  | `/api/v1/orgs/{orgId}/members/invite` (cookie; body `{ emails }`; T-040-02) | POST |
|  | `/api/v1/orgs/{orgId}/members/{userId}` (cookie; PATCH body `{ role }`, DELETE no body; T-040-02) | PATCH · DELETE |
|  | `/api/v1/orgs/invites/accept` (cookie; T-040-02) | POST |
|  | `/api/v1/orgs/{orgId}/workspaces` (cookie, OrgAdmin; #67 create body `{ name, description? }`, 409 WORKSPACE_NAME_TAKEN; #68 list `{ items }`, each with `limitsOverrides`; US-043-01) | POST · GET |
|  | `/api/v1/orgs/{orgId}/workspaces/{wsId}` (cookie, OrgAdmin; #69 PATCH body `{ name?, plan?, limitsOverrides? }`, `limitsOverrides` on the response; US-043-02) | PATCH |
|  | `/api/v1/orgs/{orgId}/workspaces/{wsId}/archive` (cookie, OrgAdmin; #70, US-043-03) | POST |
|  | `/api/v1/orgs/{orgId}/idp` (cookie, OrgAdmin; TA-4.2 #73 read; save and remove per F-ENT-001 endpoints list, T-038-01 Entra ID connect) | GET · POST · DELETE |
|  | `/api/v1/orgs/{orgId}/workspaces/{wsId}/members/{userId}` (cookie, OrgAdmin; #71, no body, the target workspace is the path; US-043-03) | PATCH |
| Email | `/unsubscribe/{token}` | GET |
| Auth | `/api/v1/auth/signup` · `/magic-link` · `/magic-link/redeem` · `/forgot-password` · `/login` · `/logout` | POST (each) |
| | `/api/v1/auth/me` | GET / PATCH / DELETE |
| | `/api/v1/auth/me/logo` | GET / PUT / DELETE |
| | `/api/v1/auth/me/export` | GET / POST |
| Admin | `/api/v1/admin/overview` · `/audit-recent` · `/erasures` · `/suppressions` · `/transfers` · `/users` · `/flags` | GET (each) |
| | `/api/v1/admin/suppressions/{id:guid}` · `/transfers/{id:guid}` · `/users/{id:guid}` | DELETE (each) |
| | `/api/v1/admin/users/{id:guid}` | PATCH |
| | `/api/v1/admin/flags/{key}` | PUT |

## 3. Auth & session wiring facts

- **Session cookie:** name `wa.session`, HttpOnly, set by endpoints (NOT middleware); JS cannot read it. Client mirrors the profile DTO in localStorage under key **`protoDrop.session`** (`src/wa.web/src/core/auth/session.ts:18`).
- **Middleware order** (`Program.cs:23–36`): SecurityHeaders → Cors → Correlation → IpRateLimiting → Idempotency → Session (reads cookie, sets `HttpContext.Items['wa.session.userId']`, refreshes < 15 d remaining) → SerilogRequestLogging → GlobalError (business codes keep status; others 500 INTERNAL) → PlanContext. The request log sits directly outside GlobalError, so it logs the status the client receives; idempotency replays and 429s stop earlier and write no request line. `TimeProvider.System` is registered in both composition roots (`ApiServices.cs`, `WorkerServices.cs`); `[LoggerMessage]` log events carry `EventId`/`EventName`.
- **Idempotency-protected POSTs** (`src/wa.api/Middleware/IdempotencyMiddleware.cs` `IsProtectedPath`) — **4**: transfer finalize, transfer send, `POST /api/v1/orgs` (exact path, US-040-01), collection submission finalize (`/api/v1/public/collections/{linkId}/submissions/draft/{draftId}/finalize`, US-026-01).
- **Blob containers** (`BlobContainerBootstrap` + `infra/bicep/modules/storage.bicep`) — **5 app containers**: `staging`, `transfers`, `exports`, `avatars`, `collections` (last two: no lifecycle rule); bicep adds `deploy` (Flex package).
- **CORS** (`src/wa.api/Middleware/CorsAllowListMiddleware.cs`): allowlist from config key `Wa:Cors:AllowedOrigins` (comma-separated); echoes exact origin + `Vary: Origin`, never `*`; preflight answered by middleware with 1 h cache, allowed headers `Authorization, Content-Type, Idempotency-Key`.
- **Stores:** `IAppUserStore` (`src/wa.application/UseCases/Auth/Interfaces/IAppUserStore.cs`) — `FindByEmailAsync`, `CreateAsync`, `GetByIdAsync` (null when unknown OR soft-deleted), `UpdateProfileAsync` (null arg = leave column alone; empty displayName → email local part), `SoftDeleteWithReHomeAsync` (one transaction, returns false on unknown id).
  `IAuthTokenStore` — `FindByHashAsync(sha256Hex)`, `CreateAsync(AuthToken)`, `MarkRedeemedAsync` (first redeem wins).
- **Magic-link token:** stored as SHA-256 hex (64 chars), single-use via `RedeemedAtUtc`.
- **Org invite token (T-040-02, ADR-023):** `AuthToken` purpose 4 (`OrgInvitePurpose`) with `OrganizationId` set; 7-day validity (`ORG_INVITE_DAYS`, D-42); magic-link redeem refuses it; expired by `f-org-invite-expire` every 15 min.
- **Document retention (T-033-01-02, D-40):** `DocumentRetention.Days` = 90 after a document ends; `f-document-retention` runs 03:00 UTC nightly and deletes blobs, final PDF and rows; an expired final PDF returns 410 `LINK_EXPIRED` (`GET /api/v1/sign/{linkId}/final/{token}`).
- **`/auth/me` profile fields (F-XCT-003 US-046-01):** `PATCH` body is additive — `emailNotifications` (bool?, absent = unchanged; 404 FEATURE_DISABLED when `feature.emailSettings` off); `GET` returns the effective value via `AppUser.EmailNotificationsOn(bool?) => stored ?? true`. Column: `AppUser.EmailNotificationsEnabled BIT NULL` (no default constraint).
- **f-email audience (F-XCT-003 US-046-02):** handlers = `SendNotificationEmailsHandler` (recipient), `SendMagicLinkEmailHandler` + `SendForgotPasswordEmailHandler` (auth), `SendBillingEmailHandler` (billing), `SendCollectionStatusEmailHandler` (recipient, T-029-02/03; template folders `collection-done`, `collection-accepted`, `collection-declined`), `SendAlbumShareEmailHandler` (recipient, US-035-01; template folder `album-invite`); none takes `OwnerNotificationGate` (it has no production caller yet). Closed lists pinned in `tests/wa.workers.unit/Email/EmailAudienceClassificationTests.cs` (handlers, EmailEnvelopeDispatcher ctor (CHORE-local-email: shared by the SB trigger `EmailFunction` and the HTTP trigger `f-email-handoff`), template folders, EventType). Window: one in-flight message (EC-046-1).

## 4. Storage keys & client constants

| Key | Value | Location |
|---|---|---|
| Session mirror | `protoDrop.session` | web localStorage |
| CSRF/idempotency header | `Idempotency-Key` | CORS-allowed header |
| Account language (AC-014-3) | `protoDrop.accountLocale` — one of the 8 locales; absent = browser → en; survives sign-out; written by Profile and the guest footer (`features/landing/SiteFooter.tsx`, T-062-05-02), both via `setAccountLocale`; only `core/i18n/init.ts` (`readAccountLocale`/`setAccountLocale`) touches it | web localStorage |

## 5. Maintenance rules (for the Coder docs step)

1. Added/removed ProblemCode, telemetry name, CSS token, or endpoint → update §1–§2 **in the same commit**.
2. Counts in headers are load-bearing; if a plan cites an old count, `verify_plan.py` flags it.
3. Keep this file under ~150 lines — it is read into every architect context.
