using wa.application.UseCases.Organizations;

namespace wa.application.unit.Organizations;

/// <summary>US-040-03: hand-rolled <see cref="IOrgAuditStore"/> that records what the handlers ask for.</summary>
internal sealed class StubAuditStore : IOrgAuditStore
{
    public List<OrgAuditRow> Rows { get; set; } = [];
    public OrgAuditSnapshot Snapshot { get; set; } = new("acme", 0, 0);
    public OrgAuditFilter? LastFilter { get; private set; }
    public (DateTime AtUtc, long Id)? LastAfter { get; private set; }
    public int LastTake { get; private set; }
    public long LastMaxId { get; private set; }
    public int PageCalls { get; private set; }
    public int SnapshotCalls { get; private set; }
    public OrgAuditWrite? Written { get; private set; }
    public int WriteCalls { get; private set; }

    public Task<IReadOnlyList<OrgAuditRow>> GetPageAsync(Guid orgId, OrgAuditFilter filter, (DateTime AtUtc, long Id)? after, int take, CancellationToken ct)
    {
        PageCalls++;
        LastFilter = filter;
        LastAfter = after;
        LastTake = take;
        return Task.FromResult<IReadOnlyList<OrgAuditRow>>(Rows.Take(take).ToList());
    }

    public Task<OrgAuditSnapshot> SnapshotAsync(Guid orgId, OrgAuditFilter filter, CancellationToken ct)
    {
        SnapshotCalls++;
        LastFilter = filter;
        return Task.FromResult(Snapshot);
    }

    public async IAsyncEnumerable<OrgAuditRow> StreamAsync(Guid orgId, OrgAuditFilter filter, long maxId, int take, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        LastMaxId = maxId;
        LastTake = take;
        foreach (var row in Rows) yield return row;
        await Task.CompletedTask;
    }

    public Task WriteAsync(OrgAuditWrite entry, CancellationToken ct)
    {
        WriteCalls++;
        Written = entry;
        return Task.CompletedTask;
    }

    public static OrgAuditRow Row(long id, DateTime? at = null, string? email = "a@x.test", string? details = null) =>
        new(id, at ?? new DateTime(2026, 3, 4, 10, 0, 0, DateTimeKind.Utc), null, null, email, "org.created", "organization", Guid.Parse("11111111-1111-1111-1111-111111111111"), "hash", details);
}
