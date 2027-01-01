using wa.application.UseCases.Scim;
using wa.domain.Scim;

namespace wa.application.unit.Scim;

/// <summary>Hand-rolled in-memory <see cref="IScimUserStore"/>: keeps resources per organization and reports the same Changed/Action shape as the real store.</summary>
internal sealed class FakeScimUserStore : IScimUserStore
{
    public List<(Guid Org, ScimUserResource Resource)> Rows { get; } = [];

    public Task<ScimUserResource?> GetAsync(Guid orgId, Guid id, CancellationToken ct) =>
        Task.FromResult(Rows.Where(r => r.Org == orgId && r.Resource.Id == id).Select(r => r.Resource).FirstOrDefault());

    public Task<ScimUserPage> ListAsync(Guid orgId, ScimUserFilter? filter, int startIndex, int count, CancellationToken ct)
    {
        var all = Rows.Where(r => r.Org == orgId).Select(r => r.Resource)
            .Where(r => filter is null || (filter.ByExternalId ? r.ExternalId == filter.Value : string.Equals(r.UserName, filter.Value, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        return Task.FromResult(new ScimUserPage(all.Count, startIndex, all.Skip(startIndex - 1).Take(count).ToList()));
    }

    public Task<ScimCreateResult> CreateAsync(ScimCreate request, CancellationToken ct)
    {
        var w = request.Write;
        if (Rows.Any(r => r.Org == request.OrgId && string.Equals(r.Resource.UserName, w.UserName, StringComparison.OrdinalIgnoreCase))) throw ScimRequestException.Conflict();
        var res = new ScimUserResource(Guid.NewGuid(), w.UserName, w.ExternalId, w.DisplayName, w.GivenName, w.FamilyName, w.WorkEmail, w.Active, request.NowUtc, request.NowUtc);
        Rows.Add((request.OrgId, res));
        return Task.FromResult(new ScimCreateResult(res, ScimProtocol.ActionCreated));
    }

    public Task<ScimUpdateResult> UpdateAsync(ScimUpdate request, CancellationToken ct)
    {
        var i = Rows.FindIndex(r => r.Org == request.OrgId && r.Resource.Id == request.Id);
        if (i < 0) return Task.FromResult(new ScimUpdateResult(null, false, null));
        var cur = Rows[i].Resource;
        var before = new ScimUserWrite(cur.UserName, cur.ExternalId, cur.DisplayName, cur.GivenName, cur.FamilyName, cur.WorkEmail, cur.Active);
        var next = request.Apply(before);
        next.EnsureValid();
        if (next == before) return Task.FromResult(new ScimUpdateResult(cur, false, null));
        var updated = cur with
        {
            UserName = next.UserName,
            ExternalId = next.ExternalId,
            DisplayName = next.DisplayName,
            GivenName = next.GivenName,
            FamilyName = next.FamilyName,
            WorkEmail = next.WorkEmail,
            Active = next.Active,
            UpdatedAtUtc = request.NowUtc,
        };
        Rows[i] = (request.OrgId, updated);
        var action = before.Active == next.Active ? ScimProtocol.ActionUpdated : next.Active ? ScimProtocol.ActionReactivated : ScimProtocol.ActionDeactivated;
        return Task.FromResult(new ScimUpdateResult(updated, true, action));
    }

    public Task<bool> DeleteAsync(Guid orgId, string orgSlug, Guid id, DateTime nowUtc, CancellationToken ct) =>
        Task.FromResult(Rows.RemoveAll(r => r.Org == orgId && r.Resource.Id == id) > 0);

    public Task<int> CountProvisionedAsync(Guid orgId, CancellationToken ct) => Task.FromResult(Rows.Count(r => r.Org == orgId && r.Resource.Active));
}
