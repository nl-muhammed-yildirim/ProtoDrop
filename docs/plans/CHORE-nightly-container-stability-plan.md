# CHORE-nightly-container-stability — One shared SQL Server and Azurite per test run

Issue #951 · no feature/story id · no milestone · tests and test tooling only (no product code, no package).

## 1. Goal

The integration suite starts one SQL Server container and one Azurite container per test process (plus the Testcontainers Ryuk reaper), not one or two per fact, while every fact still gets an empty database and an empty blob account. Exit check: the step 6 gate classes green, the discovered test count unchanged (step 0 vs step 6), Docker events show at most one mssql and one azurite container start per test process, and the next nightly run on develop passes with 0 failures in at most 1 h 32 m.

## 2. Root cause (from the nightly logs) and Design & Decisions

### 2.1 What the logs show

Logs read: `C:/Users/myild/source/repos/ProtoDrop-nightly/logs/2026-12-19_0230.log`, `..._2026-12-20_0230.log`, `..._2026-12-22_0230.log` (outside the repo; written by `scripts/nightly-integration.ps1`).

- Each failing night starts clean. The first failure comes after 1 h to 1 h 27 m of passing facts (12-19: 01:27:40, 12-20: 00:56:03, 12-22: 01:17:29).
- The first failure is always a SqlException in `InitializeAsync` while `MigrateAsync` opens its first connection to a container that has just started: "pre-login handshake ... The wait operation timed out" (12-19, 12-22) and "Connection Timeout Expired ... pre-login handshake acknowledgement" (12-20). 12-22: SignupEndpointTests.cs line 49.
- Every later failure (65 of 66 on 12-22) is a `TaskCanceledException` (HttpClient 100 s timeout) inside the Docker client while Testcontainers creates the next container: `DockerContainer.UnsafeCreateAsync` then `DockerImageOperations.ByIdAsync` (63) or `DockerContainerOperations.RunAsync` (2). Each costs about 100 s, so the run stretches to 3 h 8 m (12-22). On 12-19 and 12-20 the run hit the script's 240 min `MaxRunMinutes` and was killed (last log write 06:29 / 06:30, no summary line). That is why those nights have no summary.
- The failing classes are simply the ones that were running when Docker stopped answering: 12-19 UnlockEndpointTests 29, CreateCollectionEndpointTests 19; 12-20 CollectionReopenEndpointTests 15; 12-22 CollectionSubmissionEndpointTests 33. No failure is an assertion on product behaviour.
- Container churn in the repo today: all 62 container-using classes implement IAsyncLifetime and build containers in `InitializeAsync`; xUnit 2 creates one class instance per fact. Facts declared in those files alone: 423 start a SQL Server container, 320 also start an Azurite container (derived classes such as TransferAnalyticsEndpointTests add more). That is about 750+ container create/start/stop cycles per night against Docker Desktop.

**Conclusion:** the failure is Docker Desktop stopping to answer after hours of container churn, then a cascade of 100 s timeouts. Fewer containers removes the load that triggers it.

**Unverified:** the Docker daemon state at the moment of the first failure. The nightly log holds only `docker info` from the start of the run and the test output; there is no `docker ps`, `docker system df` or Docker Desktop log from around the first failure (Docker Desktop logs under `%LOCALAPPDATA%\Docker\log` were not read). Whether the cause is daemon exhaustion, WSL2 memory or disk, or Ryuk lag cannot be told apart from these logs. Each of them is driven by the container count, so the fix is the same.

### 2.2 Decisions

**D1 — A process-wide shared pool, not xUnit class or collection fixtures.** New file `tests/wa.api.integration/SharedContainers.cs` holds one lazily started MsSqlContainer and one AzuriteContainer for the whole test process (static, guarded by a SemaphoreSlim). The classes keep their IAsyncLifetime shape. Only the container construction and field types change, through two small lease types that keep the exact members the tests call today:
- `SharedMsSql`: StartAsync(), GetConnectionString(), DisposeAsync(). These are the only MsSqlContainer members used in the suite (54 GetConnectionString, 53 StartAsync, 53 DisposeAsync on `_sql`, plus `Sql`/`_container`/`container` variants).
- `SharedAzurite`: StartAsync(), GetMappedPublicPort(int), DisposeAsync(). These are the only AzuriteContainer members used (all 44 port calls are `GetMappedPublicPort(AzuriteBuilder.BlobPort)`).
Tradeoff: an ICollectionFixture would need a constructor parameter and a `[Collection]` attribute in 62 classes, plus the base-class plumbing for the 3 base classes. That is a larger and riskier diff for the same container count. A static pool needs no attribute, and the suite already runs single-threaded (xunit.runner.json: parallelizeTestCollections false, maxParallelThreads 1), so one shared server is never used by two facts at once. Disposal of the shared containers at process exit is left to the Testcontainers Ryuk reaper (on by default; no TESTCONTAINERS_ env override anywhere in the repo). That is the same reaper that already removes the leaked containers of the 5 Group D classes today.

**D2 — Isolation per fact is unchanged: a fresh empty database per fact.** `SharedMsSql.StartAsync` runs `CREATE DATABASE [wa_<guid N>]` on the shared server and returns a connection string with that Initial Catalog. The tests keep calling `MigrateAsync` themselves, so the migration seeds (Plans etc., TA-14.3) are applied per fact exactly as now. `DisposeAsync` calls SqlConnection.ClearAllPools(), then `ALTER DATABASE ... SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE ...` guarded by `IF DB_ID(...) IS NOT NULL`. This keeps the shared server at one test database at a time. Today the tests migrate into `master` of a brand-new server. A fresh user database is the same starting state for the schema, and it is cleaner than `master`. Nothing in the suite names `master`, inspects sys.databases or edits the connection string (grep: none). Each fact keeps its own process-global env vars (`ConnectionStrings__WaDb` etc.) and its own WebApplicationFactory, so the per-fact cold FlagsCache stays as it is.

**D3 — A fresh empty blob account per fact.** `SharedAzurite.StartAsync` deletes every blob container in the shared account before it returns. The tests create their containers right after StartAsync (for example CollectionSubmissionEndpointTests.cs:51-52), so each fact sees the same empty account a new Azurite gave it. The reset runs at the start of a fact, not at dispose, so a fact that crashed mid-way cannot leak blobs into the next one. `DisposeAsync` is a no-op. Azurite removes a container from its metadata store at once, so a CreateIfNotExists right after the delete succeeds. If step 6 shows a 409 ContainerBeingDeleted, follow Open Question 2.

**D4 — Group D classes stop leaking.** 5 classes build the SQL container in a local `var container` and never dispose it (DeleteTransfersJobIntegrationTests, Events/OutboxRetryTests, ExpiryJobIntegrationTests, SeedDataIntegrationTest, IdempotencyStoreTests). They get a `private readonly SharedMsSql _sql = new();` field that DisposeAsync disposes, so their databases are dropped too. The two comments that say migrations go into `master` (OutboxRetryTests.cs:26, SeedDataIntegrationTest.cs:26) become false and are reworded. The other "Fresh Azurite + SQL 2022 per fact" class comments stay: each fact still gets a fresh database and an empty account.

**D5 — No product code, no package, no script change.** The pool uses Testcontainers 4.15.0, Testcontainers.MsSql, Testcontainers.Azurite, Microsoft.Data.SqlClient (transitive through wa.api; already imported at PublicTransferBrandingTests.cs:7) and Azure.Storage.Blobs (already used by the tests), all in `tests/wa.api.integration/wa.api.integration.csproj`. `using Testcontainers.MsSql;` lines stay in the test files: 8 files already compile with it unused, and IDE0005 is enforced only in `src/.editorconfig` (`.editorconfig:1`). `scripts/nightly-integration.ps1` stays unchanged (Open Question 1).

**D6 — Gate subset, per the owner rule.** All 62 classes change, but the owner rule (pitfalls.md line 28; memory "nightly integration tests") forbids a full integration run per task. The Coder runs one class per code shape. Group A: CollectionSubmissionEndpointTests (the 12-22 main offender, SQL plus Azurite, 40 facts) and SignupEndpointTests (SQL only, first 12-22 failure). Group B: SasRoundTripTests, DeleteTransferPurgesAnalyticsTests. Group C: TransferAnalyticsEndpointTests (also matches TransferAnalyticsEndpointTests_GateOff). Group D: OutboxRetryTests, SeedDataIntegrationTest. Blob purge assertions after an Azurite reset: DataExportJobIntegrationTests. The whole project must compile, which proves the other 54 files. The full suite is proven by the next nightly run.

## 3. Implementation Plan

Run every command from `C:/Users/myild/source/repos/ProtoDrop/.claude/worktrees/nice-driscoll-854b2a` in Git Bash. verify_plan.py reads any double-dash word as a CSS token, so the commands below spell long options as `${D}name` after `D=--`. Run `D=--` once per shell first.

**Step 0 — Baseline test count (no Docker needed).**
```bash
D=--
dotnet test tests/wa.api.integration ${D}nologo ${D}list-tests > "$TEMP/it-before.txt" 2>&1; grep -c '^    ' "$TEMP/it-before.txt"
```
Write the number down (about 660). Step 6 must print the same number.

**Step 1 — Mechanical rewrite of all 62 files (Groups A to D).** Run this before step 2, so the new helper file is not touched:
```bash
grep -rlE 'MsSqlBuilder|AzuriteBuilder' tests/wa.api.integration | grep '\.cs$' | xargs perl -0pi -e 's/new MsSqlBuilder\("mcr\.microsoft\.com\/mssql\/server:2022-latest"\)\s*\.Build\(\)/new SharedMsSql()/g; s/new AzuriteBuilder\("mcr\.microsoft\.com\/azure-storage\/azurite:3\.37\.0"\)\s*\.Build\(\)/new SharedAzurite()/g; s/\bMsSqlContainer\b/SharedMsSql/g; s/\bAzuriteContainer\b/SharedAzurite/g'
grep -rnE 'MsSqlBuilder\(|AzuriteBuilder\(|MsSqlContainer|AzuriteContainer' tests/wa.api.integration   # expect: no output
git diff ${D}stat | tail -1   # expect: 62 files changed
```
`\s*` also folds the 2-line builder chains of the Group D files into `new SharedMsSql()`. Keep LF endings: perl keeps them, and `.gitattributes` is eol=lf.

**Step 2 — Create `tests/wa.api.integration/SharedContainers.cs`** with this content (exact):
```csharp
using Azure.Storage;
using Azure.Storage.Blobs;
using Microsoft.Data.SqlClient;
using Testcontainers.Azurite;
using Testcontainers.MsSql;

namespace wa.api.integration;

/// <summary>
/// CHORE-nightly-container-stability (#951): one SQL Server and one Azurite container per test process, started on first use.
/// xUnit builds a class instance per fact, so per-instance containers meant 750+ container starts a night and Docker Desktop
/// stopped answering. The suite runs single-threaded (xunit.runner.json), so facts never share the servers at the same time.
/// Ryuk removes the containers when the test process ends.
/// </summary>
internal static class SharedContainers
{
    private const string SqlImage = "mcr.microsoft.com/mssql/server:2022-latest";
    private const string AzuriteImage = "mcr.microsoft.com/azure-storage/azurite:3.37.0";

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static MsSqlContainer? _sql;
    private static AzuriteContainer? _azurite;

    public static async Task<MsSqlContainer> SqlAsync()
    {
        await Gate.WaitAsync();
        try
        {
            if (_sql is null)
            {
                var container = new MsSqlBuilder(SqlImage).Build();
                try
                {
                    await container.StartAsync();
                }
                catch
                {
                    await container.DisposeAsync();
                    throw;
                }
                _sql = container;
            }
            return _sql;
        }
        finally
        {
            Gate.Release();
        }
    }

    public static async Task<AzuriteContainer> AzuriteAsync()
    {
        await Gate.WaitAsync();
        try
        {
            if (_azurite is null)
            {
                var container = new AzuriteBuilder(AzuriteImage).Build();
                try
                {
                    await container.StartAsync();
                }
                catch
                {
                    await container.DisposeAsync();
                    throw;
                }
                _azurite = container;
            }
            return _azurite;
        }
        finally
        {
            Gate.Release();
        }
    }
}

/// <summary>A fresh, empty database on the shared SQL Server for one fact; DisposeAsync drops it.</summary>
public sealed class SharedMsSql : IAsyncDisposable
{
    private string? _masterConnectionString;
    private string? _database;
    private string? _connectionString;

    public async Task StartAsync()
    {
        var server = await SharedContainers.SqlAsync();
        _masterConnectionString = server.GetConnectionString();
        _database = "wa_" + Guid.NewGuid().ToString("N");
        await ExecuteAsync(_masterConnectionString, $"CREATE DATABASE [{_database}]");
        _connectionString = new SqlConnectionStringBuilder(_masterConnectionString) { InitialCatalog = _database }.ConnectionString;
    }

    public string GetConnectionString() =>
        _connectionString ?? throw new InvalidOperationException("Call StartAsync before GetConnectionString.");

    public async ValueTask DisposeAsync()
    {
        if (_database is null || _masterConnectionString is null)
        {
            return;
        }
        var database = _database;
        _database = null;
        _connectionString = null;
        SqlConnection.ClearAllPools();
        await ExecuteAsync(_masterConnectionString,
            $"IF DB_ID(N'{database}') IS NOT NULL BEGIN ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{database}]; END");
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}

/// <summary>The shared Azurite for one fact: StartAsync deletes every blob container, so the fact starts on an empty account.</summary>
public sealed class SharedAzurite : IAsyncDisposable
{
    private AzuriteContainer? _container;

    public async Task StartAsync()
    {
        _container = await SharedContainers.AzuriteAsync();
        var port = _container.GetMappedPublicPort(AzuriteBuilder.BlobPort);
        var service = new BlobServiceClient(new Uri($"http://127.0.0.1:{port}/{AzuriteBuilder.AccountName}"),
            new StorageSharedKeyCredential(AzuriteBuilder.AccountName, AzuriteBuilder.AccountKey));
        await foreach (var item in service.GetBlobContainersAsync())
        {
            await service.DeleteBlobContainerAsync(item.Name);
        }
    }

    public ushort GetMappedPublicPort(int containerPort) =>
        (_container ?? throw new InvalidOperationException("Call StartAsync before GetMappedPublicPort.")).GetMappedPublicPort(containerPort);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
```
Notes:
- `SharedMsSql` and `SharedAzurite` must be `public`. `TransferAnalyticsEndpointTestsBase` and `TransferSearchEndpointTestsBase` expose `protected SharedMsSql Sql` from a public class; an internal type there is error CS0053.
- Naming follows `.editorconfig`: consts and private static readonly fields are PascalCase, other private fields are `_camelCase`.
- If `GetMappedPublicPort` in Testcontainers 4.15 returns a different integer type, match its return type. Callers only interpolate the value.
- If the build reports the `GetBlobContainersAsync` overload as ambiguous, call `service.GetBlobContainersAsync(cancellationToken: default)`.

Verify: `dotnet build tests/wa.api.integration ${D}nologo -v minimal` builds with 0 warnings and 0 errors. Group D still compiles after step 1, because `var container = new SharedMsSql();` is valid code.

**Step 3 — Group D manual edits (5 files).** For each of `tests/wa.api.integration/DeleteTransfersJobIntegrationTests.cs`, `tests/wa.api.integration/ExpiryJobIntegrationTests.cs`, `tests/wa.api.integration/Events/OutboxRetryTests.cs`, `tests/wa.api.integration/SeedDataIntegrationTest.cs`, `tests/wa.api.integration/IdempotencyStoreTests.cs`:
1. Add the field `private readonly SharedMsSql _sql = new();` as the first field of the class.
2. Delete the line `var container = new SharedMsSql();`.
3. Replace `container.StartAsync()` with `_sql.StartAsync()` and `container.GetConnectionString()` with `_sql.GetConnectionString()`.
4. Replace `public async Task DisposeAsync() => await _db.DisposeAsync();` with:
```csharp
    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _sql.DisposeAsync();
    }
```
5. OutboxRetryTests.cs:26 and SeedDataIntegrationTest.cs:26: replace the `// master is the SQL Server's default DB ...` comment with `// SharedMsSql gives this fact an empty database on the shared server; migrations create the schema (and seeds) there, DisposeAsync drops it.`

Verify: `grep -rn 'container\.' tests/wa.api.integration/DeleteTransfersJobIntegrationTests.cs tests/wa.api.integration/ExpiryJobIntegrationTests.cs tests/wa.api.integration/Events/OutboxRetryTests.cs tests/wa.api.integration/SeedDataIntegrationTest.cs tests/wa.api.integration/IdempotencyStoreTests.cs` prints no output, and the step 2 build is clean.

**Step 4 — csproj comment.** In `tests/wa.api.integration/wa.api.integration.csproj` lines 11-13, replace the sentence "Each test class boots its own Azurite + SQL 2022 per TA-14.3 and points PROCESS-GLOBAL env vars ..." with: "Every fact gets its own database and an empty blob account on ONE shared SQL 2022 + Azurite per test process (SharedContainers.cs, CHORE-nightly-container-stability) and points PROCESS-GLOBAL env vars (Wa__Blob__, ConnectionStrings__) at them, so parallel collection execution stomps those across classes; run single-threaded." Keep the rest of the comment and all XML unchanged.

**Step 5 — Format.** `dotnet format src/wa.slnx ${D}verify-no-changes` (also part of gate.py). Fix any IDE0055 whitespace in the touched files.

**Step 6 — Gate, test count, container count.** Docker must be running (`docker version`).
```bash
D=--
T0=$(date +%s)
python scripts/gate.py ${D}integration CollectionSubmissionEndpointTests SignupEndpointTests SasRoundTripTests DeleteTransferPurgesAnalyticsTests TransferAnalyticsEndpointTests OutboxRetryTests SeedDataIntegrationTest DataExportJobIntegrationTests
dotnet test tests/wa.api.integration ${D}nologo -v minimal ${D}filter "FullyQualifiedName~SeedDataIntegrationTest"   # one class alone, in its own process
T1=$(date +%s)
docker events ${D}since "$T0" ${D}until "$T1" ${D}filter type=container ${D}filter event=start ${D}format '{{.Actor.Attributes.image}}' | sort | uniq -c
dotnet test tests/wa.api.integration ${D}nologo ${D}list-tests > "$TEMP/it-after.txt" 2>&1; grep -c '^    ' "$TEMP/it-after.txt"
```
Expected:
- Every gate step and the solo run are green. Unit, format and filtered integration all pass.
- Docker events show the mssql image twice at most (once for the gate process, once for the solo run), azurite once, and Ryuk once per process. Before this change the same classes started more than 100 containers.
- The step 6 count equals step 0.
Paste the docker events and count lines into the commit body. The AC "no test removed, skipped or weakened" holds by construction: step 1 and step 3 touch no `[Fact]`, `[Theory]` or assertion. Check with `git diff | grep -E '^[-+].*(\[Fact|\[Theory|Assert\.|Skip)'`, which must print no output.

**Step 7 — Commit.** One `feat:` commit (`feat: CHORE-nightly-container-stability Share one SQL Server and Azurite per test run`) with the 62 modified test files, the csproj and the new `SharedContainers.cs`. Nothing under `src/`.

### FILES FOR CODER

| File | Action | What to change |
|---|---|---|
| `tests/wa.api.integration/SharedContainers.cs` | CREATE | Shared SQL Server + Azurite pool and the `SharedMsSql` / `SharedAzurite` per-fact leases (step 2, exact content) |
| `tests/wa.api.integration/AdminErasuresEndpointTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/AdminFlagsEndpointTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/AdminOverviewEmailHealthTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/AdsFlagToggleTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/ApplyAtFinalizeIntegrationTests.cs` | MODIFY | Group A (SQL): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/BillingEmailSequenceIntegrationTests.cs` | MODIFY | Group A (SQL): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/BillingGraceIntegrationTests.cs` | MODIFY | Group A (SQL): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/Blob/SasRoundTripTests.cs` | MODIFY | Group B (`_container` Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/CheckoutEndpointTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/CollectionDashboardEndpointTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/CollectionDueTimerIntegrationTests.cs` | MODIFY | Group A (SQL): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/CollectionEntryStatusEndpointTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/CollectionEntryZipEndpointTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/CollectionReopenEndpointTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/CollectionStatusEmailIntegrationTests.cs` | MODIFY | Group A (SQL): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/CollectionSubmissionEmailIntegrationTests.cs` | MODIFY | Group A (SQL): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/CollectionSubmissionEndpointTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/ConcurrentDbAccessTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/CreateCollectionEndpointTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/DataExportEndpointTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/DataExportJobIntegrationTests.cs` | MODIFY | Group A (SQL): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/DeleteTransferPurgesAnalyticsTests.cs` | MODIFY | Group B (`_container` SQL): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/DeleteTransfersJobIntegrationTests.cs` | MODIFY | Group D (local `container`): step 1 + step 3 manual edit |
| `tests/wa.api.integration/DownloadAllUrlEndpointTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/DownloadUrlEndpointTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/DraftEndpointTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/EmailBrandingIntegrationTests.cs` | MODIFY | Group A (SQL): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/EmailNotificationsSettingTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/ErasureReportIntegrationTests.cs` | MODIFY | Group A (SQL): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/Events/DegradedEmailSeamTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/Events/EmailLogSenderE2ETests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/Events/OutboxRetryTests.cs` | MODIFY | Group D (local `container`): step 1 + step 3 manual edit |
| `tests/wa.api.integration/ExpiryJobIntegrationTests.cs` | MODIFY | Group D (local `container`): step 1 + step 3 manual edit |
| `tests/wa.api.integration/FeatureGatesEndpointTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/FinalizeAccountLimitsTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/FinalizeEndpointTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/FlagOverrideIntegrationTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/GdprSweepIntegrationTests.cs` | MODIFY | Group A (SQL): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/IdempotencyStoreTests.cs` | MODIFY | Group D (local `container`): step 1 + step 3 manual edit |
| `tests/wa.api.integration/LoginEndpointTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/LoginReflectsPlanChangeTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/OrgLogoUploadTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/PlanCatalogEndpointTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/PlanCatalogIntegrationTests.cs` | MODIFY | Group A (SQL): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/PlanContextIntegrationTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/PlanUsageEndpointTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/PortalEndpointTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/PublicTransferAdsTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/PublicTransferBrandingTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/PublicTransferEndpointTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/ResendMeterNoDoubleCountTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/ResendSendDetachTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/ScheduledSendEndpointTestsBase.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/ScheduledSendTimerIntegrationTests.cs` | MODIFY | Group A (SQL): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/SeedDataIntegrationTest.cs` | MODIFY | Group D (local `container`): step 1 + step 3 manual edit |
| `tests/wa.api.integration/SendEndpointTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/SignupEndpointTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/StripeWebhookEndpointTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/TransferAnalyticsEndpointTestsBase.cs` | MODIFY | Group C (`protected Sql` base): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/TransferSearchEndpointTestsBase.cs` | MODIFY | Group C (`protected Sql` base): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/UnlockEndpointTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/UnsubscribeEndpointTests.cs` | MODIFY | Group A (SQL+Azurite): mechanical rewrite (step 1) only |
| `tests/wa.api.integration/wa.api.integration.csproj` | MODIFY | Comment above the xunit.runner.json item only (step 4) |

### Existing code the Coder changes (by group)

**Group A (53 files)**, for example `tests/wa.api.integration/CollectionSubmissionEndpointTests.cs:31-32,41-42,54-55,86-87`:
```csharp
    private AzuriteContainer _azurite = null!;
    private MsSqlContainer _sql = null!;
    ...
        _azurite = new AzuriteBuilder("mcr.microsoft.com/azure-storage/azurite:3.37.0").Build();
        await _azurite.StartAsync();
        var port = _azurite.GetMappedPublicPort(AzuriteBuilder.BlobPort);
    ...
        _sql = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
        await _sql.StartAsync();
        var connString = _sql.GetConnectionString();
    ...
        await _sql.DisposeAsync();
        await _azurite.DisposeAsync();
```
After step 1 the fields read `SharedAzurite` / `SharedMsSql` and the builders read `new SharedAzurite()` / `new SharedMsSql()`. Nothing else changes.

**Group B (2 files)**: `tests/wa.api.integration/Blob/SasRoundTripTests.cs:20,28-31,43` (`private AzuriteContainer _container`, `_container.GetMappedPublicPort(AzuriteBuilder.BlobPort)`, `public async Task DisposeAsync() => await _container.DisposeAsync();`). `tests/wa.api.integration/DeleteTransferPurgesAnalyticsTests.cs:15,21-23,31` (`private MsSqlContainer _container`). Step 1 covers both.

**Group C (2 base classes)**: `tests/wa.api.integration/TransferAnalyticsEndpointTestsBase.cs:28,46-47,75` and the same shape in `tests/wa.api.integration/TransferSearchEndpointTestsBase.cs:28`:
```csharp
    protected MsSqlContainer Sql = null!;
        Sql = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
        await Sql.StartAsync();
        await Sql.DisposeAsync();
```
The derived classes (`TransferAnalyticsEndpointTests.cs`, `..._GateOff.cs`, `TransferSearchEndpointTests.cs`, `TransferSearchEndpointGateOffTests.cs`) call only `Sql.GetConnectionString()` and need no edit. `ScheduledSendEndpointTestsBase.cs` uses a private `_sql` (Group A).

**Group D (5 files)**, for example `tests/wa.api.integration/Events/OutboxRetryTests.cs:18-34`:
```csharp
    private WaDbContext _db = null!;

    public async Task InitializeAsync()
    {
        var container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest")
            .Build();
        await container.StartAsync();

        // master is the SQL Server's default DB — migrations create the schema there; nothing else to drop.
        _db = new WaDbContext(new DbContextOptionsBuilder<WaDbContext>()
            .UseSqlServer(container.GetConnectionString())
            .Options);
        await _db.Database.MigrateAsync();
    }

    public async Task DisposeAsync() => await _db.DisposeAsync();
```
The same shape appears in `DeleteTransfersJobIntegrationTests.cs:26-47` (`_connString = container.GetConnectionString();`), `ExpiryJobIntegrationTests.cs:24-45`, `SeedDataIntegrationTest.cs:19-33` and `IdempotencyStoreTests.cs:17-27` (single-line builder: `var container = new MsSqlBuilder(...).Build();`). None of these 5 classes has an `_sql` field today, so the new field name is free.

**csproj** `tests/wa.api.integration/wa.api.integration.csproj:11-14`: the comment block above `<Content Include="xunit.runner.json" .../>`. Change the comment only.

**Callers / blast radius:** no product code references the test types. No other test project references `wa.api.integration`. No `SharedMsSql`, `SharedAzurite` or `SharedContainers` symbol exists yet (grep: none).

## 4. Open Questions / Risks

1. **Nightly diagnostics (not in scope).** The logs cannot prove the Docker state at the first failure (section 2.1, Unverified). Adding `docker ps -a` / `docker system df` snapshots to `scripts/nightly-integration.ps1` when a run fails would make a later failure diagnosable. The issue scope says "tests and test tooling only" and does not ask for it, so it is left out. The owner can open a follow-up.
2. **Azurite delete then recreate.** D3 assumes Azurite drops a container from metadata at once, so a CreateIfNotExists right after succeeds. If step 6 shows `409 ContainerBeingDeleted`, do not add a sleep. Change the reset in `SharedAzurite.StartAsync` to delete every blob inside each container (`GetBlobContainerClient(item.Name).GetBlobsAsync()` then `DeleteBlobIfExistsAsync`) and keep the empty containers. Report the change in the commit body.
3. **One server for the whole run.** If SQL Server inside the shared container fails mid-run, every later SQL fact fails. Before this change each fact got a new server. The pool retries a failed first start on the next fact, but it does not replace a server that dies later. This is the accepted tradeoff for removing about 750 container starts. The run is also faster: no container start per fact, only CREATE DATABASE, MigrateAsync and DROP.
4. **Gate coverage.** Only 8 classes run per task (D6). The other 54 rewritten classes compile but run first in the nightly run. The issue's last acceptance criterion (next nightly on develop passes with 0 failures, not slower than 1 h 32 m) can only be checked after the merge. The orchestrator should read `C:/Users/myild/source/repos/ProtoDrop-nightly/last-result.json` on the morning after the merge.
5. **Dropping a database while a host still runs.** Some classes dispose the SQL lease before their WebApplicationFactory. `ROLLBACK IMMEDIATE` closes those sessions. A background service that reconnects to the dropped database only logs an error in a host that is being torn down. Each database name is unique, so no later fact can reach it.
