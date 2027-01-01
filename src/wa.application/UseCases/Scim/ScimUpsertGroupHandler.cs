using MediatR;
using wa.application.Ports;

namespace wa.application.UseCases.Scim;

/// <summary>US-039-02 (FR-039-8): creates or patches a group and emits <c>scim.group_synced</c> only when the group was created or its member set changed.</summary>
/// <param name="store">Persistence port.</param>
/// <param name="events">Event publisher.</param>
/// <param name="timeProvider">Clock.</param>
public sealed class ScimUpsertGroupHandler(IScimGroupStore store, IEventPublisher events, TimeProvider timeProvider) : IRequestHandler<ScimUpsertGroupCommand, ScimGroupResource>
{
    private readonly IScimGroupStore _store = store;
    private readonly IEventPublisher _events = events;
    private readonly TimeProvider _timeProvider = timeProvider;

    /// <inheritdoc />
    /// <exception cref="ScimRequestException">The group does not exist, the name is taken, a member is unknown, or a value is not valid.</exception>
    public async Task<ScimGroupResource> Handle(ScimUpsertGroupCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Id is null)
        {
            var create = request.Create ?? throw ScimRequestException.InvalidValue("The request holds no group.");
            create.EnsureValid();
        }
        else if (request.Ops is null)
        {
            throw ScimRequestException.InvalidValue("The request holds no change.");
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var result = await _store.UpsertAsync(new ScimGroupUpsert(request.OrgId, request.OrgSlug, request.Id, request.Create, request.Ops, now), cancellationToken)
            ?? throw ScimRequestException.NotFound();
        if (result.Created || result.MembersChanged)
            await ScimGroupSyncedEmitter.EmitAsync(_events, now, request.OrgId, result.Resource.Id, cancellationToken);
        return result.Resource;
    }
}
