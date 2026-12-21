# AGENT.md — AI Developer Operating Manual

**Last updated:** 2026-08-31
**Read this file first, every session.** It contains everything a fresh AI session needs: what to read, how to run, what may be decided alone, and how to escalate.

---

## 1. Session bootstrap (in this order)

1. **This file** — operating rules.
2. `Open-Decisions-and-Constants.md` — the values you may/may not invent (Part 2 = frozen constants).
3. `Milestone-Backlog.md` — find `CURRENT` task; do only that one.
4. The spec files for that task: `02-feature-plan.md` (FR/AC IDs), `03-technical-architecture.md` (TA IDs), `features/<Phase>/<feature-id>/` (per-feature detail + user story files).
5. `UI-Reference.md` for any UI work; `QA-SCRIPTS.md` when the task's exit check is a manual browser pass; `Preflight-Checklist.md` if a human-side dependency looks blocking.

## 2. Stack (pinned)

| Item | Value |
|---|---|
| .NET | **10** (SDK via `global.json`, rollForward latestMajor) |
| Pattern | **Clean (onion)**: `wa.domain → wa.application → wa.infrastructure → wa.api / wa.workers` |
| CQRS | **MediatR 12.5** (frozen version), FluentValidation behaviors |
| EF Core | 10.x — confined to `wa.infrastructure/Persistence` (TA-2.3) |
| Azure | SQL, Blob, Service Bus, Functions (Flex), Front Door, Communication Hub, App Insights, Key Vault |
| Frontend | React 18 + TS (strict) + Vite 5 + Tailwind 3 + TanStack Query 5 + Zustand 5 + i18next + `@azure/storage-blob` |
| IDE | **Visual Studio 2026** (primary). .NET SDK 10, Node 20 LTS, Docker Desktop (WSL2), Git |

See `Getting-Started-VS2026.md` for the full machine setup.

## 3. Golden rules (mirrors TA-0.2)

1. No new NuGet/npm package without an ADR line (TA-17).
2. No literal limit values — always from the Limits Registry (TA-3.4).
3. Background events use the TA-5.2 envelope + TA-5.3 event types only.
4. Every schema change is an EF Core migration in `wa.infrastructure/Persistence`.
5. Errors always use the Problem+JSON shape (TA-4.1.3); code list is closed.
6. Telemetry only from TA-10.2 names.
7. Dependency rule: domain → application → infrastructure → (api, workers). EF/Azure never in domain.
8. One MediatR `IRequest`/handler per use case; no `DbContext` in domain/use cases.
9. Domain events via `IEventPublisher` — MediatR-free.
10. **C# code style (CHORE-code-style, 2026-11-25):** exactly **one top-level type per file** (class/record/interface/struct/enum), file named after the type; nested types may stay nested. **Interfaces** live in `wa.application/Ports/` (ports) or an `Interfaces/` subfolder of their area (e.g. `UseCases/Transfers/Interfaces/`); namespaces do NOT follow the folder (IDE0130 silenced in `src/.editorconfig`). Every public/internal type and member in `src/` carries meaningful XML docs — `<summary>` (states intent, not the name), `<param>`, `<returns>`, `<typeparam>`/`<exception>` where relevant; `<inheritdoc />` on implementations. `src/Directory.Build.props` makes CS1570/1572/1573/1574/1587/1591 **build errors** — a missing doc fails the build. Tests are exempt from the doc rule, not from one-type-per-file.
11. **C# quality gates (CHORE-code-style-2, 2026-11-25):** `TreatWarningsAsErrors` in `src/` and `tests/` (NuGet audit NU1901–1904 stay warnings) — any compiler/analyzer/style warning breaks the build. `AnalysisLevel` pinned to `10.0-recommended` (src only); rules switched off are listed with a reason in `src/.editorconfig`. `EnforceCodeStyleInBuild`: formatting/naming rules in the root `.editorconfig`, all analyzer config in `src/.editorconfig` (Docker builds copy only `src/`). Clock: inject `TimeProvider` (`GetUtcNow()` / `.UtcDateTime`) — never `DateTime.UtcNow`; tests use `ManualTimeProvider`. Logging: `[LoggerMessage]` as `private static partial void LogX(ILogger logger, …)` with a named `Message =` (the PII guard requires that shape; `WaTelemetryReporter` excepted). DI-only classes use primary constructors that keep `private readonly _x = x;` fields. API endpoints live in `src/wa.api/Endpoints/*Endpoints.cs`, DI in `src/wa.api/ApiServices.cs`; `Program.cs` is host wiring + middleware order + `Map*Endpoints` calls.

## 4. Test gate (Definition of Done, per task)

Run **all** of these before marking a task done.

**Integration tests (owner rule, 2026-12-14):** never run the full `tests/wa.api.integration` suite for a task, a review round or a feature end. It runs once a day at night, on `develop`, on the owner's machine (Windows scheduled task, `scripts/nightly-integration.ps1`; no AI involved). Per task, run only the integration classes that cover the change, once on the final code; skip them when the change does not touch the API, infrastructure or those tests. Before starting a task, read the last nightly result (`ProtoDrop-nightly/last-result.json`, next to the main checkout). If it is not `passed`, or older than a day, report that to the owner first.

**Short form:** `python scripts/gate.py` runs the steps below that the diff needs and prints one line per step (`--integration <Class> ...` adds integration classes, `--all` runs everything, `--list` only shows the steps). The k6 check is CI only.

```powershell
dotnet test tests/wa.domain.unit
dotnet test tests/wa.application.unit
dotnet test tests/wa.workers.unit       # Azure Functions (f-zip, f-email) unit tests — added to the gate 2026-11-17 (Phase 0 gap sweep)
dotnet test tests/wa.api.integration --filter "FullyQualifiedName~<Class>"   # Only the classes that cover the change (Docker must be running). Full suite: nightly on develop, and in CI on PRs into main.
dotnet format src/wa.slnx --verify-no-changes   # CHORE-code-style-2: must leave the tree unchanged (CI job lint-dotnet)
cd src/wa.web
npm run lint && npm run test:run && npm run build   # T-017-03: `npm run lint` = eslint + scripts/check-tap-targets.mjs (44 px / 16 px floor at ≤640 px on P0 surfaces); `npm run test` is watch mode
node ../../scripts/check-bundle-budget.mjs && node ../../scripts/check-bundle-budget.mjs selftest   # T-070-03-02 (AC-070-3.2): TA-8.4 — dist index.html + landing JS < 300,000 bytes gz; one self-hosted webfont, font-display swap; run after npm run build; selftest proves each failure mode; CI web job runs the same script from repo root.
node ../../scripts/check-theme-tokens.mjs   # T-015-03 (FR-015-2): token-diff parity — all 16 tokens in :root/dark/light, dark ≠ light per token; CI job theme-check runs the same script from repo root.
node ../../scripts/check-contrast.mjs && node ../../scripts/check-contrast.mjs selftest   # T-016-06 (FR-016-4): WCAG contrast from tokens.css, both themes; gated core + status + button-text pairs ≥ 4.5:1; selftest proves a bad value fails (T-061-01-02); CI job contrast-check runs the same script from repo root.
node ../../scripts/check-telemetry-pii.mjs && node ../../scripts/check-telemetry-pii.mjs selftest   # T-012-05 (EC-012-3): no raw email / unhashed PII / unknown property reaches a telemetry call (server reporter on any receiver + client trackClientEvent); R7 (T-012-06/07) also covers ILogger `.Log<Level>(` calls, incl. `.Path/.PathBase/.QueryString/.Message` member args, and (CHORE-code-style-2) `[LoggerMessage]` templates, parameter names and call sites; R8 (T-069) checks domain-event `Payload = new { … }` members: raw addresses only under the 5 TA-5.3 keys, file name/IP/user agent must be hashed. CI job pii-check runs both from repo root.
cd ../..
az bicep build --file infra/bicep/main.bicep --stdout > /dev/null   # CHORE-infra-cd: IaC compiles (needs az CLI; CI job iac also builds every infra/bicep/main/*.bicepparam). Skip locally when az is not installed — CI is the gate.
for f in tests/load/*.js; do k6 inspect "$f" > /dev/null; done   # T-029: every tests/load/*.js parses (CI job k6-inspect). Skip locally when k6 is not installed.
```

Plus, per task: the task's own **exit check** in `Milestone-Backlog.md`.

## 5. Local run

### 5.1 `docker-compose.local.yml` (repo root)

```yaml
services:
  sql:
    image: mcr.microsoft.com/mssql/server:2022-latest
    environment:
      ACCEPT_EULA: "Y"
      MSSQL_SA_PASSWORD: "YourStrong!Passw0rd"
      MSSQL_PID: "Developer"
    ports: ["1433:1433"]
  azurite:
    image: mcr.microsoft.com/azure-storage:latest
    command: ["azurite-blob", "--blobHost", "0.0.0.0"]
    ports: ["10000:10000"]
  mailpit:                       # CHORE-local-email: SMTP catcher; inbox at http://localhost:8025
    image: axllent/mailpit:latest
    ports: ["1025:1025", "8025:8025"]
```

```powershell
docker compose -f docker-compose.local.yml up -d
```

### 5.2 Local env vars (in `wa.api/Properties/launchSettings.json`, profile `Local`)

| Variable | Local value |
|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Local` |
| `ConnectionStrings__WaDb` | `Server=localhost,1433;User Id=sa;Password=YourStrong!Passw0rd;Database=wa;TrustServerCertificate=True` |
| `Wa:Blob:AccountUrl` | `http://127.0.0.1:10000/devstoreaccount1` |
| `Wa:Blob:AccountKey` | `Eby8vdM02xNOcqTqK…> (Azurite dev key) |
| `Wa:ServiceBus:ConnectionString` | *(optional locally; unset → in-memory publisher fake, or the HTTP email hand-off to the workers when `Wa:EmailFunction:BaseUrl` is set — CHORE-local-email)* |
| `Wa:CommunicationHub:Connection` | *(optional locally when `Wa:Email:Sender` is `log` or `smtp`; required otherwise — the workers throw on first email if it is missing, T-006-06)* |
| `Wa:Email:Sender` | `smtp` → plain SMTP to Mailpit via `Wa:Email:Smtp:Host` / `Wa:Email:Smtp:Port` (compose default: `mailpit` / `1025`); `log` → the workers print mails to their console; both are refused outside Local/Development (CHORE-local-email) |
| `Wa:EmailFunction:BaseUrl` | *(optional, Local/Development only)* when set and no Service Bus string is set, the API POSTs every event to the workers' `f-email-handoff` trigger (compose: `http://host.docker.internal:8081`); refused outside Local/Development |
| `Wa:Email:HandOffSignKey` | any 32+ chars — signs the hand-off body (HMAC, header `x-email-sign`); same value on API and workers |
| `Wa:Jwt:Secret` | 64 hex chars (any fixed dev value) |
| `Wa:Url:Public` | `http://localhost:5173` |
| `Wa:Url:Api` | `http://localhost:8080` |
| `Wa:Cors:AllowedOrigins` | `http://localhost:5173` |
| `Wa:AdminEmails` | `dev@example.com` — local admin login password `ProtoDropDev!2026` (local DB only; re-create after a DB reset via `POST /api/v1/auth/signup`). **Since 2026-11-26 the admin role also needs a confirmed email**: after signup, redeem a magic link for `dev@example.com` (open it in the Mailpit inbox http://localhost:8025; with `Wa:Email:Sender=log` the workers print it to their console instead), or locally run `UPDATE AppUser SET EmailConfirmed = 1 WHERE Email = 'dev@example.com'`. Redeeming a link on an unconfirmed account clears its password, so set the password by signing up again before redeeming, or use magic-link sign-in from then on |
| `Wa:Zip:SignKey` | any 32+ chars |

### 5.3 Run

```powershell
# API (VS 2026: set wa.api as start project, F5) → http://localhost:8080/health
# Web (terminal from VS)
cd src/wa.web
npm ci && npm run dev    # http://localhost:5173
```

Migrations:
```powershell
dotnet tool restore
dotnet ef migrations add <Name> --project src/wa.infrastructure --startup-project src/wa.api
dotnet ef database update --project src/wa.infrastructure --startup-project src/wa.api
```

## 6. Where specs live (cite IDs, don't paraphrase)

| Spec | File |
|---|---|
| Product intent | `01-product-analysis.md` |
| Features (FR/AC/EC), limits, entities, events | `02-feature-plan.md` |
| Per-feature detail + **user story files** | `features/<Phase>/<feature-id>/` (index: `features/README.md`) |
| Architecture (TA-*) | `03-technical-architecture.md` |
| Production/SLOs | `04-production-plan.md` |
| Manual QA scripts ("manual pass" exit checks) | `QA-SCRIPTS.md` |
| Design | `UI-Reference.md` |

## 7. Autonomy boundary

**You may decide alone (no escalation):**
- File/folder layout details inside a project
- Internal helper names, private methods, local variables
- Test implementation details (frameworks already pinned)
- CSS specifics that don't violate `UI-Reference.md` tokens
- Which index hint to add, as long as TA-3.2/3.3 stay consistent
- Log message wording (PII rules from TA-9.4 apply)

**You MUST escalate (decision request, §8) before:**
- Any new NuGet/npm package
- Any schema change beyond what the current task's spec says (new table/column = new migration + ADR note)
- Any change to limit values (even "temporary")
- Anything PII- or security-shaped (SAS TTLs, cookie flags, token lifetimes)
- Any new Azure resource or environment variable
- Any cost line > ~$50/month
- Changing a `TBD-you` decision that isn't yet `confirmed` in `Open-Decisions-and-Constants.md`

## 8. Escalation format

Post a decision request with exactly:

```
DECISION: {one-line question}
CONTEXT: {why it matters, 1–3 lines}
OPTIONS:
  A) {option} — {tradeoff}
  B) {option} — {tradeoff}
RECOMMEND: {A or B, one line of justification}
BLOCKS: {task ID, or "none"}
```

Log every decided item in `Open-Decisions-and-Constants.md` Part 3 (append-only).

## 9. Dev loop

1. Pick `CURRENT` from `Milestone-Backlog.md`.
2. Read its spec links (feature file + user story files + TA sections).
3. Implement smallest slice → tests encoding each AC → run the test gate (§4).
4. Mark task `done` with the date; move `CURRENT` down.
5. One task at a time. Never skip. Blocked-only-by-decisions: if blocked, open a decision request and stop.

## 10. Current task pointer

`CURRENT` = first non-`done` task in `Milestone-Backlog.md`.
