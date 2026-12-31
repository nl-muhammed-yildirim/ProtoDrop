using System.Text;
using Microsoft.Extensions.Configuration;
using wa.application.Telemetry;
using wa.application.UseCases.Organizations;
using wa.application.UseCases.Sso;
using wa.application.unit.Telemetry;
using wa.domain;

namespace wa.application.unit.Organizations;

/// <summary>T-038-01 (TA-4.2 #46, #73): save, delete and read of the Entra configuration.</summary>
public class IdpConfigHandlerTests
{
    private const string Guid1 = "ABCDEF01-2345-6789-ABCD-EF0123456789";
    private readonly StubMemberStore _members = new();
    private readonly FakeStore _store = new();
    private readonly Guid _orgId = Guid.NewGuid();

    private static WaTelemetryReporter Telemetry() => new(new RecordingLogger(), Encoding.UTF8.GetBytes("k"));

    private Task<IdpConfigSummary> Save(int provider = 0, string? tenant = "contoso.com", string? client = Guid1) =>
        new SaveIdpConfigHandler(_members, _store, Telemetry()).Handle(new SaveIdpConfigCommand(_orgId, Guid.NewGuid(), provider, tenant, client, "203.0.113.7"), CancellationToken.None);

    [Fact]
    public async Task Save_PassesNormalizedValuesAndIpSlot()
    {
        await Save(tenant: "Admin@Contoso.com");

        Assert.Equal("contoso.com", _store.SavedTenant);
        Assert.Equal("abcdef01-2345-6789-abcd-ef0123456789", _store.SavedClient);
        Assert.NotNull(_store.SavedIpHash);
        Assert.NotEqual("203.0.113.7", _store.SavedIpHash);
    }

    [Fact]
    public async Task Save_PlainMember_IsForbidden()
    {
        _members.CallerRole = OrgMemberRole.Member;

        await Assert.ThrowsAsync<OrganizationForbiddenException>(() => Save());
        Assert.Null(_store.SavedTenant);
    }

    [Fact]
    public async Task Save_NotAMember_IsNotFound()
    {
        _members.CallerRole = null;

        await Assert.ThrowsAsync<OrgNotFoundException>(() => Save());
    }

    [Fact]
    public async Task Save_Saml_IsProviderValidation()
    {
        var ex = await Assert.ThrowsAsync<OrganizationValidationException>(() => Save(provider: 1));

        Assert.Equal("provider", ex.Field);
    }

    [Theory]
    [InlineData("common", Guid1, "tenantId")]
    [InlineData("contoso.com", "nope", "clientId")]
    public async Task Save_BadIdentifier_IsFieldValidation(string tenant, string client, string field)
    {
        var ex = await Assert.ThrowsAsync<OrganizationValidationException>(() => Save(tenant: tenant, client: client));

        Assert.Equal(field, ex.Field);
        Assert.Null(_store.SavedTenant);
    }

    [Fact]
    public async Task Delete_NoRow_IsNotFound()
    {
        _store.DeleteResult = false;

        await Assert.ThrowsAsync<OrgNotFoundException>(() =>
            new DeleteIdpConfigHandler(_members, _store, Telemetry()).Handle(new DeleteIdpConfigCommand(_orgId, Guid.NewGuid(), 0, null), CancellationToken.None));
    }

    [Fact]
    public async Task Delete_Row_IsDeleted()
    {
        await new DeleteIdpConfigHandler(_members, _store, Telemetry()).Handle(new DeleteIdpConfigCommand(_orgId, Guid.NewGuid(), 0, null), CancellationToken.None);

        Assert.True(_store.Deleted);
    }

    private Task<IdpConfigList> Get() =>
        new GetIdpConfigsHandler(_members, new OrgsWithSlug(_orgId), _store, new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Wa:Url:Api"] = "https://api.test/" }).Build())
            .Handle(new GetIdpConfigsQuery(_orgId, Guid.NewGuid()), CancellationToken.None);

    [Fact]
    public async Task Get_PlainMember_IsForbidden()
    {
        _members.CallerRole = OrgMemberRole.Member;

        await Assert.ThrowsAsync<OrganizationForbiddenException>(Get);
    }

    [Fact]
    public async Task Get_NotAMember_IsNotFound()
    {
        _members.CallerRole = null;

        await Assert.ThrowsAsync<OrgNotFoundException>(Get);
    }

    [Fact]
    public async Task Get_Admin_ReturnsItemsAndRedirectUri()
    {
        var r = await Get();

        Assert.Single(r.Items);
        Assert.Equal("https://api.test/api/v1/auth/sso/oidc/acme/callback", r.RedirectUri);
    }

    private sealed class FakeStore : IIdpConfigStore
    {
        public string? SavedTenant { get; private set; }
        public string? SavedClient { get; private set; }
        public string? SavedIpHash { get; private set; }
        public bool DeleteResult { get; set; } = true;
        public bool Deleted { get; private set; }

        public Task<IReadOnlyList<IdpConfigSummary>> ListAsync(Guid orgId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<IdpConfigSummary>>([new IdpConfigSummary(0, "contoso.com", Guid1.ToLowerInvariant(), false, DateTime.UtcNow)]);

        public Task<IdpConfigSummary> SaveAsync(Guid orgId, byte provider, string tenantId, string clientId, Guid actorId, string? ipHash, CancellationToken ct)
        {
            (SavedTenant, SavedClient, SavedIpHash) = (tenantId, clientId, ipHash);
            return Task.FromResult(new IdpConfigSummary(provider, tenantId, clientId, false, DateTime.UtcNow));
        }

        public Task<bool> DeleteAsync(Guid orgId, byte provider, Guid actorId, string? ipHash, CancellationToken ct)
        {
            Deleted = DeleteResult;
            return Task.FromResult(DeleteResult);
        }

        public Task<OidcLoginConfig?> FindOidcBySlugAsync(string slug, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class OrgsWithSlug(Guid orgId) : IOrganizationStore
    {
        public Task<OrgCreateOutcome> CreateAsync(OrganizationDraft draft, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlySet<string>> TakenSlugsAsync(IReadOnlyCollection<string> slugs, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<MyOrgSummary>> ListForMemberAsync(Guid userId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<MyOrgSummary>>([new MyOrgSummary(orgId, "acme", "Acme", "westeurope", "business", OrgMemberRole.OrgAdmin)]);

        public Task<MyOrgSummary?> RenameAsync(OrganizationRename rename, CancellationToken ct) => throw new NotSupportedException();
    }
}
