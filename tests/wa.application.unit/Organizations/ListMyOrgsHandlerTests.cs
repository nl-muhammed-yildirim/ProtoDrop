using wa.application.UseCases.Organizations;

namespace wa.application.unit.Organizations;

/// <summary>US-040-01 (TA-4.2 #51): the list-my-organizations handler passes the caller to the store and returns its rows.</summary>
public class ListMyOrgsHandlerTests
{
    [Fact]
    public async Task ReturnsTheStoreRows_ForTheCaller()
    {
        var user = Guid.NewGuid();
        MyOrgSummary[] rows =
        [
            new(Guid.NewGuid(), "zulu", "Zulu", "westeurope", "business", 1),
            new(Guid.NewGuid(), "acme", "Acme", "westeurope", "business", 0)
        ];
        var store = new StubStore(rows);

        var result = await new ListMyOrgsHandler(store).Handle(new ListMyOrgsQuery(user), CancellationToken.None);

        Assert.Equal(rows, result);
        Assert.Equal(user, store.SeenUser);
    }

    [Fact]
    public async Task NullRequest_Throws()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => new ListMyOrgsHandler(new StubStore([])).Handle(null!, CancellationToken.None));
    }

    private sealed class StubStore(IReadOnlyList<MyOrgSummary> rows) : IOrganizationStore
    {
        public Guid? SeenUser { get; private set; }

        public Task<OrgCreateOutcome> CreateAsync(OrganizationDraft draft, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlySet<string>> TakenSlugsAsync(IReadOnlyCollection<string> slugs, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<MyOrgSummary>> ListForMemberAsync(Guid userId, CancellationToken ct)
        {
            SeenUser = userId;
            return Task.FromResult(rows);
        }

        public Task<MyOrgSummary?> RenameAsync(OrganizationRename rename, CancellationToken ct) => throw new NotSupportedException();
    }
}
