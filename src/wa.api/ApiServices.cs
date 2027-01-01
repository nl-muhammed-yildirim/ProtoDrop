using AspNetCoreRateLimit;
using System.Globalization;
using Azure.Storage;
using Azure.Storage.Blobs;
using Microsoft.EntityFrameworkCore;
using wa.application.Limits;
using wa.application.Ports;
using wa.application.UseCases.Auth;
using wa.application.UseCases.Sample;
using wa.application.UseCases.Transfers;
using wa.domain.Errors; // T-056-02: /health catch writes through ProblemWriter (closed code list)
using wa.infrastructure.Blob;
using wa.infrastructure.Email;
using wa.infrastructure.Events;
using wa.infrastructure.Persistence;
using wa.api.Middleware;

namespace wa.api;

/// <summary>CHORE-code-style-2 (TA-2.3): the API composition root — every dependency-injection registration that used to sit at the top of Program.cs.</summary>
public static class ApiServices
{
    /// <summary>
    /// Registers the API's services in exactly the former Program.cs order (the last registration wins, enumerable order matters).
    /// Configuration is read at the same moments as before: eager reads here, per-request reads inside the registered lambdas.
    /// </summary>
    /// <param name="services">The service collection of the web application builder.</param>
    /// <param name="configuration">The live configuration of the web application builder.</param>
    /// <returns>The same <paramref name="services"/>, so calls can be chained.</returns>
    public static IServiceCollection AddApiServices(this IServiceCollection services, IConfiguration configuration)
    {
        // TA-4.1.3: a request minimal APIs cannot bind is a bare status in every environment (the framework throws in Development only);
        // GlobalErrorMiddleware turns it into 400 VALIDATION. PostConfigure runs after the framework's own Configure, whatever the registration order.
        services.PostConfigure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
        services.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(typeof(PingCommand).Assembly));
        services.AddSingleton(TimeProvider.System); // CHORE-code-style-2: the one clock — handlers/stores take TimeProvider instead of reading DateTime.UtcNow
        services.AddSingleton<wa.application.Ports.IDbHealthProbe, WaDbHealthProbe>();
        services.AddSingleton<wa.application.Ports.ISbHealthProbe, SbHealthProbe>();
        // One options instance; stores open a fresh context per call via IDbContextFactory (CHORE-dbcontext-lifetime).
        services.AddSingleton(new DbContextOptionsBuilder<WaDbContext>()
            .UseSqlServer(configuration.GetConnectionString("WaDb")).Options);
        services.AddSingleton<wa.infrastructure.Persistence.AppDbContextFactory>();
        // SbEventPublisher (T-054-03) resolves the interface — register under both types.
        services.AddSingleton<IDbContextFactory<WaDbContext>, wa.infrastructure.Persistence.AppDbContextFactory>();
        services.AddEventPublisher(configuration);
        // T-055-02 (TA-3.5 topology, §5.2 config): blob store + one-time container bootstrap. GR#7 — no "is this the fake?" branch; the adapter is picked by its §5.2 config values only.
        var blobAccountUrl = configuration["Wa:Blob:AccountUrl"];
        var blobAccountKey = configuration["Wa:Blob:AccountKey"];
        services.AddSingleton(sp => new AzureBlobStore(
            new Uri(blobAccountUrl!), blobAccountKey!, sp.GetRequiredService<ILogger<AzureBlobStore>>()));
        services.AddSingleton<wa.application.Ports.IBlobStore>(sp => sp.GetRequiredService<AzureBlobStore>());
        services.AddSingleton<wa.application.Ports.IBlobContentWriter>(sp => sp.GetRequiredService<AzureBlobStore>()); // US-021-04: logo upload with Content-Type
        // BlobContainerBootstrap (TA-3.5) needs a raw client for service-level properties; account name via the adapter's helper.
        services.AddSingleton(new BlobServiceClient(
            new Uri(blobAccountUrl!),
            new StorageSharedKeyCredential(AzureBlobStore.AccountNameFrom(new Uri(blobAccountUrl!)), blobAccountKey!)));
        services.AddHostedService<BlobContainerBootstrap>();
        // T-001-05 (TA-4.2#1): limits resolution + draft SAS minting — every read through the caches (FR-053-4); guest plan resolves via seeded rows, never literals.
        var limitsTtl = TimeSpan.FromSeconds(int.TryParse(configuration["Wa:Flags:TtlSeconds"], out var ttlSecs) ? ttlSecs : 30); // TA-3.4 — both caches share this value (Caches doc comment).
        services.AddSingleton<IPlansStore>(sp => new PlansStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        services.AddSingleton<IPlanCatalogStore>(sp => new PlansStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>())); // US-066-01 (TA-4.2#34): plan code list for the public catalogue
        services.AddSingleton<IFlagsStore>(sp => new FlagsStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        // T-001-10 (TA-4.2#2): finalize handler's DB surface — thin adapter over a per-call WaDbContext.
        services.AddSingleton<wa.application.UseCases.Transfers.ITransferStore>(sp => new wa.infrastructure.Persistence.TransferStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        // US-045-01 (FR-045-1/3/7): owner-scoped transfer search port — D-21 option B, literal substring match over FileItem.OriginalName / EmailRecipient.Address / Transfer.SenderName.
        services.AddSingleton<wa.application.UseCases.Transfers.ITransferSearchStore>(sp => new wa.infrastructure.Persistence.TransferSearchStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>())); // US-045-01
        // US-025-01 (F-COL-001): collection persistence port.
        services.AddSingleton<wa.application.UseCases.Collections.ICollectionStore>(sp => new wa.infrastructure.Persistence.CollectionStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        // US-040-01 (F-ENT-003): organization persistence port.
        services.AddSingleton<wa.application.UseCases.Organizations.IOrganizationStore>(sp => new wa.infrastructure.Persistence.OrganizationStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        services.AddSingleton<wa.application.UseCases.Organizations.IOrgMemberStore>(sp => new wa.infrastructure.Persistence.OrgMemberStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>())); // US-040-02
        services.AddSingleton<wa.application.UseCases.Organizations.IOrgAuditStore>(sp => new wa.infrastructure.Persistence.OrgAuditStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>())); // US-040-03
        services.AddSingleton<wa.application.UseCases.Organizations.IIdpConfigStore>(sp => new wa.infrastructure.Persistence.IdpConfigStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>())); // US-038-01
        services.AddSingleton<wa.application.UseCases.Organizations.IScimSecretStore>(sp => new wa.infrastructure.Persistence.ScimSecretStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>())); // US-039-03
        services.AddSingleton<wa.application.UseCases.Scim.IScimUserStore>(sp => new wa.infrastructure.Persistence.ScimUserStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>())); // US-039-01
        services.AddSingleton<wa.application.UseCases.Scim.IScimGroupStore>(sp => new wa.infrastructure.Persistence.ScimGroupStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>())); // US-039-02
        // US-039-03 (EC-039-3): the rejected-time write runs off the response path; API host only.
        services.AddSingleton<wa.infrastructure.Persistence.ScimRejectionRecorder>();
        services.AddSingleton<wa.application.UseCases.Organizations.IScimRejectionRecorder>(sp => sp.GetRequiredService<wa.infrastructure.Persistence.ScimRejectionRecorder>());
        services.AddHostedService(sp => sp.GetRequiredService<wa.infrastructure.Persistence.ScimRejectionRecorder>());
        // US-038-01 (D9): the signed wa.sso.state cookie codec — the same Wa:Jwt:Secret bytes as the other BCL-only tokens, a domain-separation prefix in the MAC input.
        services.AddSingleton(sp => new wa.application.UseCases.Sso.SsoStateCookie(System.Text.Encoding.UTF8.GetBytes(configuration["Wa:Jwt:Secret"]!), sp.GetRequiredService<TimeProvider>()));
        // US-038-01 (D8): Entra OIDC over plain HttpClient (no auth-handler package). 10 s mirrors TA-4.1.7's external-call timeout.
        services.AddSingleton<wa.application.UseCases.Sso.IEntraOidcClient>(sp => new wa.infrastructure.Sso.EntraOidcClient(
            new HttpClient { Timeout = TimeSpan.FromSeconds(10) },
            sp.GetRequiredService<ILogger<wa.infrastructure.Sso.EntraOidcClient>>(),
            sp.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>()));
        // US-038-02 (D6): the signed wa.sso.link cookie codec (D-44 pending link) — same Wa:Jwt:Secret bytes, its own MAC prefix.
        services.AddSingleton(sp => new wa.application.UseCases.Sso.SsoLinkCookie(System.Text.Encoding.UTF8.GetBytes(configuration["Wa:Jwt:Secret"]!), sp.GetRequiredService<TimeProvider>()));
        // US-038-04 (FR-038-5): "Require SSO" gate — lookup cached for the shared TA-3.4 TTL (ADR-008), no new constant.
        services.AddSingleton<wa.application.UseCases.Sso.ISsoEnforcementLookup>(sp => new wa.infrastructure.Persistence.SsoEnforcementLookup(
            sp.GetRequiredService<IDbContextFactory<WaDbContext>>(),
            sp.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>(),
            limitsTtl));
        services.AddSingleton(sp => new wa.application.UseCases.Sso.SsoEnforcementGate(
            sp.GetRequiredService<wa.application.UseCases.Sso.ISsoEnforcementLookup>(),
            sp.GetRequiredService<wa.application.UseCases.Sso.SsoLinkCookie>()));
        services.AddSingleton<wa.application.UseCases.Sso.ISsoAccountStore, wa.infrastructure.Persistence.SsoAccountStore>();
        services.AddSingleton<wa.application.UseCases.Organizations.IWorkspaceStore>(sp => new wa.infrastructure.Persistence.WorkspaceStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>())); // US-043-01
        services.AddSingleton<wa.application.UseCases.Albums.IAlbumStore>(sp => new wa.infrastructure.Persistence.AlbumStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        services.AddSingleton<wa.application.UseCases.Documents.IDocumentStore>(sp => new wa.infrastructure.Persistence.DocumentStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        services.AddSingleton<wa.application.UseCases.Documents.IDocumentFinalSource>(sp => new wa.infrastructure.Persistence.DocumentFinalSource(sp.GetRequiredService<IDbContextFactory<WaDbContext>>())); // US-033-01
        services.AddSingleton<wa.application.UseCases.Documents.IDocumentExpirySource>(sp => new wa.infrastructure.Persistence.DocumentExpirySource(sp.GetRequiredService<IDbContextFactory<WaDbContext>>())); // T-033-01-02 (EC-033-3)
        services.AddSingleton<wa.application.UseCases.Documents.IDocumentFinalTrigger, wa.application.UseCases.Documents.DocumentFinalTrigger>(); // US-033-01: fire-and-forget f-zip final-document trigger
        // US-032-01 (F-SGN-003): audit trail port + the view recorder the signer page read calls.
        services.AddSingleton<wa.application.UseCases.Documents.IDocumentAuditStore>(sp => new wa.infrastructure.Persistence.DocumentAuditStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        services.AddSingleton(sp => new wa.application.UseCases.Documents.DocumentAuditRecorder(sp.GetRequiredService<wa.application.UseCases.Documents.IDocumentAuditStore>(), sp.GetRequiredService<wa.application.Telemetry.WaTelemetryReporter>(), sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<wa.application.UseCases.Albums.IAlbumItemStore>(sp => new wa.infrastructure.Persistence.AlbumItemStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        services.AddSingleton<wa.application.UseCases.Albums.IAlbumContributionStore>(sp => new wa.infrastructure.Persistence.AlbumContributionStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        // US-031-04: signer link tokens (same Wa:Jwt:Secret bytes as the worker that mints them) + the owner-name port for the voided screen.
        services.AddSingleton(_ => new wa.application.UseCases.Documents.SignerLinkTokens(System.Text.Encoding.UTF8.GetBytes(configuration["Wa:Jwt:Secret"]!)));
        services.AddSingleton<wa.application.UseCases.Documents.IDocumentSignerEmailStore>(sp => new wa.infrastructure.Persistence.DocumentSignerEmailStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        // US-036-01: contributor link tokens — the same Wa:Jwt:Secret bytes as the unlock tokens.
        services.AddSingleton(_ => new wa.application.UseCases.Albums.ContributorLinkTokens(System.Text.Encoding.UTF8.GetBytes(configuration["Wa:Jwt:Secret"]!)));
        // US-027-01 (F-COL-003): owner-side collection entry list port.
        services.AddSingleton<wa.application.UseCases.Collections.ICollectionEntryStore>(sp => new wa.infrastructure.Persistence.CollectionEntryStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        services.AddSingleton<wa.application.UseCases.Collections.ICollectionEntryZipSource>(sp => new wa.infrastructure.Persistence.CollectionEntryZipSource(sp.GetRequiredService<IDbContextFactory<WaDbContext>>())); // US-027-02
        // US-026-01 (F-COL-002): contributor submission persistence port + the owner-plan limits it checks against (FR-026-4).
        services.AddSingleton<wa.application.UseCases.Collections.ISubmissionStore>(sp => new wa.infrastructure.Persistence.SubmissionStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        services.AddSingleton<wa.application.UseCases.Collections.ICollectorNameStore>(sp => new wa.infrastructure.Persistence.CollectorNameStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>())); // US-068-01 (D-34): collector preview
        services.AddSingleton<wa.application.UseCases.Collections.IOwnerPlanLimits>(sp => new wa.application.UseCases.Collections.OwnerPlanLimits(sp.GetRequiredService<wa.application.Ports.IUserPlanStore>(), sp.GetRequiredService<wa.application.Limits.ILimitsProvider>()));
        // T-002-04 (TA-4.2#3): send handler's DB surface — thin adapter over a per-call WaDbContext.
        // T-010-02: IBlobStore (the gate primitive, registered as a singleton at L53) — SendStore's FILES_GONE gate checks physical presence via ExistsAsync.
        services.AddSingleton<wa.application.UseCases.Transfers.ISendStore>(sp => new wa.infrastructure.Persistence.SendStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>(), sp.GetRequiredService<wa.application.Ports.IBlobStore>()));
        // T-014 (TA-4.2#4): recipient-page handler's DB surface — thin adapter over a per-call WaDbContext.
        services.AddSingleton<wa.application.UseCases.Transfers.IPublicTransferStore>(sp => new wa.infrastructure.Persistence.PublicTransferStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>(), sp.GetRequiredService<TimeProvider>()));
        // US-023-01 (F-PRF-003): download analytics read port (GET /transfers/{id}/analytics).
        services.AddSingleton<wa.application.UseCases.Transfers.ITransferAnalyticsStore>(sp => new wa.infrastructure.Persistence.TransferAnalyticsStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        // US-021-01: sender branding read port (org name beside the sender on the recipient page).
        services.AddSingleton<wa.application.UseCases.Transfers.ISenderBrandingStore>(sp => new wa.infrastructure.Persistence.SenderBrandingStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        // US-021-04: org logo path write port (DELETE /auth/me/logo).
        services.AddSingleton<wa.application.UseCases.Auth.IOrgLogoStore>(sp => new wa.infrastructure.Persistence.OrgLogoStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        // F-PRF-001: org name write port (PATCH /auth/me orgName).
        services.AddSingleton<wa.application.UseCases.Auth.IOrgNameStore>(sp => new wa.infrastructure.Persistence.OrgNameStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        // F-XCT-003: AppUser.EmailNotificationsEnabled port (PATCH /auth/me emailNotifications).
        services.AddSingleton<wa.application.UseCases.EmailSettings.IEmailNotificationsStore>(sp => new wa.infrastructure.Persistence.EmailNotificationsStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        // T-002-02 (TA-4.1.5): generic HTTP idempotency store — used by IdempotencyMiddleware for finalize + send endpoints.
        services.AddSingleton<IIdempotencyStore>(sp => new wa.infrastructure.Persistence.IdempotencyStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>(), sp.GetRequiredService<TimeProvider>()));
        // T-011-02 (FR-011-5 / TA-3.2): audit write helper — one AuditLog row + one admin.action domain event per mutation.
        services.AddSingleton<wa.application.UseCases.Admin.IAuditStore>(sp => new wa.infrastructure.Persistence.AuditStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        services.AddSingleton<wa.application.UseCases.Admin.IAuditWriter>(sp => new wa.application.UseCases.Admin.AuditWriter(sp.GetRequiredService<wa.application.UseCases.Admin.IAuditStore>(), sp.GetRequiredService<wa.application.Ports.IEventPublisher>(), sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton(sp => new PlansCache(sp.GetRequiredService<IPlansStore>(), limitsTtl, sp.GetRequiredService<TimeProvider>().GetUtcNow));
        services.AddSingleton(sp => new FlagsCache(sp.GetRequiredService<IFlagsStore>(), limitsTtl, sp.GetRequiredService<TimeProvider>().GetUtcNow));
        // T-011-03 (TA-4.2#20 / FR-011-6): overview aggregates — store + 5-min snapshot cache (pinned by spec; not config-driven).
        services.AddSingleton<wa.application.UseCases.Admin.IOverviewStore>(sp => new wa.infrastructure.Persistence.OverviewStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        services.AddSingleton(sp => new wa.application.UseCases.Admin.OverviewSnapshotCache(sp.GetRequiredService<wa.application.UseCases.Admin.IOverviewStore>(), TimeSpan.FromMinutes(5), sp.GetRequiredService<TimeProvider>().GetUtcNow));
        // T-011-04 (TA-4.2#21 / FR-011-3): admin transfer search — store over a per-call WaDbContext.
        services.AddSingleton<wa.application.UseCases.Admin.ISearchTransfersStore>(sp => new wa.infrastructure.Persistence.SearchTransfersStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        // T-011-05 (TA-4.2#21 / FR-011-4): admin force-delete — store over a per-call WaDbContext (platform-scoped predicate).
        services.AddSingleton<wa.application.UseCases.Admin.IAdminTransferStore>(sp => new wa.infrastructure.Persistence.AdminTransferStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        // T-011-06 (TA-4.2#22 / FR-011-2): admin users list — store over a per-call WaDbContext (computed plan/storage/count).
        services.AddSingleton<wa.application.UseCases.Admin.IAdminUserStore>(sp => new wa.infrastructure.Persistence.AdminUserStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        // T-011-08 (TA-4.2#23 / FR-011-2): admin flag write surface — single-key PK upsert over a per-call WaDbContext.
        services.AddSingleton<wa.application.UseCases.Admin.IAdminFlagStore>(sp => new wa.infrastructure.Persistence.AdminFlagStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        // T-011-09 (TA-4.2#24 / FR-011-2): admin suppressions surface — list + remove over a per-call WaDbContext.
        services.AddSingleton<wa.application.UseCases.Admin.IAdminSuppressionStore>(sp => new wa.infrastructure.Persistence.AdminSuppressionStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        // T-011-09 (TA-4.2#25 / US-011-04 happy path 5): audit read surface — last count rows, newest first, over a per-call WaDbContext.
        services.AddSingleton<wa.application.UseCases.Admin.IAuditReadStore>(sp => new wa.infrastructure.Persistence.AuditReadStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        // US-047-03 (FR-047-6): erasure report read — fresh context per call (DataExportStore precedent).
        services.AddSingleton<wa.application.UseCases.Admin.IErasureReportStore>(sp => new wa.infrastructure.Persistence.ErasureReportStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        services.AddSingleton(sp => new LimitsProvider(sp.GetRequiredService<PlansCache>(), sp.GetRequiredService<FlagsCache>()));
        services.AddSingleton<ILimitsProvider>(sp => sp.GetRequiredService<LimitsProvider>());
        services.AddSingleton<IFlagResolver>(sp => sp.GetRequiredService<LimitsProvider>()); // US-044-02: phase gates (FR-044-3)
        // T-031-05 (US-018-05, TA-3.4): feature toggles — one resolver over the same caches.
        services.AddSingleton<IFeaturesProvider>(sp => new FeaturesProvider(sp.GetRequiredService<PlansCache>(), sp.GetRequiredService<FlagsCache>()));
        // US-020-01 (FR-020-1): per-request PlanContext — user→plan-code port (singleton) + scoped accessor bound by PlanContextMiddleware.
        services.AddSingleton<IUserPlanStore>(sp => new wa.infrastructure.Persistence.UserPlanStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        services.AddSingleton<IWorkspacePlanStore>(sp => new wa.infrastructure.Persistence.WorkspacePlanStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>())); // US-040-04
        services.AddScoped<PlanContextAccessor>();
        services.AddScoped<IPlanContextAccessor>(sp => sp.GetRequiredService<PlanContextAccessor>());
        // TA-3.6 — minting is pure HMAC (no network at request time); §5.2 account values already read above (T-055-02).
        var sasMinter = new DraftBlobSasMinter(new Uri(blobAccountUrl!), blobAccountKey!);
        services.AddSingleton<IBlobSasMinter>(sasMinter);
        services.AddSingleton<IExportSasMinter>(sasMinter); // US-047-01: export download SAS (TA-3.6)
        services.AddSingleton<IOrgLogoSasMinter>(sasMinter); // US-021-04: org logo read SAS (TA-3.6)
        services.AddSingleton<IAlbumSasMinter>(sasMinter); // US-036-02: album thumbnail read SAS (TA-3.6)
        services.AddSingleton<ICollectionZipSasMinter>(sasMinter); // US-027-02: collector entry zip SAS (TA-3.6)
        services.AddSingleton<IDocumentFinalSasMinter>(sasMinter); // US-033-01: final document read SAS (TA-3.6)
        services.AddSingleton<IDocumentSourceSasMinter>(sasMinter); // T-031-01-02: signer document read SAS (TA-3.6, D2)
        services.AddSingleton<wa.application.UseCases.DataExport.IDataExportStore>(sp => new wa.infrastructure.Persistence.DataExportStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        // TA-9.5 second line (T-056-03): AspNetCoreRateLimit frozen at 5.0.0, in-memory store — per-instance state is correct at M0 scale; a distributed store would be an ADR change.
        services.AddMemoryCache(); // the package's MemoryCache* stores need IMemoryCache, which this app does not register by default (DI validation caught it)
        services.AddSingleton<IRateLimitConfiguration, RateLimitConfiguration>(); // v5.0.0 leaves this to the caller — AsyncKeyLockProcessingStrategy requires it and AddInMemoryRateLimiting registers no implementation
        services.AddInMemoryRateLimiting(); // must run before Build() — the middleware pulls RateLimitConfiguration from DI
        // FR-056-3 (T-056-03): *:/api/v1/auth/* = 5/min per IP → 429 RATE_LIMITED + Retry-After, body via ProblemWriter. The rule's Endpoint keeps the literal `*:` prefix —
        // the processor matches GeneralRules against both `*:{path}` and `{verb}:{path}`, so a plain path would never align (Core/RateLimitProcessor.cs).
        var authRule = new RateLimitRule { Endpoint = "*:/api/v1/auth/*", Period = "1m", Limit = 5 };
        // On breach the library's ReturnQuotaExceededResponse writes AFTER our hook on the same unstarted response — an empty application/json body keeps the Problem payload intact.
        authRule.QuotaExceededResponse = new QuotaExceededResponse { StatusCode = 429, ContentType = "application/json", Content = "" };
        // TA-9.5 / D-37: the /api/v1/transfers/draft value (10/min per IP), applied to the guest submission draft only; finalize is not matched.
        var submissionDraftRule = new RateLimitRule { Endpoint = "*:/api/v1/public/collections/*/submissions/draft", Period = "1m", Limit = 10 };
        submissionDraftRule.QuotaExceededResponse = new QuotaExceededResponse { StatusCode = 429, ContentType = "application/json", Content = "" };
        // TA-9.5 / D-37 value: the contribution draft is outside the /api/v1/public/* WAF rule, so it has its own (10/min per IP); finalize is not matched.
        var contributionDraftRule = new RateLimitRule { Endpoint = "*:/api/v1/albums/*/contributions/draft", Period = "1m", Limit = 10 };
        contributionDraftRule.QuotaExceededResponse = new QuotaExceededResponse { StatusCode = 429, ContentType = "application/json", Content = "" };
        // TA-9.5 / D-54: SCIM provisioning, 3,000/min per IP (Entra gallery needs 25 req/s per tenant; tenants share egress IPs)
        var scimRule = new RateLimitRule { Endpoint = "*:/scim/*", Period = "1m", Limit = 3000 };
        scimRule.QuotaExceededResponse = new QuotaExceededResponse { StatusCode = 429, ContentType = "application/json", Content = "" };
        services.Configure<IpRateLimitOptions>(opts =>
        {
            opts.EnableEndpointRateLimiting = true; // required — without it GeneralRules only match Endpoint == "*" (Core/RateLimitProcessor.cs)
            opts.GeneralRules = [authRule, submissionDraftRule, contributionDraftRule, scimRule];
            // The library sets Retry-After only AFTER our hook returns (RateLimitMiddleware.Invoke → ReturnQuotaExceededResponse), but Kestrel flushes headers with the first body byte — so we set it here, before WriteCompleteAsync commits headers (same formula the library uses: Extensions.RetryAfterFrom).
            opts.RequestBlockedBehaviorAsync = async (context, _, counter, rule) =>
            {
                context.Response.Headers["Retry-After"] = counter.Timestamp.RetryAfterFrom(rule); // set BEFORE WriteCompleteAsync — its StartAsync commits headers before any body byte, so this survives Kestrel's header flush
                await ProblemWriter.WriteCompleteAsync(context, 429, ProblemCodes.RateLimited, $"Too many requests — limit is {rule.Limit.ToString(CultureInfo.InvariantCulture)} per minute.");
            };
        });
        // AC-056-4 (T-056-04): one reporter for every event — names from the closed TA-10.2 set, template shapes pinned in its doc comment (T-056-05 asserts them).
        services.AddSingleton<wa.application.Telemetry.WaTelemetryReporter>(sp => new wa.application.Telemetry.WaTelemetryReporter(
            sp.GetRequiredService<ILogger<wa.application.Telemetry.WaTelemetryReporter>>(),
            System.Text.Encoding.UTF8.GetBytes(configuration["Wa:Jwt:Secret"]!))); // TA-9.4: the IP HMAC key IS Wa:Jwt:Secret — UTF-8 of the raw string (same key T-008's session cookie signs with, TA-9.1)
        // T-003-04 (TA-4.2#5): unlock-JWT minter — BCL-only HS256, the SAME Wa:Jwt:Secret bytes (TA-9.1: "same key T-008's session cookie signs with").
        // Injectable clock arg is the registered TimeProvider's GetUtcNow in production; unit tests pin exp via their own instance (D3).
        services.AddSingleton<IUnlockTokenMinter>(sp => new UnlockTokenService(
            System.Text.Encoding.UTF8.GetBytes(configuration["Wa:Jwt:Secret"]!), sp.GetRequiredService<TimeProvider>().GetUtcNow));
        // T-008-01 (TA-4.2#8): signup's DB surface — thin adapter over a per-call WaDbContext, and its TA-9.1 session-token minter (30-day rolling).
        services.AddSingleton<IAppUserStore>(sp => new wa.infrastructure.Persistence.AppUserStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        // T-008-04 (TA-9.1): magic-link token store — thin adapter over a per-call WaDbContext (single-use, hashed token).
        services.AddSingleton<IAuthTokenStore>(sp => new wa.infrastructure.Persistence.AuthTokenStore(sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        services.AddSingleton<ISessionTokenMinter>(sp => new SessionTokenService(
            System.Text.Encoding.UTF8.GetBytes(configuration["Wa:Jwt:Secret"]!), sp.GetRequiredService<TimeProvider>().GetUtcNow));
        // T-006-03 (TA-6.7): unsubscribe token verification + suppression insert — BCL-only HMAC, same Wa:Jwt:Secret key bytes.
        services.AddSingleton<wa.infrastructure.Persistence.UnsubscribeService>(sp => new wa.infrastructure.Persistence.UnsubscribeService(
            sp.GetRequiredService<IDbContextFactory<WaDbContext>>(),
            System.Text.Encoding.UTF8.GetBytes(configuration["Wa:Jwt:Secret"]!),
            sp.GetRequiredService<ILogger<wa.infrastructure.Persistence.UnsubscribeService>>(), sp.GetRequiredService<TimeProvider>()));
        // US-019-03 (D-3): webhook dedup + mirror store — factory-based (fresh context per call; concurrent deliveries never share a context).
        services.AddSingleton<wa.application.UseCases.Billing.IStripeBillingStore>(sp => new wa.infrastructure.Persistence.StripeBillingStore(
            sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        // US-019-04 (D-5): payment-failed email sequence ledger (StripeEvent + JobRun rows, no migration).
        services.AddSingleton<wa.application.UseCases.Billing.IBillingSequenceStore>(sp => new wa.infrastructure.Persistence.BillingSequenceStore(
            sp.GetRequiredService<IDbContextFactory<WaDbContext>>()));
        // US-019-01 (D-1): Stripe Checkout over plain HttpClient (no Stripe package). 10 s mirrors TA-4.1.7's external-call timeout.
        services.AddSingleton(sp => new wa.infrastructure.Billing.StripeCheckoutGateway(
            new HttpClient { BaseAddress = new Uri("https://api.stripe.com/"), Timeout = TimeSpan.FromSeconds(10) },
            configuration["Wa:Stripe:SecretKey"],
            sp.GetRequiredService<ILogger<wa.infrastructure.Billing.StripeCheckoutGateway>>()));
        services.AddSingleton<wa.application.UseCases.Billing.IStripeCheckoutGateway>(sp => sp.GetRequiredService<wa.infrastructure.Billing.StripeCheckoutGateway>());
        // US-019-07 (EC-019-4): webhook re-fetch of the subscription — same adapter, same key.
        services.AddSingleton<wa.application.UseCases.Billing.IStripeSubscriptionSource>(sp => sp.GetRequiredService<wa.infrastructure.Billing.StripeCheckoutGateway>());

        return services;
    }

    /// <summary>
    /// Registers the <see cref="IEventPublisher"/> adapter (TA-0.2 rule 7 — DI picks it from configuration, no "is this the fake?" branch).
    /// Precedence: a Service Bus connection string selects <see cref="SbEventPublisher"/> (T-054-05); otherwise a blank
    /// <c>Wa:EmailFunction:BaseUrl</c> selects <see cref="InMemoryEventPublisher"/>; otherwise (CHORE-local-email) the local-only
    /// <see cref="HttpHandOffEventPublisher"/>, which is refused outside Local/Development.
    /// </summary>
    /// <param name="services">The service collection to register the publisher in.</param>
    /// <param name="configuration">The live configuration; reads the Service Bus, hand-off base URL, hand-off sign key and environment keys.</param>
    /// <returns>The same <paramref name="services"/>, so calls can be chained.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the hand-off base URL is set outside Local/Development, or when it is set without the sign key (names keys and environment only, never a value).</exception>
    public static IServiceCollection AddEventPublisher(this IServiceCollection services, IConfiguration configuration)
    {
        var sbConnString = configuration["Wa:ServiceBus:ConnectionString"];
        if (!string.IsNullOrEmpty(sbConnString))
        {
            services.AddSingleton<wa.application.Ports.IEventPublisher>(sp => new SbEventPublisher(
                sp.GetRequiredService<IConfiguration>(),
                sp.GetRequiredService<ILogger<SbEventPublisher>>(),
                sp.GetRequiredService<IDbContextFactory<WaDbContext>>(), sp.GetRequiredService<TimeProvider>()));
            return services;
        }

        var handOffBaseUrl = configuration[EmailHandOff.BaseUrlKey];
        if (string.IsNullOrWhiteSpace(handOffBaseUrl))
        {
            services.AddSingleton<wa.application.Ports.IEventPublisher, InMemoryEventPublisher>();
            return services;
        }

        if (!EmailSenderSelector.IsLocalOrDevelopment(configuration))
        {
            var environment = EmailSenderSelector.ResolveEnvironment(configuration);
            throw new InvalidOperationException(
                $"{EmailHandOff.BaseUrlKey} is allowed only when the host environment is Local or Development; current: '{environment ?? "(unset = Production)"}'.");
        }

        var handOffSignKey = configuration[EmailHandOff.SignKeyKey];
        if (string.IsNullOrWhiteSpace(handOffSignKey))
            throw new InvalidOperationException($"{EmailHandOff.SignKeyKey} is required when {EmailHandOff.BaseUrlKey} is set.");

        var baseUri = new Uri(handOffBaseUrl.TrimEnd('/') + "/");
        services.AddSingleton<wa.application.Ports.IEventPublisher>(sp => new HttpHandOffEventPublisher(
            new HttpClient(), baseUri, handOffSignKey, sp.GetRequiredService<ILogger<HttpHandOffEventPublisher>>()));
        return services;
    }
}
