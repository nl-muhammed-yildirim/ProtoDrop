using System.Text.Json;
using wa.application.Limits;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Organizations;
using wa.application.unit.Telemetry;
using wa.domain;

namespace wa.application.unit.Organizations;

/// <summary>US-040-01: AC-040-1 (create + event + telemetry), the Business gate, validation, EC-040-5 (slug taken) and the one-org rule.</summary>
public class CreateOrganizationHandlerTests
{
    private static readonly byte[] Key = System.Text.Encoding.UTF8.GetBytes("unit-test-key");
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid User = Guid.NewGuid();

    private sealed class Fixture(string planCode = "business", OrgCreateOutcome outcome = OrgCreateOutcome.Created, params string[] taken)
    {
        public StubStore Store { get; } = new(outcome, taken);
        public RecordingPublisher Events { get; } = new();
        public RecordingLogger Logger { get; } = new();
        public Plan Business { get; } = new() { Id = Guid.NewGuid(), Code = Plan.BusinessCode, Name = "Business" };

        public CreateOrganizationHandler Build() =>
            new(Store, new StubPlans(Business), new StubPlanContext(planCode), Events, new WaTelemetryReporter(Logger, Key), new ManualTimeProvider(Now));
    }

    private static Task<CreateOrganizationResult> Run(Fixture f, string? name, string? slug = null, string? region = null, string? ip = "203.0.113.7") =>
        f.Build().Handle(new CreateOrganizationCommand(User, name, slug, region, ip), CancellationToken.None);

    [Fact]
    public async Task Business_Creates_Draft_PublishesEvent_EmitsTelemetry() // AC-040-1
    {
        var f = new Fixture();

        var result = await Run(f, "Acme Files");

        var d = Assert.Single(f.Store.Drafts);
        Assert.Equal("westeurope", d.Organization.Region);
        Assert.Equal("acme-files", d.Organization.Slug);
        Assert.Equal(f.Business.Id, d.Organization.PlanId);
        Assert.Equal(f.Business.Id, d.GeneralWorkspace.PlanId);
        Assert.Equal(Workspace.GeneralName, d.GeneralWorkspace.Name);
        Assert.Equal(d.Organization.Id, d.GeneralWorkspace.OrganizationId);
        Assert.Equal(OrgMemberRole.OrgAdmin, d.Admin.Role);
        Assert.Equal(User, d.Admin.AppUserId);
        Assert.Equal(Now.UtcDateTime, d.Admin.JoinedAtUtc);
        Assert.Equal("org.created", d.Created.Action);
        Assert.Equal("organization", d.Created.EntityType);
        Assert.Equal(d.Organization.Id, d.Created.EntityId);
        Assert.Equal(User, d.Created.ActorAppUserId);
        Assert.Null(d.Created.ActorEmail);
        Assert.NotNull(d.Created.IpHash);
        Assert.NotEqual("203.0.113.7", d.Created.IpHash);
        Assert.Equal(64, d.Created.IpHash!.Length);
        Assert.Equal(d.Organization.Id, result.Id);
        Assert.Equal("business", result.PlanCode);
        Assert.Equal("orgAdmin", result.Role);
        Assert.Equal(d.GeneralWorkspace.Id, result.GeneralWorkspaceId);

        var envelope = Assert.Single(f.Events.Published);
        Assert.Equal(EventType.OrgCreated, envelope.Type);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(envelope.Payload));
        Assert.Equal(["orgId", "region", "slug"], doc.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        Assert.Equal("org_created", Assert.Single(f.Logger.Entries).RenderedText);
    }

    [Fact]
    public async Task Pro_ThrowsForbidden_NothingWritten()
    {
        var f = new Fixture("pro");

        await Assert.ThrowsAsync<OrganizationForbiddenException>(() => Run(f, "Acme"));

        Assert.Empty(f.Store.Drafts);
        Assert.Empty(f.Events.Published);
        Assert.Empty(f.Logger.Entries);
    }

    [Fact]
    public async Task Name_IsTrimmed_EmojiKept()
    {
        var f = new Fixture();

        await Run(f, "  Acme\r\nCo \U0001F680 ", "acme-co");

        Assert.Equal("Acme Co \U0001F680", Assert.Single(f.Store.Drafts).Organization.Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("0123456789012345678901234567890123456789012345678901234567890123456789012345678901")]
    public async Task BadName_IsValidationOnName(string? name)
    {
        var f = new Fixture();

        var ex = await Assert.ThrowsAsync<OrganizationValidationException>(() => Run(f, name, "acme"));

        Assert.Equal("name", ex.Field);
        AssertNothing(f);
    }

    [Fact]
    public async Task SlugOmitted_DerivedFromName()
    {
        var f = new Fixture();

        await Run(f, "Acme Files");

        Assert.Equal("acme-files", Assert.Single(f.Store.Drafts).Organization.Slug);
    }

    [Fact]
    public async Task TypedSlug_IsNormalized()
    {
        var f = new Fixture();

        await Run(f, "Acme", "Acme Files");

        Assert.Equal("acme-files", Assert.Single(f.Store.Drafts).Organization.Slug);
    }

    [Theory]
    [InlineData("ab")]
    [InlineData("acme_files")]
    public async Task BadSlug_IsValidationOnSlug(string slug)
    {
        var f = new Fixture();

        var ex = await Assert.ThrowsAsync<OrganizationValidationException>(() => Run(f, "Acme", slug));

        Assert.Equal("slug", ex.Field);
        AssertNothing(f);
    }

    [Fact]
    public async Task NameWithoutLatinLetters_AndNoSlug_IsValidationOnSlug()
    {
        var f = new Fixture();

        var ex = await Assert.ThrowsAsync<OrganizationValidationException>(() => Run(f, "\U0001F680\U0001F680"));

        Assert.Equal("slug", ex.Field);
    }

    [Fact]
    public async Task OtherRegion_IsValidationOnRegion()
    {
        var f = new Fixture();

        var ex = await Assert.ThrowsAsync<OrganizationValidationException>(() => Run(f, "Acme", region: "eastus2"));

        Assert.Equal("region", ex.Field);
        AssertNothing(f);
    }

    [Fact]
    public async Task NullRegion_DefaultsToWestEurope()
    {
        var f = new Fixture();

        var result = await Run(f, "Acme");

        Assert.Equal("westeurope", result.Region);
    }

    [Fact]
    public async Task SlugTaken_SuggestsThreeFreeSlugs_NoEventNoTelemetry() // EC-040-5
    {
        var f = new Fixture(outcome: OrgCreateOutcome.SlugTaken, taken: "acme-files");

        var ex = await Assert.ThrowsAsync<OrgSlugTakenException>(() => Run(f, "Acme", "acme"));

        Assert.Equal(["acme-1", "acme-eu", "acme-2"], ex.Suggestions);
        Assert.Empty(f.Events.Published);
        Assert.Empty(f.Logger.Entries);
    }

    [Fact]
    public async Task AlreadyInOrg_ThrowsForbidden_NoEventNoTelemetry()
    {
        var f = new Fixture(outcome: OrgCreateOutcome.AlreadyInOrg);

        await Assert.ThrowsAsync<OrganizationForbiddenException>(() => Run(f, "Acme"));

        Assert.Empty(f.Events.Published);
        Assert.Empty(f.Logger.Entries);
    }

    [Fact]
    public async Task UserNotFound_Throws_NoEventNoTelemetry()
    {
        var f = new Fixture(outcome: OrgCreateOutcome.UserNotFound);

        await Assert.ThrowsAsync<OrganizationUserMissingException>(() => Run(f, "Acme"));

        Assert.Empty(f.Events.Published);
        Assert.Empty(f.Logger.Entries);
    }

    private static void AssertNothing(Fixture f)
    {
        Assert.Empty(f.Store.Drafts);
        Assert.Empty(f.Events.Published);
        Assert.Empty(f.Logger.Entries);
    }

    private sealed class StubStore(OrgCreateOutcome outcome, string[] taken) : IOrganizationStore
    {
        public List<OrganizationDraft> Drafts { get; } = [];

        public Task<OrgCreateOutcome> CreateAsync(OrganizationDraft draft, CancellationToken ct)
        {
            if (outcome == OrgCreateOutcome.Created) Drafts.Add(draft);
            return Task.FromResult(outcome);
        }

        public Task<IReadOnlySet<string>> TakenSlugsAsync(IReadOnlyCollection<string> slugs, CancellationToken ct) =>
            Task.FromResult<IReadOnlySet<string>>(taken.ToHashSet(StringComparer.Ordinal));

        public Task<IReadOnlyList<MyOrgSummary>> ListForMemberAsync(Guid userId, CancellationToken ct) => throw new NotSupportedException();

        public Task<MyOrgSummary?> RenameAsync(OrganizationRename rename, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class StubPlans(Plan business) : IPlansStore
    {
        public Task<Plan> GetAsync(string planCode, CancellationToken cancellationToken) =>
            planCode == Plan.BusinessCode ? Task.FromResult(business) : throw new PlanUnknownException(planCode);

        public Task<Plan?> GetByIdAsync(Guid planId, CancellationToken cancellationToken) => Task.FromResult<Plan?>(business.Id == planId ? business : null);
    }

    private sealed class StubPlanContext(string planCode) : IPlanContextAccessor
    {
        public Task<PlanContext> GetAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new PlanContext(planCode, new LimitsRecord(), new PlanFeatures()));
    }

    private sealed class RecordingPublisher : IEventPublisher
    {
        public List<EventEnvelope> Published { get; } = [];

        public Task<DomainEventRecord> PublishAsync(EventEnvelope envelope, CancellationToken cancellationToken)
        {
            Published.Add(envelope);
            return Task.FromResult(new DomainEventRecord { EventId = envelope.EventId, IsPublished = true });
        }
    }
}
