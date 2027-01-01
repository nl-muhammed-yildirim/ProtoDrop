using wa.application.UseCases.Scim;

namespace wa.application.unit.Scim;

/// <summary>In-memory <see cref="IScimGroupStore"/>: the same dedup rules as the SQL store (G6), without locks. Members are not checked against users unless <see cref="KnownUsers"/> holds ids.</summary>
internal sealed class FakeScimGroupStore : IScimGroupStore
{
    private sealed record Row(Guid Id, string Name, string? ExternalId, List<Guid> Members, DateTime CreatedAtUtc, DateTime UpdatedAtUtc);

    private readonly Dictionary<Guid, Row> _rows = [];

    /// <summary>When not null, an added member outside this set is refused as in the SQL store.</summary>
    public HashSet<Guid>? KnownUsers { get; set; }

    public int AuditRows { get; private set; }

    public Task<ScimGroupResource?> GetAsync(Guid orgId, Guid id, bool withMembers, CancellationToken ct) =>
        Task.FromResult(_rows.TryGetValue(id, out var r) ? ToResource(r, withMembers) : null);

    public Task<ScimGroupPage> ListAsync(Guid orgId, ScimGroupFilter? filter, int startIndex, int count, bool withMembers, CancellationToken ct)
    {
        var all = _rows.Values
            .Where(r => filter is null || string.Equals(filter.ByExternalId ? r.ExternalId : r.Name, filter.Value, StringComparison.OrdinalIgnoreCase))
            .OrderBy(r => r.CreatedAtUtc).ToList();
        return Task.FromResult(new ScimGroupPage(all.Count, startIndex, all.Skip(startIndex - 1).Take(count).Select(r => ToResource(r, withMembers)).ToList()));
    }

    public Task<ScimGroupWriteResult?> UpsertAsync(ScimGroupUpsert request, CancellationToken ct)
    {
        if (request.Id is null)
        {
            var w = request.Create!;
            if (_rows.Values.Any(r => string.Equals(r.Name, w.DisplayName.Trim(), StringComparison.OrdinalIgnoreCase))) throw ScimRequestException.GroupConflict();
            Check(w.Members);
            var row = new Row(Guid.NewGuid(), w.DisplayName.Trim(), w.ExternalId, [.. w.Members], request.NowUtc, request.NowUtc);
            _rows[row.Id] = row;
            AuditRows++;
            return Task.FromResult<ScimGroupWriteResult?>(new ScimGroupWriteResult(ToResource(row, true), w.Members.Count > 0, true));
        }

        if (!_rows.TryGetValue(request.Id.Value, out var stored)) return Task.FromResult<ScimGroupWriteResult?>(null);
        var next = ScimGroupPatchApplier.Apply(new ScimGroupWrite(stored.Name, stored.ExternalId, stored.Members), request.Patch!);
        var name = next.DisplayName.Trim();
        var membersChanged = !stored.Members.ToHashSet().SetEquals(next.Members);
        var attributesChanged = name != stored.Name || next.ExternalId != stored.ExternalId;
        if (!membersChanged && !attributesChanged) return Task.FromResult<ScimGroupWriteResult?>(new ScimGroupWriteResult(ToResource(stored, true), false, false));
        Check(next.Members.Where(m => !stored.Members.Contains(m)).ToList());
        var updated = stored with { Name = name, ExternalId = next.ExternalId, Members = [.. next.Members], UpdatedAtUtc = request.NowUtc };
        _rows[updated.Id] = updated;
        AuditRows++;
        return Task.FromResult<ScimGroupWriteResult?>(new ScimGroupWriteResult(ToResource(updated, true), membersChanged, false));
    }

    public Task<bool> DeleteAsync(Guid orgId, string orgSlug, Guid id, DateTime nowUtc, CancellationToken ct)
    {
        var removed = _rows.Remove(id);
        if (removed) AuditRows++;
        return Task.FromResult(removed);
    }

    private void Check(IReadOnlyCollection<Guid> added)
    {
        if (KnownUsers is not null && added.Any(a => !KnownUsers.Contains(a))) throw ScimRequestException.UnknownMember();
    }

    private static ScimGroupResource ToResource(Row r, bool withMembers) => new(r.Id, r.Name, r.ExternalId, r.CreatedAtUtc, r.UpdatedAtUtc, withMembers ? [.. r.Members] : null);
}
