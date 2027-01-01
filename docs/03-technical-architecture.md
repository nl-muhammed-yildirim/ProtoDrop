# Technical Architecture Plan — ProtoDrop File Transfer Platform

**Version 0.2** | **Last updated:** 2026-08-23
**Companions:** Product Analysis v0.2, Feature Plan v0.2
**Stack:** .NET 10 (Minimal API) · **Clean (onion) architecture** · **CQRS via MediatR 12.5** · Azure · React 18 + TypeScript + Vite · **Development environment: Visual Studio 2026**

---

## TA-0 — How to Use This Document with AI

### TA-0.1 Section reference convention
Cite sections by ID in prompts: *"The expiry job is specified in TA-6.3; implement it in `wa.workers`."* IDs are stable — do not renumber when editing.

### TA-0.2 Golden rules (apply to every implementation prompt)

1. **No new NuGet/npm package** without adding a line to the ADR table (TA-17).
2. **No literal limit values** in code — always read from the Limits Registry (TA-3.4).
3. **Every background event** uses the envelope in TA-5.2 and one of the event types in TA-5.3.
4. **Every DB schema change** is an EF Core migration in `wa.infrastructure/Persistence` — never manual SQL in prod (TA-3.7).
5. **Error responses** always use the Problem+JSON shape in TA-4.1.3.
6. **Telemetry** uses only event/metric names from TA-10.2.
7. Dependency rule: `wa.domain → wa.application → (wa.infrastructure ← wa.api, wa.workers)`. The domain must never reference EF or Azure.
8. **CQRS via MediatR 12.5:** one `IRequest<T>` + handler per use case in `wa.application`; no `DbContext` in domain or use cases (TA-2.4).
9. Domain events are **MediatR-free** — they go through `IEventPublisher` (outbox → Service Bus).

### TA-0.3 Prompt template

```text
You are implementing {FEATURE_ID} on our ProtoDrop platform.
ARCHITECTURE: see Technical Architecture Plan v0.2, sections {TA_SECTIONS}.
REPO LAYOUT: follow TA-2 exactly. DEPENDENCY RULE: TA-0.2(7). CQRS: TA-0.2(8).
Implement {SCOPE}. Satisfy {AC_IDS}. Handle {EC_IDS}.
Emit telemetry exactly per TA-10.2. Add tests per TA-14.
Definition of Done: Feature Plan §0.3.
IDE: Visual Studio 2026, .NET 10 SDK via global.json.
```

---

## TA-1 — System Overview

### TA-1.1 Component diagram

```
                    ┌────────────────────────────────────────────────────────────┐
                    │                        azuredomain.com                      │
  Browser (guest)   │                                                             │
  ───────────┐      ▼                                                              │
  Drag&drop   │  www.example.com ──► Front Door (CDN/WAF) ──► SWA (React SPA)     │
  Files       │        api.example.com ──┐                                        │
              │                          ▼                                        │
              │                   wa-api (Container App, .NET 10)                │
              │                          │        │        │                      │
              │                          ▼        │        ▼                      │
              │            Azure SQL (VNet)       │   Service Bus (topic: core)   │
              │                          │       │         │          ▲           │
              │                          ▼       │         ▼          │           │
              │            Blob Storage ◄────────┼────── wa-workers  │           │
              │            (staging + transfers) │   (Functions:     │           │
              │            via short-lived SAS   │    email, expire, │           │
              │                                 │    delete, zip)   │           │
              │   Stripe ◄── webhooks ──────────┼───────────────────┘           │
              │   Communication Hub (email) ◄───┘                               │
              └───────────────────────────────────────────────────────────────────┘
```

### TA-1.2 Component inventory

| Component | Tech | Scales by | Responsibility (and ONLY that) |
|---|---|---|---|
| `wa.web` | React 18 + Vite, Azure Static Web Apps | static | All UI. Talks to `wa-api` + Blob SAS directly. |
| `wa-api` | .NET 10 Minimal API, Container App | CPU 60%, min 1 / max 10 | All HTTP endpoints, MediatR use cases, DB writes, SAS minting, event publishing. **Never proxies file bytes.** |
| `wa-workers` | Azure Functions (Flex Consumption) | per-function | Async: email, expiry, deletion, zip. No public HTTP except zip. |
| `wa-sql` | Azure SQL Database (B-Server, VNet + PIP) | vCores | System of record (TA-3). |
| `wa-blob` | Azure Blob Storage (LRS → GRS in prod) | n/a | File bytes: `staging`, `transfers` containers. |
| `wa-sb` | Azure Service Bus (Standard) | n/a | Durable async decoupling (TA-5). |
| `wa-ch` | Azure Communication Hub (Email) | n/a | All transactional email. |
| `wa-fd` | Front Door (Standard, WAF) | n/a | Routing, WAF rate limits, TLS, CDN for web assets. |
| `wa-ai` | Application Insights | n/a | Logs/metrics/traces/alerts (TA-10). |
| `wa-kv` | Key Vault | n/a | All secrets (TA-9.5). |
| `wa-acr` | Container Registry (Basic) | n/a | Container images. |
| Stripe | SaaS | n/a | Billing (P1). |

### TA-1.3 Traffic flows (summary; details in TA-7)

- **Upload:** browser → Blob SAS (bytes), `wa-api` (metadata only).
- **Download:** browser ← Blob SAS (bytes), `wa-api` (mint URLs).
- **Async:** `wa-api` → Service Bus → `wa-workers`.
- **File bytes NEVER flow through `wa-api`.** This is the single most important cost/latency rule.

### TA-1.4 Environments

| | dev | staging | prod |
|---|---|---|---|
| Subdomain | `*.dev.example.com` | `*.staging.example.com` | `example.com`, `www.`, `api.` |
| SQL | B-Server 1 vCore | B-Server 2 vCores | B-Server Auto 4 vCores |
| Container App | min 1 / max 2 | min 1 / max 4 | min 1 / max 10 |
| Functions | 1 | 1 | 1 (Flex Consumption, scale per function) |
| TLS | Front Door auto-cert | Front Door auto-cert | Custom domain + cert |
| Data | seeded test data | prod-shaped synthetic | live |

---

## TA-2 — Repository Structure (monorepo)

### TA-2.1 Tree

```
/
├─ src/
│  ├─ wa.domain/                     # NO external deps (no EF, no Azure SDK, no MediatR)
│  │  ├─ Entities/                   # Transfer, FileItem, BlobRef, AppUser, Plan, ...
│  │  ├─ ValueObjects/               # LinkId, EmailAddress, ...
│  │  └─ Domain/                     # domain logic: limits resolution, refcounting, expiry math
│  ├─ wa.application/                # references: wa.domain
│  │  ├─ UseCases/{Feature}/         # MediatR IRequest+handler per use case (CQRS)
│  │  │  ├─ Transfers/               # CreateDraft, FinalizeTransfer, SendTransfer, Resend, ...
│  │  │  ├─ Auth/                    # Signup, Login, RedeemMagicLink, ForgotPassword, ...
│  │  │  ├─ Admin/                   # GetOverview, SearchTransfers, SetFlag, ...
│  │  │  └─ Billing/                 # (P1) CreateCheckoutSession, HandleStripeWebhook, ...
│  │  ├─ Ports/                      # abstractions (outward-facing): ITransferRepository,
│  │  │                              # IBlobStore, ILimitsProvider, IEventPublisher, IEmailSender...
│  │  └─ Common/                     # Result, paging, validation behaviors (FluentValidation)
│  ├─ wa.infrastructure/             # references: wa.application
│  │  ├─ Persistence/                # WaDbContext, EF mappings, Migrations (EF's only home)
│  │  ├─ Blob/                       # BlobStoreAdapter, SAS minting
│  │  ├─ Events/                     # SbEventPublisher, Outbox
│  │  └─ Email/                      # CommunicationHubEmailSender
│  ├─ wa.api/                        # references: wa.infrastructure, wa.application
│  │  ├─ Endpoints/                  # TransferEndpoints.cs, AuthEndpoints.cs, AdminEndpoints.cs
│  │  ├─ Pipeline/                   # correlation, error mapping (Problem+JSON), validation
│  │  ├─ Caches/                     # PlansCache, FlagsCache (30 s TTL)
│  │  ├─ ApiServices.cs              # DI: AddMediatR, services, Serilog, CORS, rate limit (CHORE-code-style-2)
│  │  └─ Program.cs                  # host wiring + middleware order + Map*Endpoints calls
│  ├─ wa.workers/                    # references: wa.infrastructure (own host for jobs)
│     ├─ Functions/
│     │  ├─ EmailFunctions.cs
│     │  ├─ ExpiryFunctions.cs
│     │  ├─ DeletionFunctions.cs
│     │  └─ ZipFunctions.cs
│     └─ Adapters/                   # job-specific adapters (ChEmailSender reuse, JobLockStore)
│  └─ wa.web/                        # React SPA, in-solution via package.json (TA-8.2)
├─ infra/
│  ├─ bicep/
│  │  ├─ main/                       # per-env param files: dev.bicep, staging.bicep, prod.bicep
│  │  ├─ modules/{network, sql, storage, servicebus, insights, containerapp, functionapp,
│  │  │           frontdoor, staticwebapp, identity, keyvault}
│  │  └─ tests/                      # bicep tests
│  └─ domains/                       # DNS notes
├─ tests/
│  ├─ wa.domain.unit/                # xUnit — pure domain tests (no host)
│  ├─ wa.application.unit/           # xUnit — use case tests (ports faked)
│  ├─ wa.api.integration/            # WebApplicationFactory + Testcontainers SQL + Azurite
│  └─ e2e/                           # Playwright (runs vs staging)
├─ .github/workflows/{ci.yml, cd-staging.yml, cd-prod.yml}
├─ docs/adr/                         # mirrors TA-17, one file per ADR
└─ wa.sln
```

### TA-2.2 Project dependency rule

`wa.domain` → nothing. `wa.application` → `wa.domain`. `wa.infrastructure` → `wa.application`.
`wa.api` / `wa.workers` → `wa.infrastructure` (composition root). No cycles;
`wa.api` never references `wa.workers`. **EF Core never appears in `wa.domain` or `wa.application`.**

### TA-2.3 Clean (onion) architecture rule (new in v0.2)

- **`wa.domain`** — entities, value objects, invariants. POCOs only; zero external packages.
- **`wa.application`** — use cases (CQRS commands/queries + handlers), ports (interfaces). Depends on domain only.
- **`wa.infrastructure`** — adapters for every port: EF Core + `WaDbContext` (the *only* home of EF), Blob, Service Bus, Communication Hub.
- **`wa.api`** — HTTP edge: endpoint groups, pipeline (correlation, error mapping, validation), DI composition root.
- **`wa.workers`** — background edge: Functions that consume events/timers; owns job-specific adapters.
- **`wa.web`** — React SPA (Vite); in-solution via `package.json` (VS 2026 web project), runs via npm in a terminal (TA-8.2).
- **Dependency inversion:** every port in `wa.application` has exactly one adapter in `wa.infrastructure` (or `wa.workers` for job-local ports); registered at the composition root.
- **EF never leaks into core:** no `IQueryable<T>` in use cases; ports return entities/DTOs; repositories hide EF.

### TA-2.4 CQRS (MediatR 12.5) rule (new in v0.2)

- **One `IRequest<T>` / handler per use case** in `wa.application/UseCases/{Feature}/`. Naming: `{Verb}{Noun}Command` / `{Verb}{Noun}Query` (e.g. `FinalizeTransferCommand`, `GetTransferQuery`).
- **Version frozen at MediatR 12.5** (pinned in CI; upgrade = ADR).
- **Cross-cutting only in pipeline:** validation via a MediatR `Behavior` (FluentValidation), correlation + logging via behaviors; use-case handlers stay thin.
- **Domain events stay MediatR-free:** use cases call `IEventPublisher` (outbox row + publish) instead of `IPublisher.Publish(DomainEvent)`, so `wa.application` never depends on MediatR's eventing.
- **Commands** mutate (and may publish events); **Queries** return DTOs and never mutate (except idempotency-safe counters).
- Thin endpoints: an endpoint group maps HTTP → request → `ISender.Send` → result; no logic in endpoint bodies (TA-4.2a).

### TA-2.5 Development environment (new in v0.2)

- **Visual Studio 2026** is the primary IDE (workloads: ASP.NET and Web Development + .NET Desktop).
- **.NET 10 SDK** pinned via `global.json` (`{ "sdk": { "version": "10.0.100", "rollForward": "latestMajor" } }`).
- Local data tier via `docker-compose.local.yml` (SQL Server 2022 + Azurite) — see AGENT.md §5.
- Frontend (`src/wa.web`) is a VS 2026 web project in the .sln (via `package.json`); it runs via npm/Vite in a terminal from within VS.

### TA-2.6 Required packages (pinned in CI; new ones need an ADR)

**wa.domain** (NuGet): *(none — pure POCOs)*

**wa.application** (NuGet): `MediatR` 12.5 · `FluentValidation` 11.x · `FluentValidation.DependencyInjectionExtensions`

**wa.infrastructure** (NuGet): `Microsoft.EntityFrameworkCore.SqlServer` 10.x · `Azure.Storage.Blobs` 12.x · `Azure.Identity` 1.x · `Azure.Messaging.ServiceBus` 12.x · `Azure.Communication.Email` 1.x · `Stubble` (Mustache)

**wa.api** (NuGet): `MediatR` 12.5 · `Serilog.AspNetCore` · `Serilog.Sinks.ApplicationInsights` · `Swashbuckle.AspNetCore` · `AspNetCoreRateLimit`

**wa.workers** (NuGet): `Microsoft.Azure.Functions.Hosting` · `Microsoft.Extensions.Hosting` · `Azure.Storage.Blobs` · `Azure.Messaging.ServiceBus` · `Azure.Communication.Email` · `Stubble` · `Serilog*` (same set)

**Billing (P1):** `Stripe.net` 14.x (wa.api + wa.application ports)

Tests: `xUnit` · `Moq` (or NSubstitute) · `FluentAssertions` · `Testcontainers` · `Testcontainers.MsSql`

**wa-web** (npm)
`react` 18 · `@tanstack/react-query` 5.x · `zustand` 5.x · `i18next` · `react-i18next` · `@azure/storage-blob` 12.x · `tailwindcss` 3.x · `typescript` 5.x · `vite` 5.x · `vitest` · `eslint` · `playwright` (dev)
*Deliberately no* Redux, no UI component kit, no axios (use `fetch` wrapper in `core/api`).

---

## TA-3 — Data Architecture

### TA-3.1 Conventions

- All timestamps `DATETIME2` UTC, suffixed `...AtUtc`.
- IDs: `UNIQUEIDENTIFIER`, generated by **clients** (the API generates IDs before any insert; enables idempotency and event-first ordering).
- Soft-delete only for `AppUser` and `Transfer` (`DeletedAtUtc`); everything else is hard-deleted by jobs.
- Money never stored in DB (Stripe is truth — see TA-7.5).

### TA-3.2 SQL DDL (authoritative; EF migrations must match)

```sql
-- ============ PLANS ============
CREATE TABLE dbo.Plan (
    Id           UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_Plan PRIMARY KEY,
    Code         VARCHAR(32)  NOT NULL CONSTRAINT UQ_Plan_Code UNIQUE,
    Name         VARCHAR(64)  NOT NULL,
    LimitsJson   NVARCHAR(MAX) NOT NULL,   -- LimitsRecord JSON, see TA-3.4
    FeaturesJson NVARCHAR(MAX) NOT NULL,   -- bools: ads, scheduling, analytics, branding
    SortOrder    INT          NOT NULL CONSTRAINT DF_Plan_Sort DEFAULT 0
);

-- ============ USERS ============
CREATE TABLE dbo.AppUser (
    Id             UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_AppUser PRIMARY KEY,
    Email          VARCHAR(320)   NOT NULL CONSTRAINT UQ_AppUser_Email UNIQUE, -- stored lowercased
    EmailConfirmed BIT            NOT NULL CONSTRAINT DF_AppUser_Conf DEFAULT 0,
    DisplayName    NVARCHAR(100)  NOT NULL,
    PasswordHash   VARCHAR(256)   NULL,  -- PBKDF2 (ASP.NET Identity PasswordHasher)
    PlanId         UNIQUEIDENTIFIER NOT NULL CONSTRAINT FK_AppUser_Plan REFERENCES dbo.Plan(Id),
    Theme          VARCHAR(16)    NOT NULL CONSTRAINT DF_AppUser_Theme DEFAULT 'system',
    OrgName        NVARCHAR(60)   NULL,   -- F-PRF-001 (FR-021-5)
    OrgLogoBlobPath VARCHAR(400)  NULL,   -- F-PRF-001 (avatars/{userId:N}/logo, TA-3.5)
    EmailNotificationsEnabled BIT NULL,   -- F-XCT-003 (FR-046-1): NULL=on, 0=off, 1=explicit on; no default constraint
    PrimaryOrgId   UNIQUEIDENTIFIER NULL CONSTRAINT FK_AppUser_PrimaryOrg REFERENCES dbo.Organization(Id), -- F-ENT-003 (EC-040-1): first-org-wins
    CreatedAtUtc   DATETIME2      NOT NULL,
    DeletedAtUtc   DATETIME2      NULL
);

CREATE TABLE dbo.AuthToken (               -- magic links, single-use
    Id             UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_AuthToken PRIMARY KEY,
    Email          VARCHAR(320)   NOT NULL,
    TokenHash      CHAR(64)       NOT NULL CONSTRAINT UQ_AuthToken_Hash UNIQUE, -- sha256(token)
    Purpose        TINYINT        NOT NULL,  -- 0=signup,1=login,2=forgot
    ExpiresAtUtc   DATETIME2      NOT NULL,
    RedeemedAtUtc  DATETIME2      NULL,
    CreatedAtUtc   DATETIME2      NOT NULL
);

-- ============ TRANSFERS ============
CREATE TABLE dbo.Transfer (
    Id                 UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_Transfer PRIMARY KEY,
    LinkId             CHAR(8)     NOT NULL CONSTRAINT UQ_Transfer_LinkId UNIQUE,
    OwnerAppUserId     UNIQUEIDENTIFIER NULL CONSTRAINT FK_Transfer_Owner REFERENCES dbo.AppUser(Id),
    Status             TINYINT     NOT NULL,   -- 0 Draft,1 Active,2 Expired,3 DownloadLimit,4 Deleted
    ExpiresAtUtc       DATETIME2   NOT NULL,
    MaxDownloads       INT         NOT NULL,
    DownloadsCount     INT         NOT NULL CONSTRAINT DF_T_Downloads DEFAULT 0,
    PasswordHash       VARCHAR(256) NULL,
    SenderName         NVARCHAR(100) NOT NULL,
    SenderEmail        VARCHAR(320) NULL,
    Note               NVARCHAR(500) NULL,
    ScheduledSendAtUtc DATETIME2   NULL,
    TotalBytes         BIGINT      NOT NULL CONSTRAINT DF_T_Bytes DEFAULT 0,
    FileCount          INT         NOT NULL CONSTRAINT DF_T_FileCount DEFAULT 0,
    SupersededBy       UNIQUEIDENTIFIER NULL CONSTRAINT FK_T_Super REFERENCES dbo.Transfer(Id),
    CreatedAtUtc       DATETIME2   NOT NULL,
    ExpiredAtUtc       DATETIME2   NULL,
    DeletedAtUtc       DATETIME2   NULL
);
CREATE INDEX IX_Transfer_Expiry  ON dbo.Transfer (Status, ExpiresAtUtc) INCLUDE (Id);
CREATE INDEX IX_Transfer_Owner   ON dbo.Transfer (OwnerAppUserId, CreatedAtUtc DESC);
CREATE INDEX IX_Transfer_Sched   ON dbo.Transfer (Status, ScheduledSendAtUtc);

-- ============ COLLECT (F-COL-001, US-025-01, FR-025-3) — built as migrations AddCollection + AddCollectionFieldSetup + AddCollectionDueIndex ============
CREATE TABLE dbo.Collection (
    Id             UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_Collection PRIMARY KEY,
    OwnerAppUserId UNIQUEIDENTIFIER NOT NULL CONSTRAINT FK_Collection_Owner REFERENCES dbo.AppUser(Id),
    Title          NVARCHAR(80)  NOT NULL,   -- Collection.TitleMaxLength (D-23, domain constant)
    Description    NVARCHAR(500) NULL,       -- Collection.DescriptionMaxLength (D-23, domain constant)
    DueAtUtc       DATETIME2     NULL,
    Status         TINYINT       NOT NULL,   -- 0 Open, 1 PastDue, 2 Closed
    LinkId         CHAR(8)       NOT NULL CONSTRAINT UQ_Collection_LinkId UNIQUE,
    CreatedAtUtc   DATETIME2     NOT NULL,
    ClosedAtUtc    DATETIME2     NULL,
    RequireName    BIT           NOT NULL,   -- FR-025-1 default 1 (US-025-03); defaults applied by CreateCollectionHandler
    RequireEmail   BIT           NOT NULL,   -- default 0
    RequireFiles   BIT           NOT NULL    -- default 1; a later setup edit applies to new submissions only
);
CREATE INDEX IX_Collection_Owner ON dbo.Collection (OwnerAppUserId, CreatedAtUtc);
CREATE INDEX IX_Collection_Due   ON dbo.Collection (Status, DueAtUtc);   -- US-025-04: F-COL-004 timer query (Status=0/1 AND DueAtUtc <= now)

-- F-COL-002 (US-026-01, FR-026-6) — built as migration 20261128184256_AddCollectionEntry (forward-only in practice: Down cannot restore FileItem.TransferId NOT NULL once entry files exist)
CREATE TABLE dbo.CollectionEntry (
    Id            UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_CollectionEntry PRIMARY KEY,
    CollectionId  UNIQUEIDENTIFIER NOT NULL CONSTRAINT FK_CollectionEntry_Collection REFERENCES dbo.Collection(Id),
    SenderName    NVARCHAR(100) NULL,        -- CollectionEntry.SenderNameMaxLength; PII
    SenderEmail   VARCHAR(320)  NULL,        -- CollectionEntry.SenderEmailMaxLength; stored lowercased; PII
    SizeBytes     BIGINT        NOT NULL,
    FileCount     INT           NOT NULL,
    Status        TINYINT       NOT NULL,    -- 0 Received, 1 Accepted, 2 Declined, 3 Done (CollectionEntryStatus)
    CreatedAtUtc  DATETIME2     NOT NULL,
    DoneAtUtc     DATETIME2     NULL
);
CREATE INDEX IX_CollectionEntry_Collection ON dbo.CollectionEntry (CollectionId, CreatedAtUtc);   -- covers the FK + the owner's entry list

-- ============ STORAGE (ref-counted) ============
CREATE TABLE dbo.BlobRef (
    Id                     UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_BlobRef PRIMARY KEY,
    BlobPath               VARCHAR(400) NOT NULL CONSTRAINT UQ_BlobRef_Path UNIQUE,
    SizeBytes              BIGINT       NOT NULL,
    RefCount               INT          NOT NULL CONSTRAINT DF_BlobRef_C DEFAULT 1,
    CreatedAtUtc           DATETIME2    NOT NULL,
    PhysicallyDeletedAtUtc DATETIME2    NULL
);
CREATE INDEX IX_BlobRef_Cleanup ON dbo.BlobRef (PhysicallyDeletedAtUtc)
    WHERE RefCount = 0 AND PhysicallyDeletedAtUtc IS NOT NULL;

CREATE TABLE dbo.FileItem (              -- a file of a transfer OR of a collection entry (exactly one parent, FR-026-6; US-026-01)
    Id                UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_FileItem PRIMARY KEY,
    TransferId        UNIQUEIDENTIFIER NULL     CONSTRAINT FK_FileItem_T  REFERENCES dbo.Transfer(Id),        -- nullable since AddCollectionEntry
    CollectionEntryId UNIQUEIDENTIFIER NULL     CONSTRAINT FK_FileItem_CE REFERENCES dbo.CollectionEntry(Id), -- US-026-01
    BlobRefId         UNIQUEIDENTIFIER NOT NULL CONSTRAINT FK_FileItem_B  REFERENCES dbo.BlobRef(Id),
    OriginalName      NVARCHAR(500)    NOT NULL,
    SizeBytes         BIGINT           NOT NULL,
    ContentType       VARCHAR(200)     NULL,
    SortOrder         INT              NOT NULL,
    CONSTRAINT CK_FileItem_Parent CHECK (([TransferId] IS NOT NULL AND [CollectionEntryId] IS NULL) OR ([TransferId] IS NULL AND [CollectionEntryId] IS NOT NULL))
);
CREATE UNIQUE INDEX UQ_FileItem_T_B ON dbo.FileItem (TransferId, BlobRefId) WHERE [TransferId] IS NOT NULL;   -- filtered since AddCollectionEntry
CREATE INDEX IX_FileItem_T  ON dbo.FileItem (TransferId, SortOrder);
CREATE INDEX IX_FileItem_CE ON dbo.FileItem (CollectionEntryId, SortOrder);   -- entry file listing; covers FK_FileItem_CE

-- ============ EMAIL ============
CREATE TABLE dbo.EmailRecipient (
    Id            UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_ER PRIMARY KEY,
    TransferId    UNIQUEIDENTIFIER NOT NULL CONSTRAINT FK_ER_T REFERENCES dbo.Transfer(Id),
    Address       VARCHAR(320)     NOT NULL,
    NotifiedAtUtc DATETIME2        NULL,
    CONSTRAINT UQ_ER UNIQUE (TransferId, Address)
);

CREATE TABLE dbo.EmailSuppression (
    Id           UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_ES PRIMARY KEY,
    Address      VARCHAR(320)     NOT NULL,
    SenderEmail  VARCHAR(320)     NULL,
    CreatedAtUtc DATETIME2        NOT NULL,
    CONSTRAINT UQ_ES UNIQUE (Address, SenderEmail)
);

-- ============ ANALYTICS ============
CREATE TABLE dbo.DownloadEvent (
    Id             BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_DownEvent PRIMARY KEY,
    TransferId     UNIQUEIDENTIFIER NOT NULL,
    FileId         UNIQUEIDENTIFIER NULL,     -- NULL = download-all
    IpHash         VARCHAR(64)    NULL,       -- HMAC(ip) — PII-safe
    Country        CHAR(2)        NULL,
    UaHash         VARCHAR(64)    NULL,
    CreatedAtUtc   DATETIME2      NOT NULL
);
CREATE INDEX IX_DownEvent_T ON dbo.DownloadEvent (TransferId, CreatedAtUtc);

-- ============ BILLING MIRROR (P1) ============
CREATE TABLE dbo.Subscription (
    Id                    UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_Sub PRIMARY KEY,
    AppUserId             UNIQUEIDENTIFIER NOT NULL CONSTRAINT FK_Sub_U REFERENCES dbo.AppUser(Id),
    StripeSubId           VARCHAR(100) NOT NULL CONSTRAINT UQ_Sub_Stripe UNIQUE,
    StripeCustomerId      VARCHAR(100) NULL,
    PlanCode              VARCHAR(32) NOT NULL,
    Status                VARCHAR(32) NOT NULL,   -- active|trialing|past_due|paused|canceled
    CurrentPeriodEndUtc   DATETIME2 NULL,
    GraceEndsAtUtc        DATETIME2 NULL,
    CreatedAtUtc          DATETIME2 NOT NULL,
    UpdatedAtUtc          DATETIME2 NOT NULL
);

CREATE TABLE dbo.StripeEvent (                     -- webhook idempotency
    StripeEventId VARCHAR(100)  NOT NULL CONSTRAINT PK_StripeEvent PRIMARY KEY,
    ProcessedAtUtc DATETIME2    NOT NULL
);

-- ============ OPERATIONAL ============
CREATE TABLE dbo.FeatureFlag (
    Key           VARCHAR(100)  NOT NULL CONSTRAINT PK_Flag PRIMARY KEY,
    Value         NVARCHAR(MAX) NOT NULL,
    Description   NVARCHAR(500) NULL,
    UpdatedAtUtc  DATETIME2     NOT NULL
);

CREATE TABLE dbo.AuditLog (
    Id            BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Audit PRIMARY KEY,
    ActorEmail    VARCHAR(320)  NULL,
    Action        VARCHAR(100)  NOT NULL,
    EntityType    VARCHAR(64)   NOT NULL,
    EntityId      VARCHAR(100)  NULL,
    DetailsJson   NVARCHAR(MAX) NULL,
    CreatedAtUtc  DATETIME2     NOT NULL
);

CREATE TABLE dbo.JobRun (                          -- timer de-dup (TA-6.1)
    JobKey        VARCHAR(64)   NOT NULL,
    RunAtUtc      DATETIME2     NOT NULL,
    LockUntilUtc  DATETIME2     NOT NULL,
    FinishedAtUtc DATETIME2     NULL,
    CONSTRAINT PK_JobRun PRIMARY KEY (JobKey, RunAtUtc)
);

CREATE TABLE dbo.IdempotencyKey (
    Key           VARCHAR(128)  NOT NULL CONSTRAINT PK_Idem PRIMARY KEY,
    ResultJson    NVARCHAR(MAX) NULL,
    TransferId    UNIQUEIDENTIFIER NULL,
    CreatedAtUtc  DATETIME2     NOT NULL,
    ExpiresAtUtc  DATETIME2     NOT NULL
);
```

**TA-3.2 addition (F-ENT-003 / F-ENT-006, US-040-01, ADR-022)** — organizations; one migration `AddOrganization`. The DDL below is the mapped schema; `UQ_Org_Subdomain` is a **filtered unique index** (`WHERE Subdomain IS NOT NULL`) because a SQL Server UNIQUE constraint allows only one NULL, and the column stays NULL until F-ENT-005. `Workspace` holds only the General workspace, one per organization (D-41).


```sql
CREATE TABLE dbo.Organization (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_Org PRIMARY KEY,
    Slug VARCHAR(32) NOT NULL CONSTRAINT UQ_Org_Slug UNIQUE,
    Name NVARCHAR(80) NOT NULL,
    PlanId UNIQUEIDENTIFIER NOT NULL CONSTRAINT FK_Org_Plan REFERENCES dbo.Plan(Id),
    Region VARCHAR(16) NOT NULL CONSTRAINT DF_Org_Region DEFAULT 'westeurope',
    Subdomain VARCHAR(64) NULL,           -- UQ_Org_Subdomain: unique index WHERE Subdomain IS NOT NULL
    CreatedAtUtc DATETIME2 NOT NULL
);
CREATE TABLE dbo.Workspace (
    Id UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_Workspace PRIMARY KEY,
    OrganizationId UNIQUEIDENTIFIER NOT NULL CONSTRAINT FK_WS_Org REFERENCES dbo.Organization(Id),
    Name NVARCHAR(80) NOT NULL,
    Description NVARCHAR(200) NULL,
    PlanId UNIQUEIDENTIFIER NOT NULL CONSTRAINT FK_WS_Plan REFERENCES dbo.Plan(Id),
    LimitsOverrides NVARCHAR(MAX) NULL,
    Status TINYINT NOT NULL CONSTRAINT DF_WS_Status DEFAULT 0,   -- 0 Active, 1 Archived
    CreatedAtUtc DATETIME2 NOT NULL,
    CONSTRAINT UQ_Workspace_Org_Name UNIQUE (OrganizationId, Name)
);
CREATE TABLE dbo.OrgMember (
    OrganizationId UNIQUEIDENTIFIER NOT NULL CONSTRAINT FK_OM_Org REFERENCES dbo.Organization(Id),
    AppUserId UNIQUEIDENTIFIER NOT NULL CONSTRAINT FK_OM_User REFERENCES dbo.AppUser(Id),
    Role TINYINT NOT NULL CONSTRAINT DF_OM_Role DEFAULT 0,       -- 0 Member, 1 OrgAdmin
    InvitedByEmail VARCHAR(320) NULL,
    JoinedAtUtc DATETIME2 NULL,
    LeftAtUtc DATETIME2 NULL,
    CONSTRAINT PK_OrgMember PRIMARY KEY (OrganizationId, AppUserId)
);
CREATE TABLE dbo.OrgAuditEntry (          -- append-only
    Id BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_OrgAudit PRIMARY KEY,
    OrganizationId UNIQUEIDENTIFIER NOT NULL CONSTRAINT FK_OA_Org REFERENCES dbo.Organization(Id),
    ActorAppUserId UNIQUEIDENTIFIER NULL,
    ActorEmail VARCHAR(320) NULL,
    Action VARCHAR(64) NOT NULL,
    EntityType VARCHAR(64) NOT NULL,
    EntityId UNIQUEIDENTIFIER NULL,
    IpHash VARCHAR(64) NULL,
    AtUtc DATETIME2 NOT NULL,
    DetailsJson NVARCHAR(MAX) NULL
);
CREATE INDEX IX_OrgAudit_Org_At ON dbo.OrgAuditEntry (OrganizationId, AtUtc DESC);
CREATE INDEX IX_OrgAudit_Org_Actor ON dbo.OrgAuditEntry (OrganizationId, ActorAppUserId, AtUtc DESC);
```

**TA-3.2 addition (US-040-04, ADR-024)** — `ALTER TABLE dbo.Transfer ADD WorkspaceId UNIQUEIDENTIFIER NULL CONSTRAINT FK_T_WS REFERENCES dbo.Workspace(Id);` and `CREATE INDEX IX_Transfer_WS ON dbo.Transfer (WorkspaceId, Status, CreatedAtUtc DESC);` in migration `AddTransferWorkspace`. Null = personal or guest send.

**TA-3.2 addition (US-043-03, ADR-025)** — `ALTER TABLE dbo.OrgMember ADD WorkspaceId UNIQUEIDENTIFIER NULL CONSTRAINT FK_OM_WS REFERENCES dbo.Workspace(Id);` in migration `AddOrgMemberWorkspace` (NO ACTION, no index). Null = General. Workspace columns `Description`, `LimitsOverrides` (nullable JSON, US-043-02) and `Status` are in the `dbo.Workspace` DDL above, as built by `AddOrganization` and the workspace tasks.

### TA-3.3 Hot queries → required indexes (verify with `SET STATISTICS` during load test)

| Query (owner) | Index |
|---|---|
| `SELECT * FROM Transfer WHERE Status=1 AND ExpiresAtUtc < @now` (expiry job) | `IX_Transfer_Expiry` |
| `SELECT * FROM Transfer WHERE Status=2 AND ExpiredAtUtc + grace < @now` (delete job) | `IX_Transfer_Expiry` |
| `SELECT * FROM Transfer WHERE OwnerAppUserId=@id ORDER BY CreatedAtUtc DESC` (My Files) | `IX_Transfer_Owner` |
| `SELECT * FROM Transfer WHERE LinkId=@id` (recipient page) | `UQ_Transfer_LinkId` |
| `SELECT * FROM BlobRef WHERE RefCount=0 AND PhysicallyDeletedAtUtc<@now` | `IX_BlobRef_Cleanup` |
| `SELECT * FROM DownloadEvent WHERE TransferId=@id ORDER BY CreatedAtUtc DESC` (analytics) | `IX_DownEvent_T` |

### TA-3.4 Limits Registry (feature plan Appendix A)

- `LimitsRecord` (in `wa.domain` / DTOs in `wa.application`): all constants from Feature Plan Appendix A as one POCO.
- `Plan.LimitsJson` holds the per-plan values. `PlansCache` + `FlagsCache` (SQL `FeatureFlag`) override individual keys with a **30 s in-memory TTL**.
- API resolves limits per request via `ILimitsProvider.Resolve(planCode)` — never hardcoded.
- `FeatureFlag` keys: `limits.free.*`, `limits.pro.*`, `limits.business.*`, plus the feature-gate keys in TA-13.2 (`feature.ads`, `feature.scheduling`, `feature.analytics`, `feature.resend`, `feature.collect`, `feature.sign`, `feature.albums`, `feature.search`, `feature.dataExport`, `feature.emailSettings`, `feature.branding`, `feature.ssoScim`) — each JSON value. Full seed list: TA-13.2 (canonical).

### TA-3.5 Blob layout

| Path | Lifetime | Written by |
|---|---|---|
| `staging/{draftId}/f/{fileId}` | lifecycle: 24 h (safety net) | browser (block blobs) |
| `transfers/{transferId}/files/{fileId}` | with transfer (job) | API (server-side blob copy on finalize) |
| `transfers/{transferId}/all.zip` | with transfer (job) | zip function |
| `avatars/{userId}` (P1) | with user | API |
| `avatars/{userId:N}/logo` (F-PRF-001, `avatars` container) | with user; deleted with account (F-TRF-008-6); **no lifecycle rule** | API |
| `collections/{collectionId:N}/entries/{entryId:N}/all.zip` (F-COL-003 US-027-02, `collections` container) | with the entry — F-COL-004 must delete it together with the entry files; **no lifecycle rule** | zip function |
| `collections/{collectionId:N}/entries/{entryId:N}/files/{fileId:N}` (F-COL-002 US-026-01, `collections` container) | until the collection lifecycle (F-COL-003/004) removes it; **no lifecycle rule** | API (server-side blob copy from `staging/{draftId}/f/{fileId}` on submission finalize) |
| `documents/{documentId:N}/source.pdf` (sign, `documents` container) | until `f-document-retention` deletes the document, 90 d after it ends (`DocumentRetention.Days`, D-40); **no lifecycle rule** | API (`CreateDocumentHandler`) |
| `documents/{documentId:N}/signatures/{recipientId:N}.png` (sign, `documents` container) | same as `source.pdf` | API (`SignDocumentHandler`) |
| `documents/{documentId:N}/final.pdf` and `documents/{documentId:N}/final.failed` (sign, `documents` container) | same as `source.pdf` | worker (`DocumentFinalFunction`) |

- One storage account, containers: `staging`, `transfers`, `exports` (F-XCT-004), `avatars` (F-PRF-001, no lifecycle rule), `collections` (F-COL-002, no lifecycle rule), `albums` (F-ALB-003, no lifecycle rule), `documents` (sign, no lifecycle rule; deleted by `f-document-retention`) — created by `BlobContainerBootstrap` and `infra/bicep/modules/storage.bicep` (which also holds `deploy` for the Flex package). Container-level **lifecycle rules**: `staging/*` delete 24 h; `transfers/*` delete 30 d (safety net only — jobs are primary, F-TRF-005-8).
- `transfers` container: versioning OFF, GRS in prod, soft-delete 14 d ON.

### TA-3.6 SAS strategy

| Purpose | Scope | Permissions | TTL |
|---|---|---|---|
| Draft upload (per file) | Blob resource (per file URL from API) | `cwr` (create, write, read) | 2 h |
| Recipient single file | Blob resource | `r` | 30 min |
| Recipient zip | Blob resource | `r` | 30 min |
| Collector entry zip (F-COL-003 US-027-02) | Blob resource `collections/{cid:N}/entries/{eid:N}/all.zip` | `r`, attachment all.zip | 30 min |
| Org logo read (F-PRF-001) | Blob resource `avatars/{userId:N}/logo` | `r`, inline `Content-Disposition` | 30 min |
| Signer document read (F-SGN-002 T-031-01-02, D2) | Blob resource `documents/{documentId:N}/source.pdf` | `r`, inline `Content-Disposition` | 30 min (`RecipientTtl`); returned only in the active state |

- Version 2024 SAS, signed with **Key Vault–stored account key** (managed identity user-delegation is a P2 optimization).
- SAS URLs are always `https://{acct}.blob.core.windows.net/...?sig=...`; browser holds them only in memory + `sessionStorage` for the unlock session.

### TA-3.7 Migrations

- EF Core migrations owned by **`wa.infrastructure/Persistence`** (`WaDbContext`) — run by `wa.api` at deploy (TA-12.2).
- Migrations run in the CD pipeline **before** the new API image starts (pre-deploy step: `dotnet ef database update`).
- Expanding schema first (add columns, never drop in the same release as code that needs them).
- Seed data: `Plan` rows (free/pro/business) and default `FeatureFlag` rows ship as a migration.

---

## TA-4 — API Design

### TA-4.1 Conventions

**TA-4.1.1 Versioning** — URL prefix `/api/v1`. Breaking change = `/api/v2` (rare; prefer additive changes).

**TA-4.1.2 Auth schemes**
- Browser: httpOnly cookie `wa.session` (same site) — set by auth endpoints.
- Recipient unlock: query `?t={jwt}` (TA-9.2).
- Admin: same cookie + `Role=Admin` claim (seeded users, P0 admin is a flag list of emails in config).
- No API keys in MVP (P2: `wa_live_...` header).

**TA-4.1.3 Error format (RFC 7804, always)**

```json
{
  "type": "https://example.com/errors/transfer-size-exceeded",
  "title": "Transfer size exceeded",
  "status": 422,
  "code": "TRANSFER_SIZE_EXCEEDED",
  "details": "Total 5200000000 bytes exceeds limit 5368709120.",
  "errors": [ { "field": "files", "message": "Transfer too large" } ],
  "correlationId": "08a1f3c2"
}
```

Machine `code` values (all of them, no others in MVP):
`VALIDATION`, `UNAUTHENTICATED`, `FORBIDDEN`, `NOT_FOUND`, `TRANSFER_NOT_FINALIZED`, `TRANSFER_SIZE_EXCEEDED`, `STORAGE_QUOTA_EXCEEDED`, `MAX_DOWNLOADS_REACHED`, `WRONG_PASSWORD`, `TRANSFER_EXPIRED`, `TRANSFER_DELETED`, `FILES_GONE`, `IDEMPOTENCY_CONFLICT`, `RATE_LIMITED`, `STRIPE_WEBHOOK_MISMATCH`, `EMAIL_UNSUBSCRIBED`, `BILLING_UNAVAILABLE`, `LINK_EXPIRED`, `ACTIVE_TRANSFERS_EXCEEDED`, `FLAG_INVALID`, `FLAG_UNKNOWN`, `FEATURE_DISABLED`, `EXPORT_IN_FLIGHT`, `LOGO_TOO_LARGE`, `LOGO_TYPE_INVALID`, `SCHEDULE_OUT_OF_WINDOW`, `Q_TOO_LONG`, `ORG_SLUG_TAKEN` (409, US-040-01: the organization slug is taken; free suggestions ride `errors[]` as `{ field: "slug", message }`), `RESIDENCY_IMMUTABLE` (409, FR-041-3 / T-040-01-04: `PATCH /api/v1/orgs/{orgId}` carried a region field; nothing changes; owner decision 2026-12-30), `SSO_ENFORCED` (403, FR-038-5 / US-038-04 / T-038-04: password login, signup with a known email or magic-link redeem for a member of an org with `IdpConfig.Enforced` returns it after the credential is proven; slug in `errors[orgSlug]`; OrgAdmins and a valid `wa.sso.link` cookie are exempt; ADR-027), `SCIM_UNAUTHORIZED` (401, EC-039-3 / T-039-03: the SCIM bearer check refused the request; SCIM error body only, not Problem+JSON; ADR-028), `INTERNAL`.

A request the API cannot read (malformed JSON, wrong type, missing required body, unbindable route value, wrong content type, body over the server limit) is always 400 `VALIDATION` with a constant `details` text, in every environment; the parser message reaches neither the response nor the log.

**TA-4.1.4 Pagination** — cursor: `?cursor={base64(created_at:id)}&limit=25`; response includes `nextCursor` (null when done).

**TA-4.1.5 Idempotency** — `Idempotency-Key` header on `POST .../finalize` (transfer finalize #2 and, since US-026-01, collection submission finalize #29) and `POST .../send`, and (since US-040-01) `POST /api/v1/orgs` (#50). Stored in `IdempotencyKey` (24 h TTL); replay returns stored `ResultJson`. Key is SHA-256 hex. **Lock protocol (#863):** the middleware claims the key before the pipeline runs by inserting a pending row (`ResultJson` null; `PK_Idem` is the lock). A same-key request that finds a fresh pending row waits up to 5 s, then gets `500 INTERNAL` (clients treat a 5xx as unknown and retry); a pending row older than 10 min is taken over; a non-2xx outcome, an exception, or a 2xx whose store failed releases the claim (only a pending row is ever deleted). A 2xx is stored with `CancellationToken.None`, so a vanished client does not lose the replay. Transfer finalize (#2) and send write their completed wire-form row (the exact 201 body, status 201) in their own transaction, so a crash after commit still replays; collection submission finalize (#29) relies on the middleware store only.

**TA-4.1.6 CORS** — allow only `https://www.{env-domain}` (config `Wa:Cors:AllowedOrigins`). Preflight cached 1 h.

**TA-4.1.7 Timeouts & retries** — API: no retries on POST except idempotent ones; Service Bus publish timeout 10 s (on failure: the outbox row stays unpublished + `PUBLISH_FAILED` alert). `transfer.created` is at least once (#863, owner decision 2026-12-17): its outbox row commits with the send, the post-commit publish reuses it, and the f-expire outbox sub-step (TA-6.3) re-sends rows that stayed unpublished for 2 min (horizon 24 h, batch 500); consumers dedupe by `eventId` (TA-5.2).

### TA-4.2 Endpoint catalog (MVP)

| # | Method + Route | Auth | Purpose | Emits |
|---|---|---|---|---|
| 1 | `POST /api/v1/transfers/draft` | none (cookie ok) | create draft, get per-file SAS. Optional `draftId` (T-064-05-02): mint URLs for the listed files in that existing draft, new file ids, same response shape, no `upload_started`; unreadable or empty id = 400 `VALIDATION`; limits apply to the listed files (the whole transfer is checked at send) | `upload_started` (new draft only) |
| 2 | `POST /api/v1/transfers/draft/{draftId}/finalize` | same | commit staged blobs → Transfer | `transfer.created` (if sent) / metrics |
| 3 | `POST /api/v1/transfers/{id}/send` | cookie (or draft-owner token) | set emails/password/note/schedule | `transfer.created` |
| 4 | `GET /api/v1/public/transfers/{linkId}` | none | recipient metadata; + `orgName`, `orgLogoUrl` (F-PRF-001); + `expiresAt` (ISO UTC, full view only; D-32 / FR-063-1) | `transfer_page_viewed` |
| 5 | `POST /api/v1/public/transfers/{linkId}/unlock` | none | password → JWT | `password_correct/wrong` |
| 6 | `GET /api/v1/public/transfers/{linkId}/files/{fileId}/download-url?t=` | JWT | mint 30-min SAS | `download_started` |
| 7 | `GET /api/v1/public/transfers/{linkId}/download-all-url?t=` | JWT | mint zip SAS (202 if generating) | `download_started` |
| 8 | `POST /api/v1/auth/signup` | none | create user (+magic link if no pw) | `user_created` |
| 9 | `POST /api/v1/auth/login` | none | password login | `login_success/failed` |
| 10 | `POST /api/v1/auth/magic-link/redeem` | none | token → session | `login_success` |
| 11 | `POST /api/v1/auth/forgot-password` | none | magic link email | metrics |
| 12 | `POST /api/v1/auth/logout` | cookie | clear session | metrics |
| 13 | `GET /api/v1/auth/me` · `PATCH /api/v1/auth/me` · `DELETE /api/v1/auth/me` · `GET /api/v1/auth/me/logo` · `PUT /api/v1/auth/me/logo` · `DELETE /api/v1/auth/me/logo` | cookie | profile (name, theme; GDPR delete). `PATCH` body gains `orgName` (absent = unchanged; null/blank = clear; max 60; no CR/LF; Pro+ only to set) and `emailNotifications` (bool?, absent = unchanged — F-XCT-003 FR-046-2); `GET` returns the effective value (`AppUser.EmailNotificationsOn`, NULL→true). Logo (F-PRF-001): `GET` owner view; `PUT` raw body, content-sniffed PNG/JPEG/WebP/SVG, size <= `MAX_LOGO_SIZE`, Pro+; `DELETE` idempotent | `account_deleted` |
| 14 | `GET /api/v1/transfers?q=&status=&cursor=&workspaceId=` | cookie | My Files (q: F-XCT-002, feature.search gate); `workspaceId` = `all` or a workspace id (US-043-04, FR-043-6; absent or `all` = no preference; other values 400 `VALIDATION`) | — |
| 15 | `GET /api/v1/transfers/{id}` | owner | detail | — |
| 16 | `POST /api/v1/transfers/{id}/resend` | owner | pre-filled new draft (BlobRef share) | metrics |
| 17 | `DELETE /api/v1/transfers/{id}` | owner/admin | hard-delete (de-dup blobs) | `transfer_deleted` |
| 18 | `POST /api/v1/billing/checkout` · `GET /api/v1/billing/portal` | cookie | Stripe flows | `plan.changed` |
| 19 | `POST /api/v1/billing/webhooks/stripe` | Stripe sig | idempotent mirror | `plan.changed` |
| 20 | `GET /api/v1/billing/plan` | cookie | plan usage + limits (`GetPlanUsageQuery`, F-BIL-003 US-020-03); `features.collect` added by US-025-01; `collectorName` (US-068-01, owner decision 2026-12-13): the name contributors see for this user, by the D-34 rule (`PublicCollectorName`), null when they see none or the plan has no Collect; owner-only, never logged | — |
| 25 | `POST /api/v1/collections` | cookie, Pro+ | create a collection (`CreateCollectionCommand`, F-COL-001 US-025-01; optional `requireName`/`requireEmail`/`requireFiles` toggles, US-025-03, echoed in the 201; optional `dueAt` ISO-8601 instant = end of the picked local day, D-24, US-025-04 — stored as DueAtUtc, initial status PastDue when ≤ now, `dueAt` echoed in the 201; malformed → 400 VALIDATION field `dueAt`); 403 FORBIDDEN on Free, 404 FEATURE_DISABLED while `feature.collect` is off | `collection_created` |
| 27 | `GET /api/v1/public/collections/{linkId}` | none | public title + description + `collectorName` (D-34, US-068-03: the owner's display name, or null when it equals the part of the email before the @, contains an email address, or the account is deleted; never an email) + field setup (`requireName`/`requireEmail`/`requireFiles`, US-025-03) + `status` (open/pastDue/closed) + `dueAt` (US-025-04) + `graceEndsAt` (US-028-01: `dueAt` + `CollectionLifecycle.DueGrace`, D-29 = 7 d, computed on read; null without a due date) + `limits { maxTransferSize, maxSingleFile }` of the **owner's** plan (US-026-01, FR-026-4: client pre-check, AC-026-3) (`GetPublicCollectionQuery`, proposed, US-025-01); malformed and unknown links share one 404 NOT_FOUND | — |
| 28 | `POST /api/v1/public/collections/{linkId}/submissions/draft` | none | start a contributor submission (`CreateSubmissionDraftCommand`, F-COL-002 US-026-01); body `{ files?: [{ name, sizeBytes, contentType? }] }` (absent/empty when the collection does not require files) → 201 `{ draftId, expiresInSec, files: [{ fileId, uploadUrl }] }` (staging SAS, TA-3.6); stateless — no row written (EC-026-4); sizes checked against the owner's plan → 422 TRANSFER_SIZE_EXCEEDED; closed collection → 403 FORBIDDEN, open/pastDue accepted (AC-026-5); malformed/unknown link → 404 NOT_FOUND; 404 FEATURE_DISABLED while `feature.collect` is off | — |
| 29 | `POST /api/v1/public/collections/{linkId}/submissions/draft/{draftId}/finalize` | none (`Idempotency-Key`, TA-4.1.5) | commit staged blobs → `CollectionEntry` (`FinalizeSubmissionCommand`, F-COL-002 US-026-01); body `{ files: [{ fileId, name, sizeBytes, contentType?, retries? }], senderName?, senderEmail? }` (US-026-02: required name/email per the collection's field setup, blank = missing → 400 VALIDATION field `senderName`/`senderEmail`; any given email must be a valid address → 400 `senderEmail`; email trimmed + lower-cased; a name not given is stored NULL = "Anonymous"; all checked before any blob copy) → 201 `{ entryId, status, fileCount, sizeBytes, collectorName }` (`collectorName` is nullable, same rule as #27: one shared `PublicCollectorName`); server-side copy `staging/… → collections/{cid}/entries/{eid}/files/{fileId}` (TA-3.5), copies deleted best-effort on failure; status `received`, or `declined` when the collection closed after the draft (EC-026-2; the status is re-read after the blob copy, US-028-03); 400 VALIDATION (malformed body, blob size mismatch, files required but none sent, sender field too long — field error); 422 TRANSFER_SIZE_EXCEEDED; 404 NOT_FOUND / FEATURE_DISABLED as #28 | `collection.entry.created`, `collection_submitted` |
| 30 | `GET /api/v1/collections/{id}/entries?cursor=&limit=&q=&status=` | cookie, owner | submissions dashboard list (`ListEntriesQuery`, F-COL-003 US-027-01): `{ collection: { id, title, linkId, status, createdAt, dueAt, graceEndsAt, closedAt }, total, receivedCount, items: [{ id, senderName?, senderEmail?, fileCount, sizeBytes, status, submittedAt, late }], nextCursor }` (`late`, US-028-02: `CollectionLifecycle.IsLate` = `CreatedAtUtc > DueAtUtc`, computed on read, false without a due date), newest first (CreatedAtUtc DESC, Id DESC keyset, TA-4.1.4 cursor), `limit` 1..25 default 25; foreign / unknown / malformed id → 404 NOT_FOUND (no existence leak); 401 without cookie; 404 FEATURE_DISABLED while `feature.collect` is off; no plan gate on read (D-23 gates create only); US-027-04 filters: `q` (F-XCT-002 `SearchTerm`, ≤ 100 chars else 400 Q_TOO_LONG) matches SenderName / SenderEmail by escaped LIKE (case-insensitive collation), ordered exact email > name contains > email contains > newest (`EntrySearch.Rank`), search cursor bound to the term (other term / plain cursor → 400 VALIDATION); `status` = `all`/empty or `received|accepted|declined|done` (else 400 VALIDATION); `total` stays the unfiltered count; US-068-02: `createdAt` = the strip's opened date, `receivedCount` = entries still Received over the whole collection, unfiltered like `total` | — |
| 31 | `PATCH /api/v1/collections/{id}/entries/{entryId}` | cookie, owner | set an entry's status (`SetEntryStatusCommand`, F-COL-003 US-027-03): body `{ status: "accepted" | "declined" | "done" }` (exact match) → 200 `{ id, status }`; rule `EntryStatusRules.Decide`: same status = no-op (200, no event), Done is terminal (Done→other = 400 VALIDATION field `status`; no conflict ProblemCode in the closed list), every other pair applies (EC-027-3 re-accept a declined entry); row read under UPDLOCK,ROWLOCK in one transaction, `DoneAtUtc` set on Done, event after commit; same 404 NOT_FOUND rules as #30 (body validated before any DB read); 401 without cookie; FEATURE_DISABLED while `feature.collect` is off; no plan gate | `collection.entry.status_changed`, `collection_status_changed` |
| 32 | `POST /api/v1/collections/{id}/reopen` | cookie, owner | re-open a closed or past-due collection (`ReopenCollectionCommand`, F-COL-004 US-028-03, FR-028-4): body `{ dueAt? }` (ISO-8601, offset-less = UTC) → 200 `{ id, status, dueAt, graceEndsAt }`; `Status=Open`, `ClosedAtUtc` cleared, `DueAtUtc` = the new date, or NULL when none is given (so the timer never flips it back, FR-028-5); a malformed date, one that is not in the future, or one whose grace end is past `DateTime.MaxValue` (`CollectionLifecycle.LatestDueAtUtc`, also on create #25) → 400 VALIDATION field `dueAt`; PastDue + new future date → Open (EC-028-4); already open = no-op (200 with the stored state, no event, a sent date is ignored); row read under UPDLOCK,ROWLOCK in one transaction, event after commit; unlimited count (EC-028-5); same 404 NOT_FOUND rules as #30; 401 without cookie; 404 FEATURE_DISABLED while `feature.collect` is off; no plan gate (D-23 gates create only) | `collection.status_changed`, `collection_status_changed` |
| 33 | `GET /api/v1/collections/{id}/entries/{entryId}/download-all-url` | cookie, owner | one person's files as one zip (`GetEntryZipUrlQuery`, F-COL-003 US-027-02, same wire shape as #7): 200 `{ url }` (30-min read SAS on `collections/{cid}/entries/{eid}/all.zip`, attachment all.zip) when the zip exists; 202 `{ pollAfterSec: 2 }` while f-zip builds it (the API fires the f-zip entry trigger, TA-6.6); 422 TRANSFER_SIZE_EXCEEDED when the entry's files exceed the **owner's** plan `MAX_ZIP_SIZE` (checked before any poll); 503 INTERNAL when the blob account is down; foreign / unknown / malformed / cross-collection id and an entry with 0 files → one 404 NOT_FOUND; 401 without cookie; 404 FEATURE_DISABLED while `feature.collect` is off; no plan gate (D-23), no `DownloadEvent`, no download cap | `zip_generated` / `zip_failed` (f-zip) |
| 34 | `GET /api/v1/plans` | none | public plan catalogue (`GetPlanCatalogQuery`, F-UXR-007 US-066-01, D-33): `{ plans: [{ code, name, price { currency, monthly, annual, perSeatMonthly, billedPer: plan|seat }, limits { maxTransferSize, maxSingleFile, storageQuota, retentionDays, maxDownloads, maxEmails, activeTransfersMax } }] }` in Plan.SortOrder; prices only via PlanPrice.Read (no price → amounts and currency null), limits from the Limits Registry (null = unlimited); never a Stripe id or user data; cache: server-side PlansCache/FlagsCache (Wa:Flags:TtlSeconds), HTTP `Cache-Control: no-store` (a renewed session cookie may ride any response) | — |
| 35 | `PATCH /api/v1/albums/{id}` | cookie, owner | close or re-open my album to new uploads, or set its cover (`SetAlbumStatusCommand`, F-ALB-003 US-036-04, FR-036-6, US-036-02 cover): body `{ status?: "active" \| "closed", coverItemId?: string }` (at least one field, else 400 `VALIDATION` field `status`) → 200 `{ id, status }`; other status values 400 `VALIDATION` (field `status`); `coverItemId` sets `CoverBlobRefId` to that item's blob; an item not in the album, or a malformed id, 400 `VALIDATION` (field `coverItemId`) and nothing changes; a status-only body leaves the cover; a cover-only body answers the current status; non-owner or unknown id 404; same status is a no-op (200, no event); no event for the cover; a combined body (`coverItemId` plus `status`) is NOT atomic: the cover commits in its own transaction before the status write, so a later non-validation status write failure leaves the cover changed (refusals checked up front, i.e. bad status, bad cover id, foreign item, non-owner, still change nothing); `feature.albums` gate; existing contributor links stay valid but uploads are refused with 403 `FORBIDDEN` while closed; emits `album.status_changed` | `album.status_changed` |
| 36 | `GET /api/v1/albums/{id}/items?cursor=&limit=` | cookie, owner | owner grid of my album without the album password (`ListMyAlbumItemsQuery`, F-ALB-003 US-036-02, option A): same shape and paging as `GET /api/v1/public/albums/{linkId}/items` (TA-4.1.4), cover first; no session 401; non-owner or unknown id 404; `feature.albums` gate | — |
| 37 | `GET /api/v1/albums/{id}/items/{itemId}/download-url?platform=` | cookie, owner | owner lightbox read URL without the album password (`GetMyAlbumItemUrlQuery`, F-ALB-003 US-036-02, option A): same 30-minute attachment read SAS as the public route; no session 401; non-owner, unknown album or item not in the album 404; `feature.albums` gate | — |
| 40 | `GET /api/v1/albums?cursor=&limit=` | cookie | list my albums (`ListMyAlbumsQuery`, F-ALB-001 US-034-01): newest first, cursor-paged (TA-4.1.4), `limit` 1–25; each item `{ id, linkId, title, itemCount, sizeBytes, maxSizeBytes, status, createdAt, coverThumbUrl }`. `coverThumbUrl` is the 30-min thumbnail read SAS of the chosen cover, else the first item (EC-034-3), null when the album is empty or the item has no thumbnail type (T-034-01-02); covers of a page load in one read; `feature.albums` gate | — |
| 41 | `POST /api/v1/albums/{id}/invite` | cookie, owner | invite people to my album by email (`InviteToAlbumCommand`, F-ALB-002 US-035-01, FR-035-1): body `{ emails: string[] }`, each item may hold several addresses split on `[\r\n,;\s]+`, trimmed, lowercased, de-duplicated → 202 `{ id, invited }` (`invited` = unique addresses accepted; the answer never reveals suppression); an empty list or an invalid address 400 `VALIDATION` (field `emails`; one bad address refuses the whole send), more than the owner's plan `MAX_EMAILS` 400 `VALIDATION` (field `emails`, EC-035-4); no session 401; foreign, unknown or malformed id 404; open or closed albums both accepted (EC-035-2); the owner's own address is accepted (EC-035-1); `feature.albums` gate; `GET /api/v1/albums/{id}` also returns `limits.maxEmails`; emits `album.invited` and telemetry `album_shared` | `album.invited` |
| 46 | `POST /api/v1/orgs/{orgId}/idp/{provider}` · `DELETE /api/v1/orgs/{orgId}/idp/{provider}` | cookie, OrgAdmin | save the org's IdP config (upsert tenant/client id, `SaveIdpConfigCommand`, F-ENT-001 US-038-01 T-038-01) or remove it (the row goes with `Enforced`), one transaction with the `sso.config_changed` audit row (details `{ enforced }`, `removed`, or `{ requiredGroup }`, US-038-05 T-038-05: a partial `requiredGroup` field, empty clears it). Body note (T-038-04 #499, owner decisions 2026-12-31): `enforced` is an optional partial field; `true` needs an Entra row (404 `NOT_FOUND` if none) and at least one active member linked to this org (`AppUser.ExternalId` prefix `{orgId:n}:`), else 400 `VALIDATION` field `enforced`; an org admin is never blocked by enforcement (DECISION-1 A) | `sso.config_changed` |
| 48 | `GET /scim/{orgSlug}/Users` (filter `userName eq` or `externalId eq`, startIndex/count) · `POST /scim/{orgSlug}/Users` · `GET`/`PUT`/`PATCH`/`DELETE /scim/{orgSlug}/Users/{id}` | SCIM bearer (`scim_…`, `ScimBearerFilter`), not the cookie; RFC 7644 error body, `scimType` where RFC sets one | F-ENT-002 US-039-01 / T-039-01 (#506; FR-039-1..5, AC-039-1..3); SCIM 2.0 subset, RFC 7643/7644 hand-written, no package; `/scim/*` rate limit 3,000/min per IP (TA-9.5, D-54); audit row `scim.user_synced` (`OrgAuditEntry.ScimUserSyncedAction`); ADR-030 |
| 49 | `POST /api/v1/orgs/{orgId}/scim/secret` (generate or rotate; the `scim_…` value is shown once, only its hash is stored) · `DELETE /api/v1/orgs/{orgId}/scim/secret` (revoke current and previous) · `DELETE …?scope=previous` (end the 24 h grace early) | cookie, OrgAdmin | F-ENT-002 US-039-03 / T-039-03 (FR-039-2, AC-039-3); audit `scim.secret_changed`, never the secret or its hash; ADR-029 |
| 50 | `POST /api/v1/orgs` | cookie, Business plan (`Idempotency-Key`, TA-4.1.5) | create my organization (`CreateOrganizationCommand`, F-ENT-003 US-040-01, FR-040-1/5): body `{ name, slug?, region? }`; name trimmed (line breaks to a space, emoji kept), 1-80 chars; slug 3-32 chars `a-z0-9-` (derived from the name when absent); region optional, only `westeurope` (D-41) → 201 `{ id, slug, name, region, plan: "business", role: "orgAdmin", generalWorkspaceId, createdAt }`; one transaction writes Organization, the General workspace, the creator as OrgAdmin, the `org.created` audit row (`AtUtc` from the database clock) and `AppUser.PrimaryOrgId` (first-org-wins); 401 no session; 403 FORBIDDEN (plan is not Business, or the user already belongs to an organization); 400 VALIDATION (field `name` / `slug` / `region`); 409 ORG_SLUG_TAKEN with up to three free suggestions as `errors[]` items `{ field: "slug", message }` | `org.created`, `org_created` |
| 51 | `GET /api/v1/orgs` | cookie | list my organizations (`ListMyOrgsQuery`, F-ENT-003 US-040-01, FR-040-1): the organizations where the caller is an active member (`OrgMember.LeftAtUtc` null), `AppUser.PrimaryOrgId` first, then by name → 200 `{ items: [{ id, slug, name, region, plan, role }] }` (`role` `orgAdmin` / `member`; empty `items` when none); 401 no session | — |
| 52 | `GET /api/v1/orgs/{orgId}/members` | cookie, OrgAdmin | list members and open invites (`ListOrgMembersQuery`, F-ENT-003 US-040-02, FR-040-2/3): every `OrgMember` of the org (status `active` while `LeftAtUtc` is null, else `left`; name, email, role, joined, left, `workspaceId` null = General) plus the open invites (`AuthToken` purpose 4, not redeemed, `ExpiresAtUtc` in the future; status `invited`, `expiresAt`) → 200 `{ items: [{ userId, inviteId, name, email, role, status, joinedAt, leftAt, expiresAt, workspaceId }] }`, active first, then invited, then left, each by email; 401 no session; 403 FORBIDDEN member without OrgAdmin; 404 NOT_FOUND not an active member | — |
| 53 | `POST /api/v1/orgs/{orgId}/members/invite` | cookie, OrgAdmin | invite members by email (`InviteOrgMemberHandler`, T-040-02; invite valid 7 days, `ORG_INVITE_DAYS`, D-42; emits `org.member.invited`) | — Errors: 400 `SELF_INVITE`. |
| 54 | `PATCH /api/v1/orgs/{orgId}/members/{userId}` | cookie, OrgAdmin | change a member's role (`UpdateOrgMemberHandler`, T-040-02) | — Errors: 409 `ORG_LAST_ADMIN`. |
| 55 | `DELETE /api/v1/orgs/{orgId}/members/{userId}` | cookie, OrgAdmin | remove a member (`RemoveOrgMemberHandler`, T-040-02) | — Errors: 409 `ORG_LAST_ADMIN`. |
| — | `POST /api/v1/orgs/invites/accept` | cookie | redeem an org invite (`AcceptOrgInviteHandler`, T-040-02) | — Errors: 409 `INVITE_REDEEMED`. |
| 58 | `PATCH /api/v1/orgs/{orgId}` | cookie, OrgAdmin | rename the organization (`UpdateOrganizationCommand`, F-ENT-003 US-040-01, FR-040-1/5, FR-041-3): body `{ name }` with the #50 name rule (trimmed, line breaks to a space, emoji kept, 1-80 chars); an unchanged name writes nothing → 200 `{ id, slug, name, region, plan, role }`; the name and the `org.updated` audit row (details `{ changed: ["name"] }`, no name text) are written in one transaction; a `region` field (any value) → 409 `RESIDENCY_IMMUTABLE`, nothing changes; 401 no session; 403 `FORBIDDEN` member without OrgAdmin; 404 `NOT_FOUND` not an active member; 400 `VALIDATION` field `name` | audit `org.updated` |
| 67 | `POST /api/v1/orgs/{orgId}/workspaces` | cookie, OrgAdmin | create a workspace (`CreateWorkspaceRequest`, US-043-01, FR-043-1): body `{ name, description? }`; 201 = the workspace body of #68 (`limitsOverrides` `{}` when none, added by #1006) | audit `workspace.created`. Errors: 409 `WORKSPACE_NAME_TAKEN` (existing name in `errors[]`). |
| 68 | `GET /api/v1/orgs/{orgId}/workspaces` | cookie, OrgAdmin | list the organization's workspaces, General first then by name (`ListWorkspacesQuery`, US-043-01, FR-043-5): `{ items: [...] }`; each item has `id`, `name`, `description`, `plan`, `status` (`active` / `archived`), `memberCount`, meters (`storageBytes`, `activeTransfers`, `storageAllowedBytes`, `activeTransfersAllowed`, `sentBytes30d`, `sentCount30d`) and `limitsOverrides` (present keys only, `{}` when none; added by #1006), `createdAt` | — |
| 69 | `PATCH /api/v1/orgs/{orgId}/workspaces/{wsId}` | cookie, OrgAdmin | edit name, plan and limit overrides (`UpdateWorkspaceCommand`, US-043-02, FR-043-1): body `{ name?, plan?, limitsOverrides? }`, `limitsOverrides` absent = unchanged, JSON null = clear, object = replace; General keeps its name (EC-043-6); 200 `{ id, name, plan, status, limitsOverrides }` | audit `workspace.updated`. Errors: 400 `VALIDATION` (bad overrides), 409 `WORKSPACE_NAME_TAKEN`. |
| 70 | `POST /api/v1/orgs/{orgId}/workspaces/{wsId}/archive` | cookie, OrgAdmin | archive a workspace (`ArchiveWorkspaceCommand`, US-043-03, FR-043-7): members return to General, transfers keep their workspace; 200 `{ id, status: "archived", reHomedMembers }` | audit `workspace.archived`. Errors: 400 `VALIDATION` (General cannot be archived). |
| 71 | `PATCH /api/v1/orgs/{orgId}/workspaces/{wsId}/members/{userId}` | cookie, OrgAdmin | move one member into the workspace (`AssignWorkspaceMemberCommand`, US-043-03, FR-043-2); General stores null; 200 `{ userId, workspaceId, workspaceName }` | audit `workspace.member_changed`. Errors: 400 `VALIDATION` (target workspace archived). |
| 72 | `GET /api/v1/documents?cursor=&limit=` | cookie | list my sent documents (`ListMyDocumentsQuery`, F-SGN-001 T-030-01-02, owner-approved addition 2026-12-30): the caller's own documents, newest first (CreatedAtUtc DESC, Id DESC keyset on `IX_Document_Owner`, TA-4.1.4 cursor), `limit` 1..25 default 25 → 200 `{ items: [{ id, linkId, title, status, signedCount, signerCount, createdAt }], nextCursor }`; no plan gate on read; 401 no session; 400 VALIDATION (bad `limit` / `cursor`); 404 FEATURE_DISABLED while `feature.sign` is off | — |
| 73 | `GET /api/v1/orgs/{orgId}/idp` | cookie, OrgAdmin | read the org's IdP configs for the Security card (`GetIdpConfigsQuery`, F-ENT-001 US-038-01 T-038-01, owner-approved addition 2026-12-31, DECISION option A) → 200 `{ items: [{ provider, tenantId, clientId, enforced, requiredGroup, createdAt }], redirectUri, scim }` (additive `scim` object, T-039-03 D10: secret state and last sync, no secret or hash); `redirectUri` = `{Wa:Url:Api}/api/v1/auth/sso/oidc/{orgSlug}/callback` (FR-038-1); no secret is stored or returned; 401 no session; 403 FORBIDDEN plain member; 404 NOT_FOUND not a member | — |
| 20 | `GET /api/v1/admin/overview` | admin | counts (5-min cached) | — |
| 21 | `GET /api/v1/admin/transfers?q=&status=&cursor=` · `DELETE .../{id}` | admin | search/kill | `admin.action` |
| 22 | `GET /api/v1/admin/users?q=&cursor=` · `PATCH .../{id}` | admin | list / set plan | `admin.action` |
| 23 | `GET /api/v1/admin/flags` · `PUT /api/v1/admin/flags/{key}` | admin | flag editing | `admin.action` |

### TA-4.2a CQRS mapping (new in v0.2)

Every endpoint maps to exactly **one MediatR request** in `wa.application/UseCases/`; endpoint bodies contain only HTTP ↔ request mapping.

| Area | Requests (MediatR) | Endpoints |
|---|---|---|
| `Transfers/` | `CreateDraftCommand`, `FinalizeTransferCommand`, `SendTransferCommand`, `GetPublicTransferQuery`, `UnlockTransferCommand`, `GetFileDownloadUrlQuery`, `GetDownloadAllUrlQuery`, `ListMyTransfersQuery`, `GetMyTransferQuery`, `ResendTransferCommand`, `DeleteTransferCommand` | 1–7, 14–17 |
| `Auth/` | `SignupCommand`, `LoginCommand`, `RedeemMagicLinkCommand`, `ForgotPasswordCommand`, `LogoutCommand`, `GetProfileQuery`, `UpdateProfileCommand`, `DeleteAccountCommand` | 8–13 |
| `Admin/` | `GetOverviewQuery`, `SearchTransfersQuery`, `AdminDeleteTransferCommand`, `SearchUsersQuery`, `SetUserPlanCommand`, `GetFlagsQuery`, `SetFlagCommand` | 20–23 |
| `Billing/` (P1) | `CreateCheckoutSessionCommand`, `GetPortalSessionQuery`, `HandleStripeWebhookCommand`, `GetPlanUsageQuery`, `GetPlanCatalogQuery` | 18–20, 34 |

**Thin-endpoint rule:** an endpoint file may reference only: its MediatR request, `ISender`, a small mapping helper, and pipeline attributes. Business logic in an endpoint body is a code-review blocker.

**Key request/response schemas**

`POST /transfers/draft`
```json
// req
{ "files": [ { "name": "render.mp4", "sizeBytes": 2147483648, "contentType": "video/mp4" } ] }
// res 201
{ "draftId": "…", "expiresInSec": 7200,
  "files": [ { "fileId": "…", "uploadUrl": "https://…?sv=…&sp=cwr&se=…" } ] }
```
`POST /transfers/draft/{draftId}/finalize` → `TransferDto`
```json
{ "id": "…", "linkId": "3F9K2A7X", "publicUrl": "https://w.example.com/t/3F9K2A7X",
  "status": "Draft", "expiresAt": "…", "totalBytes": 2147483648,
  "files": [ { "id": "…", "name": "render.mp4", "sizeBytes": 2147483648, "contentType": "video/mp4" } ] }
```
`GET /public/transfers/{linkId}` →
```json
{ "from": "Studio Nova", "note": "Final renders — please review",
  "files": [ { "fileId": "…", "name": "render.mp4", "sizeBytes": 2147483648, "hasDownloadAll": true } ],
  "status": "Active", "downloadsLeft": 87, "passwordRequired": true,
  "expiresAt": "2026-12-20T09:30:00Z" }
```
`POST /public/transfers/{linkId}/unlock` → `{ "token": "eyJ…" }`

### TA-4.3 Web (HTML) routes — served by the SPA

| Route | Page | Data source |
|---|---|---|
| `/` | Upload surface | — |
| `/t/{linkId}` | Recipient page | endpoint 4–7 |
| `/t/{linkId}/sent` | Sender confirmation | in-memory |
| `/files` | My Files | 14 |
| `/account/plan` | plan usage meters + upgrade CTA (F-BIL-003 US-020-03) | — |
| `/collections/new` | create a collection (F-COL-001 US-025-01); signed-out visitors get the sign-in card | 25 |
| `/collections/{id}` | submissions dashboard (F-COL-003 US-027-01): table with count line, status chips, Prev/Next paging, empty state with Copy link; owner only, signed-out visitors get the sign-in card; reached from **View submissions** on the create confirmation until My Collections (T-042); while closed: `Closed {date}` chip + Re-open (US-028-03); answers per status, open/due/close strip, cards up to 900 px (US-068-02) | 30, 32 |
| `/collect/{linkId}` | guest collection page (F-COL-001 US-025-02; no account) + contributor upload and in-page confirmation (F-COL-002 US-026-01) | 27, 28, 29 |
| `/account/*` | auth + profile | 8–13 |
| `/admin/*` | Admin screens | 20–23 |
| `/404`, `/500` | Error pages | — |

SPA assets: `/assets/*` hashed, `Cache-Control: immutable, max-age=1y`; `index.html` `no-cache`.


---

## TA-5 — Event Architecture (Service Bus)

### TA-5.1 Topology

- Topic: `core` (Standard tier, 30-day message retention, **dedup by `MessageId` = eventId**).
- Subscriptions:

| Subscription | Consumer | MaxDeliveryCount | DLQ policy |
|---|---|---|---|
| `email` | `f-email` | 5 | DLQ 30 d, alert `DLQ_COUNT > 0` |
| `analytics` | (App Insights receiver fn or direct) | 3 | DLQ 7 d |
| `admin-alerts` | (future) | 3 | DLQ 7 d |

- Topic: `billing` (P1) — subscription `billing-mirror`, max delivery 10.

### TA-5.2 Envelope (every message)

```json
{
  "eventId": "6f1a…",          // = ServiceBus MessageId (dedup)
  "eventType": "transfer.created",
  "version": 1,
  "occurredAt": "2026-08-24T10:00:00Z",
  "correlationId": "08a1f3c2",
  "partitionKey": "transferId-or-email",
  "payload": { }
}
```

Producers: `wa-api` via the `IEventPublisher` adapter (in tests: in-memory fake). Consumers **must** be idempotent (dedup by eventId against a 15-min LRU).

### TA-5.3 Event types (complete list; no others in MVP)

| eventType | Partition key | Payload | Emitted by |
|---|---|---|---|
| `transfer.created` | transferId | `{ transferId, linkId, totalBytes, fileCount, emails:[], senderEmail?, scheduledSendAt? }` | `SendTransferCommand` |
| `transfer.expired` | transferId | `{ transferId }` | f-expire |
| `transfer.deleted` | transferId | `{ transferId, reason: "expiry-grace"\|"user"\|"admin"\|"download-limit" }` | f-delete / API |
| `email.sent` / `email.failed` | address | `{ transferId, to, attempt, reason? }`; collection status emails (T-029-02): `{ collectionId, entryId, to, attempt, kind, reason? }`, partition entryId | f-email |
| `download.completed` | transferId | `{ transferId, fileId?, ipHash, country, uaHash }` | API (at SAS mint) |
| `zip.generated` | transferId | `{ transferId, sizeBytes, durationMs }` | f-zip |
| `user.created` / `account.deleted` | userId | `{ userId }` | API |
| `plan.changed` | userId | `{ userId, fromPlan, toPlan, reason }` | Stripe webhook handler, f-expire grace step |
| `billing.email_requested` | userId | `{ userId, email, subscriptionId, kind, step }` | f-expire billing sub-steps (F-BIL-002 US-019-04/05; D-3 option A, approved 2026-11-18) |
| `scim.user_synced` | orgId | `{ orgId, userId, action: "created"\|"updated"\|"deactivated"\|"reactivated"\|"deleted" }`, `userId` is the ScimUser row id (the SCIM resource id), server-emitted once per successful SCIM user write that changed something (T-039-01) | `ScimUserSyncedEmitter` (F-ENT-002 US-039-01) |
| `sso.login` | orgId | `{ orgSlug, userId, provider: "entra", jti? }`; `jti` is null for the link flow; listed here because the event was emitted before this list caught up (drift fix, T-039-01) | SSO sign-in handlers |
| `collection.created` | collectionId | `{ collectionId, linkId, ownerId }` | `CreateCollectionCommand` (F-COL-001 US-025-01; 14th member) |
| `collection.entry.created` | entryId | `{ collectionId, entryId, senderEmail?, sizeBytes, fileCount }` — `senderEmail` is null when the contributor gave none → no contributor confirmation email (EC-026-1, US-026-02; template T-046) | `FinalizeSubmissionCommand` (F-COL-002 US-026-01; 15th member) |
| `collection.entry.status_changed` | entryId | `{ collectionId, entryId, from, to }` — `from`/`to` are status wire names (received/accepted/declined/done), never an address; contributor emails (accepted/declined/done) fan out in T-046, which must read the address from the entry — done email shipped (T-029-02, `SendCollectionStatusEmailHandler`, template `collection-done`); accepted + declined shipped (T-029-03, templates `collection-accepted` / `collection-declined`, declined CTA Resubmit → `/collect/{linkId}?resubmit`) | `SetEntryStatusCommand` (F-COL-003 US-027-03; 16th member) |
| `collection.status_changed` | collectionId | `{ collectionId, from, to, reason }` — `from`/`to` are collection status wire names (open/pastDue/closed, `CollectionStatus.WireName`), `reason` `due_reached` (T-028-01) / `grace_ended` / `reopened` (T-028-03); no address; f-email ignores it (audience None) | `MarkCollectionsPastDueHandler` (f-expire `collection-due` sub-step, F-COL-004 US-028-01/03), `ReopenCollectionHandler` (#32, US-028-03); 17th member |
| `album.status_changed` | albumId | `{ albumId, from, to }` — `from`/`to` are album status wire names (active/closed); no address; f-email ignores it (audience None) | `SetAlbumStatusHandler` (F-ALB-003 US-036-04, #35); 21st member |
| `album.invited` | albumId | `{ albumId, emails[] }` — normalized, de-duplicated, at most MAX_EMAILS; addresses are PII; f-email audience Recipient, one email per address, dedup marker `album-invite:{eventId}:{index}` (a suppressed address is skipped, FR-035-5) | `InviteToAlbumHandler` (F-ALB-002 US-035-01, #41); 22nd member |
| `org.created` | orgId | `{ orgId, slug, region }` — no consumer yet; f-email completes it unrouted | `POST /api/v1/orgs` (US-040-01) |
| `org.member.invited` | orgId | `{ orgId, inviteId, token }` — `token` is the raw invite token | `InviteOrgMemberHandler` (T-040-02); f-email `SendOrgInviteEmailHandler` (audience Recipient, suppressed addresses skipped) |
| `admin.action` | actor | `{ actor, action, entityType, entityId, details }` | admin endpoints |

---

## TA-6 — Background Processing (wa.workers)

### TA-6.1 Timer de-dup (all timer functions)

Single-row claim in `JobRun`: `INSERT (JobKey, RunAtUtc=trunc(now,15m), LockUntilUtc=now+10m)` — unique violation ⇒ another instance already claims it. `FinishedAtUtc` set on exit.

### TA-6.2 Function inventory

| Function | Trigger | Concurrency | Timeout |
|---|---|---|---|
| `f-email` | SB `core/email` | 10 | 5 min |
| `f-email-handoff` | HTTP POST `api/events/email` — Local/Development only (CHORE-local-email: API hand-off when no Service Bus; 404 elsewhere; `x-email-sign` HMAC) | 4 (host http) | host default |
| `f-expire` | timer `0 */15 * * * *` | 1 | 10 min |
| `f-delete-transfers` | timer `0 */15 * * * *` | 1 | 10 min |
| `f-delete-blobs` | timer `0 0 * * * *` (hourly) | 1 | 30 min |
| `f-org-invite-expire` | timer `0 */15 * * * *` | 1 | host default |
| `f-document-retention` | timer `0 0 3 * * *` (03:00 UTC nightly) | 1 | host default |
| `f-zip` | HTTP POST | 4 | 60 min (streaming) |

### TA-6.3 `f-expire` (spec)

0. **Outbox relay (#863):** before the expiry claim, `IOutboxRelay.RelayAsync` re-sends unpublished `DomainEvents` rows (2 min to 24 h old, oldest first, batch 500, stop on the first broker failure).
1. Claim job (`job=expire`, 15-min window).
2. `SELECT Id, LinkId, OwnerAppUserId FROM Transfer WHERE Status=1 AND ExpiresAtUtc < @now` batch 500.
3. Per batch (single transaction): `Status=2, ExpiredAtUtc=now`.
4. Emit `transfer.expired` per row.
5. If `Status` would be `DownloadLimit` (DownloadsCount ≥ MaxDownloads): set `Status=3` directly from `1` without waiting for expiry (checked in endpoint 6).
6. **Collection past due and close (F-COL-004 US-028-01/03, T-028-01/03):** `MarkCollectionsPastDueHandler`, its own claim `job=collection-due` (15-min window, `JobRun`), runs after the transfer and billing steps. Scan `Collection WHERE Status=0 (Open) AND DueAtUtc IS NOT NULL AND DueAtUtc <= @now` ordered by `DueAtUtc`, ids only (covered by `IX_Collection_Due`), batch 500. Per row a conditional `UPDATE … SET Status=1 (PastDue) WHERE Id=@id AND Status=0 AND DueAtUtc <= @now` is the second guard (AC-028-5); emit `collection.status_changed { from: open, to: pastDue, reason: due_reached }` only for rows it flipped. Stateless, so a missed window is caught by the next run (EC-028-2). The grace end (`DueAtUtc + CollectionLifecycle.DueGrace`, D-29) is computed on read, never stored. Second sweep in the same run and claim (T-028-03, FR-028-3): `WHERE Status=1 (PastDue) AND DueAtUtc IS NOT NULL AND DueAtUtc <= @now - grace` (cutoff computed in C#, the column stays bare for `IX_Collection_Due`), per row a conditional `UPDATE … SET Status=2 (Closed), ClosedAtUtc=@now`, event `{ from: pastDue, to: closed, reason: grace_ended }`. It runs after the past-due sweep, so after an outage past both dates a collection goes Open → PastDue → Closed in one run with two events (EC-028-2). Each applied transition also logs `collection_status_changed`. The HTTP trigger `POST jobs/expire` runs this step too and returns `{ expired, activated, pastDue, closed }`.

### TA-6.4 `f-delete-transfers` (spec)

1. Claim job.
2. Candidates: `Status IN (2,3) AND ExpiredAtUtc + @graceDays < @now`.
3. Per transfer (transaction):
   - `Status=4, DeletedAtUtc=now`
   - `UPDATE BlobRef SET RefCount = RefCount-1` per `FileItem`
   - delete `FileItem` rows, `EmailRecipient` rows, zip row `transfers/{id}/all.zip` (blob delete, swallow `BlobNotFound`)
   - emit `transfer.deleted`
4. Batch 100, continue until cursor exhausted; **always re-run-safe**.

### TA-6.5 `f-delete-blobs` (spec)

1. `SELECT Id, BlobPath FROM BlobRef WHERE RefCount=0 AND PhysicallyDeletedAtUtc < @now` (flagged with 24 h buffer by f-delete-transfers).
2. Delete blob, remove row.
3. Safety: skip paths not starting with `transfers/` (log `UNEXPECTED_BLOB_PATH`).

### TA-6.6 `f-zip` (spec — F-TRF-004)

1. `POST /api/zip/{transferId}` — Functions host default `api` route prefix; route + URL builder shared via `ZipHandOff` (CHORE-zip-route-prefix, 2026-11-27) (Front Door `x-forwarded-for` + shared secret header `x-zip-sign`).
2. If `transfers/{id}/all.zip` exists → return its URL.
3. Else: stream files (ordered by `SortOrder`) through a `System.IO.Archive.ZipArchive` in **stream mode** into a new blob (`maxBufferSize=4MB`, `leaveOpen=true`), entry names = `OriginalName` with `_1`/`_2` de-dup.
4. On success: emit `zip.generated`; on failure: delete partial, 500 + `zip_failed` telemetry.
5. Enforce `MAX_ZIP_SIZE` (sum of files) before starting; else 413.
6. **Collection entry zip (US-027-02):** a second HTTP trigger in the same function app, `POST /api/zip/collections/{collectionId}/entries/{entryId}` (`ZipHandOff.EntryRoute`), with the same `x-zip-sign` check and the same steps 2-5 over `collections/{cid}/entries/{eid}/files/*` into `collections/{cid}/entries/{eid}/all.zip`; the cap in step 5 is the **owner's** plan `MAX_ZIP_SIZE`. Both triggers share one streaming core (`ZipBlobWriter`). The response is a bare 200 (the API never reads it; it mints the read SAS itself, endpoint #33).

### TA-6.7 `f-email` (spec — F-TRF-006)

1. Consume from `core/email`.
2. Resolve template `templates/transfer/{lang}.html` + `.txt` (Stubble, data from payload + transfer row).
3. Send via Communication Hub (`Reply-To = SenderEmail`, from = `no-reply@{domain}`).
4. Success → mark `EmailRecipient.NotifiedAtUtc`, emit `email.sent`.
5. Failure → retry with backoff per SB MaxDeliveryCount; last attempt emits `email.failed` (alert).
6. Unsubscribe: link `/unsubscribe/{token}` (token = HMAC(suppressionId)) → insert `EmailSuppression`, redirect to `/` with success toast.
7. Owner email setting (F-XCT-003, FR-046-3/4): only owner-notification emails consult `AppUser.EmailNotificationsEnabled`, through `OwnerNotificationGate.MaySendAsync` at send time. Recipient (transfer created), auth (magic link / forgot password) and billing (billing email requested, every kind) handlers never take the gate — pinned by `tests/wa.workers.unit/Email/EmailAudienceClassificationTests.cs`. No owner-notification email exists yet; a new one must call the gate before sending. The column is read per message (no cache), so a toggle misses at most the one message already being processed — the one-in-flight-message window (EC-046-1).
8. Collection status emails (F-COL-005, T-029-02): `collection.entry.status_changed` → `SendCollectionStatusEmailHandler` (recipient audience). Status → template map `CollectionStatusEmails` (Done → `collection-done`, Accepted → `collection-accepted`, Declined → `collection-declined` with CTA query `?resubmit`, T-029-03). Skips silently when the entry has no contributor email, the entry moved on, or the address is suppressed for (contributor, collector email). Dedup via a durable `JobRun` marker written after a successful send, key from `CollectionStatusEmails.NotifiedJobKey`: Done (terminal) per (entry, status) `collection-notify:{entryId}:{status}`; Accepted/Declined (reversible) per event `collection-notify-event:{eventId}` (T-029-03), so decline→accept→decline sends three emails while a replay of one event sends once; the producer publishes only on a real status change (transition-into-only) (not the in-memory EventDeduplicator, so an SB redelivery still retries). Unsubscribe link uses the transfer-email token scheme; Reply-To empty; English only (no contributor language stored).

### TA-6.8 Blob staging cleanup

No function — **Blob lifecycle rule** on `staging/*` (24 h) is primary (TA-3.5). Function only if lifecycle proves too coarse (P2).

---

## TA-7 — Key Sequences

### TA-7.1 Upload → finalize → send

1. Browser: user selects files → `POST /transfers/draft` (metadata only) → gets per-file SAS URLs. On the landing (T-064-05-02) this happens as soon as files are chosen; files added later join the same draft through `draftId`, one draft request at a time.
2. Browser: `BlockBlobClient` per file; 8 MiB blocks; `maxParallel=4` per file, files serialized; progress = uploaded bytes.
3. All files 100 % and Send pressed (before or after) → `POST .../finalize` with `Idempotency-Key: finalize-{draftId}`. Landing (T-064-05-02, spec FR-064-5): a lost answer, unreadable 2xx, or 5xx/408 without a Problem body is "unknown" and is repeated with the same key and body; no answer drops the draft by itself, only the sender's Upload again (new draft, every row again). Done rows are never re-uploaded. A collection Send (US-026-01) follows the same model with its own rules: see D4-D8 of `docs/plans/CHORE-collection-resend-plan.md` (unknown outcome = the finalize reply was lost or a gateway answered: only an unchanged Send, files and fields, continues that draft).
4. API (transaction): create `Transfer(Status=0)` + `FileItem`s + `BlobRef(RefCount=1)`; **server-side blob copy** `staging/… → transfers/{id}/files/{fileId}` per file (metadata-only ops); `TotalBytes`, `FileCount` set.
5. Landing: send runs right after finalize (re-send: from the link screen) → `POST /transfers/{id}/send` with a key kept for the same body and transfer; every 5xx, 408 or lost answer is "unknown" and Try again repeats the same key and body; link only always posts `emails: []` → status `1`, `ExpiresAtUtc = now + RETENTION_DAYS`, `EmailRecipient` rows, emit `transfer.created`, redirect to `/t/{linkId}/sent`.

### TA-7.2 Recipient download

1. `GET /t/{linkId}` → metadata (files listed only if `Active`; else expired screen).
2. If `passwordRequired` → `POST .../unlock` → JWT (7 d) in `sessionStorage`.
3. Single file: `GET .../download-url?t=` → 30-min SAS → browser `GET`s blob directly; API increments `DownloadsCount` + inserts `DownloadEvent` (F-TRF-003 imprecision accepted).
4. If `DownloadsCount ≥ MaxDownloads` → set `Status=3` (idempotent) → response `MAX_DOWNLOADS_REACHED`.
5. Download-all: `GET .../download-all-url?t=` → if zip exists: URL; else `202 { "pollAfterSec": 2 }` → client polls; on 200 → browser downloads zip.

### TA-7.3 Re-send (F-TRF-010)

1. `POST /transfers/{id}/resend` (owner).
2. API: verify all `BlobRef`s exist (not physically deleted) — else `FILES_GONE`.
3. Create new draft pre-filled: new `Transfer(Status=0)`, new `FileItem`s → same `BlobRefId`s, `RefCount++` per shared blob.
4. UI pre-fills emails/password/note/schedule → user sends (normal flow). Original transfer untouched; `SupersededBy` set on original when new one is sent.

### TA-7.4 Expiry lifecycle

`Active --(f-expire)--> Expired --(grace, f-delete-transfers)--> Deleted --(refcount 0, f-delete-blobs)--> blob gone`
DownloadLimit: `Active --> DownloadLimit --> (grace) --> Deleted`.

### TA-7.5 Stripe (P1)

1. `POST /billing/checkout` → Stripe `session.mode=subscription`, `client_reference_id=userId`.
2. Webhook `customer.subscription.*` → verify sig → dedup in `StripeEvent` → upsert `Subscription`, set `AppUser.PlanId`.
3. `paused` → `GraceEndsAtUtc = now + 14 d`; a 15-min timer inside `f-expire`'s pass downgrades to free when grace ends.
4. Mirror rule: **Stripe is truth**; our rows are read models for limits/UI.

---

## TA-8 — Frontend Architecture (src/wa.web)

### TA-8.1 Stack

React 18 · TypeScript 5 (strict) · Vite 5 · Tailwind 3 · TanStack Query 5 (server state) · Zustand 5 (client state: upload progress, theme, session) · i18next (en, nl, fr, es, pt, it, de, tr) · `@azure/storage-blob` 12 (upload engine).

### TA-8.2 Structure

```
src/wa.web/src/
├─ main.tsx  App.tsx  routes.tsx
├─ core/
│  ├─ api/        # fetch wrapper: baseUrl, cookie, Problem+json → typed errors, retry for GETs
│  ├─ upload/     # UploadEngine (Zustand store + @azure/storage-blob)
│  ├─ auth/       # session store, <RequireAuth>
│  ├─ i18n/       # locales/{lang}.json (flat keys: features.upload.title, ...)
│  ├─ theme/      # design tokens, data-theme bootstrap (pre-paint)
│  └─ ui/         # Button, Modal, ProgressBar, Toast, FileRow, CopyField (small, no kit)
├─ features/
│  ├─ landing/    # F-TRF-001 upload surface
│  ├─ sender/     # link screen, send form, confirmation
│  ├─ recipient/  # F-TRF-003 page: file list, password, download, growth loop
│  ├─ account/    # signup/login/magic-link/profile
│  ├─ files/      # F-TRF-009 My Files
│  ├─ billing/    # plan screen, upgrade CTA (P1)
│  └─ admin/      # F-TRF-011 screens
└─ styles/        # tokens.css (colors, spacing, radii) + tailwind.config.ts
```

### TA-8.3 UploadEngine contract

- State: `{ files: [{id, name, size, status: queued|uploading|done|failed, progress}], overall: {sentBytes, totalBytes} }`.
- API: `start(draft)`, `retry(fileId)`, `remove(fileId)`, `reset()`; since T-064-05-02 also `attachUrls`, `urlState`, `requeue` and `pump(canStart)` (the landing runner: starts no new file while the list is over the limit); remove and reset abort the row in flight.
- Block size 8 MiB, parallelism 4 per file, one file at a time (simplest correct behavior).
- On `failed`: stop after 5 block retries (F-TRF-001-6).

### TA-8.4 Performance budgets

- `index.html` + JS < 305 KB gz (raised from 300 KB, owner decision 2026-12-23, T-036-04); TTI < 1 s on 4G for `/` and `/t/{linkId}`.
- No images on landing (logo = inline SVG). Fonts: system stack + one webfont (self-hosted, `font-display: swap`).

### TA-8.5 i18n rules

- Keys: `{area}.{screen}.{control}`. Missing key → English fallback + `translation_missing` console warn (dev).
- Dates/sizes: `Intl` formatters with locale; bytes via `formatBytes()` helper (1024-based, "GB").

---

## TA-9 — Security Architecture

### TA-9.1 AuthN

- **Session**: `wa.session` cookie — value is `Base64(userId|exp|sig)` (HMAC-SHA256 with `Wa:Jwt:Secret`); httpOnly, Secure, `SameSite=Lax`, 30 d rolling (refresh on use).
- **Magic link**: 256-bit random, email with `?ml={token}`; stored hashed (`AuthToken`); 10-min TTL; single-use (`RedeemedAtUtc`).
- **Transfer unlock JWT**: HS256, claims `{ sub: linkId, pwd: true, exp: now+7d, jti }`, passed as `?t=`.
- **Password**: ASP.NET Identity `PasswordHasher` (PBKDF2-SHA256) — users *and* transfer passwords use the same hasher (separate columns, separate salts — inherent).

### TA-9.2 AuthZ

Roles: `Guest` (cookieless), `User` (session), `Admin` (session + email in `Wa:AdminEmails` list **and** `AppUser.EmailConfirmed` = true — set only by a magic-link redeem, so the mailbox is proven (CHORE-staging-blockers, 2026-11-26), P0; Entra SSO P3).
Admin endpoints reject non-admins with `FORBIDDEN`.

### TA-9.3 Token & key inventory

| Item | Store | Rotation |
|---|---|---|
| `Wa:Jwt:Secret` (HMAC for session + unlock JWT) | Key Vault `wa-jwt-secret` | 90 d |
| Storage account key (SAS signing) | Key Vault `wa-blob-key` | per-Azure schedule |
| Stripe secret + webhook signing secret | Key Vault | manual |
| Communication Hub connection | Key Vault | managed identity preferred |
| SQL: managed identity primary + PIM password fallback | — | per-Azure |
| Zip internal sign header `x-zip-sign` | Key Vault | 90 d |

### TA-9.4 PII policy

- PII = email addresses, sender names, file names, IPs.
- Telemetry: file names → SHA-256; IP → HMAC(`Wa:Jwt:Secret`); raw PII only in `DownloadEvent` (IP) and `AppUser`/`EmailRecipient` rows, all marked `Pii=true` in App Insights custom properties.
- GDPR erase: `DELETE /auth/me` cascades `AppUser` → re-home active transfers to anonymous (keep `SenderName`), delete profile, suppress rows.

### TA-9.5 Network & transport

- TLS 1.2+ (Front Door auto-terminate).
- SQL: VNet + PIP (managed identity auth); firewall = Front Door service tag + VPN IP.
- Blob: **no public network access**; all via SAS (browser) or managed identity (workers).
- CORS per TA-4.1.6. CSP on `index.html`: `default-src 'self'; script-src 'self'; img-src 'self' data: {acct}.blob.core.windows.net; style-src 'self' 'unsafe-inline'; connect-src 'self' {api} {blobacct}.blob.core.windows.net`. F-PRF-001 adds the blob account host to `img-src` (org logo via 30-min read SAS). Emitted since CHORE-deploy-hardening (2026-11-26): nginx template `src/wa.web/nginx.conf` (origins from `WA_API_ORIGIN` / `WA_BLOB_ORIGIN`, plus the client telemetry host and `frame-ancestors 'none'`); the API sends nosniff / `Referrer-Policy: no-referrer` / `X-Frame-Options: DENY` / HSTS outside Development/Local (`SecurityHeadersMiddleware`). Enabling ads (D-14) needs a CSP widening decision.
- Rate limits (Front Door WAF, by IP): `/api/v1/auth/*` 10/min; `/api/v1/transfers/draft` 10/min; `/api/v1/public/*` 30/min; admin 60/min. API in-memory `AspNetCoreRateLimit` as second layer for `/auth` (5/min per IP). SCIM `/scim/*` (F-ENT-002, D-54, owner 2027-01-01): 3,000/min per IP in `AspNetCoreRateLimit` (429 + Retry-After); the Entra app gallery requires at least 25 req/s per tenant and several tenants share one egress IP.

### TA-9.6 Threat notes (design mitigations)

- **SAS leak**: TTLs per TA-3.6; SAS never in logs (mask `sig=`).
- **LinkId enumeration**: 8-char Crockford = 40 bits; 404 vs 410 identical bodies (F-TRF-003-9).
- **Replay of finalize**: idempotency key (TA-4.1.5).
- **Zip DoS**: `MAX_ZIP_SIZE` cap + function timeout + 4-way concurrency.
- **Admin bootstrap**: seed via migration (email list in config), documented runbook.
- **SVG logo (F-PRF-001, EC-021-3, accepted risk)**: logos may be SVG. Served with `Content-Disposition: inline` and rendered only via `<img>`, so scripts do not run; scripts inside an SVG could run only on the cookie-less blob origin.

---

## TA-10 — Observability

### TA-10.1 Resources

- `wa-{env}-ai` (Application Insights) per environment; log retention 30 d (prod: 90 d on metrics).
- Correlation: W3C `traceparent` in → out; `CorrelationId` = first 8 hex of trace-id; echoed in error JSON (`correlationId`) and logs.

### TA-10.2 Telemetry contract (only these; names are code)

**Events** (App Insights, custom): `sso_login` (orgSlug), `sso_login_failed` (orgSlug, reason), `scim_sync_failed` (orgSlug, reason), `upload_started`, `upload_completed` (bytes, durationMs, retries), `upload_failed`, `growth_cta_shown`, `growth_cta_clicked`, `transfer_page_viewed`, `transfer_not_found`, `password_correct`, `password_wrong`, `download_started`, `download_completed`, `zip_generated`, `zip_failed`, `email_sent`, `email_failed`, `user_created`, `login_success`, `login_failed`, `account_deleted`, `plan_changed`, `translation_missing`, `admin_action`, `dlq_count`, `branding_logo_missing` (F-PRF-001, property-free), `ad_impression`, `ad_error` (F-PRF-004, client-only; props slotId, reason), `collection_created` (F-COL-001 US-025-01, server-only, property-free), `collection_submitted`, `collection_status_changed` (server-only, property-free; submission status US-027-03, collection status US-028-03), (F-COL-002 US-026-01, server-only; sizeBytes, durationMs, retries), `album_shared` (F-ALB-002 US-035-01, server-only, property-free), `album_opened` (F-ALB-004 US-037-01, server-emitted; albumId, isMobile; decision A 2026-12-24), `org_created` (F-ENT-003 US-040-01, server-only, property-free), `org_invite_expired` (T-040-02, server-emitted, property-free; `ExpireOrgInvitesHandler`), `scim_sync` (US-039-01 / T-039-01, server-emitted; orgSlug, durationMs; one per successful SCIM user write).

**Metrics** (custom): `upload.success_rate` (5-min), `scim.last_sync_age_seconds` (f-expire, every 15 min, per org with an active secret), `link_to_download_seconds`, `expiry_job_lag_seconds`, `email_failures_1h`, `active_transfers`, `storage_bytes_active`, `api.requests{status}`.

### TA-10.3 Alerts (Azure Monitor)

| Name | Condition | Severity |
|---|---|---|
| Upload success low | `upload.success_rate` < 0.99 for 15 min | P1 |
| Expiry lag | `expiry_job_lag_seconds` > 1800 | P1 |
| Email failures | `email_failures_1h` > 50 | P2 |
| DLQ | `dlq_count` > 0 | P2 |
| 5xx spike | 5xx > 5% for 10 min | P1 |
| Blob 429s | storage 429 rate > 10/min | P2 |
| SCIM stale | `scim.last_sync_age_seconds` > 604800 (7 d) for an org with an active SCIM secret | P2 |

### TA-10.4 Dashboards

1. **Upload funnel** started→completed→failed. 2. **Link funnel** viewed→download. 3. **Job health** (lag per job). 4. **Email health**. 5. **Business** (transfers/day, storage, plan mix).

### TA-10.5 Logging

- Serilog everywhere: `Serilog.AspNetCore` (API), `Serilog` (Functions).
- Levels: Information for request/transfer lifecycle, Warning for retries, Error for 5xx/DLQ.
- Request log (API): one line per request that gets past the rate limiter and the idempotency replay, with the status the client receives (4xx Information, 5xx Error), the correlationId and the route template. It carries no mapped exception: the stack of a 500, and the cause of a 5xx business error, is logged once by `GlobalErrorMiddleware`; a 4xx logs code and status only (TA-9.4).
- Rule: no PII in default level; `Log.Information("{Message:Pii}", ...)` for PII slots.
- Log streaming: Container Apps → App Insights; Functions → App Insights (host setting).

---

## TA-11 — Infrastructure & Environments

### TA-11.1 Naming convention

`wa-{env}-{purpose}`: `wa-prod-sql`, `wa-prod-blob`, `wa-prod-sb`, `wa-prod-ai`, `wa-prod-kv`, `wa-prod-acr`, `wa-prod-fd`, `wa-prod-ca` (container app env), `wa-prod-api` (app), `wa-prod-fa` (function app), `wa-prod-swa` (static web app). Resource groups: `rg-wa-{env}`.

### TA-11.2 Resource list (prod; dev/staging same shape, smaller sizes)

| Resource | Type | Settings |
|---|---|---|
| `wa-prod-sql` | SQL DB B-Server Auto | 4 vCore, 32 GB, zone-redundant, PIP on, M2I |
| `wa-prod-blob` | Storage `Standard_LRS` (→ GRS) | lifecycle per TA-3.5, soft-delete 14 d |
| `wa-prod-sb` | Service Bus Standard | topic retention 30 d |
| `wa-prod-ai` | App Insights | 90 d metrics |
| `wa-prod-kv` | Key Vault | premium not needed; soft-delete 90 d |
| `wa-prod-acr` | ACR Basic | — |
| `wa-prod-fd` | Front Door Standard + WAF | rules per TA-11.3 |
| `wa-prod-ca` | Container App env | VNet-injected, M2I |
| `wa-prod-api` | Container App | min 1 / max 10, CPU 60%, 500 m CPU / 1 GiB per instance |
| `wa-prod-fa` | Functions Flex Consumption | per-function scaling (TA-6.2) |
| `wa-prod-swa` | Static Web Apps | custom domain, per-PR preview (staging) |
| `wa-prod-vnet` | VNet | subnets: `sub-ca`, `sub-fa`, `sub-sql` (delegated) |

### TA-11.3 Front Door routing (all environments)

| Host/path | Origin |
|---|---|
| `www.{d}/` | SWA default host |
| `api.{d}/api/*` | `wa-{env}-api` (Container Apps internal FQDN) |
| `api.{d}/zip/*` | `wa-{env}-fa` (f-zip) |

TLS: auto certs for custom domains; WAF: `RateLimitRule` set (TA-9.5); logs → App Insights.

### TA-11.4 Bicep layout

`infra/bicep/main/{env}.bicep` (params: names, sizes, domain) → modules in `modules/` (one per resource group, TA-11.2 rows). `azd` not required; plain `az deployment` via CI.

---

## TA-12 — CI/CD

### TA-12.1 Pipeline stages (GitHub Actions; same shape for DevOps)

```
PR → ci.yml:
  1. lint (eslint+prettier; dotnet format)
  2. unit (wa.domain.unit, wa.application.unit)          # gate: 100% pass
  3. integration (wa.api.integration: Testcontainers SQL + Azurite)  # gate
  4. typecheck + build web, vitest
  5. docker build wa-api → push ACR (dev)

main → cd-staging.yml:
  0. IaC apply (staging)          # az deployment
  1. migrate: dotnet ef database update  (pre-deploy)
  2. deploy wa-workers → wa-api → wa-web (SWA)   # order matters: workers first
  3. smoke: GET /health, create+expire a test transfer via API
  4. playwright e2e vs staging   # gate for prod promotion

tag v* → cd-prod.yml: same as staging + manual approval + canary (20% → 100%)
```

### TA-12.2 Deployment rules

- Migrations **always** before API cutover (TA-3.7).
- Rollback = redeploy previous image tag; migrations are add-only in the release (TA-3.7).
- Secrets: CI reads Key Vault via OIDC federation (no long-lived secrets).
- Health: `GET /health` (DB ping + SB ping), Front Door health probe on it.

### TA-12.3 Branch model

`main` = staging; `release/*` → prod (tag); `feat/{id}-{slug}`; squash merge; PR must include: feature IDs touched, ACs covered, migration? flag changes?

---

## TA-13 — Configuration Reference

### TA-13.1 Environment variables (wa-api / wa-workers)

| Variable | Required | Example |
|---|---|---|
| `ConnectionStrings__WaDb` | ✓ | `Server=…;Database=wa;…;Encrypt=True;Authentication=…` |
| `Wa:Blob:AccountUrl` | ✓ | `https://waprodblob.blob.core.windows.net` |
| `Wa:Blob:AccountKey` | ✓ (KV ref) | |
| `Wa:ServiceBus:ConnectionString` | ✓ | |
| `Wa:CommunicationHub:Connection` | ✓ | |
| `Wa:Jwt:Secret` | ✓ (KV) | 64 hex |
| `Wa:Stripe:SecretKey` / `Wa:Stripe:WebhookSecret` | P1 | |
| `Wa:AppInsights:ConnectionString` | ✓ | |
| `Wa:Url:Public` / `Wa:Url:Api` | ✓ | `https://w.example.com` / `https://api.example.com` |
| `Wa:Cors:AllowedOrigins` | ✓ | `https://www.example.com` |
| `Wa:AdminEmails` | ✓ | `ops@example.com` (role needs a confirmed email: first sign-in by magic link) |
| `Wa:Zip:SignKey` | ✓ (KV) | |
| `Wa:Flags:TtlSeconds` | – | `30` |
| `AZURE_FUNCTIONS_ENVIRONMENT` (wa-workers) | – | `Development` only where `Wa:Email:Sender=log`/`smtp`; unset = Production (log/smtp senders refused at startup) |
| `Wa:Email:Sender` (wa-workers) | – | unset/other = Communication Hub; `log` or `smtp` (Local/Development only) |
| `Wa:Email:Smtp:Host` / `Wa:Email:Smtp:Port` (wa-workers) | when `Wa:Email:Sender=smtp` | `mailpit` / `1025` (local compose) |
| `Wa:EmailFunction:BaseUrl` (wa-api) | – (Local/Development only; startup throws elsewhere) | `http://host.docker.internal:8081` — HTTP email hand-off when `Wa:ServiceBus:ConnectionString` is unset (CHORE-local-email) |
| `Wa:Email:HandOffSignKey` (wa-api + wa-workers) | with `Wa:EmailFunction:BaseUrl` | any dev-only string; HMAC-SHA256 of the body in `x-email-sign` |

**wa-web (CHORE-deploy-hardening, 2026-11-26):**

| Variable | When | Example |
|---|---|---|
| `VITE_WA_API_BASE` | build arg | `/api/v1` behind Front Door; default `http://localhost:8080/api/v1` |
| `WA_API_ORIGIN` | nginx runtime (CSP `connect-src`) | `'self'` behind Front Door; default `http://localhost:8080` |
| `WA_BLOB_ORIGIN` | nginx runtime (CSP `img-src`/`connect-src`) | `https://<acct>.blob.core.windows.net`; default Azurite origins |
| `VITE_WA_AI_KEY` | build arg (optional) | client telemetry ingestion key (2026-11-06 ADR) |

App settings: `appsettings.json` (env-neutral defaults only) + `appsettings.{Environment}.json` (never committed with secrets — CI injects KV refs).

### TA-13.2 Feature flag keys (seeded; TA-3.4)

Plan-limit keys: `limits.free.maxTransferSize`, `limits.free.retentionDays`, `limits.free.maxDownloads`, `limits.pro.*` (…), `limits.business.*` — one per Part-2 constant.

Feature-gate keys (seeded with default `false` unless noted): `feature.ads` (D-14, off at launch) · `feature.scheduling` · `feature.analytics` · `feature.resend` · `feature.collect` · `feature.sign` · `feature.albums` · `feature.search` · `feature.dataExport` · `feature.emailSettings` (F-XCT-001) · `feature.branding` · `feature.ssoScim` (Phase 3, per Part-2 `BRANDING`/`SSO_SCIM` row). Plan gating for collect/sign/albums uses the `FeaturesJson` extension on `Plan` (F-BIL-001 shape) read through the same registry — never literals.

---

## TA-14 — Test Strategy

### TA-14.1 Pyramid

- **Unit (wa.domain.unit, wa.application.unit; xUnit)**: pure domain — LinkId generation, refcounting, limits resolution, expiry math. Use-case tests fake ports with in-memory records. Target ≥ 90 % of `wa.domain` + `wa.application`.
- **Integration (wa.api.integration)**: `WebApplicationFactory` + **Testcontainers** (`mcr.microsoft.com/mssql/server:2022-latest`) + **Azurite**; Service Bus replaced by in-memory `IEventPublisher` fake. Every endpoint in TA-4.2 gets ≥ 1 happy + ≥ 1 error test.
- **E2E (Playwright, vs staging)**: scenarios: guest upload → link → download on a second context (guest, no cookie); password flow; expiry via admin flag override; My Files CRUD; i18n spot-check (de).
- **Load (k6 vs staging)**: 5 GB synthetic file; targets: upload completes in < 10 min at 100 Mbps; API p50 < 100 ms, p99 < 500 ms; recipient page TTFB < 500 ms global (from 2 regions via k6 zones).

### TA-14.2 Gates

- PR: lint + unit + integration must pass.
- Staging deploy: smoke + e2e.
- Prod promotion: load test green (per release train, not per PR).

### TA-14.3 Test data

- `Plans` seeded identically in all test scopes (same fixture as migration seed).
- No PII in tests (test-accounts@example.com).

---

## TA-15 — Performance Targets & Scaling

| SLO | Target |
|---|---|
| `api.requests` p50 / p99 | < 100 ms / < 500 ms |
| Recipient page TTFB (global) | < 500 ms |
| Expiry job lag | < 15 min |
| Email lag (send → inbox) | < 60 s p95 |
| Upload aggregate | 10 GB/min per tenant (100 Mbps uplink) |
| Throughput plan | 10 TB/day, 10 k concurrent active transfers |

**Scaling rules**: `wa-api` CPU 60 % (Container Apps scale-out). `f-zip` scale on queue depth (HTTP). SQL: read scale not needed until > 2 k rps (add read replica ADR then).

---

## TA-16 — Cost Model (monthly, prod, at 10 TB/day transfers)

| Line | Driver | Est. $ |
|---|---|---|
| Blob egress (direct SAS) | ~10 TB × 0.6 retention ≈ 6 TB egress × $0.0875 | ~$525 |
| Blob storage | ~10 TB × 0.02/GB avg | ~$200 |
| Container Apps | ~150 h × scale | ~$150 |
| Functions Flex | ~$0.10/M GB-s | ~$50 |
| SQL B-Server Auto | 4 vCore | ~$450 |
| Communication Hub | ~200 k emails × $1.50/1k | ~$300 |
| Front Door + WAF | requests + data | ~$40 |
| App Insights | ingestion | ~$60 |
| **Total** | | **~$1,800/mo** |

Top cost controls: (1) egress — P2 CDN download path (TA-17 ADR-006); (2) retention days = storage + egress directly (plan pricing lever); (3) `staging` lifecycle is free cleanup.

---

## TA-17 — Architecture Decision Records (summary — this table is canonical)

The table below is canonical. Full ADR files land in `docs/adr/` when an ADR is **amended or superseded** (one file per ADR, mirroring this row); until then, cite the row ID (`ADR-015`, …) and do not expect a file.

| ID | Decision | Alternatives rejected | Key consequence |
|---|---|---|---|
| ADR-001 | .NET 10 Minimal API, one `wa-api` host | Node/Express; multiple microservices | Fewer moving parts; team knows C# |
| ADR-002 | Browser↔Blob **direct SAS** upload/download (never proxy bytes in API) | API-mediated multipart; Upload API service | API stays cheap; blob egress is the cost line |
| ADR-003 | Container Apps (not AKS/App Service) | AKS; App Service | Zero k8s ops; M2I + VNet + scale in one service |
| ADR-004 | Functions Flex Consumption for all background work | Durable orchestrations; background tasks in API | No 10-min timeout surprise (flex), per-fn scale |
| ADR-005 | Service Bus Standard topic `core` | In-process `Channel`; Event Hubs | Durable handoff to email; dedup by MessageId |
| ADR-006 | MVP: direct SAS downloads; **P2: Front Door CDN token path** | All downloads via API now; CDN from day 1 | Accept $0.0875/GB egress until volume justifies |
| ADR-007 | Lightweight cookie-session auth + magic link (custom `AppUser`, no ASP.NET Identity tables) | ASP.NET Identity; Entra ID from day 1 | 4 tables vs 12; Entra added at P3 via `ExternalId` |
| ADR-008 | No Redis in MVP (SQL + in-memory caches, 30 s TTL) | Redis from day 1 | Fewer resources; document per-replica flag cache divergence |
| ADR-009 | **BlobRef ref-counted sharing** for re-send | Copy-on-resend; content-addressed dedup | Re-send is free + instant; dedup is a P2 option |
| ADR-010 | Stripe (Checkout + Customer Portal + webhooks) | Azure Billing (Revenue Cycle); manual invoices | Self-serve billing; webhooks are truth-mirror |
| ADR-011 | Azure Communication Hub for email | SendGrid; direct SMTP | Azure-native, per-recipient attrs for i18n |
| ADR-012 | Front Door (Standard+WAF) as single edge | Azure CDN + separate API Gateway | One routing/WAF/TLS surface |
| ADR-013 | Single SQL instance per env (no replica until > 2 k rps) | Read replica from day 1 | Cost; revisit with ADR |
| ADR-014 | Monorepo (`src/` + `web/` + `infra/` + `tests/`) | Polyrepo per service | One CI, atomic schema+API changes |
| ADR-015 | **Clean (onion) architecture**: `wa.domain → wa.application → wa.infrastructure → wa.api / wa.workers`; EF confined to `wa.infrastructure/Persistence` (new v0.2) | Flat `wa.core`; 2-project core | Ports/adapters make each layer testable; EF never leaks to domain/use cases |
| ADR-016 | **CQRS via MediatR 12.5**: one `IRequest`/handler per use case in `wa.application/UseCases/`; domain events via `IEventPublisher` (MediatR-free) (new v0.2) | MediatR `INotification` domain events; custom home-grown mediator | Frozen, known API; pipeline owns cross-cutting; 12.5 is the last stable line before 13.x breaking changes |
| ADR-017 | Azure.Communication.Email SDK for f-email sender (v1.1.0) | Direct SMTP; SendGrid; raw REST calls | Azure-native (ADR-011), typed SDK, per-recipient attrs for i18n later |
| ADR-018 | Stubble.Core for email template rendering (v1.10.8) | Razor templates; inline strings in code | Mustache is simple enough for M0 single-language; file-based templates live in Emails/templates/ (TA-6.7) |
| ADR-019 | `BILLING_UNAVAILABLE` (503) added to the closed TA-4.1.3 Problem code list (US-019-01, AC-019-5): Stripe Checkout/Portal timeout or 5xx maps to it | Reuse `INTERNAL` (500); retry inside the API | Stable code the plan screen can show as "billing is temporarily unavailable" without hiding real 500s; written 2026-11-26, closing the Open-Decisions 2026-11-18 follow-up |
| ADR-020 | **PDFsharp** (MIT) writes signatures and date stamps into the final PDF (F-SGN-004, D-40); the task that adds it pins the version | iText (AGPL or paid licence) | Free for commercial use; written 2026-12-22 |
| ADR-021 | **pdfjs-dist** (Apache 2.0) shows document pages in the browser (F-SGN-002, D-40); loaded only on document pages, outside the landing bundle (TA-8.4); pinned at 5.6.205 exact by T-031-01-02 (legacy build, for older phone browsers; Node ≥ 20.19 matches CI) | The browser's built-in PDF viewer | Same page view on desktop and phone; written 2026-12-22 |
| ADR-022 | Organizations land in shared SQL (`Organization`, `OrgMember`, `OrgAuditEntry`, `Workspace` with the General workspace only, `AppUser.PrimaryOrgId`), EU region only (D-41); `UQ_Org_Subdomain` is a filtered unique index (a plain UNIQUE allows one NULL) | Per-organization database; US region now | One migration `AddOrganization`; region is a stored string, no regional storage yet (F-ENT-004); written 2026-12-26 |
| ADR-023 | Organization invites are AuthToken rows (Purpose 4) with one new nullable column `AuthToken.OrganizationId` (FK `FK_AuthToken_Org` to Organization, NO ACTION; index `IX_AuthToken_Org_Email`), migration `AddOrgInvite`; the OrgMember row is written on accept; revoke, remove and the 7-day expiry close the token (RedeemedAtUtc); purpose-4 tokens are refused by magic-link redeem. Removing a member re-homes through a shared `TransferReHome` helper scoped by organization, which matches no transfers until Transfer attribution exists (F-ENT-006 / US-040-04); `SoftDeleteWithReHomeAsync` is not used for org removal (US-040-02, owner decisions 1A and 2A) | A separate OrgInvite table; a pending OrgMember row with JoinedAtUtc NULL; reusing the account-delete re-home (would anonymize personal transfers) | One column instead of a table; invite expiry reuses the single-use token model (TA-9.1); written 2026-12-26 |
| ADR-024 | Transfers carry `WorkspaceId` (nullable FK `FK_T_WS` to Workspace, NO ACTION; index `IX_Transfer_WS (WorkspaceId, Status, CreatedAtUtc DESC)`), migration `AddTransferWorkspace`; a signed-in send is attributed server-side to the General workspace of the user's primary org when they are an active member, unless the body says `personal: true`; limits resolve workspace plan → org plan (archived workspace) → personal through `PlanContextAccessor`; quotas are per workspace and personal meters exclude workspace transfers; `storage_bytes_active` reports the workspace meter for org-attributed sends and the personal meter otherwise | Wait for F-ENT-006 / US-043-03 for the column | owner choice A, 2026-12-27 (US-040-04, T-040-04) |
| ADR-025 | `OrgMember` carries `WorkspaceId` (nullable FK `FK_OM_WS` to Workspace, NO ACTION, no index), migration `AddOrgMemberWorkspace`; send attribution = the member's assigned active workspace, else General (ADR-024 path); archive re-homes members to null; transfers keep their stamped workspace | General-only attribution (ADR-024) | owner Option C, 2026-12-29 (US-043-03, T-043-03; `docs/plans/T-043-03-plan.md`) |
| ADR-026 | Entra ID OIDC (F-ENT-001) uses `Microsoft.IdentityModel.Protocols.OpenIdConnect` 8.26.0 (discovery document) and `Microsoft.IdentityModel.JsonWebTokens` 8.26.0 (id_token validation), referenced in wa.infrastructure only; authorization code + PKCE (S256), public client, no client secret; sign-in state in the signed short-lived cookie wa.sso.state (HMAC with the `Wa:Jwt:Secret` bytes, 10 min, HttpOnly, Secure, SameSite=Lax, Path `/api/v1/auth/sso/oidc/`) | `Microsoft.AspNetCore.Authentication.OpenIdConnect` handler (one static scheme, Data Protection correlation cookies, no per-org config); state in memory or Key Vault | owner D-43, 2026-12-26 (US-038-01, T-038-01; `docs/plans/T-038-01-plan.md`) |
| ADR-027 | `SSO_ENFORCED` (403) is a new closed ProblemCode (FR-038-5, AC-038-3). It is raised only after the credential is proven and the plan row exists, so an unknown email or wrong password still answers WRONG_PASSWORD. The slug rides in `errors[orgSlug]`, as ORG_SLUG_TAKEN does. OrgAdmins are exempt (break-glass). Enforcement is cached for `limitsTtl` (TA-3.4, ADR-008) | 401 (rejected: the web reads 401 as sign-in-again); a separate enforcement endpoint | owner decisions DECISION-1 A, DECISION-2 A, DECISION-4 B, DECISION-6 A, 2026-12-31 (US-038-04, T-038-04; `docs/plans/T-038-04-plan.md`) |
| ADR-028 | `SCIM_UNAUTHORIZED` (401) is a new closed ProblemCode for the SCIM bearer check (F-ENT-002, EC-039-3, T-039-03 plan D1/D2). The SCIM surface answers with the RFC 7644 error body (`WWW-Authenticate: Bearer`), not Problem+JSON. `ScimBearerFilter` is an endpoint filter; the SCIM routes arrive in #506/#508. Count of closed codes 40 → 41 | architect (plan D1/D2); not yet confirmed by the owner | T-039-03 (#510) |
| ADR-030 | SCIM users (F-ENT-002 US-039-01, T-039-01 #506): table `dbo.ScimUser` (one row per org and SCIM resource; `Ownership` byte: 1 Created, 2 Pending (attached as Linked when its account is an active member of the org: on invite accept, SSO link, and SCIM update/delete under D13 locks; an inactive resource attached this way ends the membership at once, owner decision 2027-01-01; also on POST with active false for an existing member and on JIT create, review round 4), 3 Linked; `ExternalId`, `UserName`, `DisplayName`, `GivenName`, `FamilyName`, `WorkEmail`, `Active`, `AppUserId` nullable) plus `dbo.AppUser.ProvisioningSource` (NULL = self-service, 1 = SSO JIT, 2 = SCIM) and `dbo.AppUser.DeprovisionedAtUtc`; one EF migration `AddScimUser`. Sessions end only for deprovisioned (Created) accounts, via `SessionsValidAfterUtc` and the `DeprovisionedAtUtc` sentinel in `GetSessionsValidAfterUtcAsync`; linked and pending accounts lose only membership and SSO link. SCIM writes `AppUser.ExternalId` only as the org-prefixed SSO key on link (cleared again on deactivate and DELETE of a linked account), never `DeletedAtUtc`, never `Email` | owner, 2027-01-01 (D-49, D-52, D-53: option A); architect (plan D12) for the claim rules, not yet confirmed by the owner | T-039-01 (#506) |
| ADR-029 | Organization SCIM secret columns (F-ENT-002 US-039-03): `ScimSecretHash` BINARY(32), `ScimPreviousSecretHash` BINARY(32), `ScimPreviousSecretExpiresAtUtc` DATETIME2, `ScimLastSyncAtUtc` DATETIME2, `ScimLastRejectedAtUtc` DATETIME2, all NULL; SHA-256 hash only, no Key Vault entry (replaces `Wa:ScimSecrets`); one EF migration `AddOrganizationScimSecret`; 24 h grace for the previous secret | owner, 2026-12-31 (hash in DB); columns D4; DECISION-1 = A (last-sync and last-rejected columns), owner 2026-12-31 | T-039-03 (#510) |

---

## TA-18 — Naming & Coding Conventions

- **C#**: namespaces mirror folders (`Wa.Api.Endpoints`, `Wa.Application.UseCases.Transfers`); endpoint files named `*Endpoints.cs` with one `MapGroup` per file; use-case request + handler per file (`FinalizeTransferCommand.cs` contains `record FinalizeTransferCommand : IRequest<TransferDto>` + `FinalizeTransferCommandHandler`); DTOs named `{Area}{Shape}Dto` and live with their use case (or shared `Common` if cross-use-case).
- **Status ints** are constants in `wa.domain/TransferStatus` — never raw ints in logic.
- **Time**: `DateTime` only UTC (suffix `AtUtc` on properties); `DateTimeOffset` in DTO JSON (ISO 8601 `Z`).
- **TS**: strict mode; features own their data fetching; `core/` is import-only (no feature-to-feature imports); file naming kebab-case, components PascalCase.
- **Branch/commit**: `feat/{FR-id}-slug`; Conventional Commits (`feat:`, `fix:`, `chore:`) with feature ID in body.
- **Error codes**: TA-4.1.3 list is closed for MVP; new codes need an ADR line.

---

## TA-19 — Risk Register

| Risk | Likelihood | Impact | Mitigation |
|---|---|---|---|
| Blob egress cost overrun (biggest) | High | High | P2 CDN path (ADR-006); per-plan egress metering; lifecycle enforced |
| Zip function OOM/timeout on huge sets | Med | Med | `MAX_ZIP_SIZE` cap; streaming (TA-6.6); per-file fallback |
| SAS key leak | Low | High | Short TTLs; key rotation in KV; mask `sig=` in logs |
| Function timer duplication | Med | Med | `JobRun` claim (TA-6.1) |
| SQL connection exhaustion at scale | Low | Med | Pooling defaults reviewed at load test; Container App replicas fixed 1 GiB |
| Flag divergence across replicas (no Redis) | Med | Low | 30 s TTL accepted for limits; document (ADR-008) |
| iOS Safari zip download quirks | Med | Low | E2E mobile matrix in staging; per-file fallback always visible |
| Stripe webhook loss | Low | High | Idempotent replay endpoint; `plan.changed` audit; manual re-sync admin action |

---

## TA-20 — Traceability: Feature → Architecture

| Feature (Feature Plan) | Architecture sections | Primary resources |
|---|---|---|
| F-TRF-001 Upload | TA-4.2#1–2, TA-6.8, TA-7.1, TA-8.3 | blob `staging`, SAS `cwr` |
| F-TRF-002 Link | TA-3.2 `Transfer`, TA-4.2#2–3, TA-7.1 | sql |
| F-TRF-003 Recipient page | TA-4.2#4–6, TA-7.2, TA-8 | sql, SAS `r` |
| F-TRF-004 Zip | TA-6.6, TA-4.2#7 | `f-zip`, blob |
| F-TRF-005 Expiry | TA-6.3–6.5, TA-7.4, TA-3.5 | `f-expire`, `f-delete-*`, lifecycle |
| F-TRF-006 Email | TA-5.3, TA-6.7 | `f-email`, Communication Hub |
| F-TRF-007 Limits | TA-3.4, TA-13.2 | `FeatureFlag`, `Plan` |
| F-TRF-008 Accounts | TA-4.2#8–13, TA-9.1 | `AppUser`, `AuthToken` |
| F-TRF-009 My Files | TA-4.2#14–15, TA-3.2 indexes | sql |
| F-TRF-010 Re-send | TA-7.3, ADR-009 | `BlobRef` refcount |
| F-TRF-011 Admin | TA-4.2#20–23, TA-9.2 | `AuditLog` |
| F-TRF-012 Telemetry | TA-10 | App Insights |
| F-TRF-013 Errors | TA-4.1.3, TA-10.5 | — |
| F-TRF-014 i18n | TA-8.5, TA-6.7 (email i18n) | — |
| F-TRF-015 Dark mode | TA-8.2 `core/theme` | — |
| F-TRF-016 A11y | TA-8.2, TA-10.4 (audit) | — |
| F-TRF-017 Mobile | TA-8.4, TA-14.1 (E2E matrix) | — |
| F-BIL-001…003 | TA-7.5, TA-4.2#18–19, TA-3.2 `Subscription` | Stripe, KV |
| F-PRF-001…004 | TA-4.2, TA-3.4 flags | — |
| F-COL-001…005 | TA-3.2 (+ `Collection` (US-025-01) and `CollectionEntry` (US-026-01) tables), TA-3.5 (`collections` container), TA-7 | sql, blob |
| F-SGN-001…004 | TA-3.2 (+ `Document`, `Signature`, `AuditEntry`), TA-5.3 | sql |
| F-ALB-001…004 | TA-3.2 (+ `Album`, `AlbumItem`), TA-8 | sql, blob |
| F-ENT-001…006 | TA-9.1 (`ExternalId`), TA-11.4 (per-org VNet/residency), ADR-007 addendum | Entra ID |

**Change log**

- **v0.2 (2026-08-23):** Clean (onion) projects (`wa.domain/wa.application/wa.infrastructure/wa.api/wa.workers`), CQRS via MediatR 12.5, .NET 10, VS 2026 as dev environment, ADR-015/016, TA-2.3–TA-2.5, TA-4.2a.
- **v0.1:** initial architecture.
